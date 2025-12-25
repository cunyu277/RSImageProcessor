using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using RSImageProcessor.Core.Processing;
using RSImageProcessor.Core.Processing.Export;
using RSImageProcessor.Models;

namespace RSImageProcessor.Views.Dialogs
{
    public partial class ExportDialog : Window
    {
        private CancellationTokenSource? _cts;
        private readonly DataExporter _exporter;

        public ExportDialog()
        {
            InitializeComponent();
            _exporter = new DataExporter();
            _exporter.ProgressChanged += OnProgressChanged;
        }

        public ExportDialog(string inputPath) : this()
        {
            txtInputPath.Text = inputPath;
            UpdateOutputPath();
        }

        private void CboFormat_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (grpDelimiter == null) return;
            
            if (cboFormat.SelectedItem is ComboBoxItem item)
            {
                string format = item.Tag?.ToString() ?? "xlsx";
                grpDelimiter.Visibility = format != "xlsx" ? Visibility.Visible : Visibility.Collapsed;
                UpdateOutputPath();
            }
        }

        private void UpdateOutputPath()
        {
            if (string.IsNullOrEmpty(txtInputPath.Text)) return;
            
            string ext = "xlsx";
            if (cboFormat.SelectedItem is ComboBoxItem item)
            {
                ext = item.Tag?.ToString() ?? "xlsx";
            }
            
            txtOutputPath.Text = System.IO.Path.Combine(
                System.IO.Path.GetDirectoryName(txtInputPath.Text) ?? "",
                System.IO.Path.GetFileNameWithoutExtension(txtInputPath.Text) + "." + ext
            );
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
                UpdateOutputPath();
            }
        }

        private void BtnBrowseOutput_Click(object sender, RoutedEventArgs e)
        {
            string filter = "Excel文件|*.xlsx";
            if (cboFormat.SelectedItem is ComboBoxItem item)
            {
                filter = item.Tag?.ToString() switch
                {
                    "csv" => "CSV文件|*.csv",
                    "txt" => "文本文件|*.txt",
                    _ => "Excel文件|*.xlsx"
                };
            }

            var dialog = new SaveFileDialog
            {
                Title = "选择输出位置",
                Filter = filter,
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

            // 配置导出参数
            var param = new ExportParams
            {
                IncludeCoordinates = chkIncludeCoordinates.IsChecked == true,
                IncludeRowCol = chkIncludeRowCol.IsChecked == true,
                SkipNoData = chkSkipNoData.IsChecked == true,
                SampleInterval = (int)nudSampleInterval.Value,
                BandIndex = (int)nudBandIndex.Value
            };

            // 获取格式
            if (cboFormat.SelectedItem is ComboBoxItem item)
            {
                param.Format = item.Tag?.ToString() switch
                {
                    "csv" => ExportFormat.CSV,
                    "txt" => ExportFormat.TXT,
                    _ => ExportFormat.XLSX
                };
            }

            // 获取分隔符
            if (rbTab.IsChecked == true)
                param.Delimiter = "\t";
            else if (rbSemicolon.IsChecked == true)
                param.Delimiter = ";";
            else
                param.Delimiter = ",";

            // 执行导出
            _cts = new CancellationTokenSource();
            btnExecute.IsEnabled = false;
            btnCancel.Content = "停止";

            try
            {
                await _exporter.ExportAsync(txtInputPath.Text, txtOutputPath.Text, param, _cts.Token);
                MessageBox.Show("导出完成！", "成功", MessageBoxButton.OK, MessageBoxImage.Information);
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
                MessageBox.Show($"导出失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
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
