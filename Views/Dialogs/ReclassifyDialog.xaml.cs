using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using RSImageProcessor.Core.Processing;

namespace RSImageProcessor.Views.Dialogs
{
    /// <summary>
    /// 重分类规则项
    /// </summary>
    public class ReclassifyRuleItem
    {
        public double MinValue { get; set; }
        public double MaxValue { get; set; }
        public double NewValue { get; set; }
        public string Description { get; set; } = string.Empty;

        public ReclassifyRuleItem() { }

        public ReclassifyRuleItem(double value, double newValue, string desc = "")
        {
            MinValue = value;
            MaxValue = value;
            NewValue = newValue;
            Description = desc;
        }

        public ReclassifyRuleItem(double min, double max, double newValue, string desc = "")
        {
            MinValue = min;
            MaxValue = max;
            NewValue = newValue;
            Description = desc;
        }
    }

    public partial class ReclassifyDialog : Window
    {
        private CancellationTokenSource? _cts;
        private readonly Reclassifier _processor;
        public ObservableCollection<ReclassifyRuleItem> Rules { get; } = new();

        public ReclassifyDialog()
        {
            InitializeComponent();
            _processor = new Reclassifier();
            _processor.ProgressChanged += OnProgressChanged;
            
            dgRules.ItemsSource = Rules;
            
            // 添加示例规则
            Rules.Add(new ReclassifyRuleItem(1, 1, 1, "类别1"));
            Rules.Add(new ReclassifyRuleItem(2, 2, 1, "类别1"));
            Rules.Add(new ReclassifyRuleItem(3, 3, 2, "类别2"));
        }

        public ReclassifyDialog(string inputPath) : this()
        {
            txtInputPath.Text = inputPath;
            txtOutputPath.Text = System.IO.Path.Combine(
                System.IO.Path.GetDirectoryName(inputPath) ?? "",
                System.IO.Path.GetFileNameWithoutExtension(inputPath) + "_reclassified.tif"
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
                if (string.IsNullOrEmpty(txtOutputPath.Text))
                {
                    txtOutputPath.Text = System.IO.Path.Combine(
                        System.IO.Path.GetDirectoryName(dialog.FileName) ?? "",
                        System.IO.Path.GetFileNameWithoutExtension(dialog.FileName) + "_reclassified.tif"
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

        private void BtnAddRule_Click(object sender, RoutedEventArgs e)
        {
            Rules.Add(new ReclassifyRuleItem());
        }

        private void BtnRemoveRule_Click(object sender, RoutedEventArgs e)
        {
            if (dgRules.SelectedItem is ReclassifyRuleItem item)
            {
                Rules.Remove(item);
            }
        }

        private void BtnClearRules_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("确定要清空所有规则吗？", "确认", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                Rules.Clear();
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

            if (Rules.Count == 0 && string.IsNullOrWhiteSpace(txtDeleteValues.Text))
            {
                MessageBox.Show("请添加至少一条重分类规则或删除值", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 配置处理器
            _processor.ReclassifyRules.Clear();
            foreach (var rule in Rules)
            {
                // 如果是单值
                if (Math.Abs(rule.MinValue - rule.MaxValue) < 0.0001)
                {
                    _processor.ReclassifyRules[rule.MinValue] = rule.NewValue;
                }
                else
                {
                    // 范围规则 - 简化为整数范围
                    for (int v = (int)rule.MinValue; v <= (int)rule.MaxValue; v++)
                    {
                        _processor.ReclassifyRules[v] = rule.NewValue;
                    }
                }
            }

            // 解析删除值
            _processor.DeleteValues.Clear();
            if (!string.IsNullOrWhiteSpace(txtDeleteValues.Text))
            {
                var parts = txtDeleteValues.Text.Split(',', StringSplitOptions.RemoveEmptyEntries);
                foreach (var part in parts)
                {
                    if (double.TryParse(part.Trim(), out double val))
                    {
                        _processor.DeleteValues.Add(val);
                    }
                }
            }

            _processor.KeepUnmatchedValues = chkKeepUnmatched.IsChecked == true;
            
            if (double.TryParse(txtOutputNoData.Text, out double noData))
            {
                _processor.OutputNoData = noData;
            }

            // 执行重分类
            _cts = new CancellationTokenSource();
            btnExecute.IsEnabled = false;
            btnCancel.Content = "停止";

            try
            {
                await _processor.ProcessAsync(txtInputPath.Text, txtOutputPath.Text, _cts.Token);
                MessageBox.Show("重分类完成！", "成功", MessageBoxButton.OK, MessageBoxImage.Information);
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
                MessageBox.Show($"重分类失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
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
