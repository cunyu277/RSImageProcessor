using System;
using System.IO;
using System.Threading.Tasks;
using OSGeo.GDAL;
using RSImageProcessor.DataStructures;
using RSImageProcessor.Models;
using SkiaSharp;

namespace RSImageProcessor.Core
{
    /// <summary>
    /// 栅格读取器 - 负责读取遥感图像数据
    /// </summary>
    public class RasterReader : IDisposable
    {
        private Dataset? _dataset;
        private bool _disposed;
        private readonly object _lock = new();

        /// <summary>
        /// 当前打开的文件路径
        /// </summary>
        public string? FilePath { get; private set; }

        /// <summary>
        /// 是否已打开文件
        /// </summary>
        public bool IsOpen => _dataset != null;

        /// <summary>
        /// 打开栅格文件
        /// </summary>
        public RasterImage Open(string filePath)
        {
            GdalManager.EnsureInitialized();

            if (!File.Exists(filePath))
                throw new FileNotFoundException($"File not found: {filePath}");

            lock (_lock)
            {
                Close();

                // 检查ENVI格式需要头文件
                if (GdalManager.IsEnviFormat(filePath))
                {
                    var hdrPath = GdalManager.FindEnviHeaderFile(filePath);
                    if (hdrPath == null)
                    {
                        throw new InvalidOperationException(
                            $"ENVI格式文件需要配套的.hdr头文件！\n" +
                            $"数据文件: {Path.GetFileName(filePath)}\n" +
                            $"请确保同目录下存在对应的 .hdr 文件");
                    }
                }

                _dataset = Gdal.Open(filePath, Access.GA_ReadOnly);
                if (_dataset == null)
                    throw new InvalidOperationException($"Failed to open file: {filePath}");

                FilePath = filePath;

                var rasterImage = new RasterImage
                {
                    FilePath = filePath,
                    Metadata = ReadMetadata(),
                    IsLoaded = true,
                    LoadTime = DateTime.Now,
                    LayerName = Path.GetFileNameWithoutExtension(filePath)
                };

                // 设置默认显示设置
                SetupDefaultDisplaySettings(rasterImage);

                // 初始化瓦片缓存
                rasterImage.InitializeTileCache();

                return rasterImage;
            }
        }

        /// <summary>
        /// 读取元数据
        /// </summary>
        private RasterMetadata ReadMetadata()
        {
            if (_dataset == null)
                throw new InvalidOperationException("No dataset is open");

            var metadata = new RasterMetadata
            {
                FilePath = FilePath!,
                Width = _dataset.RasterXSize,
                Height = _dataset.RasterYSize,
                BandCount = _dataset.RasterCount
            };

            // 文件信息
            var fileInfo = new FileInfo(FilePath!);
            metadata.FileSize = fileInfo.Length;
            metadata.CreationTime = fileInfo.CreationTime;
            metadata.ModificationTime = fileInfo.LastWriteTime;

            // 驱动信息
            using var driver = _dataset.GetDriver();
            if (driver != null)
            {
                metadata.DriverName = driver.ShortName;
                metadata.DriverDescription = driver.LongName;
            }

            // 地理变换
            double[] geoTransform = new double[6];
            _dataset.GetGeoTransform(geoTransform);
            metadata.Transform = GeoTransform.FromArray(geoTransform);

            // 坐标系
            string? wkt = _dataset.GetProjection();
            if (!string.IsNullOrEmpty(wkt))
            {
                metadata.CoordinateSystem = ParseCoordinateSystem(wkt);
            }

            // 波段信息
            for (int i = 1; i <= _dataset.RasterCount; i++)
            {
                using var band = _dataset.GetRasterBand(i);
                metadata.Bands.Add(ReadBandInfo(band, i));
            }

            // 概览信息
            if (_dataset.RasterCount > 0)
            {
                using var firstBand = _dataset.GetRasterBand(1);
                metadata.OverviewCount = firstBand.GetOverviewCount();

                int blockX, blockY;
                firstBand.GetBlockSize(out blockX, out blockY);
                metadata.IsTiled = blockX != metadata.Width;
                metadata.TileWidth = blockX;
                metadata.TileHeight = blockY;
            }

            // 元数据项
            var metadataItems = _dataset.GetMetadata("");
            if (metadataItems != null)
            {
                foreach (string item in metadataItems)
                {
                    var parts = item.Split('=', 2);
                    if (parts.Length == 2)
                    {
                        metadata.MetadataItems[parts[0]] = parts[1];
                    }
                }
            }

            // 计算边界
            metadata.CalculateBounds();

            return metadata;
        }

        /// <summary>
        /// 读取波段信息
        /// </summary>
        private BandInfo ReadBandInfo(Band band, int index)
        {
            var info = new BandInfo
            {
                Index = index,
                DataType = ConvertDataType(band.DataType),
                ColorInterpretation = ConvertColorInterpretation(band.GetColorInterpretation())
            };

            // 波段描述
            info.Description = band.GetDescription() ?? string.Empty;

            // NoData值
            double noData;
            int hasNoData;
            band.GetNoDataValue(out noData, out hasNoData);
            if (hasNoData != 0)
            {
                info.NoDataValue = noData;
            }

            // 缩放和偏移
            double scale, offset;
            int hasScale, hasOffset;
            band.GetScale(out scale, out hasScale);
            band.GetOffset(out offset, out hasOffset);
            info.Scale = hasScale != 0 ? scale : 1.0;
            info.Offset = hasOffset != 0 ? offset : 0.0;

            // 块大小
            int blockX, blockY;
            band.GetBlockSize(out blockX, out blockY);
            info.BlockSizeX = blockX;
            info.BlockSizeY = blockY;

            // 概览数量
            info.OverviewCount = band.GetOverviewCount();

            // 单位
            info.Unit = band.GetUnitType() ?? string.Empty;

            return info;
        }

        /// <summary>
        /// 读取指定区域的像素数据
        /// </summary>
        public PixelBuffer ReadRegion(int x, int y, int width, int height, int band = 0)
        {
            if (_dataset == null)
                throw new InvalidOperationException("No dataset is open");

            var bandObj = _dataset.GetRasterBand(band > 0 ? band : 1);
            var dataType = ConvertDataType(bandObj.DataType);

            int bandCount = band > 0 ? 1 : _dataset.RasterCount;
            var buffer = new PixelBuffer(width, height, bandCount, dataType);

            for (int b = 0; b < bandCount; b++)
            {
                int bandIndex = band > 0 ? band : b + 1;
                ReadBandData(_dataset.GetRasterBand(bandIndex), x, y, width, height, buffer, b);
            }

            return buffer;
        }

