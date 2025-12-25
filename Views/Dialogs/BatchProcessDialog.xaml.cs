using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using HandyControl.Controls;
using OSGeo.GDAL;
using OSGeo.OSR;

namespace RSImageProcessor.Views.Dialogs
{
    /// <summary>
    /// 批量处理文件项
    /// </summary>
    public class BatchFileItem : INotifyPropertyChanged
    {
        private bool _isSelected = true;
        private string _status = "";
        private Brush _statusColor = Brushes.Gray;

        public string FilePath { get; set; } = "";
        public string FileName => Path.GetFileName(FilePath);
        public string RelativePath { get; set; } = "";

        public bool IsSelected
        {
            get => _isSelected;
            set { _isSelected = value; OnPropertyChanged(nameof(IsSelected)); }
        }

        public string Status
        {
            get => _status;
            set { _status = value; OnPropertyChanged(nameof(Status)); }
        }

        public Brush StatusColor
        {
            get => _statusColor;
            set { _statusColor = value; OnPropertyChanged(nameof(StatusColor)); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>
    /// 批量处理对话框
    /// </summary>
    public partial class BatchProcessDialog : HandyControl.Controls.Window
    {
        private ObservableCollection<BatchFileItem> _files = new();
        private CancellationTokenSource? _cts;
        private bool _isProcessing;

        public BatchProcessDialog()
        {
            InitializeComponent();
            FileListBox.ItemsSource = _files;
            OperationCombo.SelectedIndex = 0;
        }

        #region 文件夹浏览 (使用COM接口)

        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SHBrowseForFolder(ref BROWSEINFO bi);

        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        private static extern bool SHGetPathFromIDList(IntPtr pidl, IntPtr pszPath);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct BROWSEINFO
        {
            public IntPtr hwndOwner;
            public IntPtr pidlRoot;
            public IntPtr pszDisplayName;
            [MarshalAs(UnmanagedType.LPTStr)]
            public string lpszTitle;
            public uint ulFlags;
            public IntPtr lpfn;
            public IntPtr lParam;
            public int iImage;
        }

        private const uint BIF_RETURNONLYFSDIRS = 0x0001;
        private const uint BIF_NEWDIALOGSTYLE = 0x0040;

        private string? BrowseForFolder(string title)
        {
            var bi = new BROWSEINFO();
            bi.hwndOwner = new WindowInteropHelper(this).Handle;
            bi.lpszTitle = title;
            bi.ulFlags = BIF_RETURNONLYFSDIRS | BIF_NEWDIALOGSTYLE;

            IntPtr pidl = SHBrowseForFolder(ref bi);
            if (pidl != IntPtr.Zero)
            {
                IntPtr pszPath = Marshal.AllocHGlobal(260 * 2);
                try
                {
                    if (SHGetPathFromIDList(pidl, pszPath))
                    {
                        return Marshal.PtrToStringAuto(pszPath);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(pszPath);
                    Marshal.FreeCoTaskMem(pidl);
                }
            }
            return null;
        }

        private void BrowseInputFolder_Click(object sender, RoutedEventArgs e)
        {
            string? folder = BrowseForFolder("选择输入文件夹");
            if (!string.IsNullOrEmpty(folder))
            {
                InputFolderTextBox.Text = folder;
                
                // 自动设置输出文件夹
                if (string.IsNullOrEmpty(OutputFolderTextBox.Text))
                {
                    OutputFolderTextBox.Text = Path.Combine(
                        Path.GetDirectoryName(folder) ?? "",
                        Path.GetFileName(folder) + "_output");
                }
            }
        }

        private void BrowseOutputFolder_Click(object sender, RoutedEventArgs e)
        {
            string? folder = BrowseForFolder("选择输出文件夹");
            if (!string.IsNullOrEmpty(folder))
            {
                OutputFolderTextBox.Text = folder;
            }
        }

        #endregion

        #region 文件扫描

        private void ScanFiles_Click(object sender, RoutedEventArgs e)
        {
            string inputFolder = InputFolderTextBox.Text.Trim();
            if (string.IsNullOrEmpty(inputFolder) || !Directory.Exists(inputFolder))
            {
                Growl.Warning("请选择有效的输入文件夹");
                return;
            }

            string filter = FileFilterTextBox.Text.Trim();
            var patterns = filter.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries)
                                 .Select(p => p.Trim())
                                 .ToArray();

            _files.Clear();

            try
            {
                var files = new List<string>();
                foreach (var pattern in patterns)
                {
                    files.AddRange(Directory.GetFiles(inputFolder, pattern, SearchOption.AllDirectories));
                }

                foreach (var file in files.Distinct().OrderBy(f => f))
                {
                    _files.Add(new BatchFileItem
                    {
                        FilePath = file,
                        RelativePath = Path.GetRelativePath(inputFolder, file)
                    });
                }

                FileCountText.Text = $"共 {_files.Count} 个文件";
                
                if (_files.Count == 0)
                {
                    Growl.Info("未找到匹配的文件");
                }
            }
            catch (Exception ex)
            {
                Growl.Error($"扫描失败: {ex.Message}");
            }
        }

        #endregion

        #region 操作选择

        private void OperationCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (BandCalcPanel == null) return;

            // 隐藏所有参数面板
            BandCalcPanel.Visibility = Visibility.Collapsed;
            ClipPanel.Visibility = Visibility.Collapsed;
            ResamplePanel.Visibility = Visibility.Collapsed;
            ConvertPanel.Visibility = Visibility.Collapsed;
            ReprojectPanel.Visibility = Visibility.Collapsed;

            // 显示选中操作的参数面板
            var item = OperationCombo.SelectedItem as System.Windows.Controls.ComboBoxItem;
            if (item == null) return;

            switch (item.Tag?.ToString())
            {
                case "BandCalc":
                    BandCalcPanel.Visibility = Visibility.Visible;
                    break;
                case "Clip":
                    ClipPanel.Visibility = Visibility.Visible;
                    break;
                case "Resample":
                    ResamplePanel.Visibility = Visibility.Visible;
                    break;
                case "Convert":
                    ConvertPanel.Visibility = Visibility.Visible;
                    break;
                case "Reproject":
                    ReprojectPanel.Visibility = Visibility.Visible;
                    break;
            }
        }

        #endregion

        #region 预设表达式

        private void BatchPresetNDVI_Click(object sender, RoutedEventArgs e)
        {
            BatchExpressionTextBox.Text = "(B5-B4)/(B5+B4)";
        }

        private void BatchPresetNDWI_Click(object sender, RoutedEventArgs e)
        {
            BatchExpressionTextBox.Text = "(B3-B5)/(B3+B5)";
        }

        private void BatchPresetNDBI_Click(object sender, RoutedEventArgs e)
        {
            BatchExpressionTextBox.Text = "(B6-B5)/(B6+B5)";
        }

        #endregion

        #region 文件列表操作

        private void SelectAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _files)
                item.IsSelected = true;
        }

