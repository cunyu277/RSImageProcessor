using System;
using System.Threading;
using System.Threading.Tasks;
using OSGeo.GDAL;
using RSImageProcessor.Models;

namespace RSImageProcessor.Core.Processing
{
    /// <summary>
    /// 坡度计算处理器
    /// 对应Python代码: batch slope.py
    /// </summary>
    public class SlopeCalculator : ImageProcessorBase
    {
        public override string Name => "坡度计算";
        public override string Description => "从DEM数据计算坡度";

        /// <summary>
        /// 是否输出为度数（false则输出百分比）
        /// </summary>
        public bool OutputInDegrees { get; set; } = true;

        /// <summary>
        /// Z因子（高程单位与XY单位的比值）
        /// </summary>
        public double ZFactor { get; set; } = 1.0;

        /// <summary>
        /// 是否同时计算坡向
        /// </summary>
        public bool CalculateAspect { get; set; } = false;

        /// <summary>
        /// 坡向输出路径（如果计算坡向）
        /// </summary>
        public string? AspectOutputPath { get; set; }

        public SlopeCalculator() { }

        public SlopeCalculator(bool outputInDegrees, double zFactor = 1.0)
        {
            OutputInDegrees = outputInDegrees;
            ZFactor = zFactor;
        }

        public override async Task ProcessAsync(string inputPath, string outputPath, CancellationToken cancellationToken = default)
        {
            await Task.Run(() =>
            {
                GdalManager.EnsureInitialized();
                EnsureOutputDirectory(outputPath);

                ReportProgress(10, "正在打开DEM文件...");

                using var srcDs = Gdal.Open(inputPath, Access.GA_ReadOnly);
                if (srcDs == null)
                    throw new InvalidOperationException($"无法打开文件: {inputPath}");

                int width = srcDs.RasterXSize;
                int height = srcDs.RasterYSize;

                // 获取地理信息
                double[] geoTransform = new double[6];
                srcDs.GetGeoTransform(geoTransform);
                string projection = srcDs.GetProjection();

                // 获取像素大小
                double pixelSizeX = Math.Abs(geoTransform[1]);
                double pixelSizeY = Math.Abs(geoTransform[5]);

                ReportProgress(20, "正在读取DEM数据...");

                // 读取DEM数据
                using var srcBand = srcDs.GetRasterBand(1);
                double[] demData = new double[width * height];
                srcBand.ReadRaster(0, 0, width, height, demData, width, height, 0, 0);

                // 获取NoData值
                double noData;
                int hasNoData;
                srcBand.GetNoDataValue(out noData, out hasNoData);

                ReportProgress(40, "正在计算坡度...");

                // 计算坡度
                double[] slopeData = CalculateSlopeArray(demData, width, height, pixelSizeX, pixelSizeY, 
                    hasNoData != 0 ? noData : double.NaN);

                ReportProgress(70, "正在保存坡度结果...");

                // 创建输出文件
                SaveRaster(outputPath, slopeData, width, height, geoTransform, projection, noData);

                // 如果需要计算坡向
                if (CalculateAspect && !string.IsNullOrEmpty(AspectOutputPath))
                {
                    ReportProgress(80, "正在计算坡向...");
                    double[] aspectData = CalculateAspectArray(demData, width, height, pixelSizeX, pixelSizeY,
                        hasNoData != 0 ? noData : double.NaN);

                    ReportProgress(90, "正在保存坡向结果...");
                    SaveRaster(AspectOutputPath, aspectData, width, height, geoTransform, projection, noData);
                }

                ReportProgress(100, "坡度计算完成");
            }, cancellationToken);
        }

        /// <summary>
        /// 计算坡度数组
        /// </summary>
        private double[] CalculateSlopeArray(double[] dem, int width, int height, 
            double pixelSizeX, double pixelSizeY, double noData)
        {
            double[] slope = new double[width * height];

            // 使用3x3 Sobel算子计算坡度
            Parallel.For(1, height - 1, y =>
            {
                for (int x = 1; x < width - 1; x++)
                {
                    int idx = y * width + x;

                    // 获取3x3窗口的值
                    double z1 = dem[(y - 1) * width + (x - 1)];
                    double z2 = dem[(y - 1) * width + x];
                    double z3 = dem[(y - 1) * width + (x + 1)];
                    double z4 = dem[y * width + (x - 1)];
                    double z5 = dem[y * width + x];  // 中心点
                    double z6 = dem[y * width + (x + 1)];
                    double z7 = dem[(y + 1) * width + (x - 1)];
                    double z8 = dem[(y + 1) * width + x];
                    double z9 = dem[(y + 1) * width + (x + 1)];

                    // 检查NoData
                    if (!double.IsNaN(noData) &&
                        (Math.Abs(z5 - noData) < 1e-10 ||
                         Math.Abs(z1 - noData) < 1e-10 || Math.Abs(z2 - noData) < 1e-10 ||
                         Math.Abs(z3 - noData) < 1e-10 || Math.Abs(z4 - noData) < 1e-10 ||
                         Math.Abs(z6 - noData) < 1e-10 || Math.Abs(z7 - noData) < 1e-10 ||
                         Math.Abs(z8 - noData) < 1e-10 || Math.Abs(z9 - noData) < 1e-10))
                    {
                        slope[idx] = noData;
                        continue;
                    }

                    // Sobel算子计算X和Y方向的梯度
                    double dzdx = ((z3 + 2 * z6 + z9) - (z1 + 2 * z4 + z7)) / (8 * pixelSizeX * ZFactor);
                    double dzdy = ((z7 + 2 * z8 + z9) - (z1 + 2 * z2 + z3)) / (8 * pixelSizeY * ZFactor);

                    // 计算坡度
                    double slopeRad = Math.Atan(Math.Sqrt(dzdx * dzdx + dzdy * dzdy));

                    if (OutputInDegrees)
                    {
                        slope[idx] = slopeRad * 180.0 / Math.PI;
                    }
                    else
                    {
                        // 输出百分比
                        slope[idx] = Math.Tan(slopeRad) * 100.0;
                    }
                }
            });

            // 处理边缘像素
            ProcessEdges(slope, width, height, noData);

            return slope;
        }

