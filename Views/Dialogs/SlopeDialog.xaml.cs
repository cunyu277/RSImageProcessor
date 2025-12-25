using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using RSImageProcessor.Core.Processing;

namespace RSImageProcessor.Views.Dialogs
{
    public partial class SlopeDialog : Window
    {
        private CancellationTokenSource? _cts;
        private readonly SlopeCalculator _processor;

        public SlopeDialog()
        {
            InitializeComponent();
            _processor = new SlopeCalculator();
            _processor.ProgressChanged += OnProgressChanged;
        }

        public SlopeDialog(string inputPath) : this()
        {
            txtInputPath.Text = inputPath;
            txtOutputPath.Text = System.IO.Path.Combine(
                System.IO.Path.GetDirectoryName(inputPath) ?? "",
                System.IO.Path.GetFileNameWithoutExtension(inputPath) + "_slope.tif"
            );
            txtAspectPath.Text = System.IO.Path.Combine(
                System.IO.Path.GetDirectoryName(inputPath) ?? "",
                System.IO.Path.GetFileNameWithoutExtension(inputPath) + "_aspect.tif"
            );
        }

        private void BtnBrowseInput_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择DEM文件",
                Filter = "栅格文件|*.tif;*.tiff;*.img|所有文件|*.*"
            };

            if (dialog.ShowDialog() == true)
            {
                txtInputPath.Text = dialog.FileName;
                if (string.IsNullOrEmpty(txtOutputPath.Text))
                {
                    txtOutputPath.Text = System.IO.Path.Combine(
                        System.IO.Path.GetDirectoryName(dialog.FileName) ?? "",
                        System.IO.Path.GetFileNameWithoutExtension(dialog.FileName) + "_slope.tif"
                    );
                    txtAspectPath.Text = System.IO.Path.Combine(
                        System.IO.Path.GetDirectoryName(dialog.FileName) ?? "",
                        System.IO.Path.GetFileNameWithoutExtension(dialog.FileName) + "_aspect.tif"
                    );
                }
            }
        }

        private void BtnBrowseOutput_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Title = "选择坡度输出位置",
                Filter = "GeoTIFF文件|*.tif",
                FileName = System.IO.Path.GetFileName(txtOutputPath.Text)
            };

            if (dialog.ShowDialog() == true)
            {
                txtOutputPath.Text = dialog.FileName;
            }
        }

        private void BtnBrowseAspect_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Title = "选择坡向输出位置",
                Filter = "GeoTIFF文件|*.tif",
                FileName = System.IO.Path.GetFileName(txtAspectPath.Text)
            };

            if (dialog.ShowDialog() == true)
            {
                txtAspectPath.Text = dialog.FileName;
            }
        }

        private async void BtnExecute_Click(object sender, RoutedEventArgs e)
        {
            // 验证输入
            if (string.IsNullOrEmpty(txtInputPath.Text))
            {
                MessageBox.Show("请选择DEM文件", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.IsNullOrEmpty(txtOutputPath.Text))
            {
                MessageBox.Show("请指定输出路径", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 配置处理器
            _processor.OutputInDegrees = rbDegrees.IsChecked == true;
            _processor.ZFactor = nudZFactor.Value;
            _processor.CalculateAspect = chkAspect.IsChecked == true;
            _processor.AspectOutputPath = chkAspect.IsChecked == true ? txtAspectPath.Text : null;

            // 执行计算
            _cts = new CancellationTokenSource();
            btnExecute.IsEnabled = false;
            btnCancel.Content = "停止";

            try
            {
                await _processor.ProcessAsync(txtInputPath.Text, txtOutputPath.Text, _cts.Token);
                
                string message = "坡度计算完成！";
                if (chkAspect.IsChecked == true)
                {
                    message += "\n坡向计算完成！";
                }
                
                MessageBox.Show(message, "成功", MessageBoxButton.OK, MessageBoxImage.Information);
                DialogResult = true;
                Close();
            }
            catch (OperationCanceledException)
            {
                txtStatus.Text = "已取消";
                progressBar.Value = 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"计算失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                btnExecute.IsEnabled = true;
                btnCancel.Content = "取消";
                _cts?.Dispose();
                _cts = null;
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            if (_cts != null)
            {
                _cts.Cancel();
            }
            else
            {
                DialogResult = false;
                Close();
            }
        }

        private void OnProgressChanged(object? sender, ProcessingProgressEventArgs e)
        {
            Dispatcher.Invoke(() =>
            {
                progressBar.Value = e.Progress;
                txtStatus.Text = e.Message;
            });
        }
    }
}