        private void DeselectAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _files)
                item.IsSelected = false;
        }

        private void RemoveSelected_Click(object sender, RoutedEventArgs e)
        {
            var toRemove = _files.Where(f => f.IsSelected).ToList();
            foreach (var item in toRemove)
                _files.Remove(item);
            
            FileCountText.Text = $"共 {_files.Count} 个文件";
        }

        #endregion

        #region 执行处理

        private async void Execute_Click(object sender, RoutedEventArgs e)
        {
            // 验证
            var selectedFiles = _files.Where(f => f.IsSelected).ToList();
            if (selectedFiles.Count == 0)
            {
                Growl.Warning("请选择要处理的文件");
                return;
            }

            string outputFolder = OutputFolderTextBox.Text.Trim();
            if (string.IsNullOrEmpty(outputFolder))
            {
                Growl.Warning("请选择输出文件夹");
                return;
            }

            // 创建输出文件夹
            if (!Directory.Exists(outputFolder))
            {
                Directory.CreateDirectory(outputFolder);
            }

            // 获取操作类型
            var opItem = OperationCombo.SelectedItem as System.Windows.Controls.ComboBoxItem;
            string operation = opItem?.Tag?.ToString() ?? "BandCalc";

            // 开始处理
            _isProcessing = true;
            _cts = new CancellationTokenSource();
            
            ExecuteButton.IsEnabled = false;
            CancelButton.IsEnabled = true;

            int completed = 0;
            int failed = 0;
            int total = selectedFiles.Count;

            try
            {
                foreach (var file in selectedFiles)
                {
                    if (_cts.Token.IsCancellationRequested)
                        break;

                    file.Status = "处理中...";
                    file.StatusColor = Brushes.Blue;

                    try
                    {
                        string outputPath = GetOutputPath(file, outputFolder);
                        
                        // 确保输出目录存在
                        string? outputDir = Path.GetDirectoryName(outputPath);
                        if (!string.IsNullOrEmpty(outputDir) && !Directory.Exists(outputDir))
                        {
                            Directory.CreateDirectory(outputDir);
                        }

                        await Task.Run(() =>
                        {
                            switch (operation)
                            {
                                case "BandCalc":
                                    ProcessBandCalculation(file.FilePath, outputPath);
                                    break;
                                case "Clip":
                                    ProcessClip(file.FilePath, outputPath);
                                    break;
                                case "Resample":
                                    ProcessResample(file.FilePath, outputPath);
                                    break;
                                case "Convert":
                                    ProcessConvert(file.FilePath, outputPath);
                                    break;
                                case "Reproject":
                                    ProcessReproject(file.FilePath, outputPath);
                                    break;
                            }
                        }, _cts.Token);

                        file.Status = "完成";
                        file.StatusColor = Brushes.Green;
                        completed++;
                    }
                    catch (Exception ex)
                    {
                        file.Status = $"失败: {ex.Message}";
                        file.StatusColor = Brushes.Red;
                        failed++;
                    }

                    // 更新进度
                    int progress = (completed + failed) * 100 / total;
                    ProgressBar.Value = progress;
                    ProgressText.Text = $"{progress}%";
                    StatusText.Text = $"已处理 {completed + failed}/{total}，成功 {completed}，失败 {failed}";
                }

                if (_cts.Token.IsCancellationRequested)
                {
                    Growl.Info("处理已取消");
                }
                else
                {
                    Growl.Success($"批量处理完成！成功 {completed} 个，失败 {failed} 个");
                }
            }
            catch (Exception ex)
            {
                Growl.Error($"处理出错: {ex.Message}");
            }
            finally
            {
                _isProcessing = false;
                ExecuteButton.IsEnabled = true;
                CancelButton.IsEnabled = false;
                _cts?.Dispose();
                _cts = null;
            }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            _cts?.Cancel();
            StatusText.Text = "正在取消...";
        }

        private string GetOutputPath(BatchFileItem file, string outputFolder)
        {
            string suffix = OutputSuffixTextBox.Text.Trim();
            string baseName = Path.GetFileNameWithoutExtension(file.FilePath);
            string extension = GetOutputExtension();

            string relativePath = "";
            if (CreateSubfolderCheck.IsChecked == true)
            {
                relativePath = Path.GetDirectoryName(file.RelativePath) ?? "";
            }

            string outputPath = Path.Combine(outputFolder, relativePath, $"{baseName}{suffix}{extension}");

            if (!OverwriteCheck.IsChecked == true && File.Exists(outputPath))
            {
                int counter = 1;
                string newPath;
                do
                {
                    newPath = Path.Combine(outputFolder, relativePath, $"{baseName}{suffix}_{counter}{extension}");
                    counter++;
                } while (File.Exists(newPath));
                outputPath = newPath;
            }

            return outputPath;
        }

        private string GetOutputExtension()
        {
            var opItem = OperationCombo.SelectedItem as System.Windows.Controls.ComboBoxItem;
            string operation = opItem?.Tag?.ToString() ?? "";

            if (operation == "Convert")
            {
                return OutputFormatCombo.SelectedIndex switch
                {
                    0 => ".tif",
                    1 => ".img",
                    2 => ".png",
                    3 => ".jpg",
                    _ => ".tif"
                };
            }

            return ".tif";
        }

        #endregion

        #region 处理方法

        private void ProcessBandCalculation(string inputPath, string outputPath)
        {
            string expression = "";
            Dispatcher.Invoke(() => expression = BatchExpressionTextBox.Text);

            using var srcDataset = Gdal.Open(inputPath, Access.GA_ReadOnly);
            if (srcDataset == null)
                throw new Exception("无法打开输入文件");

            int width = srcDataset.RasterXSize;
            int height = srcDataset.RasterYSize;
            int bandCount = srcDataset.RasterCount;

            // 解析使用的波段
            var usedBands = new HashSet<int>();
            var matches = Regex.Matches(expression, @"B(\d+)", RegexOptions.IgnoreCase);
            foreach (Match match in matches)
            {
                if (int.TryParse(match.Groups[1].Value, out int bandNum))
                    usedBands.Add(bandNum);
            }

            // 读取波段数据
            var bandData = new Dictionary<int, double[]>();
            foreach (int bandNum in usedBands)
            {
                if (bandNum > bandCount) continue;
                var band = srcDataset.GetRasterBand(bandNum);
                var data = new double[width * height];
                band.ReadRaster(0, 0, width, height, data, width, height, 0, 0);
                bandData[bandNum] = data;
            }

            // 计算
            var result = new double[width * height];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = EvaluateExpression(expression, bandData, i);
            }

            // 输出
            SaveResult(srcDataset, outputPath, result, width, height);
        }

        private void ProcessClip(string inputPath, string outputPath)
        {
            int startX = 0, startY = 0, clipWidth = 0, clipHeight = 0;
            Dispatcher.Invoke(() =>
            {
                startX = (int)ClipStartX.Value;
                startY = (int)ClipStartY.Value;
                clipWidth = (int)ClipWidth.Value;
                clipHeight = (int)ClipHeight.Value;
            });

            using var srcDataset = Gdal.Open(inputPath, Access.GA_ReadOnly);
            if (srcDataset == null)
                throw new Exception("无法打开输入文件");

            int srcWidth = srcDataset.RasterXSize;
            int srcHeight = srcDataset.RasterYSize;

            // 调整裁剪范围
            clipWidth = Math.Min(clipWidth, srcWidth - startX);
            clipHeight = Math.Min(clipHeight, srcHeight - startY);

            if (clipWidth <= 0 || clipHeight <= 0)
                throw new Exception("裁剪范围无效");

            // 创建输出
            var driver = Gdal.GetDriverByName("GTiff");
            int bandCount = srcDataset.RasterCount;
            var dataType = srcDataset.GetRasterBand(1).DataType;

            using var dstDataset = driver.Create(outputPath, clipWidth, clipHeight, bandCount, dataType,
                new[] { "TILED=YES", "COMPRESS=LZW" });

            // 设置地理信息
            double[] gt = new double[6];
            srcDataset.GetGeoTransform(gt);
            gt[0] = gt[0] + startX * gt[1] + startY * gt[2];
            gt[3] = gt[3] + startX * gt[4] + startY * gt[5];
            dstDataset.SetGeoTransform(gt);
            dstDataset.SetProjection(srcDataset.GetProjection());

            // 复制数据
            for (int b = 1; b <= bandCount; b++)
            {
                var srcBand = srcDataset.GetRasterBand(b);
                var dstBand = dstDataset.GetRasterBand(b);
                var buffer = new double[clipWidth * clipHeight];
                srcBand.ReadRaster(startX, startY, clipWidth, clipHeight, buffer, clipWidth, clipHeight, 0, 0);
                dstBand.WriteRaster(0, 0, clipWidth, clipHeight, buffer, clipWidth, clipHeight, 0, 0);
            }

            dstDataset.FlushCache();
        }

        private void ProcessResample(string inputPath, string outputPath)
        {
            double targetRes = 30;
            int method = 0;
            Dispatcher.Invoke(() =>
            {
                targetRes = (double)TargetResolution.Value;
                method = ResampleMethodCombo.SelectedIndex;
            });

            using var srcDataset = Gdal.Open(inputPath, Access.GA_ReadOnly);
            if (srcDataset == null)
                throw new Exception("无法打开输入文件");

            double[] gt = new double[6];
            srcDataset.GetGeoTransform(gt);

            double srcResX = Math.Abs(gt[1]);
            double srcResY = Math.Abs(gt[5]);

            int newWidth = (int)(srcDataset.RasterXSize * srcResX / targetRes);
            int newHeight = (int)(srcDataset.RasterYSize * srcResY / targetRes);

            if (newWidth <= 0 || newHeight <= 0)
                throw new Exception("目标分辨率无效");

            // 使用GDAL Warp进行重采样
            var warpOptions = new string[]
            {
                "-tr", targetRes.ToString(), targetRes.ToString(),
                "-r", method switch { 0 => "bilinear", 1 => "near", 2 => "cubic", _ => "bilinear" }
            };

            var result = Gdal.Warp(outputPath, new[] { srcDataset }, new GDALWarpAppOptions(warpOptions), null, null);
            result?.Dispose();
        }

        private void ProcessConvert(string inputPath, string outputPath)
        {
            int formatIndex = 0;
            bool compress = true;
            Dispatcher.Invoke(() =>
            {
                formatIndex = OutputFormatCombo.SelectedIndex;
                compress = CompressCheck.IsChecked == true;
            });

            string driverName = formatIndex switch
            {
                0 => "GTiff",
                1 => "ENVI",
                2 => "PNG",
                3 => "JPEG",
                _ => "GTiff"
            };

            using var srcDataset = Gdal.Open(inputPath, Access.GA_ReadOnly);
            if (srcDataset == null)
                throw new Exception("无法打开输入文件");

            var driver = Gdal.GetDriverByName(driverName);
            var options = new List<string>();

            if (driverName == "GTiff" && compress)
            {
                options.Add("COMPRESS=LZW");
                options.Add("TILED=YES");
            }

            using var dstDataset = driver.CreateCopy(outputPath, srcDataset, 0, options.ToArray(), null, null);
            dstDataset?.FlushCache();
        }

        private void ProcessReproject(string inputPath, string outputPath)
        {
            string targetEPSG = "4326";
            Dispatcher.Invoke(() => targetEPSG = TargetEPSGTextBox.Text.Trim());

            using var srcDataset = Gdal.Open(inputPath, Access.GA_ReadOnly);
            if (srcDataset == null)
                throw new Exception("无法打开输入文件");

            var warpOptions = new string[]
            {
                "-t_srs", $"EPSG:{targetEPSG}",
                "-r", "bilinear"
            };

            var result = Gdal.Warp(outputPath, new[] { srcDataset }, new GDALWarpAppOptions(warpOptions), null, null);
            result?.Dispose();
        }

        private void SaveResult(Dataset srcDataset, string outputPath, double[] result, int width, int height)
        {
            var driver = Gdal.GetDriverByName("GTiff");
            using var dstDataset = driver.Create(outputPath, width, height, 1, DataType.GDT_Float32,
                new[] { "TILED=YES", "COMPRESS=LZW" });

            double[] gt = new double[6];
            srcDataset.GetGeoTransform(gt);
            dstDataset.SetGeoTransform(gt);
            dstDataset.SetProjection(srcDataset.GetProjection());

            var band = dstDataset.GetRasterBand(1);
            band.WriteRaster(0, 0, width, height, result, width, height, 0, 0);
            band.SetNoDataValue(double.NaN);

            dstDataset.FlushCache();
        }

        private double EvaluateExpression(string expression, Dictionary<int, double[]> bandData, int index)
        {
            try
            {
                string evalExpr = expression;
                foreach (var kvp in bandData)
                {
                    string pattern = $@"B{kvp.Key}(?!\d)";
                    evalExpr = Regex.Replace(evalExpr, pattern,
                        kvp.Value[index].ToString(System.Globalization.CultureInfo.InvariantCulture),
                        RegexOptions.IgnoreCase);
                }
                return ParseExpression(evalExpr, 0, out _);
            }
            catch
            {
                return double.NaN;
            }
        }

        // 简单的表达式解析器
        private double ParseExpression(string expr, int pos, out int newPos)
        {
            expr = expr.Replace(" ", "");
            double result = ParseTerm(expr, pos, out pos);
            
            while (pos < expr.Length && (expr[pos] == '+' || expr[pos] == '-'))
            {
                char op = expr[pos++];
                double term = ParseTerm(expr, pos, out pos);
                result = op == '+' ? result + term : result - term;
            }
            
            newPos = pos;
            return result;
        }

        private double ParseTerm(string expr, int pos, out int newPos)
        {
            double result = ParseFactor(expr, pos, out pos);
            
            while (pos < expr.Length && (expr[pos] == '*' || expr[pos] == '/'))
            {
                char op = expr[pos++];
                double factor = ParseFactor(expr, pos, out pos);
                result = op == '*' ? result * factor : (factor != 0 ? result / factor : double.NaN);
            }
            
            newPos = pos;
            return result;
        }

        private double ParseFactor(string expr, int pos, out int newPos)
        {
            bool negative = pos < expr.Length && expr[pos] == '-';
            if (negative) pos++;

            double result;
            if (pos < expr.Length && expr[pos] == '(')
            {
                pos++;
                result = ParseExpression(expr, pos, out pos);
                if (pos < expr.Length && expr[pos] == ')') pos++;
            }
            else
            {
                int start = pos;
                while (pos < expr.Length && (char.IsDigit(expr[pos]) || expr[pos] == '.'))
                    pos++;
                result = double.Parse(expr.Substring(start, pos - start), 
                    System.Globalization.CultureInfo.InvariantCulture);
            }

            // 处理幂运算
            if (pos < expr.Length && expr[pos] == '^')
            {
                pos++;
                result = Math.Pow(result, ParseFactor(expr, pos, out pos));
            }

            newPos = pos;
            return negative ? -result : result;
        }

        #endregion
    }
}
