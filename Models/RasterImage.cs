using System;
using System.Collections.Generic;
using RSImageProcessor.DataStructures;
using SkiaSharp;

namespace RSImageProcessor.Models
{
    /// <summary>
    /// 渲染模式
    /// </summary>
    public enum RenderMode
    {
        Grayscale,      // 灰度显示
        RGB,            // RGB彩色显示
        RGBA,           // RGBA显示
        Pseudocolor,    // 伪彩色显示
        Classification  // 分类显示
    }

    /// <summary>
    /// 拉伸方式
    /// </summary>
    public enum StretchType
    {
        None,               // 无拉伸
        MinMax,             // 最小最大值拉伸
        Percent,            // 百分比截断拉伸
        StandardDeviation,  // 标准差拉伸
        Histogram,          // 直方图均衡化
        Linear,             // 线性拉伸（自定义范围）
        Logarithmic,        // 对数拉伸
        SquareRoot,         // 平方根拉伸
        Sigmoid             // S型曲线拉伸
    }

    /// <summary>
    /// 显示设置
    /// </summary>
    public class DisplaySettings
    {
        /// <summary>
        /// 渲染模式
        /// </summary>
        public RenderMode RenderMode { get; set; } = RenderMode.Grayscale;

        /// <summary>
        /// 红色波段索引（从1开始）
        /// </summary>
        public int RedBandIndex { get; set; } = 1;

        /// <summary>
        /// 绿色波段索引
        /// </summary>
        public int GreenBandIndex { get; set; } = 2;

        /// <summary>
        /// 蓝色波段索引
        /// </summary>
        public int BlueBandIndex { get; set; } = 3;

        /// <summary>
        /// 灰度波段索引
        /// </summary>
        public int GrayBandIndex { get; set; } = 1;

        /// <summary>
        /// 拉伸方式
        /// </summary>
        public StretchType StretchType { get; set; } = StretchType.MinMax;

        /// <summary>
        /// 拉伸参数（如百分比截断的百分比值）
        /// </summary>
        public double StretchParameter { get; set; } = 2.0;

        /// <summary>
        /// 透明度 (0-1)
        /// </summary>
        public float Opacity { get; set; } = 1.0f;

        /// <summary>
        /// 亮度调整 (-100 到 100)
        /// </summary>
        public int Brightness { get; set; } = 0;

        /// <summary>
        /// 对比度调整 (-100 到 100)
        /// </summary>
        public int Contrast { get; set; } = 0;

        /// <summary>
        /// 是否显示NoData区域为透明
        /// </summary>
        public bool TransparentNoData { get; set; } = true;

        /// <summary>
        /// 色带名称（伪彩色显示）
        /// </summary>
        public string ColorRampName { get; set; } = "Viridis";

        /// <summary>
        /// 克隆设置
        /// </summary>
        public DisplaySettings Clone()
        {
            return new DisplaySettings
            {
                RenderMode = RenderMode,
                RedBandIndex = RedBandIndex,
                GreenBandIndex = GreenBandIndex,
                BlueBandIndex = BlueBandIndex,
                GrayBandIndex = GrayBandIndex,
                StretchType = StretchType,
                StretchParameter = StretchParameter,
                Opacity = Opacity,
                Brightness = Brightness,
                Contrast = Contrast,
                TransparentNoData = TransparentNoData,
                ColorRampName = ColorRampName
            };
        }
    }

    /// <summary>
    /// 栅格图像 - 完整的遥感图像数据模型
    /// </summary>
    public class RasterImage : IDisposable
    {
        private bool _disposed;
        private readonly object _lock = new();

        /// <summary>
        /// 唯一标识符
        /// </summary>
        public Guid Id { get; } = Guid.NewGuid();

        /// <summary>
        /// 文件路径
        /// </summary>
        public string FilePath { get; set; } = string.Empty;

        /// <summary>
        /// 元数据
        /// </summary>
        public RasterMetadata Metadata { get; set; } = new();

        /// <summary>
        /// 显示设置
        /// </summary>
        public DisplaySettings DisplaySettings { get; set; } = new();

        /// <summary>
        /// 瓦片缓存
        /// </summary>
        public RasterTileCache? TileCache { get; private set; }

        /// <summary>
        /// 当前缩放级别
        /// </summary>
        public int CurrentZoomLevel { get; set; } = 0;

        /// <summary>
        /// 预览图像
        /// </summary>
        public SKBitmap? PreviewImage { get; set; }

        /// <summary>
        /// 预览图像与原始图像的缩放比例
        /// </summary>
        public double PreviewScale { get; set; } = 1.0;

