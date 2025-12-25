using System;
using System.Collections.Generic;
using RSImageProcessor.DataStructures;

namespace RSImageProcessor.Models
{
    /// <summary>
    /// 压缩类型
    /// </summary>
    public enum CompressionType
    {
        None,
        LZW,
        Deflate,
        JPEG,
        PackBits,
        Other
    }

    /// <summary>
    /// 栅格元数据 - 包含栅格图像的完整属性信息
    /// </summary>
    public class RasterMetadata
    {
        /// <summary>
        /// 文件路径
        /// </summary>
        public string FilePath { get; set; } = string.Empty;

        /// <summary>
        /// 文件名
        /// </summary>
        public string FileName => System.IO.Path.GetFileName(FilePath);

        /// <summary>
        /// 文件大小（字节）
        /// </summary>
        public long FileSize { get; set; }

        /// <summary>
        /// 驱动程序名称（如GTiff）
        /// </summary>
        public string DriverName { get; set; } = string.Empty;

        /// <summary>
        /// 驱动程序描述
        /// </summary>
        public string DriverDescription { get; set; } = string.Empty;

        /// <summary>
        /// 宽度（像素）
        /// </summary>
        public int Width { get; set; }

        /// <summary>
        /// 高度（像素）
        /// </summary>
        public int Height { get; set; }

        /// <summary>
        /// 波段数量
        /// </summary>
        public int BandCount { get; set; }

        /// <summary>
        /// 地理变换参数
        /// </summary>
        public GeoTransform Transform { get; set; } = new();

        /// <summary>
        /// 坐标系
        /// </summary>
        public CoordinateSystem CoordinateSystem { get; set; } = new();

        /// <summary>
        /// 波段信息列表
        /// </summary>
        public List<BandInfo> Bands { get; set; } = new();

        /// <summary>
        /// 边界框
        /// </summary>
        public BoundingBox Bounds { get; set; }

        /// <summary>
        /// 压缩类型
        /// </summary>
        public CompressionType Compression { get; set; } = CompressionType.None;

        /// <summary>
        /// 是否分块存储
        /// </summary>
        public bool IsTiled { get; set; }

        /// <summary>
        /// 块宽度
        /// </summary>
        public int TileWidth { get; set; }

        /// <summary>
        /// 块高度
        /// </summary>
        public int TileHeight { get; set; }

        /// <summary>
        /// 概览级别数量
        /// </summary>
        public int OverviewCount { get; set; }

        /// <summary>
        /// 元数据字典
        /// </summary>
        public Dictionary<string, string> MetadataItems { get; set; } = new();

        /// <summary>
        /// 创建时间
        /// </summary>
        public DateTime? CreationTime { get; set; }

        /// <summary>
        /// 最后修改时间
        /// </summary>
        public DateTime? ModificationTime { get; set; }

        /// <summary>
        /// X方向分辨率
        /// </summary>
        public double ResolutionX => Transform.ResolutionX;

        /// <summary>
        /// Y方向分辨率
        /// </summary>
        public double ResolutionY => Transform.ResolutionY;

        /// <summary>
        /// 像素总数
        /// </summary>
        public long PixelCount => (long)Width * Height;

        /// <summary>
        /// 估算内存大小（字节）
        /// </summary>
        public long EstimatedMemorySize
        {
            get
            {
                if (Bands.Count == 0)
                    return PixelCount * BandCount * 4; // 默认假设float32

                long size = 0;
                foreach (var band in Bands)
                {
                    size += PixelCount * PixelBuffer.GetBytesPerPixel(band.DataType);
                }
                return size;
            }
        }

        /// <summary>
        /// 文件大小（人类可读格式）
        /// </summary>
        public string FileSizeDisplay
        {
            get
            {
                if (FileSize < 1024)
                    return $"{FileSize} B";
                if (FileSize < 1024 * 1024)
                    return $"{FileSize / 1024.0:F2} KB";
                if (FileSize < 1024 * 1024 * 1024)
                    return $"{FileSize / (1024.0 * 1024.0):F2} MB";
                return $"{FileSize / (1024.0 * 1024.0 * 1024.0):F2} GB";
            }
        }

        /// <summary>
        /// 尺寸显示
        /// </summary>
        public string DimensionDisplay => $"{Width} x {Height} x {BandCount}";

        /// <summary>
        /// 分辨率显示
        /// </summary>
        public string ResolutionDisplay
        {
            get
            {
                if (CoordinateSystem.IsGeographic)
                    return $"{ResolutionX:F6}° x {ResolutionY:F6}°";
                return $"{ResolutionX:F2}m x {ResolutionY:F2}m";
            }
        }

        /// <summary>
        /// 计算边界框
        /// </summary>
        public void CalculateBounds()
        {
            var (minX, maxY) = Transform.PixelToGeo(0, 0);
            var (maxX, minY) = Transform.PixelToGeo(Width, Height);
            
            // 确保min < max
            if (minX > maxX) (minX, maxX) = (maxX, minX);
            if (minY > maxY) (minY, maxY) = (maxY, minY);
            
            Bounds = new BoundingBox(minX, minY, maxX, maxY);
        }

        /// <summary>
        /// 获取指定位置的地理坐标
        /// </summary>
        public (double x, double y) GetGeoCoordinate(int pixelX, int pixelY)
        {
            return Transform.PixelCenterToGeo(pixelX, pixelY);
        }

        /// <summary>
        /// 获取指定地理坐标的像素位置
        /// </summary>
        public (int x, int y) GetPixelCoordinate(double geoX, double geoY)
        {
            return Transform.GeoToPixelInt(geoX, geoY);
        }

        /// <summary>
        /// 检查像素坐标是否有效
        /// </summary>
        public bool IsValidPixel(int x, int y)
        {
            return x >= 0 && x < Width && y >= 0 && y < Height;
        }

        /// <summary>
        /// 检查地理坐标是否在范围内
        /// </summary>
        public bool ContainsGeoPoint(double geoX, double geoY)
        {
            return Bounds.Contains(geoX, geoY);
        }

        /// <summary>
        /// 克隆元数据
        /// </summary>
        public RasterMetadata Clone()
        {
            var clone = new RasterMetadata
            {
                FilePath = FilePath,
                FileSize = FileSize,
                DriverName = DriverName,
                DriverDescription = DriverDescription,
                Width = Width,
                Height = Height,
                BandCount = BandCount,
                Transform = Transform.Clone(),
                CoordinateSystem = new CoordinateSystem
                {
                    WKT = CoordinateSystem.WKT,
                    EPSG = CoordinateSystem.EPSG,
                    Name = CoordinateSystem.Name,
                    Type = CoordinateSystem.Type
                },
                Bounds = Bounds,
                Compression = Compression,
                IsTiled = IsTiled,
                TileWidth = TileWidth,
                TileHeight = TileHeight,
                OverviewCount = OverviewCount,
                CreationTime = CreationTime,
                ModificationTime = ModificationTime
            };

            foreach (var band in Bands)
            {
                clone.Bands.Add(band.Clone());
            }

            foreach (var item in MetadataItems)
            {
                clone.MetadataItems[item.Key] = item.Value;
            }

            return clone;
        }

        public override string ToString()
        {
            return $"Raster[{FileName}, {DimensionDisplay}, {CoordinateSystem}]";
        }
    }
}
