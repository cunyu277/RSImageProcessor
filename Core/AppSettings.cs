using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RSImageProcessor.Core
{
    /// <summary>
    /// 应用配置管理 - 增强版
    /// 支持完整的API配置、Python服务配置、历史记录等
    /// </summary>
    public class AppSettings
    {
        private static readonly string ConfigPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "RSImageProcessor", "settings.json");

        private static AppSettings? _instance;
        public static AppSettings Instance => _instance ??= Load();

        #region API配置

        /// <summary>
        /// API基础地址
        /// </summary>
        public string ApiBaseUrl { get; set; } = "http://localhost:8080";

        /// <summary>
        /// API认证Token
        /// </summary>
        public string ApiToken { get; set; } = "sk-666";

        /// <summary>
        /// 默认模型名称
        /// </summary>
        public string ApiModel { get; set; } = "qwen3-vl-plus";

        /// <summary>
        /// API端口
        /// </summary>
        public int ApiPort { get; set; } = 8080;

        /// <summary>
        /// 请求超时时间(秒)
        /// </summary>
        public int ApiTimeout { get; set; } = 180;

        /// <summary>
        /// 最大重试次数
        /// </summary>
        public int ApiRetries { get; set; } = 3;

        /// <summary>
        /// 是否启用思考模式
        /// </summary>
        public bool EnableThinking { get; set; } = false;

        /// <summary>
        /// 思考预算
        /// </summary>
        public int? ThinkingBudget { get; set; } = null;

        /// <summary>
        /// 是否启用流式响应
        /// </summary>
        public bool EnableStreaming { get; set; } = true;

        #endregion

        #region Python服务配置

        /// <summary>
        /// Python脚本路径
        /// </summary>
        public string PythonScriptPath { get; set; } = "";

        /// <summary>
        /// Conda环境名称
        /// </summary>
        public string CondaEnvName { get; set; } = "";

        /// <summary>
        /// 服务自动启动
        /// </summary>
        public bool AutoStartService { get; set; } = false;

        /// <summary>
        /// 服务启动超时(秒)
        /// </summary>
        public int ServiceStartupTimeout { get; set; } = 30;

        #endregion

        #region 提示词模板

        /// <summary>
        /// 图像描述默认提示词
        /// </summary>
        public string DefaultDescriptionPrompt { get; set; } =
            "请为这张图像生成客观、简洁的中文描述：概述主要场景/目标/结构，若有明显异常或潜在风险请简述。";

        /// <summary>
        /// 图像分析默认提示词
        /// </summary>
        public string DefaultAnalysisPrompt { get; set; } =
            "请详细分析这张图像，包括：1) 主要内容 2) 关键特征 3) 可能的用途或场景";

        /// <summary>
        /// 遥感图像分析提示词
        /// </summary>
        public string RemoteSensingPrompt { get; set; } =
            "这是一张遥感图像，请分析：1) 地物类型 2) 空间分布特征 3) 可能的变化或异常";

        /// <summary>
        /// 自定义提示词模板列表
        /// </summary>
        public List<PromptTemplate> CustomPrompts { get; set; } = new();

        #endregion

        #region 可用模型列表

        /// <summary>
        /// 可用的模型列表
        /// </summary>
        public List<string> AvailableModels { get; set; } = new()
        {
            "qwen3-vl-plus",
            "qwen3-vl-max",
            "qwen-vl-plus",
            "qwen-vl-max",
            "qwen3-max",
            "qwen-max-latest",
            "qwen-plus-2025-09-11",
            "qwen-turbo-2025-02-11",
            "qwq-32b",
            "qvq-72b-preview-0310"
        };

        #endregion

        #region UI配置

        /// <summary>
        /// 主题模式 (Dark/Light)
        /// </summary>
        public string ThemeMode { get; set; } = "Dark";

        /// <summary>
        /// 字体大小
        /// </summary>
        public double FontSize { get; set; } = 14;

        /// <summary>
        /// 聊天气泡最大宽度
        /// </summary>
        public double ChatBubbleMaxWidth { get; set; } = 500;

        /// <summary>
        /// 是否显示时间戳
        /// </summary>
        public bool ShowTimestamp { get; set; } = true;

        /// <summary>
        /// 是否自动滚动到底部
        /// </summary>
        public bool AutoScrollToBottom { get; set; } = true;

        #endregion

        #region 历史记录

        /// <summary>
        /// 最大历史记录条数
        /// </summary>
        public int MaxHistoryItems { get; set; } = 100;

        /// <summary>
        /// 最近使用的图像路径
        /// </summary>
        public List<string> RecentImages { get; set; } = new();

        /// <summary>
        /// 最近使用的提示词
        /// </summary>
        public List<string> RecentPrompts { get; set; } = new();

        #endregion

        #region 方法

        /// <summary>
        /// 加载配置
        /// </summary>
        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    var json = File.ReadAllText(ConfigPath);
                    var options = new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true,
                        WriteIndented = true
                    };
                    var settings = JsonSerializer.Deserialize<AppSettings>(json, options);
                    if (settings != null)
                    {
                        _instance = settings;
                        return settings;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"加载配置失败: {ex.Message}");
            }

            return new AppSettings();
        }

        /// <summary>
        /// 保存配置
        /// </summary>
        public void Save()
        {
            try
            {
                var dir = Path.GetDirectoryName(ConfigPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var options = new JsonSerializerOptions
                {
                    WriteIndented = true,
                    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
                };
                var json = JsonSerializer.Serialize(this, options);
                File.WriteAllText(ConfigPath, json);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"保存配置失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 重新加载配置
        /// </summary>
        public static void Reload()
        {
            _instance = null;
            _instance = Load();
        }

        /// <summary>
        /// 添加最近使用的图像
        /// </summary>
        public void AddRecentImage(string path)
        {
            if (string.IsNullOrEmpty(path)) return;

            RecentImages.Remove(path);
            RecentImages.Insert(0, path);

            if (RecentImages.Count > 20)
            {
                RecentImages.RemoveRange(20, RecentImages.Count - 20);
            }

            Save();
        }

        /// <summary>
        /// 添加最近使用的提示词
        /// </summary>
        public void AddRecentPrompt(string prompt)
        {
            if (string.IsNullOrEmpty(prompt)) return;

            RecentPrompts.Remove(prompt);
            RecentPrompts.Insert(0, prompt);

            if (RecentPrompts.Count > 50)
            {
                RecentPrompts.RemoveRange(50, RecentPrompts.Count - 50);
            }

            Save();
        }

        /// <summary>
        /// 获取完整的API URL
        /// </summary>
        public string GetApiUrl(string endpoint)
        {
            return $"{ApiBaseUrl.TrimEnd('/')}/{endpoint.TrimStart('/')}";
        }

        /// <summary>
        /// 重置为默认值
        /// </summary>
        public void ResetToDefaults()
        {
            var defaults = new AppSettings();

            ApiBaseUrl = defaults.ApiBaseUrl;
            ApiToken = defaults.ApiToken;
            ApiModel = defaults.ApiModel;
            ApiPort = defaults.ApiPort;
            ApiTimeout = defaults.ApiTimeout;
            ApiRetries = defaults.ApiRetries;
            EnableThinking = defaults.EnableThinking;
            ThinkingBudget = defaults.ThinkingBudget;
            EnableStreaming = defaults.EnableStreaming;
            DefaultDescriptionPrompt = defaults.DefaultDescriptionPrompt;
            DefaultAnalysisPrompt = defaults.DefaultAnalysisPrompt;
            RemoteSensingPrompt = defaults.RemoteSensingPrompt;

            Save();
        }

        #endregion
    }

    /// <summary>
    /// 提示词模板
    /// </summary>
    public class PromptTemplate
    {
        /// <summary>
        /// 模板名称
        /// </summary>
        public string Name { get; set; } = "";

        /// <summary>
        /// 模板内容
        /// </summary>
        public string Content { get; set; } = "";

        /// <summary>
        /// 模板类型 (Image/Text/Analysis等)
        /// </summary>
        public string Type { get; set; } = "Image";

        /// <summary>
        /// 创建时间
        /// </summary>
        public DateTime CreatedAt { get; set; } = DateTime.Now;

        /// <summary>
        /// 使用次数
        /// </summary>
        public int UseCount { get; set; } = 0;
    }
}