        /// <summary>
        /// 是否已加载
        /// </summary>
        public bool IsLoaded { get; set; }

        /// <summary>
        /// 是否可见
        /// </summary>
        public bool IsVisible { get; set; } = true;

        /// <summary>
        /// 图层名称
        /// </summary>
        public string LayerName { get; set; } = string.Empty;

        /// <summary>
        /// 图层顺序
        /// </summary>
        public int ZOrder { get; set; }

        /// <summary>
        /// 加载时间
        /// </summary>
        public DateTime LoadTime { get; set; }

        /// <summary>
        /// 宽度
        /// </summary>
        public int Width => Metadata.Width;

        /// <summary>
        /// 高度
        /// </summary>
        public int Height => Metadata.Height;

        /// <summary>
        /// 波段数
        /// </summary>
        public int BandCount => Metadata.BandCount;

        /// <summary>
        /// 边界
        /// </summary>
        public BoundingBox Bounds => Metadata.Bounds;

        /// <summary>
        /// 坐标系
        /// </summary>
        public CoordinateSystem CRS => Metadata.CoordinateSystem;

        /// <summary>
        /// 文件名
        /// </summary>
        public string FileName => Metadata.FileName;

        /// <summary>
        /// 初始化瓦片缓存
        /// </summary>
        public void InitializeTileCache(int maxMemoryMB = 256)
        {
            TileCache?.Dispose();
            TileCache = new RasterTileCache(maxMemoryMB);
        }

        /// <summary>
        /// 获取最佳概览级别
        /// </summary>
        /// <param name="viewportWidth">视口宽度</param>
        /// <param name="viewportHeight">视口高度</param>
        /// <param name="viewBounds">视口地理范围</param>
        /// <returns>概览级别（0为原始分辨率）</returns>
        public int GetBestOverviewLevel(int viewportWidth, int viewportHeight, BoundingBox viewBounds)
        {
            if (Metadata.OverviewCount == 0)
                return 0;

            // 计算视口范围在图像中的像素范围
            var (px1, py1) = Metadata.Transform.GeoToPixel(viewBounds.MinX, viewBounds.MaxY);
            var (px2, py2) = Metadata.Transform.GeoToPixel(viewBounds.MaxX, viewBounds.MinY);

            double imagePixelWidth = Math.Abs(px2 - px1);
            double imagePixelHeight = Math.Abs(py2 - py1);

            // 计算需要的降采样率
            double scaleX = imagePixelWidth / viewportWidth;
            double scaleY = imagePixelHeight / viewportHeight;
            double scale = Math.Max(scaleX, scaleY);

            // 选择合适的概览级别
            int level = 0;
            int ovLevel = 1;
            while (level < Metadata.OverviewCount && ovLevel * 2 <= scale)
            {
                ovLevel *= 2;
                level++;
            }

            return level;
        }

        /// <summary>
        /// 获取指定位置的像素值
        /// </summary>
        public double[]? GetPixelValues(int x, int y)
        {
            if (!Metadata.IsValidPixel(x, y))
                return null;

            // 这里需要通过GDAL读取，返回null表示需要通过RasterReader获取
            return null;
        }

        /// <summary>
        /// 判断两个栅格是否有重叠区域
        /// </summary>
        public bool Overlaps(RasterImage other)
        {
            return Bounds.Intersects(other.Bounds);
        }

        /// <summary>
        /// 获取与另一个栅格的重叠区域
        /// </summary>
        public BoundingBox? GetOverlapRegion(RasterImage other)
        {
            if (!Overlaps(other))
                return null;
            return Bounds.Intersection(other.Bounds);
        }

        /// <summary>
        /// 设置RGB波段组合
        /// </summary>
        public void SetRGBBands(int red, int green, int blue)
        {
            DisplaySettings.RenderMode = RenderMode.RGB;
            DisplaySettings.RedBandIndex = red;
            DisplaySettings.GreenBandIndex = green;
            DisplaySettings.BlueBandIndex = blue;
        }

        /// <summary>
        /// 设置灰度显示
        /// </summary>
        public void SetGrayscale(int bandIndex)
        {
            DisplaySettings.RenderMode = RenderMode.Grayscale;
            DisplaySettings.GrayBandIndex = bandIndex;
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
                    lock (_lock)
                    {
                        TileCache?.Dispose();
                        TileCache = null;
                        PreviewImage?.Dispose();
                        PreviewImage = null;
                    }
                }
                _disposed = true;
            }
        }

        ~RasterImage()
        {
            Dispose(false);
        }

        public override string ToString()
        {
            return $"RasterImage[{FileName}, {Width}x{Height}x{BandCount}]";
        }
    }
}