using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using HandyControl.Controls;
using Microsoft.Win32;
using RSImageProcessor.Core;
using RSImageProcessor.Core.Services;

namespace RSImageProcessor.Views.Dialogs
{
    /// <summary>
    /// 图像描述生成Dialog - 增强版
    /// 支持流式响应、多种提示词模板等
    /// </summary>
    public partial class ImageDescriptionDialog : HandyControl.Controls.Window
    {
        private string? _currentImagePath;
        private CancellationTokenSource? _cts;
        private readonly string? _initialImagePath;
        private bool _isProcessing;
        private DateTime _startTime;

        public ImageDescriptionDialog(string? imagePath = null)
        {
            InitializeComponent();
            _initialImagePath = imagePath;

            LoadSettings();

            if (!string.IsNullOrEmpty(imagePath) && File.Exists(imagePath))
            {
                LoadImage(imagePath);
            }

            // 绑定粘贴快捷键
            this.PreviewKeyDown += Window_PreviewKeyDown;
        }

        #region 配置加载

        private void LoadSettings()
        {
            var settings = AppSettings.Instance;

            // 设置模型
            SetComboBoxValue(CmbModel, settings.ApiModel);

            // 设置超时
            NumTimeout.Value = settings.ApiTimeout;

            // 设置提示词
            TxtPrompt.Text = settings.DefaultDescriptionPrompt;

            // 高级选项
            ChkEnableThinking.IsChecked = settings.EnableThinking;
            ChkEnableStreaming.IsChecked = settings.EnableStreaming;
        }

        private void SetComboBoxValue(System.Windows.Controls.ComboBox comboBox, string value)
        {
            for (int i = 0; i < comboBox.Items.Count; i++)
            {
                var item = comboBox.Items[i] as ComboBoxItem;
                if (item?.Content?.ToString() == value)
                {
                    comboBox.SelectedIndex = i;
                    return;
                }
            }
        }

        private string GetSelectedModel()
        {
            return (CmbModel.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "qwen3-vl-plus";
        }

        #endregion

        #region 图像操作

        private void BtnBrowse_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择图像文件",
                Filter = "图像文件|*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.webp|所有文件|*.*"
            };

            if (dialog.ShowDialog() == true)
            {
                LoadImage(dialog.FileName);
            }
        }

