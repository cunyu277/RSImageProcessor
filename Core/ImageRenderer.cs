using System;
using System.Threading.Tasks;
using RSImageProcessor.DataStructures;
using RSImageProcessor.Models;
using SkiaSharp;

namespace RSImageProcessor.Core
{
    /// <summary>
    /// 色带定义
    /// </summary>
    public class ColorRamp
    {
        public string Name { get; set; } = string.Empty;
        public SKColor[] Colors { get; set; } = Array.Empty<SKColor>();

        /// <summary>
        /// 获取插值颜色
        /// </summary>
        public SKColor GetColor(double normalizedValue)
        {
            if (Colors.Length == 0) return SKColors.Black;
            if (Colors.Length == 1) return Colors[0];

            normalizedValue = Math.Clamp(normalizedValue, 0, 1);
            double position = normalizedValue * (Colors.Length - 1);
            int index = (int)position;
            double fraction = position - index;

            if (index >= Colors.Length - 1)
                return Colors[^1];

            var c1 = Colors[index];
            var c2 = Colors[index + 1];

            return new SKColor(
                (byte)(c1.Red + (c2.Red - c1.Red) * fraction),
                (byte)(c1.Green + (c2.Green - c1.Green) * fraction),
                (byte)(c1.Blue + (c2.Blue - c1.Blue) * fraction)
            );
        }

        /// <summary>
        /// 预定义色带 - Viridis
        /// </summary>
        public static ColorRamp Viridis => new()
        {
            Name = "Viridis",
            Colors = new[]
            {
                new SKColor(68, 1, 84),
                new SKColor(72, 40, 120),
                new SKColor(62, 74, 137),
                new SKColor(49, 104, 142),
                new SKColor(38, 130, 142),
                new SKColor(31, 158, 137),
                new SKColor(53, 183, 121),
                new SKColor(109, 205, 89),
                new SKColor(180, 222, 44),
                new SKColor(253, 231, 37)
            }
        };

        /// <summary>
        /// 预定义色带 - Jet
        /// </summary>
        public static ColorRamp Jet => new()
        {
            Name = "Jet",
            Colors = new[]
            {
                new SKColor(0, 0, 127),
                new SKColor(0, 0, 255),
                new SKColor(0, 127, 255),
                new SKColor(0, 255, 255),
                new SKColor(127, 255, 127),
                new SKColor(255, 255, 0),
                new SKColor(255, 127, 0),
                new SKColor(255, 0, 0),
                new SKColor(127, 0, 0)
            }
        };

        /// <summary>
        /// 预定义色带 - Terrain
        /// </summary>
        public static ColorRamp Terrain => new()
        {
            Name = "Terrain",
            Colors = new[]
            {
                new SKColor(51, 51, 153),   // 深蓝（深水）
                new SKColor(68, 117, 170),  // 浅蓝（浅水）
                new SKColor(85, 170, 85),   // 绿色（低地）
                new SKColor(187, 187, 68),  // 黄绿（丘陵）
                new SKColor(170, 119, 68),  // 棕色（山地）
                new SKColor(136, 68, 68),   // 深棕（高山）
                new SKColor(255, 255, 255)  // 白色（雪线）
            }
        };

        /// <summary>
        /// 预定义色带 - Grayscale
        /// </summary>
        public static ColorRamp Grayscale => new()
        {
            Name = "Grayscale",
            Colors = new[]
            {
                SKColors.Black,
                SKColors.White
            }
        };

        /// <summary>
        /// 获取预定义色带
        /// </summary>
        public static ColorRamp GetByName(string name)
        {
            return name.ToLower() switch
            {
                "viridis" => Viridis,
                "jet" => Jet,
                "terrain" => Terrain,
                "grayscale" => Grayscale,
                _ => Viridis
            };
        }
    }

