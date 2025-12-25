using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HandyControl.Controls;
using Microsoft.Win32;
using RSImageProcessor.Core;
using RSImageProcessor.Core.Services;

namespace RSImageProcessor.Views.Dialogs
{
    /// <summary>
    /// AI图像对话Dialog - 增强版
    /// 支持多轮对话、流式响应、历史记录等
    /// </summary>
    public partial class ImageChatDialog : HandyControl.Controls.Window
    {
        private readonly List<ChatMessage> _chatHistory = new();
        private readonly PythonServiceManager _serviceManager = PythonServiceManager.Instance;
        private string? _currentImagePath;
        private string? _currentImageBase64;
        private string? _currentImageMimeType;
        private CancellationTokenSource? _cts;
        private bool _isProcessing;
        private int _messageCount = 0;

        public ImageChatDialog(string? imagePath = null)
        {
            InitializeComponent();

            LoadSettings();
            UpdateServiceStatus();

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

            // 设置模型下拉框
            SetComboBoxValue(CmbModel, settings.ApiModel);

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

        #region 服务状态管理

        private void UpdateServiceStatus()
        {
            if (_serviceManager.IsRunning)
            {
                StatusIndicator.Fill = new SolidColorBrush(Color.FromRgb(34, 197, 94));
                TxtServiceStatus.Text = $"运行中 (:{_serviceManager.Port})";
                BtnStartService.Content = "✓ 服务运行中";
                BtnStartService.IsEnabled = false;
            }
            else
            {
                StatusIndicator.Fill = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                TxtServiceStatus.Text = "服务未运行";
                BtnStartService.Content = "▶ 启动服务";
                BtnStartService.IsEnabled = true;
            }
        }

        private async void BtnStartService_Click(object sender, RoutedEventArgs e)
        {
            BtnStartService.IsEnabled = false;
            BtnStartService.Content = "启动中...";

            try
            {
                var settings = AppSettings.Instance;
                var success = await _serviceManager.StartServiceAsync(settings.ApiPort);

                if (success)
                {
                    Growl.Success($"服务已启动，端口: {_serviceManager.Port}");
                }
                else
                {
                    HandyControl.Controls.MessageBox.Show(
                        $"启动服务失败\n\n{_serviceManager.LastError}\n\n请在API设置中检查配置",
                        "启动失败", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                Growl.Error($"启动失败: {ex.Message}");
            }
            finally
            {
                UpdateServiceStatus();
            }
        }

        private void BtnApiSettings_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new ApiSettingsDialog();
            dialog.Owner = this;
            if (dialog.ShowDialog() == true)
            {
                LoadSettings();
                UpdateServiceStatus();
            }
        }

        #endregion

        #region 图像操作

        private void BtnSelectImage_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择图像文件",
                Filter = "图像文件|*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.webp;*.gif|所有文件|*.*"
            };

            if (dialog.ShowDialog() == true)
            {
                LoadImage(dialog.FileName);
            }
        }

        private void BtnPaste_Click(object sender, RoutedEventArgs e)
        {
            PasteImageFromClipboard();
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

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Ctrl+V 粘贴图像
            if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && !TxtInput.IsFocused)
            {
                PasteImageFromClipboard();
                e.Handled = true;
            }
        }

