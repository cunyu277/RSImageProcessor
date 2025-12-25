using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using RSImageProcessor.Core.Processing;
using RSImageProcessor.DataStructures;

namespace RSImageProcessor.Views.Dialogs
{
    public partial class ClipDialog : Window
    {
        private CancellationTokenSource? _cts;
        private readonly RasterClipper _processor;

        public ClipDialog()
        {
            InitializeComponent();
            _processor = new RasterClipper();
            _processor.ProgressChanged += OnProgressChanged;
        }

        public ClipDialog(string inputPath) : this()
        {
            txtInputPath.Text = inputPath;
            txtOutputPath.Text = System.IO.Path.Combine(
                System.IO.Path.GetDirectoryName(inputPath) ?? "",
                System.IO.Path.GetFileNameWithoutExtension(inputPath) + "_clipped.tif"
            );
        }

        private void RbClipMethod_Checked(object sender, RoutedEventArgs e)
        {
            if (grpVector == null || grpBounds == null) return;
            
            if (rbVector.IsChecked == true)
            {
                grpVector.Visibility = Visibility.Visible;
                grpBounds.Visibility = Visibility.Collapsed;
            }
            else
            {
                grpVector.Visibility = Visibility.Collapsed;
                grpBounds.Visibility = Visibility.Visible;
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
                        System.IO.Path.GetFileNameWithoutExtension(dialog.FileName) + "_clipped.tif"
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

            // 配置处理器
            if (rbVector.IsChecked == true)
            {
                if (string.IsNullOrEmpty(txtVectorPath.Text))
                {
                    MessageBox.Show("请选择矢量文件", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                _processor.VectorPath = txtVectorPath.Text;
                _processor.ClipBounds = null;
            }
            else
            {
                if (!double.TryParse(txtMinX.Text, out double minX) ||
                    !double.TryParse(txtMaxX.Text, out double maxX) ||
                    !double.TryParse(txtMinY.Text, out double minY) ||
                    !double.TryParse(txtMaxY.Text, out double maxY))
                {
                    MessageBox.Show("请输入有效的边界范围", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                _processor.VectorPath = null;
                _processor.ClipBounds = new BoundingBox(minX, minY, maxX, maxY);
            }

            _processor.CropToPolygon = chkCropToPolygon.IsChecked == true;
            _processor.AllTouched = chkAllTouched.IsChecked == true;
            
            if (double.TryParse(txtNoData.Text, out double noData))
            {
                _processor.NoDataValue = noData;
            }

            // 执行裁剪
            _cts = new CancellationTokenSource();
            btnExecute.IsEnabled = false;
            btnCancel.Content = "停止";

            try
            {
                await _processor.ProcessAsync(txtInputPath.Text, txtOutputPath.Text, _cts.Token);
                MessageBox.Show("裁剪完成！", "成功", MessageBoxButton.OK, MessageBoxImage.Information);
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
                MessageBox.Show($"裁剪失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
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