        /// <summary>
        /// 读取波段数据到缓冲区
        /// </summary>
        private void ReadBandData(Band band, int x, int y, int width, int height, PixelBuffer buffer, int bufferBand)
        {
            var tempBuffer = new double[width * height];
            band.ReadRaster(x, y, width, height, tempBuffer, width, height, 0, 0);

            for (int py = 0; py < height; py++)
            {
                for (int px = 0; px < width; px++)
                {
                    buffer.SetPixelValue(px, py, bufferBand, tempBuffer[py * width + px]);
                }
            }
        }

        /// <summary>
        /// 生成预览图像
        /// </summary>
        public SKBitmap GeneratePreview(RasterImage rasterImage, int maxSize = 512)
        {
            if (_dataset == null)
                throw new InvalidOperationException("No dataset is open");

            // 计算预览尺寸
            double scale = Math.Min((double)maxSize / rasterImage.Width, (double)maxSize / rasterImage.Height);
            scale = Math.Min(scale, 1.0);  // 不放大，只缩小
            int previewWidth = Math.Max(1, (int)(rasterImage.Width * scale));
            int previewHeight = Math.Max(1, (int)(rasterImage.Height * scale));

            // 保存预览缩放比例
            rasterImage.PreviewScale = scale;

            var bitmap = new SKBitmap(previewWidth, previewHeight, SKColorType.Rgba8888, SKAlphaType.Premul);

            // 读取用于预览的数据
            var settings = rasterImage.DisplaySettings;

            if (settings.RenderMode == RenderMode.RGB && rasterImage.BandCount >= 3)
            {
                RenderRGBPreviewWithOverview(bitmap, previewWidth, previewHeight, settings);
            }
            else
            {
                RenderGrayscalePreviewWithOverview(bitmap, previewWidth, previewHeight, settings);
            }

            return bitmap;
        }

        /// <summary>
        /// 根据缩放级别生成指定分辨率的图像（用于动态缩放）
        /// </summary>
        /// <param name="rasterImage">栅格图像</param>
        /// <param name="zoomLevel">缩放级别</param>
        /// <param name="viewportWidth">视口宽度</param>
        /// <param name="viewportHeight">视口高度</param>
        /// <returns>渲染后的位图</returns>
        public SKBitmap GenerateViewAtZoom(RasterImage rasterImage, double zoomLevel, int viewportWidth, int viewportHeight)
        {
            // 调用带偏移量的版本，默认偏移为0
            return GenerateViewAtZoomWithOffset(rasterImage, zoomLevel, viewportWidth, viewportHeight, 0, 0);
        }