    /// <summary>
    /// 图像渲染器 - 将栅格数据渲染为可显示的图像
    /// </summary>
    public class ImageRenderer
    {
        /// <summary>
        /// 渲染像素缓冲区为位图
        /// </summary>
        public SKBitmap Render(PixelBuffer buffer, DisplaySettings settings)
        {
            var bitmap = new SKBitmap(buffer.Width, buffer.Height, SKColorType.Rgba8888, SKAlphaType.Premul);

            switch (settings.RenderMode)
            {
                case RenderMode.Grayscale:
                    RenderGrayscale(buffer, bitmap, settings);
                    break;
                case RenderMode.RGB:
                    RenderRGB(buffer, bitmap, settings);
                    break;
                case RenderMode.Pseudocolor:
                    RenderPseudocolor(buffer, bitmap, settings);
                    break;
                default:
                    RenderGrayscale(buffer, bitmap, settings);
                    break;
            }

            // 应用亮度和对比度调整
            if (settings.Brightness != 0 || settings.Contrast != 0)
            {
                ApplyBrightnessContrast(bitmap, settings.Brightness, settings.Contrast);
            }

            return bitmap;
        }

        /// <summary>
        /// 渲染灰度图像
        /// </summary>
        private void RenderGrayscale(PixelBuffer buffer, SKBitmap bitmap, DisplaySettings settings)
        {
            int bandIndex = Math.Clamp(settings.GrayBandIndex - 1, 0, buffer.BandCount - 1);
            var stats = buffer.ComputeStatistics(bandIndex);

            // 直方图均衡化需要特殊处理
            if (settings.StretchType == StretchType.Histogram)
            {
                RenderWithHistogramEqualization(buffer, bitmap, settings, bandIndex);
                return;
            }

            var (min, max) = GetStretchRange(stats, settings);

            Parallel.For(0, buffer.Height, y =>
            {
                for (int x = 0; x < buffer.Width; x++)
                {
                    double value = buffer.GetPixelValue(x, y, bandIndex);

                    // 处理NoData
                    if (settings.TransparentNoData && buffer.NoDataValue.HasValue &&
                        Math.Abs(value - buffer.NoDataValue.Value) < 1e-10)
                    {
                        bitmap.SetPixel(x, y, SKColors.Transparent);
                        continue;
                    }

                    byte gray = ApplyStretch(value, min, max, settings.StretchType);
                    bitmap.SetPixel(x, y, new SKColor(gray, gray, gray));
                }
            });
        }

        /// <summary>
        /// 渲染RGB图像
        /// </summary>
        private void RenderRGB(PixelBuffer buffer, SKBitmap bitmap, DisplaySettings settings)
        {
            int rBand = Math.Clamp(settings.RedBandIndex - 1, 0, buffer.BandCount - 1);
            int gBand = Math.Clamp(settings.GreenBandIndex - 1, 0, buffer.BandCount - 1);
            int bBand = Math.Clamp(settings.BlueBandIndex - 1, 0, buffer.BandCount - 1);

            // 直方图均衡化需要特殊处理
            if (settings.StretchType == StretchType.Histogram)
            {
                RenderRGBWithHistogramEqualization(buffer, bitmap, settings, rBand, gBand, bBand);
                return;
            }

            var rStats = buffer.ComputeStatistics(rBand);
            var gStats = buffer.ComputeStatistics(gBand);
            var bStats = buffer.ComputeStatistics(bBand);

            var (rMin, rMax) = GetStretchRange(rStats, settings);
            var (gMin, gMax) = GetStretchRange(gStats, settings);
            var (bMin, bMax) = GetStretchRange(bStats, settings);

            Parallel.For(0, buffer.Height, y =>
            {
                for (int x = 0; x < buffer.Width; x++)
                {
                    double rValue = buffer.GetPixelValue(x, y, rBand);
                    double gValue = buffer.GetPixelValue(x, y, gBand);
                    double bValue = buffer.GetPixelValue(x, y, bBand);

                    // 处理NoData
                    if (settings.TransparentNoData && buffer.NoDataValue.HasValue)
                    {
                        if (Math.Abs(rValue - buffer.NoDataValue.Value) < 1e-10 ||
                            Math.Abs(gValue - buffer.NoDataValue.Value) < 1e-10 ||
                            Math.Abs(bValue - buffer.NoDataValue.Value) < 1e-10)
                        {
                            bitmap.SetPixel(x, y, SKColors.Transparent);
                            continue;
                        }
                    }

                    byte r = ApplyStretch(rValue, rMin, rMax, settings.StretchType);
                    byte g = ApplyStretch(gValue, gMin, gMax, settings.StretchType);
                    byte b = ApplyStretch(bValue, bMin, bMax, settings.StretchType);

                    bitmap.SetPixel(x, y, new SKColor(r, g, b));
                }
            });
        }

