using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using RSImageProcessor.Core.Processing;
using RSImageProcessor.Core.Processing.Interpolation;
using RSImageProcessor.Models;

namespace RSImageProcessor.Views.Dialogs
{
    public partial class InterpolationDialog : Window
    {
        private CancellationTokenSource? _cts;

        public InterpolationDialog()
        {
            InitializeComponent();
        }

        public InterpolationDialog(string inputPath) : this()
        {
            txtInputPath.Text = inputPath;
            txtOutputPath.Text = System.IO.Path.Combine(
                System.IO.Path.GetDirectoryName(inputPath) ?? "",
                System.IO.Path.GetFileNameWithoutExtension(inputPath) + "_interpolated.tif"
            );
        }

        private void CboMethod_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (grpIDWParams == null) return;
            
            if (cboMethod.SelectedItem is ComboBoxItem item && item.Tag?.ToString() == "idw")
            {
                grpIDWParams.Visibility = Visibility.Visible;
            }
            else
            {
                grpIDWParams.Visibility = Visibility.Collapsed;
            }
        }

        private void BtnBrowseInput_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择输入栅格文件",
                Filter = "栅格文件|*.tif;*.tiff;*.img|所有文件|*.*"
            };

            if (dialog.ShowDialog() == true)
            {
                txtInputPath.Text = dialog.FileName;
                if (string.IsNullOrEmpty(txtOutputPath.Text))
                {
                    txtOutputPath.Text = System.IO.Path.Combine(
                        System.IO.Path.GetDirectoryName(dialog.FileName) ?? "",
                        System.IO.Path.GetFileNameWithoutExtension(dialog.FileName) + "_interpolated.tif"
                    );
                }
            }
        }

        private void BtnBrowseVector_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择矢量文件",
                Filter = "Shapefile|*.shp|GeoJSON|*.geojson;*.json|所有文件|*.*"
            };

            if (dialog.ShowDialog() == true)
            {
                txtVectorPath.Text = dialog.FileName;
            }
        }

        private void BtnBrowseOutput_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Title = "选择输出位置",
                Filter = "GeoTIFF文件|*.tif",
                FileName = System.IO.Path.GetFileName(txtOutputPath.Text)
            };

            if (dialog.ShowDialog() == true)
            {
                txtOutputPath.Text = dialog.FileName;
            }
        }

        private async void BtnExecute_Click(object sender, RoutedEventArgs e)
        {
            // 验证输入
            if (string.IsNullOrEmpty(txtInputPath.Text))
            {
                MessageBox.Show("请选择输入文件", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.IsNullOrEmpty(txtOutputPath.Text))
            {
                MessageBox.Show("请指定输出路径", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 获取插值方法
            string method = "bilinear";
            if (cboMethod.SelectedItem is ComboBoxItem item)
            {
                method = item.Tag?.ToString() ?? "bilinear";
            }

            // 创建插值参数
            var param = new InterpolationParams
            {
                Method = GetInterpolationMethod(method),
                TargetResolution = nudResolution.Value
            };

            // IDW参数
            if (method == "idw")
            {
                param.Power = nudPower.Value;
                param.SearchRadius = nudSearchRadius.Value;
                param.MinPoints = (int)nudMinPoints.Value;
                param.MaxPoints = (int)nudMaxPoints.Value;
            }

            // 创建处理器
            IInterpolator processor = method switch
            {
                "nearest" => new NearestInterpolator(),
                "idw" => new IDWInterpolator(),
                _ => new BilinearInterpolator()
            };

            // 设置裁剪
            if (processor is BilinearInterpolator bilinear && chkClip.IsChecked == true && !string.IsNullOrEmpty(txtVectorPath.Text))
            {
                bilinear.ClipVectorPath = txtVectorPath.Text;
            }

            // 订阅进度事件
            if (processor is ImageProcessorBase baseProcessor)
            {
                baseProcessor.ProgressChanged += OnProgressChanged;
            }

            // 执行插值
            _cts = new CancellationTokenSource();
            btnExecute.IsEnabled = false;
            btnCancel.Content = "停止";

            try
            {
                await processor.InterpolateAsync(txtInputPath.Text, txtOutputPath.Text, param, _cts.Token);
                MessageBox.Show("插值完成！", "成功", MessageBoxButton.OK, MessageBoxImage.Information);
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
                MessageBox.Show($"插值失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                btnExecute.IsEnabled = true;
                btnCancel.Content = "取消";
                _cts?.Dispose();
                _cts = null;
            }
        }

        private InterpolationMethod GetInterpolationMethod(string method)
        {
            return method switch
            {
                "nearest" => InterpolationMethod.NearestNeighbor,
                "bilinear" => InterpolationMethod.Bilinear,
                "cubic" => InterpolationMethod.Cubic,
                "cubicspline" => InterpolationMethod.CubicSpline,
                "lanczos" => InterpolationMethod.Lanczos,
                "idw" => InterpolationMethod.IDW,
                _ => InterpolationMethod.Bilinear
            };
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