        /// <summary>
        /// 根据缩放级别和偏移量生成指定区域的图像（支持1:1像素显示）
        /// </summary>
        public SKBitmap GenerateViewAtZoomWithOffset(RasterImage rasterImage, double zoomLevel, int viewportWidth, int viewportHeight, double offsetX, double offsetY)
        {
            if (_dataset == null)
                throw new InvalidOperationException("No dataset is open");

            int imageWidth = rasterImage.Width;
            int imageHeight = rasterImage.Height;
            
            int targetWidth, targetHeight;
            int srcX = 0, srcY = 0, srcWidth = imageWidth, srcHeight = imageHeight;
            
            if (zoomLevel >= 1.0)
            {
                // 放大或1:1显示：只加载可见区域，原始分辨率
                // 计算可见区域在原图中的位置和大小
                int visiblePixelsX = (int)Math.Ceiling(viewportWidth / zoomLevel);
                int visiblePixelsY = (int)Math.Ceiling(viewportHeight / zoomLevel);
                
                // 计算源区域（考虑偏移）
                srcX = (int)Math.Max(0, -offsetX / zoomLevel);
                srcY = (int)Math.Max(0, -offsetY / zoomLevel);
                srcWidth = Math.Min(visiblePixelsX + 2, imageWidth - srcX);  // +2 边缘buffer
                srcHeight = Math.Min(visiblePixelsY + 2, imageHeight - srcY);
                
                srcWidth = Math.Max(1, srcWidth);
                srcHeight = Math.Max(1, srcHeight);
                
                // 目标尺寸 = 源尺寸（1:1像素对应）
                targetWidth = srcWidth;
                targetHeight = srcHeight;
            }
            else
            {
                // 缩小显示：加载整个图像，降采样
                // 预览分辨率 = 显示尺寸 * 1.5（保证清晰）
                double displayWidth = imageWidth * zoomLevel;
                double displayHeight = imageHeight * zoomLevel;
                
                targetWidth = (int)(displayWidth * 1.5);
                targetHeight = (int)(displayHeight * 1.5);
                
                // 至少覆盖视口
                targetWidth = Math.Max(targetWidth, viewportWidth);
                targetHeight = Math.Max(targetHeight, viewportHeight);
                
                // 限制最大尺寸
                const int MAX_DIM = 4096;
                if (targetWidth > MAX_DIM || targetHeight > MAX_DIM)
                {
                    double ratio = Math.Min((double)MAX_DIM / targetWidth, (double)MAX_DIM / targetHeight);
                    targetWidth = (int)(targetWidth * ratio);
                    targetHeight = (int)(targetHeight * ratio);
                }
            }
            
            // 保持宽高比
            double srcAspect = (double)srcWidth / srcHeight;
            double tgtAspect = (double)targetWidth / targetHeight;
            if (Math.Abs(srcAspect - tgtAspect) > 0.001)
            {
                if (srcAspect > tgtAspect)
                    targetHeight = Math.Max(1, (int)(targetWidth / srcAspect));
                else
                    targetWidth = Math.Max(1, (int)(targetHeight * srcAspect));
            }
            
            targetWidth = Math.Max(64, targetWidth);
            targetHeight = Math.Max(64, targetHeight);

            var bitmap = new SKBitmap(targetWidth, targetHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
            var settings = rasterImage.DisplaySettings;

            if (zoomLevel >= 1.0)
            {
                // 高缩放：读取指定区域
                if (settings.RenderMode == RenderMode.RGB && rasterImage.BandCount >= 3)
                {
                    RenderRGBRegion(bitmap, srcX, srcY, srcWidth, srcHeight, targetWidth, targetHeight, settings);
                }
                else
                {
                    RenderGrayscaleRegion(bitmap, srcX, srcY, srcWidth, srcHeight, targetWidth, targetHeight, settings);
                }
            }
            else
            {
                // 低缩放：读取整个图像
                if (settings.RenderMode == RenderMode.RGB && rasterImage.BandCount >= 3)
                {
                    RenderRGBPreviewWithOverview(bitmap, targetWidth, targetHeight, settings);
                }
                else
                {
                    RenderGrayscalePreviewWithOverview(bitmap, targetWidth, targetHeight, settings);
                }
            }

            rasterImage.PreviewScale = (double)targetWidth / srcWidth;
            return bitmap;
        }

        /// <summary>
        /// 渲染RGB指定区域（用于1:1显示）
        /// </summary>
        private void RenderRGBRegion(SKBitmap bitmap, int srcX, int srcY, int srcWidth, int srcHeight, int dstWidth, int dstHeight, DisplaySettings settings)
        {
            var redBand = _dataset!.GetRasterBand(settings.RedBandIndex);
            var greenBand = _dataset.GetRasterBand(settings.GreenBandIndex);
            var blueBand = _dataset.GetRasterBand(settings.BlueBandIndex);

            double rNoData = 0, gNoData = 0, bNoData = 0;
            int rHasNoData = 0, gHasNoData = 0, bHasNoData = 0;
            redBand.GetNoDataValue(out rNoData, out rHasNoData);
            greenBand.GetNoDataValue(out gNoData, out gHasNoData);
            blueBand.GetNoDataValue(out bNoData, out bHasNoData);
            bool hasNoData = rHasNoData != 0 || gHasNoData != 0 || bHasNoData != 0;

            double[] redData = new double[dstWidth * dstHeight];
            double[] greenData = new double[dstWidth * dstHeight];
            double[] blueData = new double[dstWidth * dstHeight];

            redBand.ReadRaster(srcX, srcY, srcWidth, srcHeight, redData, dstWidth, dstHeight, 0, 0);
            greenBand.ReadRaster(srcX, srcY, srcWidth, srcHeight, greenData, dstWidth, dstHeight, 0, 0);
            blueBand.ReadRaster(srcX, srcY, srcWidth, srcHeight, blueData, dstWidth, dstHeight, 0, 0);

            var (rMin, rMax, rMean, rStdDev) = GetStatisticsExcludeNoData(redData, rHasNoData != 0 ? rNoData : (double?)null);
            var (gMin, gMax, gMean, gStdDev) = GetStatisticsExcludeNoData(greenData, gHasNoData != 0 ? gNoData : (double?)null);
            var (bMin, bMax, bMean, bStdDev) = GetStatisticsExcludeNoData(blueData, bHasNoData != 0 ? bNoData : (double?)null);

            var (rStretchMin, rStretchMax) = GetStretchRange(rMin, rMax, rMean, rStdDev, settings);
            var (gStretchMin, gStretchMax) = GetStretchRange(gMin, gMax, gMean, gStdDev, settings);
            var (bStretchMin, bStretchMax) = GetStretchRange(bMin, bMax, bMean, bStdDev, settings);

            for (int y = 0; y < dstHeight; y++)
            {
                for (int x = 0; x < dstWidth; x++)
                {
                    int idx = y * dstWidth + x;
                    
                    if (hasNoData && IsNoDataValue(redData[idx], rNoData, rHasNoData != 0, greenData[idx], gNoData, gHasNoData != 0, blueData[idx], bNoData, bHasNoData != 0))
                    {
                        bitmap.SetPixel(x, y, SKColors.Transparent);
                        continue;
                    }
                    
                    byte r = ApplyStretch(redData[idx], rStretchMin, rStretchMax, settings.StretchType);
                    byte g = ApplyStretch(greenData[idx], gStretchMin, gStretchMax, settings.StretchType);
                    byte b = ApplyStretch(blueData[idx], bStretchMin, bStretchMax, settings.StretchType);
                    bitmap.SetPixel(x, y, new SKColor(r, g, b));
                }
            }
        }

        /// <summary>
        /// 渲染灰度指定区域（用于1:1显示）
        /// </summary>
        private void RenderGrayscaleRegion(SKBitmap bitmap, int srcX, int srcY, int srcWidth, int srcHeight, int dstWidth, int dstHeight, DisplaySettings settings)
        {
            var band = _dataset!.GetRasterBand(settings.GrayBandIndex);
            
            double noDataValue = 0;
            int hasNoData = 0;
            band.GetNoDataValue(out noDataValue, out hasNoData);

            double[] data = new double[dstWidth * dstHeight];
            band.ReadRaster(srcX, srcY, srcWidth, srcHeight, data, dstWidth, dstHeight, 0, 0);

            var (min, max, mean, stdDev) = GetStatisticsExcludeNoData(data, hasNoData != 0 ? noDataValue : (double?)null);
            var (stretchMin, stretchMax) = GetStretchRange(min, max, mean, stdDev, settings);

            for (int y = 0; y < dstHeight; y++)
            {
                for (int x = 0; x < dstWidth; x++)
                {
                    int idx = y * dstWidth + x;
                    
                    if (hasNoData != 0 && Math.Abs(data[idx] - noDataValue) < 1e-10)
                    {
                        bitmap.SetPixel(x, y, SKColors.Transparent);
                        continue;
                    }
                    
                    byte gray = ApplyStretch(data[idx], stretchMin, stretchMax, settings.StretchType);
                    bitmap.SetPixel(x, y, new SKColor(gray, gray, gray));
                }
            }
        }

        /// <summary>
        /// 根据目标尺寸选择最佳的概览图级别
        /// </summary>
        /// <param name="band">波段对象</param>
        /// <param name="targetWidth">目标宽度</param>
        /// <param name="targetHeight">目标高度</param>
        /// <returns>最佳概览图索引，-1表示使用原始数据</returns>
        private int SelectBestOverviewLevel(Band band, int targetWidth, int targetHeight)
        {
            int overviewCount = band.GetOverviewCount();
            if (overviewCount == 0) return -1;

            int fullWidth = band.XSize;
            int fullHeight = band.YSize;
            
            // 如果目标尺寸接近或大于原始尺寸，使用原始数据
            if (targetWidth >= fullWidth * 0.8 && targetHeight >= fullHeight * 0.8)
                return -1;
            
            // 计算目标分辨率比例
            double targetRatio = Math.Max((double)targetWidth / fullWidth, (double)targetHeight / fullHeight);
            
            int bestOverview = -1;
            double bestRatioDiff = double.MaxValue;
            
            for (int i = 0; i < overviewCount; i++)
            {
                using var overview = band.GetOverview(i);
                double overviewRatio = (double)overview.XSize / fullWidth;
                
                // 选择比目标分辨率稍大或等于的概览图（确保质量）
                if (overviewRatio >= targetRatio)
                {
                    double diff = overviewRatio - targetRatio;
                    if (diff < bestRatioDiff)
                    {
                        bestRatioDiff = diff;
                        bestOverview = i;
                    }
                }
            }
            
            // 如果没有找到比目标大的概览图，选择最大的概览图
            if (bestOverview == -1)
            {
                double maxRatio = 0;
                for (int i = 0; i < overviewCount; i++)
                {
                    using var overview = band.GetOverview(i);
                    double overviewRatio = (double)overview.XSize / fullWidth;
                    if (overviewRatio > maxRatio)
                    {
                        maxRatio = overviewRatio;
                        bestOverview = i;
                    }
                }
            }
            
            return bestOverview;
        }

        /// <summary>
        /// 获取指定位置的像素值
        /// </summary>
        /// <param name="x">像素X坐标（原始图像坐标）</param>
        /// <param name="y">像素Y坐标（原始图像坐标）</param>
        /// <returns>各波段的像素值数组</returns>
        public double[]? GetPixelValues(int x, int y)
        {
            if (_dataset == null) return null;
            if (x < 0 || x >= _dataset.RasterXSize || y < 0 || y >= _dataset.RasterYSize)
                return null;

            int bandCount = _dataset.RasterCount;
            double[] values = new double[bandCount];

            for (int i = 1; i <= bandCount; i++)
            {
                var band = _dataset.GetRasterBand(i);
                double[] buffer = new double[1];
                band.ReadRaster(x, y, 1, 1, buffer, 1, 1, 0, 0);
                values[i - 1] = buffer[0];
            }

            return values;
        }

        /// <summary>
        /// 获取指定位置的像素值（原始值和拉伸后的显示值）
        /// </summary>
        /// <param name="x">像素X坐标（原始图像坐标）</param>
        /// <param name="y">像素Y坐标（原始图像坐标）</param>
        /// <param name="settings">显示设置</param>
        /// <returns>原始值数组和拉伸后的值数组</returns>
        public (double[] originalValues, byte[] stretchedValues)? GetPixelValuesWithStretch(int x, int y, DisplaySettings settings)
        {
            if (_dataset == null) return null;
            if (x < 0 || x >= _dataset.RasterXSize || y < 0 || y >= _dataset.RasterYSize)
                return null;

            try
            {
                // 根据渲染模式决定读取哪些波段
                int[] bandIndices;
                if (settings.RenderMode == RenderMode.RGB && _dataset.RasterCount >= 3)
                {
                    bandIndices = new[] { settings.RedBandIndex, settings.GreenBandIndex, settings.BlueBandIndex };
                }
                else
                {
                    bandIndices = new[] { settings.GrayBandIndex };
                }

                double[] originalValues = new double[bandIndices.Length];
                byte[] stretchedValues = new byte[bandIndices.Length];

                for (int i = 0; i < bandIndices.Length; i++)
                {
                    int bandIndex = Math.Clamp(bandIndices[i], 1, _dataset.RasterCount);
                    var band = _dataset.GetRasterBand(bandIndex);

                    // 读取当前像素值
                    double[] buffer = new double[1];
                    band.ReadRaster(x, y, 1, 1, buffer, 1, 1, 0, 0);
                    originalValues[i] = buffer[0];

                    // 计算该波段的统计信息（用于拉伸）
                    // 为了性能，使用波段的统计信息而不是遍历整个图像
                    double min, max, mean, stdDev;
                    band.GetStatistics(0, 1, out min, out max, out mean, out stdDev);

                    // 计算拉伸范围
                    var (stretchMin, stretchMax) = GetStretchRange(min, max, mean, stdDev, settings);

                    // 应用拉伸
                    stretchedValues[i] = ApplyStretch(originalValues[i], stretchMin, stretchMax, settings.StretchType);
                }

                return (originalValues, stretchedValues);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 渲染RGB预览（使用概览图优化大图像显示）
        /// </summary>
        private void RenderRGBPreviewWithOverview(SKBitmap bitmap, int width, int height, DisplaySettings settings)
        {
            var redBand = _dataset!.GetRasterBand(settings.RedBandIndex);
            var greenBand = _dataset.GetRasterBand(settings.GreenBandIndex);
            var blueBand = _dataset.GetRasterBand(settings.BlueBandIndex);

            // 获取NoData值
            double rNoData = 0, gNoData = 0, bNoData = 0;
            int rHasNoData = 0, gHasNoData = 0, bHasNoData = 0;
            redBand.GetNoDataValue(out rNoData, out rHasNoData);
            greenBand.GetNoDataValue(out gNoData, out gHasNoData);
            blueBand.GetNoDataValue(out bNoData, out bHasNoData);
            bool hasNoData = rHasNoData != 0 || gHasNoData != 0 || bHasNoData != 0;

            // 选择最佳概览图级别
            int overviewLevel = SelectBestOverviewLevel(redBand, width, height);
            
            Band rBandToRead, gBandToRead, bBandToRead;
            int srcWidth, srcHeight;
            bool useOverview = overviewLevel >= 0;
            
            if (useOverview)
            {
                rBandToRead = redBand.GetOverview(overviewLevel);
                gBandToRead = greenBand.GetOverview(overviewLevel);
                bBandToRead = blueBand.GetOverview(overviewLevel);
                srcWidth = rBandToRead.XSize;
                srcHeight = rBandToRead.YSize;
            }
            else
            {
                rBandToRead = redBand;
                gBandToRead = greenBand;
                bBandToRead = blueBand;
                srcWidth = _dataset.RasterXSize;
                srcHeight = _dataset.RasterYSize;
            }

            double[] redData = new double[width * height];
            double[] greenData = new double[width * height];
            double[] blueData = new double[width * height];

            // 从概览图或原图读取数据
            rBandToRead.ReadRaster(0, 0, srcWidth, srcHeight, redData, width, height, 0, 0);
            gBandToRead.ReadRaster(0, 0, srcWidth, srcHeight, greenData, width, height, 0, 0);
            bBandToRead.ReadRaster(0, 0, srcWidth, srcHeight, blueData, width, height, 0, 0);

            // 释放概览图对象
            if (useOverview)
            {
                rBandToRead.Dispose();
                gBandToRead.Dispose();
                bBandToRead.Dispose();
            }

            // 计算统计信息用于拉伸（排除NoData值）
            var (rMin, rMax, rMean, rStdDev) = GetStatisticsExcludeNoData(redData, rHasNoData != 0 ? rNoData : (double?)null);
            var (gMin, gMax, gMean, gStdDev) = GetStatisticsExcludeNoData(greenData, gHasNoData != 0 ? gNoData : (double?)null);
            var (bMin, bMax, bMean, bStdDev) = GetStatisticsExcludeNoData(blueData, bHasNoData != 0 ? bNoData : (double?)null);

            var (rStretchMin, rStretchMax) = GetStretchRange(rMin, rMax, rMean, rStdDev, settings);
            var (gStretchMin, gStretchMax) = GetStretchRange(gMin, gMax, gMean, gStdDev, settings);
            var (bStretchMin, bStretchMax) = GetStretchRange(bMin, bMax, bMean, bStdDev, settings);

            // 直方图均衡化需要特殊处理
            if (settings.StretchType == StretchType.Histogram)
            {
                byte[] rLut = ComputeHistogramLUT(redData, rMin, rMax);
                byte[] gLut = ComputeHistogramLUT(greenData, gMin, gMax);
                byte[] bLut = ComputeHistogramLUT(blueData, bMin, bMax);

                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int idx = y * width + x;
                        
                        // 检查NoData - 任一波段为NoData则显示透明
                        if (hasNoData && IsNoDataValue(redData[idx], rNoData, rHasNoData != 0, greenData[idx], gNoData, gHasNoData != 0, blueData[idx], bNoData, bHasNoData != 0))
                        {
                            bitmap.SetPixel(x, y, SKColors.Transparent);
                            continue;
                        }
                        
                        int rBin = (int)Math.Clamp((redData[idx] - rMin) / (rMax - rMin) * 255, 0, 255);
                        int gBin = (int)Math.Clamp((greenData[idx] - gMin) / (gMax - gMin) * 255, 0, 255);
                        int bBin = (int)Math.Clamp((blueData[idx] - bMin) / (bMax - bMin) * 255, 0, 255);
                        bitmap.SetPixel(x, y, new SKColor(rLut[rBin], gLut[gBin], bLut[bBin]));
                    }
                }
            }
            else
            {
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int idx = y * width + x;
                        
                        // 检查NoData - 任一波段为NoData则显示透明
                        if (hasNoData && IsNoDataValue(redData[idx], rNoData, rHasNoData != 0, greenData[idx], gNoData, gHasNoData != 0, blueData[idx], bNoData, bHasNoData != 0))
                        {
                            bitmap.SetPixel(x, y, SKColors.Transparent);
                            continue;
                        }
                        
                        byte r = ApplyStretch(redData[idx], rStretchMin, rStretchMax, settings.StretchType);
                        byte g = ApplyStretch(greenData[idx], gStretchMin, gStretchMax, settings.StretchType);
                        byte b = ApplyStretch(blueData[idx], bStretchMin, bStretchMax, settings.StretchType);
                        bitmap.SetPixel(x, y, new SKColor(r, g, b));
                    }
                }
            }
        }