        /// <summary>
        /// 渲染伪彩色图像
        /// </summary>
        private void RenderPseudocolor(PixelBuffer buffer, SKBitmap bitmap, DisplaySettings settings)
        {
            int bandIndex = Math.Clamp(settings.GrayBandIndex - 1, 0, buffer.BandCount - 1);
            var stats = buffer.ComputeStatistics(bandIndex);
            var (min, max) = GetStretchRange(stats, settings);
            var colorRamp = ColorRamp.GetByName(settings.ColorRampName);

            Parallel.For(0, buffer.Height, y =>
            {
                for (int x = 0; x < buffer.Width; x++)
                {
                    double value = buffer.GetPixelValue(x, y, bandIndex);

                    // 处理NoData
                    if (settings.TransparentNoData && buffer.NoDataValue.HasValue &&
                        Math.Abs(value - buffer.NoDataValue.Value) < 1e-10)
                    {
                        bitmap.SetPixel(x, y, SKColors.Transparent);
                        continue;
                    }

                    double normalized = (value - min) / (max - min);
                    normalized = Math.Clamp(normalized, 0, 1);
                    var color = colorRamp.GetColor(normalized);
                    bitmap.SetPixel(x, y, color);
                }
            });
        }

        /// <summary>
        /// 使用直方图均衡化渲染灰度图像
        /// </summary>
        private void RenderWithHistogramEqualization(PixelBuffer buffer, SKBitmap bitmap, DisplaySettings settings, int bandIndex)
        {
            // 计算直方图
            int[] histogram = new int[256];
            var stats = buffer.ComputeStatistics(bandIndex);
            double min = stats.min;
            double max = stats.max;
            int totalPixels = 0;

            for (int y = 0; y < buffer.Height; y++)
            {
                for (int x = 0; x < buffer.Width; x++)
                {
                    double value = buffer.GetPixelValue(x, y, bandIndex);
                    if (settings.TransparentNoData && buffer.NoDataValue.HasValue &&
                        Math.Abs(value - buffer.NoDataValue.Value) < 1e-10)
                        continue;

                    int bin = (int)Math.Clamp((value - min) / (max - min) * 255, 0, 255);
                    histogram[bin]++;
                    totalPixels++;
                }
            }

            // 计算累积分布函数（CDF）
            int[] cdf = new int[256];
            cdf[0] = histogram[0];
            for (int i = 1; i < 256; i++)
            {
                cdf[i] = cdf[i - 1] + histogram[i];
            }

            // 找到CDF最小非零值
            int cdfMin = 0;
            for (int i = 0; i < 256; i++)
            {
                if (cdf[i] > 0)
                {
                    cdfMin = cdf[i];
                    break;
                }
            }

            // 构建查找表
            byte[] lut = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                if (totalPixels - cdfMin > 0)
                    lut[i] = (byte)Math.Round((cdf[i] - cdfMin) * 255.0 / (totalPixels - cdfMin));
                else
                    lut[i] = (byte)i;
            }

            // 应用均衡化
            Parallel.For(0, buffer.Height, y =>
            {
                for (int x = 0; x < buffer.Width; x++)
                {
                    double value = buffer.GetPixelValue(x, y, bandIndex);

                    if (settings.TransparentNoData && buffer.NoDataValue.HasValue &&
                        Math.Abs(value - buffer.NoDataValue.Value) < 1e-10)
                    {
                        bitmap.SetPixel(x, y, SKColors.Transparent);
                        continue;
                    }

                    int bin = (int)Math.Clamp((value - min) / (max - min) * 255, 0, 255);
                    byte gray = lut[bin];
                    bitmap.SetPixel(x, y, new SKColor(gray, gray, gray));
                }
            });
        }

