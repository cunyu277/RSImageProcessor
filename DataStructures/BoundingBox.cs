using System;

namespace RSImageProcessor.DataStructures
{
    /// <summary>
    /// 边界框结构 - 表示地理空间范围
    /// </summary>
    public struct BoundingBox : IEquatable<BoundingBox>
    {
        /// <summary>
        /// 最小X坐标（西边界）
        /// </summary>
        public double MinX { get; set; }

        /// <summary>
        /// 最小Y坐标（南边界）
        /// </summary>
        public double MinY { get; set; }

        /// <summary>
        /// 最大X坐标（东边界）
        /// </summary>
        public double MaxX { get; set; }

        /// <summary>
        /// 最大Y坐标（北边界）
        /// </summary>
        public double MaxY { get; set; }

        /// <summary>
        /// 宽度
        /// </summary>
        public readonly double Width => MaxX - MinX;

        /// <summary>
        /// 高度
        /// </summary>
        public readonly double Height => MaxY - MinY;

        /// <summary>
        /// 中心X坐标
        /// </summary>
        public readonly double CenterX => (MinX + MaxX) / 2.0;

        /// <summary>
        /// 中心Y坐标
        /// </summary>
        public readonly double CenterY => (MinY + MaxY) / 2.0;

        /// <summary>
        /// 面积
        /// </summary>
        public readonly double Area => Width * Height;

        /// <summary>
        /// 是否为空
        /// </summary>
        public readonly bool IsEmpty => Width <= 0 || Height <= 0;

        public BoundingBox(double minX, double minY, double maxX, double maxY)
        {
            MinX = minX;
            MinY = minY;
            MaxX = maxX;
            MaxY = maxY;
        }

        /// <summary>
        /// 从中心点和尺寸创建边界框
        /// </summary>
        public static BoundingBox FromCenterAndSize(double centerX, double centerY, double width, double height)
        {
            double halfWidth = width / 2.0;
            double halfHeight = height / 2.0;
            return new BoundingBox(
                centerX - halfWidth,
                centerY - halfHeight,
                centerX + halfWidth,
                centerY + halfHeight
            );
        }

        /// <summary>
        /// 检查是否包含点
        /// </summary>
        public readonly bool Contains(double x, double y)
        {
            return x >= MinX && x <= MaxX && y >= MinY && y <= MaxY;
        }

        /// <summary>
        /// 检查是否与另一个边界框相交
        /// </summary>
        public readonly bool Intersects(BoundingBox other)
        {
            return !(other.MinX > MaxX || other.MaxX < MinX ||
                    other.MinY > MaxY || other.MaxY < MinY);
        }

        /// <summary>
        /// 检查是否完全包含另一个边界框
        /// </summary>
        public readonly bool Contains(BoundingBox other)
        {
            return MinX <= other.MinX && MaxX >= other.MaxX &&
                   MinY <= other.MinY && MaxY >= other.MaxY;
        }

        /// <summary>
        /// 获取与另一个边界框的交集
        /// </summary>
        public readonly BoundingBox Intersection(BoundingBox other)
        {
            if (!Intersects(other))
                return new BoundingBox(0, 0, 0, 0);

            return new BoundingBox(
                Math.Max(MinX, other.MinX),
                Math.Max(MinY, other.MinY),
                Math.Min(MaxX, other.MaxX),
                Math.Min(MaxY, other.MaxY)
            );
        }

        /// <summary>
        /// 获取包含两个边界框的最小边界框
        /// </summary>
        public readonly BoundingBox Union(BoundingBox other)
        {
            return new BoundingBox(
                Math.Min(MinX, other.MinX),
                Math.Min(MinY, other.MinY),
                Math.Max(MaxX, other.MaxX),
                Math.Max(MaxY, other.MaxY)
            );
        }

        /// <summary>
        /// 扩展边界框
        /// </summary>
        public readonly BoundingBox Expand(double amount)
        {
            return new BoundingBox(
                MinX - amount,
                MinY - amount,
                MaxX + amount,
                MaxY + amount
            );
        }

        /// <summary>
        /// 缩放边界框
        /// </summary>
        public readonly BoundingBox Scale(double factor)
        {
            double newWidth = Width * factor;
            double newHeight = Height * factor;
            return FromCenterAndSize(CenterX, CenterY, newWidth, newHeight);
        }

        public readonly bool Equals(BoundingBox other)
        {
            const double epsilon = 1e-10;
            return Math.Abs(MinX - other.MinX) < epsilon &&
                   Math.Abs(MinY - other.MinY) < epsilon &&
                   Math.Abs(MaxX - other.MaxX) < epsilon &&
                   Math.Abs(MaxY - other.MaxY) < epsilon;
        }

        public override readonly bool Equals(object? obj)
        {
            return obj is BoundingBox box && Equals(box);
        }

        public override readonly int GetHashCode()
        {
            return HashCode.Combine(MinX, MinY, MaxX, MaxY);
        }

        public override readonly string ToString()
        {
            return $"BoundingBox[({MinX:F4}, {MinY:F4}) - ({MaxX:F4}, {MaxY:F4})]";
        }

        public static bool operator ==(BoundingBox left, BoundingBox right) => left.Equals(right);
        public static bool operator !=(BoundingBox left, BoundingBox right) => !left.Equals(right);
    }
}