        /// <summary>
        /// 计算坡向数组
        /// </summary>
        private double[] CalculateAspectArray(double[] dem, int width, int height,
            double pixelSizeX, double pixelSizeY, double noData)
        {
            double[] aspect = new double[width * height];

            Parallel.For(1, height - 1, y =>
            {
                for (int x = 1; x < width - 1; x++)
                {
                    int idx = y * width + x;

                    double z1 = dem[(y - 1) * width + (x - 1)];
                    double z2 = dem[(y - 1) * width + x];
                    double z3 = dem[(y - 1) * width + (x + 1)];
                    double z4 = dem[y * width + (x - 1)];
                    double z5 = dem[y * width + x];
                    double z6 = dem[y * width + (x + 1)];
                    double z7 = dem[(y + 1) * width + (x - 1)];
                    double z8 = dem[(y + 1) * width + x];
                    double z9 = dem[(y + 1) * width + (x + 1)];

                    if (!double.IsNaN(noData) && Math.Abs(z5 - noData) < 1e-10)
                    {
                        aspect[idx] = noData;
                        continue;
                    }

                    double dzdx = ((z3 + 2 * z6 + z9) - (z1 + 2 * z4 + z7)) / (8 * pixelSizeX);
                    double dzdy = ((z7 + 2 * z8 + z9) - (z1 + 2 * z2 + z3)) / (8 * pixelSizeY);

                    // 计算坡向（以正北为0度，顺时针方向）
                    double aspectRad = Math.Atan2(dzdy, -dzdx);
                    double aspectDeg = aspectRad * 180.0 / Math.PI;

                    // 转换到0-360度范围
                    if (aspectDeg < 0)
                        aspectDeg += 360;

                    // 平坦区域设为-1
                    if (Math.Abs(dzdx) < 1e-10 && Math.Abs(dzdy) < 1e-10)
                        aspectDeg = -1;

                    aspect[idx] = aspectDeg;
                }
            });

            ProcessEdges(aspect, width, height, noData);

            return aspect;
        }

        /// <summary>
        /// 处理边缘像素
        /// </summary>
        private void ProcessEdges(double[] data, int width, int height, double noData)
        {
            double fillValue = double.IsNaN(noData) ? 0 : noData;

            // 处理四条边
            for (int x = 0; x < width; x++)
            {
                data[x] = fillValue;  // 顶边
                data[(height - 1) * width + x] = fillValue;  // 底边
            }

            for (int y = 0; y < height; y++)
            {
                data[y * width] = fillValue;  // 左边
                data[y * width + width - 1] = fillValue;  // 右边
            }
        }

        /// <summary>
        /// 保存栅格数据
        /// </summary>
        private void SaveRaster(string outputPath, double[] data, int width, int height,
            double[] geoTransform, string projection, double noData)
        {
            using var driver = Gdal.GetDriverByName("GTiff");
            var createOptions = new string[] { "COMPRESS=LZW", "TILED=YES" };

            using var dstDs = driver.Create(outputPath, width, height, 1, DataType.GDT_Float32, createOptions);
            dstDs.SetGeoTransform(geoTransform);
            dstDs.SetProjection(projection);

            using var dstBand = dstDs.GetRasterBand(1);
            dstBand.SetNoDataValue(noData);

            // 转换为float数组写入
            float[] floatData = new float[data.Length];
            for (int i = 0; i < data.Length; i++)
            {
                floatData[i] = (float)data[i];
            }

            dstBand.WriteRaster(0, 0, width, height, floatData, width, height, 0, 0);
        }

        public override bool ValidateInput(string inputPath, out string errorMessage)
        {
            if (!base.ValidateInput(inputPath, out errorMessage))
                return false;

            if (ZFactor <= 0)
            {
                errorMessage = "Z因子必须大于0";
                return false;
            }

            return true;
        }
    }
}