        /// <summary>
        /// 使用直方图均衡化渲染RGB图像
        /// </summary>
        private void RenderRGBWithHistogramEqualization(PixelBuffer buffer, SKBitmap bitmap, DisplaySettings settings, int rBand, int gBand, int bBand)
        {
            // 为每个波段计算查找表
            byte[] rLut = ComputeHistogramLUT(buffer, settings, rBand);
            byte[] gLut = ComputeHistogramLUT(buffer, settings, gBand);
            byte[] bLut = ComputeHistogramLUT(buffer, settings, bBand);

            var rStats = buffer.ComputeStatistics(rBand);
            var gStats = buffer.ComputeStatistics(gBand);
            var bStats = buffer.ComputeStatistics(bBand);

            Parallel.For(0, buffer.Height, y =>
            {
                for (int x = 0; x < buffer.Width; x++)
                {
                    double rValue = buffer.GetPixelValue(x, y, rBand);
                    double gValue = buffer.GetPixelValue(x, y, gBand);
                    double bValue = buffer.GetPixelValue(x, y, bBand);

                    if (settings.TransparentNoData && buffer.NoDataValue.HasValue)
                    {
                        if (Math.Abs(rValue - buffer.NoDataValue.Value) < 1e-10 ||
                            Math.Abs(gValue - buffer.NoDataValue.Value) < 1e-10 ||
                            Math.Abs(bValue - buffer.NoDataValue.Value) < 1e-10)
                        {
                            bitmap.SetPixel(x, y, SKColors.Transparent);
                            continue;
                        }
                    }

                    int rBin = (int)Math.Clamp((rValue - rStats.min) / (rStats.max - rStats.min) * 255, 0, 255);
                    int gBin = (int)Math.Clamp((gValue - gStats.min) / (gStats.max - gStats.min) * 255, 0, 255);
                    int bBin = (int)Math.Clamp((bValue - bStats.min) / (bStats.max - bStats.min) * 255, 0, 255);

                    bitmap.SetPixel(x, y, new SKColor(rLut[rBin], gLut[gBin], bLut[bBin]));
                }
            });
        }

        /// <summary>
        /// 计算直方图均衡化查找表
        /// </summary>
        private byte[] ComputeHistogramLUT(PixelBuffer buffer, DisplaySettings settings, int bandIndex)
        {
            int[] histogram = new int[256];
            var stats = buffer.ComputeStatistics(bandIndex);
            double min = stats.min;
            double max = stats.max;
            int totalPixels = 0;

            for (int y = 0; y < buffer.Height; y++)
            {
                for (int x = 0; x < buffer.Width; x++)
                {
                    double value = buffer.GetPixelValue(x, y, bandIndex);
                    if (settings.TransparentNoData && buffer.NoDataValue.HasValue &&
                        Math.Abs(value - buffer.NoDataValue.Value) < 1e-10)
                        continue;

                    int bin = (int)Math.Clamp((value - min) / (max - min) * 255, 0, 255);
                    histogram[bin]++;
                    totalPixels++;
                }
            }

            int[] cdf = new int[256];
            cdf[0] = histogram[0];
            for (int i = 1; i < 256; i++)
                cdf[i] = cdf[i - 1] + histogram[i];

            int cdfMin = 0;
            for (int i = 0; i < 256; i++)
            {
                if (cdf[i] > 0) { cdfMin = cdf[i]; break; }
            }

            byte[] lut = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                if (totalPixels - cdfMin > 0)
                    lut[i] = (byte)Math.Round((cdf[i] - cdfMin) * 255.0 / (totalPixels - cdfMin));
                else
                    lut[i] = (byte)i;
            }