        private void BtnUseCurrent_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrEmpty(_initialImagePath) && File.Exists(_initialImagePath))
            {
                LoadImage(_initialImagePath);
            }
            else
            {
                Growl.Warning("没有可用的当前图像");
            }
        }

        private void BtnPaste_Click(object sender, RoutedEventArgs e)
        {
            PasteImageFromClipboard();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control)
            {
                PasteImageFromClipboard();
                e.Handled = true;
            }
        }

        private void PasteImageFromClipboard()
        {
            if (Clipboard.ContainsImage())
            {
                try
                {
                    var image = Clipboard.GetImage();
                    if (image != null)
                    {
                        var tempPath = Path.Combine(Path.GetTempPath(), $"clipboard_{Guid.NewGuid():N}.png");
                        using (var stream = new FileStream(tempPath, FileMode.Create))
                        {
                            var encoder = new PngBitmapEncoder();
                            encoder.Frames.Add(BitmapFrame.Create(image));
                            encoder.Save(stream);
                        }
                        LoadImage(tempPath);
                        Growl.Success("已从剪贴板粘贴图像");
                    }
                }
                catch (Exception ex)
                {
                    Growl.Error($"粘贴失败: {ex.Message}");
                }
            }
            else
            {
                Growl.Warning("剪贴板中没有图像");
            }
        }

        private void LoadImage(string path)
        {
            try
            {
                _currentImagePath = path;

                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(path);
                bitmap.EndInit();
                bitmap.Freeze();
                ImgPreview.Source = bitmap;
                NoImagePanel.Visibility = Visibility.Collapsed;

                // 显示图像信息
                var fileInfo = new FileInfo(path);
                TxtImageInfo.Text = $"{Path.GetFileName(path)} ({FormatFileSize(fileInfo.Length)}, {bitmap.PixelWidth}x{bitmap.PixelHeight})";

                // 添加到最近使用
                AppSettings.Instance.AddRecentImage(path);
            }
            catch (Exception ex)
            {
                Growl.Error($"加载图像失败: {ex.Message}");
            }
        }

        private string FormatFileSize(long bytes)
        {
            if (bytes < 1024) return $"{bytes} B";
            if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
            return $"{bytes / (1024.0 * 1024):F1} MB";
        }

        #endregion

        #region 提示词模板

        private void BtnPromptDescribe_Click(object sender, RoutedEventArgs e)
        {
            TxtPrompt.Text = AppSettings.Instance.DefaultDescriptionPrompt;
        }

        private void BtnPromptAnalyze_Click(object sender, RoutedEventArgs e)
        {
            TxtPrompt.Text = AppSettings.Instance.DefaultAnalysisPrompt;
        }

        private void BtnPromptRS_Click(object sender, RoutedEventArgs e)
        {
            TxtPrompt.Text = AppSettings.Instance.RemoteSensingPrompt;
        }

        #endregion

        #region 生成描述

        private async void BtnGenerate_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_currentImagePath) || !File.Exists(_currentImagePath))
            {
                Growl.Warning("请先选择图像文件");
                return;
            }

            var prompt = TxtPrompt.Text.Trim();
            if (string.IsNullOrEmpty(prompt))
            {
                prompt = "请描述这张图像的内容。";
            }

            SetBusy(true);
            TxtResult.Text = "";
            TxtTokenCount.Text = "";
            _startTime = DateTime.Now;

            _cts = new CancellationTokenSource();

            try
            {
                var settings = AppSettings.Instance;
                var enableStreaming = ChkEnableStreaming.IsChecked == true;

                using var service = new QwenVisionService
                {
                    BaseUrl = settings.ApiBaseUrl,
                    Token = settings.ApiToken,
                    Model = GetSelectedModel(),
                    Timeout = (int)NumTimeout.Value,
                    MaxRetries = settings.ApiRetries,
                    EnableThinking = ChkEnableThinking.IsChecked == true,
                    ThinkingBudget = settings.ThinkingBudget
                };

                // 保存使用的提示词
                AppSettings.Instance.AddRecentPrompt(prompt);

                if (enableStreaming)
                {
                    await GenerateWithStreamingAsync(service, prompt, _cts.Token);
                }
                else
                {
                    await GenerateWithoutStreamingAsync(service, prompt, _cts.Token);
                }
            }
            catch (OperationCanceledException)
            {
                TxtResult.Text = "已取消";
                TxtProgress.Text = "已取消";
            }
            catch (Exception ex)
            {
                TxtResult.Text = $"异常: {ex.Message}";
                ShowConnectionError(ex.Message);
            }
            finally
            {
                SetBusy(false);
                _cts?.Dispose();
                _cts = null;
            }
        }

        private async Task GenerateWithStreamingAsync(QwenVisionService service, string prompt, CancellationToken cancellationToken)
        {
            var resultBuilder = new StringBuilder();

            TxtProgress.Text = "正在生成...";

            await foreach (var chunk in service.UploadAndChatStreamAsync(_currentImagePath!, prompt, cancellationToken))
            {
                resultBuilder.Append(chunk);
                TxtResult.Text = resultBuilder.ToString();

                // 更新字符计数
                TxtTokenCount.Text = $"{resultBuilder.Length} 字符";

                // 滚动到底部
                TxtResult.ScrollToEnd();
            }

            var elapsed = DateTime.Now - _startTime;
            TxtProgress.Text = $"完成 (耗时 {elapsed.TotalSeconds:F1}s)";

            if (resultBuilder.Length > 0)
            {
                BtnCopy.IsEnabled = true;
                BtnSave.IsEnabled = true;
                Growl.Success("描述生成完成");
            }
        }

        private async Task GenerateWithoutStreamingAsync(QwenVisionService service, string prompt, CancellationToken cancellationToken)
        {
            TxtProgress.Text = "正在生成，请稍候...";

            var (success, result) = await service.UploadAndChatAsync(_currentImagePath!, prompt, cancellationToken);

            var elapsed = DateTime.Now - _startTime;

            if (success)
            {
                TxtResult.Text = result;
                TxtTokenCount.Text = $"{result.Length} 字符";
                TxtProgress.Text = $"完成 (耗时 {elapsed.TotalSeconds:F1}s)";
                BtnCopy.IsEnabled = true;
                BtnSave.IsEnabled = true;
                Growl.Success("描述生成完成");
            }
            else
            {
                TxtResult.Text = $"错误: {result}";
                TxtProgress.Text = "生成失败";
                ShowConnectionError(result);
            }
        }

        private void ShowConnectionError(string error)
        {
            var result = HandyControl.Controls.MessageBox.Show(
                $"API调用失败！\n\n错误信息：{error}\n\n是否打开设置进行修改？",
                "连接失败",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result == MessageBoxResult.Yes)
            {
                BtnApiSettings_Click(null, null);
            }
        }

        #endregion

        #region 结果操作

        private void BtnCopy_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrEmpty(TxtResult.Text))
            {
                Clipboard.SetText(TxtResult.Text);
                Growl.Success("已复制到剪贴板");
            }
        }

        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(TxtResult.Text)) return;

            var dialog = new SaveFileDialog
            {
                Title = "保存描述文本",
                Filter = "文本文件|*.txt|Markdown文件|*.md|所有文件|*.*",
                DefaultExt = ".txt",
                FileName = Path.GetFileNameWithoutExtension(_currentImagePath) + "_description.txt"
            };

            if (dialog.ShowDialog() == true)
            {
                try
                {
                    var content = new StringBuilder();
                    content.AppendLine($"# 图像描述");
                    content.AppendLine($"生成时间: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                    content.AppendLine($"图像文件: {_currentImagePath}");
                    content.AppendLine($"使用模型: {GetSelectedModel()}");
                    content.AppendLine();
                    content.AppendLine("## 描述内容");
                    content.AppendLine(TxtResult.Text);

                    File.WriteAllText(dialog.FileName, content.ToString());
                    Growl.Success($"已保存到: {dialog.FileName}");
                }
                catch (Exception ex)
                {
                    Growl.Error($"保存失败: {ex.Message}");
                }
            }
        }

        #endregion

        #region 其他操作

        private void BtnApiSettings_Click(object? sender, RoutedEventArgs? e)
        {
            var dialog = new ApiSettingsDialog();
            dialog.Owner = this;
            if (dialog.ShowDialog() == true)
            {
                LoadSettings();
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            _cts?.Cancel();
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            _cts?.Cancel();
            Close();
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            _cts?.Cancel();
        }

        private void SetBusy(bool busy)
        {
            _isProcessing = busy;
            BtnGenerate.IsEnabled = !busy;
            BtnBrowse.IsEnabled = !busy;
            BtnUseCurrent.IsEnabled = !busy;
            BtnPaste.IsEnabled = !busy;
            BtnCancel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            LoadingIndicator.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            ProgressBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;

            if (busy)
            {
                BtnGenerate.Content = "生成中...";
                TxtProgress.Text = "正在处理...";
            }
            else
            {
                BtnGenerate.Content = "🚀 生成描述";
            }
        }

        #endregion
    }
}
