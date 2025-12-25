using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using RSImageProcessor.Core.Processing;

namespace RSImageProcessor.Views.Dialogs
{
    public partial class CoordinateConvertDialog : Window
    {
        private CancellationTokenSource? _cts;
        private readonly CoordinateConverter _processor;

        public string? InputPath => txtInputPath.Text;
        public string? OutputPath => txtOutputPath.Text;

        public CoordinateConvertDialog()
        {
            InitializeComponent();
            _processor = new CoordinateConverter();
            _processor.ProgressChanged += OnProgressChanged;
            
            cboTargetCRS.SelectionChanged += CboTargetCRS_SelectionChanged;
        }

        public CoordinateConvertDialog(string inputPath) : this()
        {
            txtInputPath.Text = inputPath;
            // 自动生成输出路径
            txtOutputPath.Text = System.IO.Path.Combine(
                System.IO.Path.GetDirectoryName(inputPath) ?? "",
                System.IO.Path.GetFileNameWithoutExtension(inputPath) + "_converted.tif"
            );
        }

        private void CboTargetCRS_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (cboTargetCRS.SelectedItem is ComboBoxItem item)
            {
                pnlCustomEPSG.Visibility = item.Tag?.ToString() == "custom" 
                    ? Visibility.Visible 
                    : Visibility.Collapsed;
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
                        System.IO.Path.GetFileNameWithoutExtension(dialog.FileName) + "_converted.tif"
                    );
                }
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

            // 获取目标坐标系
            string targetCRS;
            if (cboTargetCRS.SelectedItem is ComboBoxItem item)
            {
                if (item.Tag?.ToString() == "custom")
                {
                    targetCRS = $"EPSG:{txtCustomEPSG.Text}";
                }
                else
                {
                    targetCRS = item.Tag?.ToString() ?? "EPSG:4326";
                }
            }
            else
            {
                targetCRS = "EPSG:4326";
            }

            // 获取重采样方法
            string resampleMethod = "near";
            if (cboResampleMethod.SelectedItem is ComboBoxItem resampleItem)
            {
                resampleMethod = resampleItem.Tag?.ToString() ?? "near";
            }

            // 配置处理器
            _processor.TargetCRS = targetCRS;
            _processor.ResampleMethod = GetResampleAlg(resampleMethod);

            // 执行转换
            _cts = new CancellationTokenSource();
            btnExecute.IsEnabled = false;
            btnCancel.Content = "停止";

            try
            {
                await _processor.ProcessAsync(txtInputPath.Text, txtOutputPath.Text, _cts.Token);
                MessageBox.Show("坐标系转换完成！", "成功", MessageBoxButton.OK, MessageBoxImage.Information);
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
                MessageBox.Show($"转换失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                btnExecute.IsEnabled = true;
                btnCancel.Content = "取消";
                _cts?.Dispose();
                _cts = null;
            }
        }

        private OSGeo.GDAL.ResampleAlg GetResampleAlg(string method)
        {
            return method switch
            {
                "near" => OSGeo.GDAL.ResampleAlg.GRA_NearestNeighbour,
                "bilinear" => OSGeo.GDAL.ResampleAlg.GRA_Bilinear,
                "cubic" => OSGeo.GDAL.ResampleAlg.GRA_Cubic,
                "cubicspline" => OSGeo.GDAL.ResampleAlg.GRA_CubicSpline,
                "lanczos" => OSGeo.GDAL.ResampleAlg.GRA_Lanczos,
                "average" => OSGeo.GDAL.ResampleAlg.GRA_Average,
                _ => OSGeo.GDAL.ResampleAlg.GRA_NearestNeighbour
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