        /// <summary>
        /// 检查RGB像素是否为NoData值
        /// </summary>
        private bool IsNoDataValue(double r, double rNoData, bool rHas, double g, double gNoData, bool gHas, double b, double bNoData, bool bHas)
        {
            if (rHas && Math.Abs(r - rNoData) < 1e-10) return true;
            if (gHas && Math.Abs(g - gNoData) < 1e-10) return true;
            if (bHas && Math.Abs(b - bNoData) < 1e-10) return true;
            return false;
        }

        /// <summary>
        /// 获取统计信息（排除NoData值）
        /// </summary>
        private (double min, double max, double mean, double stdDev) GetStatisticsExcludeNoData(double[] data, double? noDataValue)
        {
            double min = double.MaxValue;
            double max = double.MinValue;
            double sum = 0;
            int count = 0;

            foreach (var val in data)
            {
                if (double.IsNaN(val) || double.IsInfinity(val)) continue;
                if (noDataValue.HasValue && Math.Abs(val - noDataValue.Value) < 1e-10) continue;
                if (val < min) min = val;
                if (val > max) max = val;
                sum += val;
                count++;
            }

            double mean = count > 0 ? sum / count : 0;

            // 计算标准差
            double sumSquaredDiff = 0;
            foreach (var val in data)
            {
                if (double.IsNaN(val) || double.IsInfinity(val)) continue;
                if (noDataValue.HasValue && Math.Abs(val - noDataValue.Value) < 1e-10) continue;
                sumSquaredDiff += (val - mean) * (val - mean);
            }
            double stdDev = count > 1 ? Math.Sqrt(sumSquaredDiff / (count - 1)) : 0;

            return (min == double.MaxValue ? 0 : min, max == double.MinValue ? 0 : max, mean, stdDev);
        }

