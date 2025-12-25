using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using HandyControl.Controls;
using Microsoft.Win32;
using OSGeo.GDAL;

namespace RSImageProcessor.Views.Dialogs
{
    /// <summary>
    /// 波段运算器对话框
    /// </summary>
    public partial class BandCalculatorDialog : HandyControl.Controls.Window
    {
        private string? _inputPath;
        private int _bandCount;
        private int _width;
        private int _height;

        public BandCalculatorDialog()
        {
            InitializeComponent();
        }

        public BandCalculatorDialog(string inputPath) : this()
        {
            _inputPath = inputPath;
            InputPathTextBox.Text = inputPath;
            LoadImageInfo();
        }

        private void BrowseInput_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择输入图像",
                Filter = "遥感图像|*.tif;*.tiff;*.img;*.hdf;*.nc|所有文件|*.*"
            };

            if (dialog.ShowDialog() == true)
            {
                _inputPath = dialog.FileName;
                InputPathTextBox.Text = dialog.FileName;
                LoadImageInfo();
                
                // 自动生成输出路径
                string dir = Path.GetDirectoryName(dialog.FileName) ?? "";
                string name = Path.GetFileNameWithoutExtension(dialog.FileName);
                OutputPathTextBox.Text = Path.Combine(dir, $"{name}_calc.tif");
            }
        }

        private void LoadImageInfo()
        {
            if (string.IsNullOrEmpty(_inputPath) || !File.Exists(_inputPath))
            {
                BandInfoText.Text = "文件不存在";
                return;
            }

            try
            {
                using var dataset = Gdal.Open(_inputPath, Access.GA_ReadOnly);
                if (dataset == null)
                {
                    BandInfoText.Text = "无法打开文件";
                    return;
                }

                _bandCount = dataset.RasterCount;
                _width = dataset.RasterXSize;
                _height = dataset.RasterYSize;

                BandInfoText.Text = $"尺寸: {_width} x {_height} 像素\n" +
                                   $"波段数: {_bandCount}\n" +
                                   $"可用波段: B1 - B{_bandCount}";
            }
            catch (Exception ex)
            {
                BandInfoText.Text = $"读取失败: {ex.Message}";
            }
        }

        private void BrowseOutput_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Title = "保存输出图像",
                Filter = "GeoTIFF|*.tif|所有文件|*.*",
                DefaultExt = ".tif"
            };

            if (dialog.ShowDialog() == true)
            {
                OutputPathTextBox.Text = dialog.FileName;
            }
        }

        #region 预设表达式

        private void PresetNDVI_Click(object sender, RoutedEventArgs e)
        {
            // NDVI = (NIR - Red) / (NIR + Red)
            // Landsat 8: B5 = NIR, B4 = Red
            ExpressionTextBox.Text = "(B5-B4)/(B5+B4)";
        }

        private void PresetNDWI_Click(object sender, RoutedEventArgs e)
        {
            // NDWI = (Green - NIR) / (Green + NIR)
            // Landsat 8: B3 = Green, B5 = NIR
            ExpressionTextBox.Text = "(B3-B5)/(B3+B5)";
        }

        private void PresetNDBI_Click(object sender, RoutedEventArgs e)
        {
            // NDBI = (SWIR - NIR) / (SWIR + NIR)
            // Landsat 8: B6 = SWIR, B5 = NIR
            ExpressionTextBox.Text = "(B6-B5)/(B6+B5)";
        }

        private void PresetEVI_Click(object sender, RoutedEventArgs e)
        {
            // EVI = 2.5 * (NIR - Red) / (NIR + 6*Red - 7.5*Blue + 1)
            // Landsat 8: B5 = NIR, B4 = Red, B2 = Blue
            ExpressionTextBox.Text = "2.5*(B5-B4)/(B5+6*B4-7.5*B2+1)";
        }

        private void PresetSAVI_Click(object sender, RoutedEventArgs e)
        {
            // SAVI = (NIR - Red) / (NIR + Red + L) * (1 + L), L = 0.5
            // Landsat 8: B5 = NIR, B4 = Red
            ExpressionTextBox.Text = "1.5*(B5-B4)/(B5+B4+0.5)";
        }

        #endregion

        private async void Execute_Click(object sender, RoutedEventArgs e)
        {
            // 验证输入
            if (string.IsNullOrEmpty(_inputPath) || !File.Exists(_inputPath))
            {
                Growl.Warning("请选择有效的输入图像");
                return;
            }

            string expression = ExpressionTextBox.Text.Trim();
            if (string.IsNullOrEmpty(expression))
            {
                Growl.Warning("请输入运算表达式");
                return;
            }

            string outputPath = OutputPathTextBox.Text.Trim();
            if (string.IsNullOrEmpty(outputPath))
            {
                Growl.Warning("请选择输出路径");
                return;
            }

            // 解析表达式中使用的波段
            var usedBands = ParseBands(expression);
            if (usedBands.Count == 0)
            {
                Growl.Warning("表达式中未找到有效的波段引用(B1, B2, ...)");
                return;
            }

            // 检查波段是否存在
            foreach (int band in usedBands)
            {
                if (band < 1 || band > _bandCount)
                {
                    Growl.Warning($"波段 B{band} 不存在，图像只有 {_bandCount} 个波段");
                    return;
                }
            }

            // 执行运算
            try
            {
                IsEnabled = false;
                
                await Task.Run(() =>
                {
                    ExecuteBandCalculation(_inputPath!, outputPath, expression, usedBands);
                });

                Growl.Success("波段运算完成！");
                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                Growl.Error($"运算失败: {ex.Message}");
            }
            finally
            {
                IsEnabled = true;
            }
        }

        private HashSet<int> ParseBands(string expression)
        {
            var bands = new HashSet<int>();
            var matches = Regex.Matches(expression, @"B(\d+)", RegexOptions.IgnoreCase);
            
            foreach (Match match in matches)
            {
                if (int.TryParse(match.Groups[1].Value, out int bandNum))
                {
                    bands.Add(bandNum);
                }
            }

            return bands;
        }

        private void ExecuteBandCalculation(string inputPath, string outputPath, 
            string expression, HashSet<int> usedBands)
        {
            using var srcDataset = Gdal.Open(inputPath, Access.GA_ReadOnly);
            if (srcDataset == null)
                throw new Exception("无法打开输入文件");

            int width = srcDataset.RasterXSize;
            int height = srcDataset.RasterYSize;

            // 读取所有需要的波段数据
            var bandData = new Dictionary<int, double[]>();
            foreach (int bandNum in usedBands)
            {
                var band = srcDataset.GetRasterBand(bandNum);
                var data = new double[width * height];
                band.ReadRaster(0, 0, width, height, data, width, height, 0, 0);
                bandData[bandNum] = data;
            }

            // 计算结果
            var result = new double[width * height];
            
            // 获取输出数据类型
            DataType outputType = GetOutputDataType();
            bool scaleOutput = ScaleOutputCheck.IsChecked == true;

            // 逐像素计算
            double minVal = double.MaxValue;
            double maxVal = double.MinValue;

            for (int i = 0; i < width * height; i++)
            {
                try
                {
                    result[i] = EvaluateExpression(expression, bandData, i);
                    
                    if (!double.IsNaN(result[i]) && !double.IsInfinity(result[i]))
                    {
                        minVal = Math.Min(minVal, result[i]);
                        maxVal = Math.Max(maxVal, result[i]);
                    }
                }
                catch
                {
                    result[i] = double.NaN;
                }
            }

            // 缩放到0-255（如果需要）
            if (scaleOutput && maxVal > minVal)
            {
                for (int i = 0; i < result.Length; i++)
                {
                    if (!double.IsNaN(result[i]) && !double.IsInfinity(result[i]))
                    {
                        result[i] = (result[i] - minVal) / (maxVal - minVal) * 255;
                    }
                    else
                    {
                        result[i] = 0;
                    }
                }
            }

            // 创建输出文件
            var driver = Gdal.GetDriverByName("GTiff");
            string[] options = new[] { "TILED=YES", "COMPRESS=LZW" };
            
            using var dstDataset = driver.Create(outputPath, width, height, 1, outputType, options);

            // 复制地理参考信息
            double[] geoTransform = new double[6];
            srcDataset.GetGeoTransform(geoTransform);
            dstDataset.SetGeoTransform(geoTransform);
            dstDataset.SetProjection(srcDataset.GetProjection());

            // 写入数据
            var dstBand = dstDataset.GetRasterBand(1);
            dstBand.WriteRaster(0, 0, width, height, result, width, height, 0, 0);
            dstBand.SetNoDataValue(double.NaN);

            dstDataset.FlushCache();
        }

        private DataType GetOutputDataType()
        {
            return OutputTypeCombo.SelectedIndex switch
            {
                0 => DataType.GDT_Float32,
                1 => DataType.GDT_Float64,
                2 => DataType.GDT_Int16,
                3 => DataType.GDT_UInt16,
                4 => DataType.GDT_Byte,
                _ => DataType.GDT_Float32
            };
        }

        private double EvaluateExpression(string expression, Dictionary<int, double[]> bandData, int index)
        {
            // 替换波段引用为实际值
            string evalExpr = expression;
            
            foreach (var kvp in bandData)
            {
                string pattern = $@"B{kvp.Key}(?!\d)";
                evalExpr = Regex.Replace(evalExpr, pattern, 
                    kvp.Value[index].ToString(System.Globalization.CultureInfo.InvariantCulture),
                    RegexOptions.IgnoreCase);
            }

            // 使用简单的表达式求值器
            return EvaluateMathExpression(evalExpr);
        }

        /// <summary>
        /// 简单的数学表达式求值器
        /// </summary>
        private double EvaluateMathExpression(string expression)
        {
            try
            {
                // 移除空格
                expression = expression.Replace(" ", "");
                
                // 使用DataTable的Compute方法（简单但有效）
                var table = new System.Data.DataTable();
                
                // 替换 ^ 为 Math.Pow 格式不可行，改用循环处理
                // 这里使用简单的递归下降解析器
                return ParseExpression(expression, 0, out _);
            }
            catch
            {
                return double.NaN;
            }
        }

        // 简单的递归下降表达式解析器
        private double ParseExpression(string expr, int pos, out int newPos)
        {
            double result = ParseTerm(expr, pos, out pos);
            
            while (pos < expr.Length)
            {
                char op = expr[pos];
                if (op == '+')
                {
                    pos++;
                    result += ParseTerm(expr, pos, out pos);
                }
                else if (op == '-')
                {
                    pos++;
                    result -= ParseTerm(expr, pos, out pos);
                }
                else
                {
                    break;
                }
            }
            
            newPos = pos;
            return result;
        }

        private double ParseTerm(string expr, int pos, out int newPos)
        {
            double result = ParsePower(expr, pos, out pos);
            
            while (pos < expr.Length)
            {
                char op = expr[pos];
                if (op == '*')
                {
                    pos++;
                    result *= ParsePower(expr, pos, out pos);
                }
                else if (op == '/')
                {
                    pos++;
                    double divisor = ParsePower(expr, pos, out pos);
                    result = divisor != 0 ? result / divisor : double.NaN;
                }
                else
                {
                    break;
                }
            }
            
            newPos = pos;
            return result;
        }

        private double ParsePower(string expr, int pos, out int newPos)
        {
            double baseVal = ParseFactor(expr, pos, out pos);
            
            if (pos < expr.Length && expr[pos] == '^')
            {
                pos++;
                double exp = ParseFactor(expr, pos, out pos);
                baseVal = Math.Pow(baseVal, exp);
            }
            
            newPos = pos;
            return baseVal;
        }

        private double ParseFactor(string expr, int pos, out int newPos)
        {
            // 跳过空格
            while (pos < expr.Length && expr[pos] == ' ') pos++;
            
            // 处理负号
            bool negative = false;
            if (pos < expr.Length && expr[pos] == '-')
            {
                negative = true;
                pos++;
            }
            
            double result;
            
            if (pos < expr.Length && expr[pos] == '(')
            {
                // 括号表达式
                pos++; // 跳过 '('
                result = ParseExpression(expr, pos, out pos);
                if (pos < expr.Length && expr[pos] == ')')
                    pos++; // 跳过 ')'
            }
            else
            {
                // 数字
                int start = pos;
                while (pos < expr.Length && (char.IsDigit(expr[pos]) || expr[pos] == '.'))
                    pos++;
                
                string numStr = expr.Substring(start, pos - start);
                result = double.Parse(numStr, System.Globalization.CultureInfo.InvariantCulture);
            }
            
            newPos = pos;
            return negative ? -result : result;
        }
    }
}
