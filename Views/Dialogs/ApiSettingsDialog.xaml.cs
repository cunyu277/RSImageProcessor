using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using HandyControl.Controls;
using Microsoft.Win32;
using RSImageProcessor.Core;
using RSImageProcessor.Core.Services;

namespace RSImageProcessor.Views.Dialogs
{
    /// <summary>
    /// API设置对话框 - 增强版
    /// 支持服务配置、API配置、提示词模板等
    /// </summary>
    public partial class ApiSettingsDialog : HandyControl.Controls.Window
    {
        private readonly PythonServiceManager _serviceManager = PythonServiceManager.Instance;

        public ApiSettingsDialog()
        {
            InitializeComponent();
            LoadSettings();
            UpdateServiceStatus();

            // 绑定事件
            ChkUseThinkingBudget.Checked += (s, e) => NumThinkingBudget.IsEnabled = true;
            ChkUseThinkingBudget.Unchecked += (s, e) => NumThinkingBudget.IsEnabled = false;
        }

        #region 加载和保存配置

        private void LoadSettings()
        {
            var settings = AppSettings.Instance;

            // 服务配置
            NumPort.Value = settings.ApiPort;
            TxtScriptPath.Text = settings.PythonScriptPath;
            ChkAutoStart.IsChecked = settings.AutoStartService;

            // API配置
            SetComboBoxValue(CmbModel, settings.ApiModel);
            TxtApiToken.Text = settings.ApiToken;
            NumTimeout.Value = settings.ApiTimeout;
            NumRetries.Value = settings.ApiRetries;
            ChkEnableThinking.IsChecked = settings.EnableThinking;
            ChkEnableStreaming.IsChecked = settings.EnableStreaming;

            if (settings.ThinkingBudget.HasValue)
            {
                ChkUseThinkingBudget.IsChecked = true;
                NumThinkingBudget.Value = settings.ThinkingBudget.Value;
                NumThinkingBudget.IsEnabled = true;
            }
            else
            {
                ChkUseThinkingBudget.IsChecked = false;
                NumThinkingBudget.IsEnabled = false;
            }

            // 提示词模板
            TxtDescriptionPrompt.Text = settings.DefaultDescriptionPrompt;
            TxtAnalysisPrompt.Text = settings.DefaultAnalysisPrompt;
            TxtRemoteSensingPrompt.Text = settings.RemoteSensingPrompt;

            // 加载Conda环境
            _ = LoadCondaEnvironmentsAsync(settings.CondaEnvName);
        }

        private void SetComboBoxValue(System.Windows.Controls.ComboBox comboBox, string value)
        {
            for (int i = 0; i < comboBox.Items.Count; i++)
            {
                var item = comboBox.Items[i] as System.Windows.Controls.ComboBoxItem;
                if (item?.Content?.ToString() == value)
                {
                    comboBox.SelectedIndex = i;
                    return;
                }
            }
            // 如果没有找到匹配项，设置文本
            comboBox.Text = value;
        }

        private void SaveSettings()
        {
            var settings = AppSettings.Instance;

            // 服务配置
            settings.ApiPort = (int)NumPort.Value;
            settings.ApiBaseUrl = $"http://localhost:{(int)NumPort.Value}";
            settings.PythonScriptPath = TxtScriptPath.Text.Trim();
            settings.AutoStartService = ChkAutoStart.IsChecked == true;

            var selectedEnv = CmbCondaEnv.SelectedItem as PythonServiceManager.CondaEnvInfo;
            if (selectedEnv != null)
                settings.CondaEnvName = selectedEnv.Name;

            // API配置
            settings.ApiModel = GetComboBoxText(CmbModel);
            settings.ApiToken = TxtApiToken.Text.Trim();
            settings.ApiTimeout = (int)NumTimeout.Value;
            settings.ApiRetries = (int)NumRetries.Value;
            settings.EnableThinking = ChkEnableThinking.IsChecked == true;
            settings.EnableStreaming = ChkEnableStreaming.IsChecked == true;

            if (ChkUseThinkingBudget.IsChecked == true)
            {
                settings.ThinkingBudget = (int)NumThinkingBudget.Value;
            }
            else
            {
                settings.ThinkingBudget = null;
            }

            // 提示词模板
            settings.DefaultDescriptionPrompt = TxtDescriptionPrompt.Text.Trim();
            settings.DefaultAnalysisPrompt = TxtAnalysisPrompt.Text.Trim();
            settings.RemoteSensingPrompt = TxtRemoteSensingPrompt.Text.Trim();

            settings.Save();
        }