        /// <summary>
        /// 渲染RGB预览（保留原始函数）
        /// </summary>
        private void RenderRGBPreview(SKBitmap bitmap, int width, int height, DisplaySettings settings)
        {
            var redBand = _dataset!.GetRasterBand(settings.RedBandIndex);
            var greenBand = _dataset.GetRasterBand(settings.GreenBandIndex);
            var blueBand = _dataset.GetRasterBand(settings.BlueBandIndex);

            // 获取NoData值
            double rNoData = 0, gNoData = 0, bNoData = 0;
            int rHasNoData = 0, gHasNoData = 0, bHasNoData = 0;
            redBand.GetNoDataValue(out rNoData, out rHasNoData);
            greenBand.GetNoDataValue(out gNoData, out gHasNoData);
            blueBand.GetNoDataValue(out bNoData, out bHasNoData);
            bool hasNoData = rHasNoData != 0 || gHasNoData != 0 || bHasNoData != 0;

            double[] redData = new double[width * height];
            double[] greenData = new double[width * height];
            double[] blueData = new double[width * height];

            redBand.ReadRaster(0, 0, _dataset.RasterXSize, _dataset.RasterYSize, redData, width, height, 0, 0);
            greenBand.ReadRaster(0, 0, _dataset.RasterXSize, _dataset.RasterYSize, greenData, width, height, 0, 0);
            blueBand.ReadRaster(0, 0, _dataset.RasterXSize, _dataset.RasterYSize, blueData, width, height, 0, 0);

            // 计算统计信息用于拉伸（排除NoData值）
            var (rMin, rMax, rMean, rStdDev) = GetStatisticsExcludeNoData(redData, rHasNoData != 0 ? rNoData : (double?)null);
            var (gMin, gMax, gMean, gStdDev) = GetStatisticsExcludeNoData(greenData, gHasNoData != 0 ? gNoData : (double?)null);
            var (bMin, bMax, bMean, bStdDev) = GetStatisticsExcludeNoData(blueData, bHasNoData != 0 ? bNoData : (double?)null);

            var (rStretchMin, rStretchMax) = GetStretchRange(rMin, rMax, rMean, rStdDev, settings);
            var (gStretchMin, gStretchMax) = GetStretchRange(gMin, gMax, gMean, gStdDev, settings);
            var (bStretchMin, bStretchMax) = GetStretchRange(bMin, bMax, bMean, bStdDev, settings);

            // 直方图均衡化需要特殊处理
            if (settings.StretchType == StretchType.Histogram)
            {
                byte[] rLut = ComputeHistogramLUT(redData, rMin, rMax);
                byte[] gLut = ComputeHistogramLUT(greenData, gMin, gMax);
                byte[] bLut = ComputeHistogramLUT(blueData, bMin, bMax);

                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int idx = y * width + x;
                        
                        // 检查NoData
                        if (hasNoData && IsNoDataValue(redData[idx], rNoData, rHasNoData != 0, greenData[idx], gNoData, gHasNoData != 0, blueData[idx], bNoData, bHasNoData != 0))
                        {
                            bitmap.SetPixel(x, y, SKColors.Transparent);
                            continue;
                        }
                        
                        int rBin = (int)Math.Clamp((redData[idx] - rMin) / (rMax - rMin) * 255, 0, 255);
                        int gBin = (int)Math.Clamp((greenData[idx] - gMin) / (gMax - gMin) * 255, 0, 255);
                        int bBin = (int)Math.Clamp((blueData[idx] - bMin) / (bMax - bMin) * 255, 0, 255);
                        bitmap.SetPixel(x, y, new SKColor(rLut[rBin], gLut[gBin], bLut[bBin]));
                    }
                }
            }
            else
            {
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int idx = y * width + x;
                        
                        // 检查NoData
                        if (hasNoData && IsNoDataValue(redData[idx], rNoData, rHasNoData != 0, greenData[idx], gNoData, gHasNoData != 0, blueData[idx], bNoData, bHasNoData != 0))
                        {
                            bitmap.SetPixel(x, y, SKColors.Transparent);
                            continue;
                        }
                        
                        byte r = ApplyStretch(redData[idx], rStretchMin, rStretchMax, settings.StretchType);
                        byte g = ApplyStretch(greenData[idx], gStretchMin, gStretchMax, settings.StretchType);
                        byte b = ApplyStretch(blueData[idx], bStretchMin, bStretchMax, settings.StretchType);
                        bitmap.SetPixel(x, y, new SKColor(r, g, b));
                    }
                }
            }
        }

        /// <summary>
        /// 渲染灰度预览（使用概览图优化大图像显示）
        /// </summary>
        private void RenderGrayscalePreviewWithOverview(SKBitmap bitmap, int width, int height, DisplaySettings settings)
        {
            var band = _dataset!.GetRasterBand(settings.GrayBandIndex);
            
            // 获取NoData值
            double noDataValue = 0;
            int hasNoData = 0;
            band.GetNoDataValue(out noDataValue, out hasNoData);
            
            // 选择最佳概览图级别
            int overviewLevel = SelectBestOverviewLevel(band, width, height);
            
            Band bandToRead;
            int srcWidth, srcHeight;
            bool useOverview = overviewLevel >= 0;
            
            if (useOverview)
            {
                bandToRead = band.GetOverview(overviewLevel);
                srcWidth = bandToRead.XSize;
                srcHeight = bandToRead.YSize;
            }
            else
            {
                bandToRead = band;
                srcWidth = _dataset.RasterXSize;
                srcHeight = _dataset.RasterYSize;
            }

            double[] data = new double[width * height];
            bandToRead.ReadRaster(0, 0, srcWidth, srcHeight, data, width, height, 0, 0);

            // 释放概览图对象
            if (useOverview)
            {
                bandToRead.Dispose();
            }

            var (min, max, mean, stdDev) = GetStatisticsExcludeNoData(data, hasNoData != 0 ? noDataValue : (double?)null);
            var (stretchMin, stretchMax) = GetStretchRange(min, max, mean, stdDev, settings);

            // 直方图均衡化需要特殊处理
            if (settings.StretchType == StretchType.Histogram)
            {
                byte[] lut = ComputeHistogramLUT(data, min, max);
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int idx = y * width + x;
                        
                        // 检查NoData
                        if (hasNoData != 0 && Math.Abs(data[idx] - noDataValue) < 1e-10)
                        {
                            bitmap.SetPixel(x, y, SKColors.Transparent);
                            continue;
                        }
                        
                        int bin = (int)Math.Clamp((data[idx] - min) / (max - min) * 255, 0, 255);
                        byte gray = lut[bin];
                        bitmap.SetPixel(x, y, new SKColor(gray, gray, gray));
                    }
                }
            }
            else
            {
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int idx = y * width + x;
                        
                        // 检查NoData
                        if (hasNoData != 0 && Math.Abs(data[idx] - noDataValue) < 1e-10)
                        {
                            bitmap.SetPixel(x, y, SKColors.Transparent);
                            continue;
                        }
                        
                        byte gray = ApplyStretch(data[idx], stretchMin, stretchMax, settings.StretchType);
                        bitmap.SetPixel(x, y, new SKColor(gray, gray, gray));
                    }
                }
            }
        }

        /// <summary>
        /// 渲染灰度预览（保留原始函数）
        /// </summary>
        private void RenderGrayscalePreview(SKBitmap bitmap, int width, int height, DisplaySettings settings)
        {
            var band = _dataset!.GetRasterBand(settings.GrayBandIndex);
            
            // 获取NoData值
            double noDataValue = 0;
            int hasNoData = 0;
            band.GetNoDataValue(out noDataValue, out hasNoData);
            
            double[] data = new double[width * height];
            band.ReadRaster(0, 0, _dataset.RasterXSize, _dataset.RasterYSize, data, width, height, 0, 0);

            var (min, max, mean, stdDev) = GetStatisticsExcludeNoData(data, hasNoData != 0 ? noDataValue : (double?)null);
            var (stretchMin, stretchMax) = GetStretchRange(min, max, mean, stdDev, settings);

            // 直方图均衡化需要特殊处理
            if (settings.StretchType == StretchType.Histogram)
            {
                byte[] lut = ComputeHistogramLUT(data, min, max);
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int idx = y * width + x;
                        
                        // 检查NoData
                        if (hasNoData != 0 && Math.Abs(data[idx] - noDataValue) < 1e-10)
                        {
                            bitmap.SetPixel(x, y, SKColors.Transparent);
                            continue;
                        }
                        
                        int bin = (int)Math.Clamp((data[idx] - min) / (max - min) * 255, 0, 255);
                        byte gray = lut[bin];
                        bitmap.SetPixel(x, y, new SKColor(gray, gray, gray));
                    }
                }
            }
            else
            {
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int idx = y * width + x;
                        
                        // 检查NoData
                        if (hasNoData != 0 && Math.Abs(data[idx] - noDataValue) < 1e-10)
                        {
                            bitmap.SetPixel(x, y, SKColors.Transparent);
                            continue;
                        }
                        
                        byte gray = ApplyStretch(data[idx], stretchMin, stretchMax, settings.StretchType);
                        bitmap.SetPixel(x, y, new SKColor(gray, gray, gray));
                    }
                }
            }
        }

        /// <summary>
        /// 获取统计信息（最小值、最大值、均值、标准差）
        /// </summary>
        private (double min, double max, double mean, double stdDev) GetStatistics(double[] data)
        {
            double min = double.MaxValue;
            double max = double.MinValue;
            double sum = 0;
            int count = 0;

            foreach (var val in data)
            {
                if (double.IsNaN(val) || double.IsInfinity(val)) continue;
                if (val < min) min = val;
                if (val > max) max = val;
                sum += val;
                count++;
            }

            double mean = count > 0 ? sum / count : 0;

            // 计算标准差
            double sumSquaredDiff = 0;
            foreach (var val in data)
            {
                if (double.IsNaN(val) || double.IsInfinity(val)) continue;
                sumSquaredDiff += (val - mean) * (val - mean);
            }
            double stdDev = count > 1 ? Math.Sqrt(sumSquaredDiff / (count - 1)) : 0;

            return (min, max, mean, stdDev);
        }

        /// <summary>
        /// 获取拉伸范围
        /// </summary>
        private (double min, double max) GetStretchRange(double min, double max, double mean, double stdDev, DisplaySettings settings)
        {
            return settings.StretchType switch
            {
                StretchType.None => (0, 255),
                StretchType.MinMax => (min, max),
                StretchType.Linear => (min, max),
                StretchType.Percent =>
                    (min + (max - min) * settings.StretchParameter / 100,
                     max - (max - min) * settings.StretchParameter / 100),
                StretchType.StandardDeviation =>
                    (mean - settings.StretchParameter * stdDev,
                     mean + settings.StretchParameter * stdDev),
                StretchType.Logarithmic => (min, max),
                StretchType.SquareRoot => (min, max),
                StretchType.Sigmoid => (min, max),
                _ => (min, max)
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
        /// 计算直方图均衡化查找表
        /// </summary>
        private byte[] ComputeHistogramLUT(double[] data, double min, double max)
        {
            int[] histogram = new int[256];
            int totalPixels = 0;

            foreach (var value in data)
            {
                if (double.IsNaN(value) || double.IsInfinity(value)) continue;
                int bin = (int)Math.Clamp((value - min) / (max - min) * 255, 0, 255);
                histogram[bin]++;
                totalPixels++;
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

            return lut;
        }

        /// <summary>
        /// 值拉伸到0-255（简单线性）
        /// </summary>
        private byte StretchValue(double value, double min, double max)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return 0;
            if (Math.Abs(max - min) < 1e-10) return 128;

            double normalized = (value - min) / (max - min);
            return (byte)Math.Clamp(normalized * 255, 0, 255);
        }

        /// <summary>
        /// 解析坐标系
        /// </summary>
        private CoordinateSystem ParseCoordinateSystem(string wkt)
        {
            var crs = new CoordinateSystem { WKT = wkt };

            try
            {
                using var srs = new OSGeo.OSR.SpatialReference(wkt);

                // 获取EPSG代码
                string? code = srs.GetAuthorityCode(null);
                if (!string.IsNullOrEmpty(code) && int.TryParse(code, out int epsg))
                {
                    crs.EPSG = epsg;
                }

                // 获取名称
                crs.Name = srs.GetName() ?? "";

                // 判断类型
                crs.Type = srs.IsProjected() == 1
                    ? CoordinateSystemType.Projected
                    : (srs.IsGeographic() == 1 ? CoordinateSystemType.Geographic : CoordinateSystemType.Unknown);

                // 获取投影名称
                if (crs.IsProjected)
                {
                    crs.ProjectionName = srs.GetAttrValue("PROJECTION", 0);
                }

                // 获取基准面
                crs.DatumName = srs.GetAttrValue("DATUM", 0);
                crs.SpheroidName = srs.GetAttrValue("SPHEROID", 0);

                // 获取单位 - 使用兼容的方式
                try
                {
                    // 尝试无参数版本
                    crs.UnitToMeter = srs.GetLinearUnits();
                }
                catch
                {
                    crs.UnitToMeter = 1.0;
                }

                // 从WKT属性获取单位名称
                crs.UnitName = srs.GetAttrValue("UNIT", 0) ?? "metre";
            }
            catch
            {
                // 解析失败时保持基本信息
            }

            return crs;
        }

        /// <summary>
        /// 转换数据类型
        /// </summary>
        private PixelDataType ConvertDataType(DataType gdalType)
        {
            return gdalType switch
            {
                DataType.GDT_Byte => PixelDataType.Byte,
                DataType.GDT_Int16 => PixelDataType.Int16,
                DataType.GDT_UInt16 => PixelDataType.UInt16,
                DataType.GDT_Int32 => PixelDataType.Int32,
                DataType.GDT_UInt32 => PixelDataType.UInt32,
                DataType.GDT_Float32 => PixelDataType.Float32,
                DataType.GDT_Float64 => PixelDataType.Float64,
                _ => PixelDataType.Float32
            };
        }

        /// <summary>
        /// 转换颜色解释
        /// </summary>
        private ColorInterpretation ConvertColorInterpretation(OSGeo.GDAL.ColorInterp ci)
        {
            return ci switch
            {
                OSGeo.GDAL.ColorInterp.GCI_GrayIndex => ColorInterpretation.GrayIndex,
                OSGeo.GDAL.ColorInterp.GCI_PaletteIndex => ColorInterpretation.PaletteIndex,
                OSGeo.GDAL.ColorInterp.GCI_RedBand => ColorInterpretation.RedBand,
                OSGeo.GDAL.ColorInterp.GCI_GreenBand => ColorInterpretation.GreenBand,
                OSGeo.GDAL.ColorInterp.GCI_BlueBand => ColorInterpretation.BlueBand,
                OSGeo.GDAL.ColorInterp.GCI_AlphaBand => ColorInterpretation.AlphaBand,
                _ => ColorInterpretation.Undefined
            };
        }

        /// <summary>
        /// 设置默认显示设置
        /// </summary>
        private void SetupDefaultDisplaySettings(RasterImage rasterImage)
        {
            if (rasterImage.BandCount >= 3)
            {
                rasterImage.DisplaySettings.RenderMode = RenderMode.RGB;
                rasterImage.DisplaySettings.RedBandIndex = 1;
                rasterImage.DisplaySettings.GreenBandIndex = 2;
                rasterImage.DisplaySettings.BlueBandIndex = 3;
            }
            else
            {
                rasterImage.DisplaySettings.RenderMode = RenderMode.Grayscale;
                rasterImage.DisplaySettings.GrayBandIndex = 1;
            }
        }

        /// <summary>
        /// 裁剪栅格图像
        /// </summary>
        /// <param name="outputPath">输出文件路径</param>
        /// <param name="startX">起始X坐标（像素）</param>
        /// <param name="startY">起始Y坐标（像素）</param>
        /// <param name="width">宽度（像素）</param>
        /// <param name="height">高度（像素）</param>
        public void ClipRaster(string outputPath, int startX, int startY, int width, int height)
        {
            if (_dataset == null)
                throw new InvalidOperationException("No dataset is open");

            // 验证参数
            if (startX < 0 || startY < 0 || width <= 0 || height <= 0)
                throw new ArgumentException("Invalid clip parameters");

            if (startX + width > _dataset.RasterXSize || startY + height > _dataset.RasterYSize)
                throw new ArgumentException("Clip region exceeds image bounds");

            // 获取驱动
            var driver = Gdal.GetDriverByName("GTiff");
            if (driver == null)
                throw new Exception("GTiff driver not available");

            // 创建输出数据集
            int bandCount = _dataset.RasterCount;
            var dataType = _dataset.GetRasterBand(1).DataType;

            string[] options = new string[]
            {
                "TILED=YES",
                "COMPRESS=LZW",
                "BIGTIFF=IF_SAFER"
            };

            using var outDataset = driver.Create(outputPath, width, height, bandCount, dataType, options);

            // 计算新的地理变换参数
            double[] geoTransform = new double[6];
            _dataset.GetGeoTransform(geoTransform);

            // 计算裁剪区域左上角的地理坐标
            double newOriginX = geoTransform[0] + startX * geoTransform[1] + startY * geoTransform[2];
            double newOriginY = geoTransform[3] + startX * geoTransform[4] + startY * geoTransform[5];

            double[] newGeoTransform = new double[]
            {
                newOriginX,
                geoTransform[1],
                geoTransform[2],
                newOriginY,
                geoTransform[4],
                geoTransform[5]
            };

            outDataset.SetGeoTransform(newGeoTransform);

            // 复制投影信息
            var projection = _dataset.GetProjection();
            if (!string.IsNullOrEmpty(projection))
            {
                outDataset.SetProjection(projection);
            }

            // 复制各波段数据
            for (int b = 1; b <= bandCount; b++)
            {
                var srcBand = _dataset.GetRasterBand(b);
                var dstBand = outDataset.GetRasterBand(b);

                // 读取源数据
                double[] buffer = new double[width * height];
                srcBand.ReadRaster(startX, startY, width, height, buffer, width, height, 0, 0);

                // 写入目标数据
                dstBand.WriteRaster(0, 0, width, height, buffer, width, height, 0, 0);

                // 复制NoData值
                double noDataValue;
                int hasNoData;
                srcBand.GetNoDataValue(out noDataValue, out hasNoData);
                if (hasNoData != 0)
                {
                    dstBand.SetNoDataValue(noDataValue);
                }

                // 复制颜色解释
                dstBand.SetColorInterpretation(srcBand.GetColorInterpretation());
            }

            // 刷新并关闭
            outDataset.FlushCache();
        }

        /// <summary>
        /// 关闭当前文件
        /// </summary>
        public void Close()
        {
            lock (_lock)
            {
                _dataset?.Dispose();
                _dataset = null;
                FilePath = null;
            }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                if (disposing)
                {
                    Close();
                }
                _disposed = true;
            }
        }

        ~RasterReader()
        {
            Dispose(false);
        }
    }
}