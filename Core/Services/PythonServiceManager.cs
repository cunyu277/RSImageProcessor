using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace RSImageProcessor.Core.Services
{
    /// <summary>
    /// Python API服务管理器 - 增强版
    /// 支持Anaconda环境、服务监控、自动重启等功能
    /// </summary>
    public class PythonServiceManager : IDisposable
    {
        private Process? _process;
        private bool _disposed;
        private static PythonServiceManager? _instance;
        private readonly StringBuilder _outputLog = new();
        private readonly StringBuilder _errorLog = new();
        private CancellationTokenSource? _healthCheckCts;
        private Task? _healthCheckTask;

        public static PythonServiceManager Instance => _instance ??= new PythonServiceManager();

        #region 属性

        /// <summary>
        /// 服务是否正在运行
        /// </summary>
        public bool IsRunning => _process != null && !_process.HasExited;

        /// <summary>
        /// 服务端口
        /// </summary>
        public int Port { get; private set; } = 8080;

        /// <summary>
        /// 最后错误信息
        /// </summary>
        public string? LastError { get; private set; }

        /// <summary>
        /// 服务启动时间
        /// </summary>
        public DateTime? StartTime { get; private set; }

        /// <summary>
        /// 输出日志
        /// </summary>
        public string OutputLog => _outputLog.ToString();

        /// <summary>
        /// 错误日志
        /// </summary>
        public string ErrorLog => _errorLog.ToString();

        /// <summary>
        /// 是否启用自动重启
        /// </summary>
        public bool AutoRestart { get; set; } = false;

        /// <summary>
        /// 服务状态变化事件
        /// </summary>
        public event EventHandler<ServiceStatusEventArgs>? StatusChanged;

        #endregion

        #region Conda环境

        /// <summary>
        /// Conda环境信息
        /// </summary>
        public class CondaEnvInfo
        {
            public string Name { get; set; } = "";
            public string Path { get; set; } = "";
            public bool IsActive { get; set; }
            public string? PythonVersion { get; set; }
            public override string ToString() => IsActive ? $"* {Name}" : Name;
        }

        /// <summary>
        /// 获取所有Conda环境
        /// </summary>
        public async Task<List<CondaEnvInfo>> GetCondaEnvironmentsAsync()
        {
            var envs = new List<CondaEnvInfo>();

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = "/c conda env list",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using var process = Process.Start(psi);
                if (process == null) return envs;

                var output = await process.StandardOutput.ReadToEndAsync();
                await process.WaitForExitAsync();

                // 解析输出
                var lines = output.Split('\n');
                foreach (var line in lines)
                {
                    var trimmed = line.Trim();
                    if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith("#"))
                        continue;

                    // 匹配: name  [*]  path
                    var match = Regex.Match(trimmed, @"^(\S+)\s+(\*)?\s*(.+)$");
                    if (match.Success)
                    {
                        var name = match.Groups[1].Value;
                        var isActive = match.Groups[2].Value == "*";
                        var path = match.Groups[3].Value.Trim();

                        if (Directory.Exists(path))
                        {
                            envs.Add(new CondaEnvInfo
                            {
                                Name = name,
                                Path = path,
                                IsActive = isActive
                            });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"获取Conda环境失败: {ex.Message}");
            }

            return envs;
        }

        /// <summary>
        /// 检查指定Conda环境
        /// </summary>
        public async Task<(bool Success, string Message)> CheckCondaEnvAsync(string envName)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c conda activate {envName} && python --version",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using var process = Process.Start(psi);
                if (process == null) return (false, "无法启动进程");

                var output = await process.StandardOutput.ReadToEndAsync();
                var error = await process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();

                var result = !string.IsNullOrEmpty(output) ? output.Trim() : error.Trim();

                if (result.Contains("Python"))
                {
                    return (true, $"{result} (Conda: {envName})");
                }

                return (false, $"环境检查失败: {result}");
            }
            catch (Exception ex)
            {
                return (false, $"检查失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 检查环境依赖
        /// </summary>
        public async Task<(bool Success, List<string> MissingPackages)> CheckDependenciesAsync(string envName)
        {
            var missing = new List<string>();
            var requiredPackages = new[] { "fastapi", "uvicorn", "requests", "python-dotenv", "pydantic" };

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c conda run -n {envName} pip list",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using var process = Process.Start(psi);
                if (process == null) return (false, missing);

                var output = await process.StandardOutput.ReadToEndAsync();
                await process.WaitForExitAsync();

                var outputLower = output.ToLower();
                foreach (var pkg in requiredPackages)
                {
                    if (!outputLower.Contains(pkg.ToLower()))
                    {
                        missing.Add(pkg);
                    }
                }

                return (missing.Count == 0, missing);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"检查依赖失败: {ex.Message}");
                return (false, missing);
            }
        }

        #endregion

        #region 脚本路径

        /// <summary>
        /// 获取Python脚本路径
        /// </summary>
        public static string GetScriptPath()
        {
            var settings = AppSettings.Instance;
            if (!string.IsNullOrEmpty(settings.PythonScriptPath) && File.Exists(settings.PythonScriptPath))
                return settings.PythonScriptPath;

            var appDir = AppDomain.CurrentDomain.BaseDirectory;

            // 尝试多个可能的路径
            var possiblePaths = new[]
            {
                Path.Combine(appDir, "scripts", "qwen_reverse_fastapi.py"),
                Path.Combine(appDir, "qwen_reverse_fastapi.py"),
                Path.Combine(appDir, "..", "scripts", "qwen_reverse_fastapi.py"),
                Path.Combine(appDir, "..", "..", "scripts", "qwen_reverse_fastapi.py"),
            };

            foreach (var path in possiblePaths)
            {
                var fullPath = Path.GetFullPath(path);
                if (File.Exists(fullPath))
                    return fullPath;
            }

            // 向上查找
            var currentDir = new DirectoryInfo(appDir);
            for (int i = 0; i < 5; i++)
            {
                if (currentDir?.Parent == null) break;
                currentDir = currentDir.Parent;

                var scriptPath = Path.Combine(currentDir.FullName, "scripts", "qwen_reverse_fastapi.py");
                if (File.Exists(scriptPath))
                    return scriptPath;
            }

            return Path.Combine(appDir, "scripts", "qwen_reverse_fastapi.py");
        }

        /// <summary>
        /// 验证脚本文件
        /// </summary>
        public static (bool IsValid, string Message) ValidateScript(string scriptPath)
        {
            if (string.IsNullOrEmpty(scriptPath))
                return (false, "脚本路径为空");

            if (!File.Exists(scriptPath))
                return (false, $"脚本文件不存在: {scriptPath}");

            try
            {
                var content = File.ReadAllText(scriptPath);

                // 检查是否包含关键代码
                if (!content.Contains("FastAPI") && !content.Contains("fastapi"))
                    return (false, "脚本不包含FastAPI");

                if (!content.Contains("uvicorn"))
                    return (false, "脚本不包含uvicorn");

                return (true, "脚本验证通过");
            }
            catch (Exception ex)
            {
                return (false, $"读取脚本失败: {ex.Message}");
            }
        }

        #endregion

        #region 服务管理

        /// <summary>
        /// 启动服务
        /// </summary>
        public async Task<bool> StartServiceAsync(int port = 8080)
        {
            if (IsRunning)
            {
                if (Port == port) return true;
                StopService();
            }

            Port = port;
            _outputLog.Clear();
            _errorLog.Clear();

            var settings = AppSettings.Instance;
            var scriptPath = !string.IsNullOrEmpty(settings.PythonScriptPath)
                ? settings.PythonScriptPath
                : GetScriptPath();

            // 验证脚本
            var (isValid, validateMsg) = ValidateScript(scriptPath);
            if (!isValid)
            {
                LastError = $"脚本验证失败: {validateMsg}\n\n请在API设置中选择正确的脚本路径";
                OnStatusChanged(ServiceStatus.Error, LastError);
                return false;
            }

            // 检查Conda环境
            if (string.IsNullOrEmpty(settings.CondaEnvName))
            {
                LastError = "请先选择Conda环境！\n\n在API设置中选择一个已安装依赖的Conda环境";
                OnStatusChanged(ServiceStatus.Error, LastError);
                return false;
            }

            try
            {
                OnStatusChanged(ServiceStatus.Starting, "正在启动服务...");

                // 使用conda run运行脚本
                var command = $"conda run -n {settings.CondaEnvName} python \"{scriptPath}\"";

                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c {command}",
                    WorkingDirectory = Path.GetDirectoryName(scriptPath),
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };

                // 设置环境变量
                psi.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";

                _process = Process.Start(psi);
                if (_process == null)
                {
                    LastError = "无法启动Python进程";
                    OnStatusChanged(ServiceStatus.Error, LastError);
                    return false;
                }

                // 设置进程退出事件
                _process.EnableRaisingEvents = true;
                _process.Exited += Process_Exited;

                // 异步读取输出
                _process.OutputDataReceived += (s, e) =>
                {
                    if (!string.IsNullOrEmpty(e.Data))
                    {
                        _outputLog.AppendLine($"[{DateTime.Now:HH:mm:ss}] {e.Data}");
                        Debug.WriteLine($"[Python] {e.Data}");
                    }
                };

                _process.ErrorDataReceived += (s, e) =>
                {
                    if (!string.IsNullOrEmpty(e.Data))
                    {
                        _errorLog.AppendLine($"[{DateTime.Now:HH:mm:ss}] {e.Data}");
                        Debug.WriteLine($"[Python Error] {e.Data}");
                    }
                };

                _process.BeginOutputReadLine();
                _process.BeginErrorReadLine();

                // 等待服务启动
                var startupTimeout = settings.ServiceStartupTimeout * 1000;
                var elapsed = 0;
                var checkInterval = 500;

                while (elapsed < startupTimeout)
                {
                    await Task.Delay(checkInterval);
                    elapsed += checkInterval;

                    if (_process.HasExited)
                    {
                        LastError = BuildStartupError();
                        OnStatusChanged(ServiceStatus.Error, LastError);
                        return false;
                    }

                    if (await CheckServiceHealthAsync())
                    {
                        StartTime = DateTime.Now;
                        LastError = null;
                        OnStatusChanged(ServiceStatus.Running, $"服务已启动 (端口 {Port})");

                        // 启动健康检查任务
                        StartHealthCheck();

                        return true;
                    }
                }

                LastError = "服务启动超时\n\n请检查:\n1. 端口是否被占用\n2. 防火墙设置\n3. 查看日志获取更多信息";
                OnStatusChanged(ServiceStatus.Error, LastError);
                return false;
            }
            catch (Exception ex)
            {
                LastError = $"启动服务失败: {ex.Message}";
                OnStatusChanged(ServiceStatus.Error, LastError);
                return false;
            }
        }

        private string BuildStartupError()
        {
            var sb = new StringBuilder();
            sb.AppendLine("服务启动后立即退出");
            sb.AppendLine();
            sb.AppendLine("可能原因:");
            sb.AppendLine("1. 缺少依赖库");
            sb.AppendLine("2. .env文件配置错误");
            sb.AppendLine("3. 端口被占用");
            sb.AppendLine("4. Python脚本语法错误");
            sb.AppendLine();

            if (_errorLog.Length > 0)
            {
                sb.AppendLine("错误日志:");
                sb.AppendLine("─────────────────");
                var errorLines = _errorLog.ToString().Split('\n');
                foreach (var line in errorLines.TakeLast(10))
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        sb.AppendLine(line);
                }
            }

            return sb.ToString();
        }

        private void Process_Exited(object? sender, EventArgs e)
        {
            OnStatusChanged(ServiceStatus.Stopped, "服务已停止");

            if (AutoRestart && !_disposed)
            {
                Debug.WriteLine("服务意外退出，尝试自动重启...");
                Task.Run(async () =>
                {
                    await Task.Delay(2000);
                    if (!_disposed)
                    {
                        await StartServiceAsync(Port);
                    }
                });
            }
        }

        /// <summary>
        /// 停止服务
        /// </summary>
        public void StopService()
        {
            StopHealthCheck();

            if (_process != null && !_process.HasExited)
            {
                try
                {
                    _process.Kill(true);
                    _process.WaitForExit(5000);
                }
                catch { }
                finally
                {
                    _process.Dispose();
                    _process = null;
                }
            }

            StartTime = null;
            OnStatusChanged(ServiceStatus.Stopped, "服务已停止");
        }

        /// <summary>
        /// 重启服务
        /// </summary>
        public async Task<bool> RestartServiceAsync()
        {
            StopService();
            await Task.Delay(1000);
            return await StartServiceAsync(Port);
        }

        #endregion

        #region 健康检查

        /// <summary>
        /// 检查服务健康状态
        /// </summary>
        public async Task<bool> CheckServiceHealthAsync()
        {
            try
            {
                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
                var response = await client.GetAsync($"http://localhost:{Port}/health");
                return response.IsSuccessStatusCode;
            }
            catch
            {
                try
                {
                    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
                    var response = await client.GetAsync($"http://localhost:{Port}/");
                    return response.IsSuccessStatusCode;
                }
                catch
                {
                    return false;
                }
            }
        }

        private void StartHealthCheck()
        {
            StopHealthCheck();

            _healthCheckCts = new CancellationTokenSource();
            _healthCheckTask = Task.Run(async () =>
            {
                while (!_healthCheckCts.Token.IsCancellationRequested)
                {
                    await Task.Delay(30000, _healthCheckCts.Token); // 每30秒检查一次

                    if (IsRunning)
                    {
                        var isHealthy = await CheckServiceHealthAsync();
                        if (!isHealthy)
                        {
                            OnStatusChanged(ServiceStatus.Unhealthy, "服务响应异常");
                        }
                    }
                }
            }, _healthCheckCts.Token);
        }

        private void StopHealthCheck()
        {
            _healthCheckCts?.Cancel();
            _healthCheckCts?.Dispose();
            _healthCheckCts = null;
            _healthCheckTask = null;
        }

        #endregion

        #region 事件

        private void OnStatusChanged(ServiceStatus status, string message)
        {
            StatusChanged?.Invoke(this, new ServiceStatusEventArgs(status, message));
        }

        #endregion

        #region IDisposable

        public void Dispose()
        {
            if (!_disposed)
            {
                AutoRestart = false;
                StopService();
                _disposed = true;
            }
        }

        #endregion
    }

    #region 辅助类

    /// <summary>
    /// 服务状态
    /// </summary>
    public enum ServiceStatus
    {
        Stopped,
        Starting,
        Running,
        Unhealthy,
        Error
    }

    /// <summary>
    /// 服务状态事件参数
    /// </summary>
    public class ServiceStatusEventArgs : EventArgs
    {
        public ServiceStatus Status { get; }
        public string Message { get; }
        public DateTime Timestamp { get; }

        public ServiceStatusEventArgs(ServiceStatus status, string message)
        {
            Status = status;
            Message = message;
            Timestamp = DateTime.Now;
        }
    }

    #endregion
}