        private string GetComboBoxText(System.Windows.Controls.ComboBox comboBox)
        {
            if (comboBox.SelectedItem is System.Windows.Controls.ComboBoxItem item)
            {
                return item.Content?.ToString() ?? "";
            }
            return comboBox.Text ?? "";
        }

        #endregion

        #region 服务状态管理

        private void UpdateServiceStatus()
        {
            if (_serviceManager.IsRunning)
            {
                StatusIndicator.Fill = new SolidColorBrush(Color.FromRgb(34, 197, 94)); // Green
                TxtServiceStatus.Text = $"运行中 (端口 {_serviceManager.Port})";
                TxtServiceStatus.Foreground = new SolidColorBrush(Color.FromRgb(34, 197, 94));
                BtnStartService.IsEnabled = false;
                BtnStartService.Content = "✓ 运行中";
                BtnStopService.IsEnabled = true;
            }
            else
            {
                StatusIndicator.Fill = new SolidColorBrush(Color.FromRgb(239, 68, 68)); // Red
                TxtServiceStatus.Text = "未运行";
                TxtServiceStatus.Foreground = new SolidColorBrush(Color.FromRgb(170, 170, 170));
                BtnStartService.IsEnabled = true;
                BtnStartService.Content = "▶ 启动服务";
                BtnStopService.IsEnabled = false;
            }
        }

        private async Task LoadCondaEnvironmentsAsync(string? selectedEnvName = null)
        {
            TxtCondaStatus.Text = "正在获取...";
            TxtCondaStatus.Foreground = new SolidColorBrush(Colors.Gray);
            BtnRefreshEnv.IsEnabled = false;

            try
            {
                var envs = await _serviceManager.GetCondaEnvironmentsAsync();
                CmbCondaEnv.ItemsSource = envs;

                if (envs.Count == 0)
                {
                    TxtCondaStatus.Text = "未找到Conda环境";
                    TxtCondaStatus.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                }
                else
                {
                    TxtCondaStatus.Text = $"找到 {envs.Count} 个环境";
                    TxtCondaStatus.Foreground = new SolidColorBrush(Color.FromRgb(34, 197, 94));

                    // 选择之前保存的环境
                    if (!string.IsNullOrEmpty(selectedEnvName))
                    {
                        for (int i = 0; i < envs.Count; i++)
                        {
                            if (envs[i].Name == selectedEnvName)
                            {
                                CmbCondaEnv.SelectedIndex = i;
                                break;
                            }
                        }
                    }

                    if (CmbCondaEnv.SelectedIndex < 0 && envs.Count > 0)
                        CmbCondaEnv.SelectedIndex = 0;
                }
            }
            catch (Exception ex)
            {
                TxtCondaStatus.Text = $"获取失败: {ex.Message}";
                TxtCondaStatus.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            }
            finally
            {
                BtnRefreshEnv.IsEnabled = true;
            }
        }

        #endregion

        #region 事件处理

        private async void BtnRefreshEnv_Click(object sender, RoutedEventArgs e)
        {
            await LoadCondaEnvironmentsAsync();
        }

        private void BtnBrowseScript_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择Python脚本",
                Filter = "Python文件|*.py|所有文件|*.*",
                FileName = "qwen_reverse_fastapi.py"
            };