        private void BtnClearImage_Click(object sender, RoutedEventArgs e)
        {
            ClearImage();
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

                var bytes = File.ReadAllBytes(path);
                _currentImageBase64 = Convert.ToBase64String(bytes);
                _currentImageMimeType = GetMimeType(path);

                // 添加到最近使用
                AppSettings.Instance.AddRecentImage(path);
            }
            catch (Exception ex)
            {
                Growl.Error($"加载图像失败: {ex.Message}");
            }
        }

        private void ClearImage()
        {
            _currentImagePath = null;
            _currentImageBase64 = null;
            _currentImageMimeType = null;
            ImgPreview.Source = null;
            NoImagePanel.Visibility = Visibility.Visible;
        }

        private string GetMimeType(string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            return ext switch
            {
                ".jpg" or ".jpeg" => "image/jpeg",
                ".png" => "image/png",
                ".gif" => "image/gif",
                ".bmp" => "image/bmp",
                ".webp" => "image/webp",
                ".tif" or ".tiff" => "image/tiff",
                _ => "image/png"
            };
        }

        #endregion

        #region 聊天操作

        private void BtnSend_Click(object sender, RoutedEventArgs e)
        {
            SendMessage();
        }

        private void TxtInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
            {
                SendMessage();
                e.Handled = true;
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            _cts?.Cancel();
        }

        // 快捷提示词按钮
        private void BtnQuickDescribe_Click(object sender, RoutedEventArgs e)
        {
            TxtInput.Text = AppSettings.Instance.DefaultDescriptionPrompt;
            TxtInput.Focus();
        }

        private void BtnQuickAnalyze_Click(object sender, RoutedEventArgs e)
        {
            TxtInput.Text = AppSettings.Instance.DefaultAnalysisPrompt;
            TxtInput.Focus();
        }

        private void BtnQuickOCR_Click(object sender, RoutedEventArgs e)
        {
            TxtInput.Text = "请提取并识别图像中的所有文字内容，保持原有格式。";
            TxtInput.Focus();
        }

        private async void SendMessage()
        {
            var text = TxtInput.Text.Trim();
            if (string.IsNullOrEmpty(text) || _isProcessing)
                return;

            // 首次对话必须有图像
            if (_chatHistory.Count == 0 && string.IsNullOrEmpty(_currentImagePath))
            {
                Growl.Warning("请先选择或粘贴一张图像");
                return;
            }

            // 添加用户消息到界面
            bool isFirstMessage = _chatHistory.Count == 0;
            AddUserMessage(text, isFirstMessage ? _currentImagePath : null);

            // 添加到历史记录
            _chatHistory.Add(new ChatMessage
            {
                Role = "user",
                Content = text,
                ImagePath = isFirstMessage ? _currentImagePath : null,
                Timestamp = DateTime.Now
            });

            // 保存提示词
            AppSettings.Instance.AddRecentPrompt(text);

            TxtInput.Text = "";
            SetBusy(true);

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
                    Timeout = settings.ApiTimeout,
                    MaxRetries = settings.ApiRetries,
                    EnableThinking = ChkEnableThinking.IsChecked == true,
                    ThinkingBudget = settings.ThinkingBudget
                };

                if (enableStreaming)
                {
                    // 流式响应
                    await HandleStreamingResponseAsync(service, text, isFirstMessage, _cts.Token);
                }
                else
                {
                    // 非流式响应
                    await HandleNonStreamingResponseAsync(service, text, isFirstMessage, _cts.Token);
                }
            }
            catch (OperationCanceledException)
            {
                AddAiMessage("⚠️ 已取消");
            }
            catch (Exception ex)
            {
                AddAiMessage($"❌ 异常: {ex.Message}");
                ShowConnectionError(ex.Message);
            }
            finally
            {
                SetBusy(false);
                _cts?.Dispose();
                _cts = null;
            }
        }

        private async Task HandleStreamingResponseAsync(QwenVisionService service, string text, bool isFirstMessage, CancellationToken cancellationToken)
        {
            var responseBuilder = new StringBuilder();
            Border? aiBubble = null;
            TextBlock? contentBlock = null;

            try
            {
                IAsyncEnumerable<string> stream;

                if (isFirstMessage)
                {
                    stream = service.UploadAndChatStreamAsync(_currentImagePath!, text, cancellationToken);
                }
                else
                {
                    // 构建包含历史的提示
                    var fullPrompt = BuildPromptWithHistory(text);
                    stream = service.UploadAndChatStreamAsync(_currentImagePath!, fullPrompt, cancellationToken);
                }

                await foreach (var chunk in stream)
                {
                    if (aiBubble == null)
                    {
                        // 创建AI消息气泡
                        (aiBubble, contentBlock) = CreateAiBubbleForStreaming();
                    }

                    responseBuilder.Append(chunk);
                    if (contentBlock != null)
                    {
                        contentBlock.Text = responseBuilder.ToString();
                    }
                    ScrollToBottom();
                }

                // 流式完成，添加到历史
                var fullResponse = responseBuilder.ToString();
                if (!string.IsNullOrEmpty(fullResponse))
                {
                    _chatHistory.Add(new ChatMessage
                    {
                        Role = "assistant",
                        Content = fullResponse,
                        Timestamp = DateTime.Now
                    });
                    UpdateMessageCount();

                    // 添加复制按钮
                    AddCopyButtonToBubble(aiBubble, fullResponse);
                }
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                if (aiBubble != null && contentBlock != null)
                {
                    contentBlock.Text = $"❌ 错误: {ex.Message}";
                }
                else
                {
                    AddAiMessage($"❌ 错误: {ex.Message}");
                }
                throw;
            }
        }

        private async Task HandleNonStreamingResponseAsync(QwenVisionService service, string text, bool isFirstMessage, CancellationToken cancellationToken)
        {
            (bool success, string result) response;

            if (isFirstMessage)
            {
                response = await service.UploadAndChatAsync(_currentImagePath!, text, cancellationToken);
            }
            else
            {
                response = await service.ChatWithImageBase64Async(
                    _currentImageBase64!, text,_currentImageMimeType!,cancellationToken);
            }

            if (response.success)
            {
                AddAiMessage(response.result);
                _chatHistory.Add(new ChatMessage
                {
                    Role = "assistant",
                    Content = response.result,
                    Timestamp = DateTime.Now
                });
                UpdateMessageCount();
            }
            else
            {
                AddAiMessage($"❌ 错误: {response.result}");
                ShowConnectionError(response.result);
            }
        }

        private string BuildPromptWithHistory(string newPrompt)
        {
            var sb = new StringBuilder();
            sb.AppendLine("以下是之前的对话历史：");
            sb.AppendLine("─────────────────");

            foreach (var msg in _chatHistory)
            {
                var role = msg.Role == "user" ? "用户" : "助手";
                sb.AppendLine($"{role}: {msg.Content}");
            }

            sb.AppendLine("─────────────────");
            sb.AppendLine("请基于以上对话历史和图像内容，回答用户的新问题：");
            sb.AppendLine(newPrompt);

            return sb.ToString();
        }

        private (Border, TextBlock) CreateAiBubbleForStreaming()
        {
            var bubble = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(45, 45, 48)),
                CornerRadius = new CornerRadius(16, 16, 16, 4),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(12, 6, 80, 6),
                HorizontalAlignment = HorizontalAlignment.Left,
                MaxWidth = 550
            };

            var panel = new StackPanel();

            panel.Children.Add(new TextBlock
            {
                Text = "🤖 AI助手",
                Foreground = new SolidColorBrush(Color.FromRgb(136, 136, 136)),
                FontSize = 11,
                Margin = new Thickness(0, 0, 0, 6)
            });

            var contentBlock = new TextBlock
            {
                Text = "▌",
                Foreground = new SolidColorBrush(Color.FromRgb(232, 232, 232)),
                FontSize = 14,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 22
            };

            panel.Children.Add(contentBlock);
            bubble.Child = panel;
            ChatPanel.Children.Add(bubble);

            return (bubble, contentBlock);
        }

        private void AddCopyButtonToBubble(Border? bubble, string content)
        {
            if (bubble?.Child is StackPanel panel)
            {
                var copyBtn = new Button
                {
                    Content = "📋 复制",
                    ToolTip = "复制内容",
                    Padding = new Thickness(8, 4, 8, 4),
                    Margin = new Thickness(0, 8, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Background = Brushes.Transparent,
                    BorderBrush = new SolidColorBrush(Color.FromRgb(68, 68, 68)),
                    Foreground = new SolidColorBrush(Color.FromRgb(170, 170, 170)),
                    FontSize = 11
                };
                copyBtn.Click += (s, e) =>
                {
                    Clipboard.SetText(content);
                    Growl.Success("已复制");
                };
                panel.Children.Add(copyBtn);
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
                var dialog = new ApiSettingsDialog();
                dialog.Owner = this;
                if (dialog.ShowDialog() == true)
                {
                    LoadSettings();
                    UpdateServiceStatus();
                }
            }
        }

        private void AddUserMessage(string text, string? imagePath = null)
        {
            var bubble = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(45, 90, 39)),
                CornerRadius = new CornerRadius(16, 16, 4, 16),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(80, 6, 12, 6),
                HorizontalAlignment = HorizontalAlignment.Right,
                MaxWidth = 550
            };

            var panel = new StackPanel();

            // 显示缩略图（如果有）
            if (!string.IsNullOrEmpty(imagePath) && File.Exists(imagePath))
            {
                try
                {
                    var thumbnail = new Image
                    {
                        MaxHeight = 120,
                        MaxWidth = 180,
                        Stretch = Stretch.Uniform,
                        Margin = new Thickness(0, 0, 0, 10),
                        HorizontalAlignment = HorizontalAlignment.Right
                    };

                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.DecodePixelHeight = 120;
                    bitmap.UriSource = new Uri(imagePath);
                    bitmap.EndInit();
                    bitmap.Freeze();
                    thumbnail.Source = bitmap;

                    // 添加圆角
                    thumbnail.Clip = new RectangleGeometry(new Rect(0, 0, 180, 120), 8, 8);

                    panel.Children.Add(thumbnail);
                }
                catch { }
            }

            panel.Children.Add(new TextBlock
            {
                Text = text,
                Foreground = new SolidColorBrush(Color.FromRgb(232, 232, 232)),
                FontSize = 14,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 22
            });

            // 时间戳
            panel.Children.Add(new TextBlock
            {
                Text = DateTime.Now.ToString("HH:mm"),
                Foreground = new SolidColorBrush(Color.FromRgb(102, 102, 102)),
                FontSize = 10,
                Margin = new Thickness(0, 4, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Right
            });

            bubble.Child = panel;
            ChatPanel.Children.Add(bubble);
            ScrollToBottom();

            _messageCount++;
            UpdateMessageCount();
        }

        private void AddAiMessage(string text)
        {
            var bubble = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(45, 45, 48)),
                CornerRadius = new CornerRadius(16, 16, 16, 4),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(12, 6, 80, 6),
                HorizontalAlignment = HorizontalAlignment.Left,
                MaxWidth = 550
            };

            var panel = new StackPanel();

            panel.Children.Add(new TextBlock
            {
                Text = "🤖 AI助手",
                Foreground = new SolidColorBrush(Color.FromRgb(136, 136, 136)),
                FontSize = 11,
                Margin = new Thickness(0, 0, 0, 6)
            });

            panel.Children.Add(new TextBlock
            {
                Text = text,
                Foreground = new SolidColorBrush(Color.FromRgb(232, 232, 232)),
                FontSize = 14,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 22
            });

            // 复制按钮
            var copyBtn = new Button
            {
                Content = "📋 复制",
                ToolTip = "复制内容",
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 8, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = Brushes.Transparent,
                BorderBrush = new SolidColorBrush(Color.FromRgb(68, 68, 68)),
                Foreground = new SolidColorBrush(Color.FromRgb(170, 170, 170)),
                FontSize = 11
            };
            copyBtn.Click += (s, e) =>
            {
                Clipboard.SetText(text);
            };
            panel.Children.Add(copyBtn);

            bubble.Child = panel;
            ChatPanel.Children.Add(bubble);
            ScrollToBottom();

            _messageCount++;
            UpdateMessageCount();
        }

        private void UpdateMessageCount()
        {
            TxtMessageCount.Text = $"({_messageCount} 条消息)";
        }

        private void ScrollToBottom()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ChatScrollViewer.ScrollToEnd();
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        private void BtnClearChat_Click(object sender, RoutedEventArgs e)
        {
            if (HandyControl.Controls.MessageBox.Show(
                "确定要清空所有对话记录吗？",
                "确认清空",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                _chatHistory.Clear();
                ChatPanel.Children.Clear();
                _messageCount = 0;
                UpdateMessageCount();

                // 重新添加欢迎消息
                AddAiMessage("对话已清空。请上传图像开始新的对话。");
            }
        }

        private void BtnExportChat_Click(object sender, RoutedEventArgs e)
        {
            if (_chatHistory.Count == 0)
            {
                Growl.Warning("没有可导出的对话记录");
                return;
            }

            var dialog = new SaveFileDialog
            {
                Title = "导出对话记录",
                Filter = "文本文件|*.txt|Markdown文件|*.md|所有文件|*.*",
                DefaultExt = ".txt",
                FileName = $"对话记录_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
            };

            if (dialog.ShowDialog() == true)
            {
                try
                {
                    var sb = new StringBuilder();
                    sb.AppendLine($"AI图像对话记录 - {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                    sb.AppendLine(new string('=', 50));
                    sb.AppendLine();

                    foreach (var msg in _chatHistory)
                    {
                        var role = msg.Role == "user" ? "👤 用户" : "🤖 AI助手";
                        sb.AppendLine($"[{msg.Timestamp:HH:mm:ss}] {role}:");
                        sb.AppendLine(msg.Content);
                        sb.AppendLine();
                    }

                    File.WriteAllText(dialog.FileName, sb.ToString());
                    Growl.Success($"已导出到: {dialog.FileName}");
                }
                catch (Exception ex)
                {
                    Growl.Error($"导出失败: {ex.Message}");
                }
            }
        }

        private void SetBusy(bool busy)
        {
            _isProcessing = busy;
            BtnSend.IsEnabled = !busy;
            TxtInput.IsEnabled = !busy;
            BtnCancel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            LoadingIndicator.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            TxtStatus.Text = busy ? "思考中..." : "就绪";

            if (busy)
            {
                BtnSend.Content = "...";
            }
            else
            {
                BtnSend.Content = "发送";
            }
        }

        #endregion

        #region 窗口事件

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            // 取消正在进行的请求
            _cts?.Cancel();
        }

        #endregion
    }
}
