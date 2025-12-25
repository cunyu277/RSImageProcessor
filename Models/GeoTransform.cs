using System;

namespace RSImageProcessor.Models
{
    /// <summary>
    /// 地理变换参数 - 用于栅格坐标与地理坐标的转换
    /// 遵循GDAL的GeoTransform约定
    /// </summary>
    public class GeoTransform
    {
        /// <summary>
        /// 左上角X坐标（西边界）
        /// </summary>
        public double OriginX { get; set; }

        /// <summary>
        /// 像素宽度（X方向分辨率）
        /// </summary>
        public double PixelWidth { get; set; }

        /// <summary>
        /// 行旋转（通常为0）
        /// </summary>
        public double RowRotation { get; set; }

        /// <summary>
        /// 左上角Y坐标（北边界）
        /// </summary>
        public double OriginY { get; set; }

        /// <summary>
        /// 列旋转（通常为0）
        /// </summary>
        public double ColumnRotation { get; set; }

        /// <summary>
        /// 像素高度（Y方向分辨率，通常为负值）
        /// </summary>
        public double PixelHeight { get; set; }

        /// <summary>
        /// 是否为北向上（标准方向）
        /// </summary>
        public bool IsNorthUp => RowRotation == 0 && ColumnRotation == 0 && PixelHeight < 0;

        /// <summary>
        /// X方向分辨率（绝对值）
        /// </summary>
        public double ResolutionX => Math.Abs(PixelWidth);

        /// <summary>
        /// Y方向分辨率（绝对值）
        /// </summary>
        public double ResolutionY => Math.Abs(PixelHeight);

        public GeoTransform()
        {
            OriginX = 0;
            PixelWidth = 1;
            RowRotation = 0;
            OriginY = 0;
            ColumnRotation = 0;
            PixelHeight = -1;
        }

        public GeoTransform(double originX, double pixelWidth, double rowRotation,
                           double originY, double columnRotation, double pixelHeight)
        {
            OriginX = originX;
            PixelWidth = pixelWidth;
            RowRotation = rowRotation;
            OriginY = originY;
            ColumnRotation = columnRotation;
            PixelHeight = pixelHeight;
        }

        /// <summary>
        /// 从GDAL数组创建
        /// </summary>
        public static GeoTransform FromArray(double[] gdalTransform)
        {
            if (gdalTransform == null || gdalTransform.Length != 6)
                throw new ArgumentException("GeoTransform array must have 6 elements");

            return new GeoTransform(
                gdalTransform[0],
                gdalTransform[1],
                gdalTransform[2],
                gdalTransform[3],
                gdalTransform[4],
                gdalTransform[5]
            );
        }

        /// <summary>
        /// 转换为GDAL数组
        /// </summary>
        public double[] ToArray()
        {
            return [OriginX, PixelWidth, RowRotation, OriginY, ColumnRotation, PixelHeight];
        }

        /// <summary>
        /// 像素坐标转地理坐标
        /// </summary>
        /// <param name="pixelX">像素X坐标（列）</param>
        /// <param name="pixelY">像素Y坐标（行）</param>
        /// <returns>地理坐标 (X, Y)</returns>
        public (double geoX, double geoY) PixelToGeo(double pixelX, double pixelY)
        {
            double geoX = OriginX + pixelX * PixelWidth + pixelY * RowRotation;
            double geoY = OriginY + pixelX * ColumnRotation + pixelY * PixelHeight;
            return (geoX, geoY);
        }

        /// <summary>
        /// 像素坐标转地理坐标（返回中心点）
        /// </summary>
        public (double geoX, double geoY) PixelCenterToGeo(int pixelX, int pixelY)
        {
            return PixelToGeo(pixelX + 0.5, pixelY + 0.5);
        }

        /// <summary>
        /// 地理坐标转像素坐标
        /// </summary>
        /// <param name="geoX">地理X坐标</param>
        /// <param name="geoY">地理Y坐标</param>
        /// <returns>像素坐标 (X, Y)</returns>
        public (double pixelX, double pixelY) GeoToPixel(double geoX, double geoY)
        {
            // 求解逆变换
            double det = PixelWidth * PixelHeight - RowRotation * ColumnRotation;
            if (Math.Abs(det) < 1e-10)
                throw new InvalidOperationException("Transformation matrix is singular");

            double dx = geoX - OriginX;
            double dy = geoY - OriginY;

            double pixelX = (PixelHeight * dx - RowRotation * dy) / det;
            double pixelY = (-ColumnRotation * dx + PixelWidth * dy) / det;

            return (pixelX, pixelY);
        }

        /// <summary>
        /// 地理坐标转像素坐标（返回整数）
        /// </summary>
        public (int pixelX, int pixelY) GeoToPixelInt(double geoX, double geoY)
        {
            var (px, py) = GeoToPixel(geoX, geoY);
            return ((int)Math.Floor(px), (int)Math.Floor(py));
        }

        /// <summary>
        /// 创建副本
        /// </summary>
        public GeoTransform Clone()
        {
            return new GeoTransform(OriginX, PixelWidth, RowRotation, OriginY, ColumnRotation, PixelHeight);
        }

        /// <summary>
        /// 缩放变换
        /// </summary>
        public GeoTransform Scale(double factor)
        {
            return new GeoTransform(
                OriginX,
                PixelWidth / factor,
                RowRotation / factor,
                OriginY,
                ColumnRotation / factor,
                PixelHeight / factor
            );
        }

        public override string ToString()
        {
            return $"GeoTransform[Origin=({OriginX:F2}, {OriginY:F2}), Resolution=({ResolutionX:F4}, {ResolutionY:F4})]";
        }
    }
}