            if (dialog.ShowDialog() == true)
            {
                TxtScriptPath.Text = dialog.FileName;
            }
        }

        private async void BtnStartService_Click(object sender, RoutedEventArgs e)
        {
            // 验证配置
            var selectedEnv = CmbCondaEnv.SelectedItem as PythonServiceManager.CondaEnvInfo;
            if (selectedEnv == null)
            {
                Growl.Warning("请先选择Conda环境");
                return;
            }

            if (string.IsNullOrWhiteSpace(TxtScriptPath.Text))
            {
                Growl.Warning("请先选择Python脚本");
                return;
            }

            BtnStartService.IsEnabled = false;
            BtnStartService.Content = "启动中...";
            StatusIndicator.Fill = new SolidColorBrush(Color.FromRgb(251, 191, 36)); // Yellow
            TxtServiceStatus.Text = "正在启动...";
            TxtServiceLog.Text = "";

            try
            {
                // 保存当前配置
                SaveSettings();

                var success = await _serviceManager.StartServiceAsync((int)NumPort.Value);

                if (success)
                {
                    Growl.Success($"服务已启动，端口: {NumPort.Value}");
                    TxtServiceLog.Text = "✓ 服务启动成功";
                    TxtServiceLog.Foreground = new SolidColorBrush(Color.FromRgb(34, 197, 94));
                }
                else
                {
                    TxtServiceLog.Text = $"✗ {_serviceManager.LastError}";
                    TxtServiceLog.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));

                    HandyControl.Controls.MessageBox.Show(
                        $"启动失败\n\n{_serviceManager.LastError}\n\n请检查:\n1. Conda环境是否正确\n2. Python脚本路径是否正确\n3. 端口是否被占用",
                        "启动失败", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                TxtServiceLog.Text = $"✗ 异常: {ex.Message}";
                TxtServiceLog.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                Growl.Error($"启动失败: {ex.Message}");
            }
            finally
            {
                UpdateServiceStatus();
            }
        }

        private void BtnStopService_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                _serviceManager.StopService();
                Growl.Info("服务已停止");
                TxtServiceLog.Text = "服务已停止";
                TxtServiceLog.Foreground = new SolidColorBrush(Colors.Gray);
            }
            catch (Exception ex)
            {
                Growl.Error($"停止失败: {ex.Message}");
            }
            finally
            {
                UpdateServiceStatus();
            }
        }

        private async void BtnTest_Click(object sender, RoutedEventArgs e)
        {
            BtnTest.IsEnabled = false;
            TestLoading.Visibility = Visibility.Visible;
            TxtTestResult.Text = "正在测试...";
            TxtTestResult.Foreground = new SolidColorBrush(Colors.Gray);

            try
            {
                var baseUrl = $"http://localhost:{(int)NumPort.Value}";

                using var service = new QwenVisionService
                {
                    BaseUrl = baseUrl,
                    Token = TxtApiToken.Text.Trim(),
                    Model = GetComboBoxText(CmbModel),
                    Timeout = 30,
                    MaxRetries = 1,
                    EnableThinking = false
                };

                // 先检查健康状态
                var (isHealthy, healthMessage) = await service.CheckHealthAsync();

                if (isHealthy)
                {
                    // 再测试对话API
                    var (success, result) = await service.ChatAsync("你好，请简短回复");

                    if (success)
                    {
                        TxtTestResult.Text = "✓ 连接成功，API正常";
                        TxtTestResult.Foreground = new SolidColorBrush(Color.FromRgb(34, 197, 94));
                        Growl.Success("连接测试成功！");
                    }
                    else
                    {
                        TxtTestResult.Text = $"✗ API调用失败: {result}";
                        TxtTestResult.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                    }
                }
                else
                {
                    TxtTestResult.Text = $"✗ 服务不可用: {healthMessage}";
                    TxtTestResult.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                }
            }
            catch (Exception ex)
            {
                TxtTestResult.Text = $"✗ 异常: {ex.Message}";
                TxtTestResult.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            }
            finally
            {
                BtnTest.IsEnabled = true;
                TestLoading.Visibility = Visibility.Collapsed;
            }
        }

        private async void BtnViewModels_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var baseUrl = $"http://localhost:{(int)NumPort.Value}";

                using var service = new QwenVisionService
                {
                    BaseUrl = baseUrl,
                    Token = TxtApiToken.Text.Trim(),
                    Timeout = 30
                };

                var (success, models, error) = await service.GetModelsAsync();

                if (success && models != null && models.Count > 0)
                {
                    var sb = new StringBuilder();
                    sb.AppendLine($"可用模型列表 ({models.Count} 个):");
                    sb.AppendLine("─────────────────────────");

                    foreach (var model in models)
                    {
                        sb.AppendLine($"• {model.Id}");
                        if (!string.IsNullOrEmpty(model.OwnedBy))
                        {
                            sb.AppendLine($"  所有者: {model.OwnedBy}");
                        }
                    }

                    HandyControl.Controls.MessageBox.Show(
                        sb.ToString(), "可用模型", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    HandyControl.Controls.MessageBox.Show(
                        $"获取模型列表失败\n\n{error}", "错误", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                HandyControl.Controls.MessageBox.Show(
                    $"获取模型列表异常\n\n{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnResetPrompts_Click(object sender, RoutedEventArgs e)
        {
            var defaults = new AppSettings();
            TxtDescriptionPrompt.Text = defaults.DefaultDescriptionPrompt;
            TxtAnalysisPrompt.Text = defaults.DefaultAnalysisPrompt;
            TxtRemoteSensingPrompt.Text = defaults.RemoteSensingPrompt;
            Growl.Success("提示词已重置为默认值");
        }

        private void BtnReset_Click(object sender, RoutedEventArgs e)
        {
            var result = HandyControl.Controls.MessageBox.Show(
                "确定要重置所有设置为默认值吗？",
                "确认重置",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result == MessageBoxResult.Yes)
            {
                AppSettings.Instance.ResetToDefaults();
                LoadSettings();
                Growl.Success("已重置为默认设置");
            }
        }

        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            SaveSettings();
            Growl.Success("设置已保存");
            DialogResult = true;
            Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        #endregion
    }
}