            return lut;
        }

        /// <summary>
        /// 获取拉伸范围
        /// </summary>
        private (double min, double max) GetStretchRange(
            (double min, double max, double mean, double stdDev) stats,
            DisplaySettings settings)
        {
            return settings.StretchType switch
            {
                StretchType.None => (0, 255),
                StretchType.MinMax => (stats.min, stats.max),
                StretchType.Linear => (stats.min, stats.max),  // 线性拉伸使用min-max范围
                StretchType.Percent =>
                    (stats.min + (stats.max - stats.min) * settings.StretchParameter / 100,
                     stats.max - (stats.max - stats.min) * settings.StretchParameter / 100),
                StretchType.StandardDeviation =>
                    (stats.mean - settings.StretchParameter * stats.stdDev,
                     stats.mean + settings.StretchParameter * stats.stdDev),
                StretchType.Logarithmic => (stats.min, stats.max),
                StretchType.SquareRoot => (stats.min, stats.max),
                StretchType.Sigmoid => (stats.min, stats.max),
                _ => (stats.min, stats.max)
            };
        }

        /// <summary>
        /// 应用拉伸变换
        /// </summary>
        private byte ApplyStretch(double value, double min, double max, StretchType stretchType)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return 0;
            if (Math.Abs(max - min) < 1e-10) return 128;

            double normalized = (value - min) / (max - min);
            normalized = Math.Clamp(normalized, 0, 1);

            double result = stretchType switch
            {
                StretchType.Logarithmic => Math.Log10(1 + normalized * 9) / Math.Log10(10),  // 对数拉伸
                StretchType.SquareRoot => Math.Sqrt(normalized),  // 平方根拉伸
                StretchType.Sigmoid => 1.0 / (1.0 + Math.Exp(-10 * (normalized - 0.5))),  // S型曲线
                _ => normalized  // 线性（默认）
            };

            return (byte)Math.Clamp(result * 255, 0, 255);
        }

        /// <summary>
        /// 拉伸值到字节范围（简单线性）
        /// </summary>
        private byte StretchToByte(double value, double min, double max)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return 0;
            if (Math.Abs(max - min) < 1e-10) return 128;

            double normalized = (value - min) / (max - min);
            return (byte)Math.Clamp(normalized * 255, 0, 255);
        }

        /// <summary>
        /// 应用亮度和对比度调整
        /// </summary>
        private void ApplyBrightnessContrast(SKBitmap bitmap, int brightness, int contrast)
        {
            double factor = (259.0 * (contrast + 255)) / (255.0 * (259 - contrast));

            for (int y = 0; y < bitmap.Height; y++)
            {
                for (int x = 0; x < bitmap.Width; x++)
                {
                    var pixel = bitmap.GetPixel(x, y);
                    if (pixel.Alpha == 0) continue;

                    int r = (int)(factor * (pixel.Red - 128) + 128 + brightness);
                    int g = (int)(factor * (pixel.Green - 128) + 128 + brightness);
                    int b = (int)(factor * (pixel.Blue - 128) + 128 + brightness);

                    bitmap.SetPixel(x, y, new SKColor(
                        (byte)Math.Clamp(r, 0, 255),
                        (byte)Math.Clamp(g, 0, 255),
                        (byte)Math.Clamp(b, 0, 255),
                        pixel.Alpha
                    ));
                }
            }
        }

        /// <summary>
        /// 缩放位图
        /// </summary>
        public SKBitmap Resize(SKBitmap source, int newWidth, int newHeight, SKFilterQuality quality = SKFilterQuality.Medium)
        {
            var resized = new SKBitmap(newWidth, newHeight, source.ColorType, source.AlphaType);
            using var canvas = new SKCanvas(resized);
            using var paint = new SKPaint { FilterQuality = quality };

            canvas.DrawBitmap(source, new SKRect(0, 0, newWidth, newHeight), paint);
            return resized;
        }

        /// <summary>
        /// 裁剪位图
        /// </summary>
        public SKBitmap Crop(SKBitmap source, int x, int y, int width, int height)
        {
            var cropped = new SKBitmap(width, height, source.ColorType, source.AlphaType);
            using var canvas = new SKCanvas(cropped);

            canvas.DrawBitmap(source, new SKRect(x, y, x + width, y + height), new SKRect(0, 0, width, height));
            return cropped;
        }
    }
}