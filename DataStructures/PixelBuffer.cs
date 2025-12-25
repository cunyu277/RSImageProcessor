using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RSImageProcessor.DataStructures
{
    /// <summary>
    /// 像素数据类型
    /// </summary>
    public enum PixelDataType
    {
        Byte,
        Int16,
        UInt16,
        Int32,
        UInt32,
        Float32,
        Float64
    }

    /// <summary>
    /// 像素缓冲区 - 高效的栅格数据存储和操作
    /// 支持多波段数据的直接内存访问
    /// </summary>
    public class PixelBuffer : IDisposable
    {
        private byte[] _data;
        private readonly int _width;
        private readonly int _height;
        private readonly int _bandCount;
        private readonly PixelDataType _dataType;
        private readonly int _bytesPerPixel;
        private readonly int _stride;
        private bool _disposed;

        /// <summary>
        /// 宽度（像素）
        /// </summary>
        public int Width => _width;

        /// <summary>
        /// 高度（像素）
        /// </summary>
        public int Height => _height;

        /// <summary>
        /// 波段数量
        /// </summary>
        public int BandCount => _bandCount;

        /// <summary>
        /// 数据类型
        /// </summary>
        public PixelDataType DataType => _dataType;

        /// <summary>
        /// 每像素字节数
        /// </summary>
        public int BytesPerPixel => _bytesPerPixel;

        /// <summary>
        /// 行步长（字节）
        /// </summary>
        public int Stride => _stride;

        /// <summary>
        /// 总字节数
        /// </summary>
        public int TotalBytes => _data.Length;

        /// <summary>
        /// 原始数据
        /// </summary>
        public byte[] RawData => _data;

        /// <summary>
        /// NoData值
        /// </summary>
        public double? NoDataValue { get; set; }

        public PixelBuffer(int width, int height, int bandCount, PixelDataType dataType)
        {
            if (width <= 0) throw new ArgumentException("Width must be positive", nameof(width));
            if (height <= 0) throw new ArgumentException("Height must be positive", nameof(height));
            if (bandCount <= 0) throw new ArgumentException("Band count must be positive", nameof(bandCount));

            _width = width;
            _height = height;
            _bandCount = bandCount;
            _dataType = dataType;
            _bytesPerPixel = GetBytesPerPixel(dataType);
            _stride = width * _bytesPerPixel * bandCount;
            _data = new byte[height * _stride];
        }

        /// <summary>
        /// 从现有数据创建缓冲区
        /// </summary>
        public PixelBuffer(int width, int height, int bandCount, PixelDataType dataType, byte[] data)
            : this(width, height, bandCount, dataType)
        {
            if (data.Length != _data.Length)
                throw new ArgumentException($"Data length mismatch. Expected {_data.Length}, got {data.Length}");
            Buffer.BlockCopy(data, 0, _data, 0, data.Length);
        }

        /// <summary>
        /// 获取数据类型的字节大小
        /// </summary>
        public static int GetBytesPerPixel(PixelDataType type)
        {
            return type switch
            {
                PixelDataType.Byte => 1,
                PixelDataType.Int16 => 2,
                PixelDataType.UInt16 => 2,
                PixelDataType.Int32 => 4,
                PixelDataType.UInt32 => 4,
                PixelDataType.Float32 => 4,
                PixelDataType.Float64 => 8,
                _ => throw new ArgumentException($"Unknown data type: {type}")
            };
        }

        /// <summary>
        /// 获取像素值（通用方法）
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public double GetPixelValue(int x, int y, int band = 0)
        {
            ValidateCoordinates(x, y, band);
            int offset = GetOffset(x, y, band);
            return ReadValue(offset);
        }

        /// <summary>
        /// 设置像素值（通用方法）
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetPixelValue(int x, int y, int band, double value)
        {
            ValidateCoordinates(x, y, band);
            int offset = GetOffset(x, y, band);
            WriteValue(offset, value);
        }

        /// <summary>
        /// 获取一行数据
        /// </summary>
        public double[] GetRow(int y, int band = 0)
        {
            if (y < 0 || y >= _height)
                throw new ArgumentOutOfRangeException(nameof(y));

            var row = new double[_width];
            for (int x = 0; x < _width; x++)
            {
                row[x] = GetPixelValue(x, y, band);
            }
            return row;
        }

        /// <summary>
        /// 设置一行数据
        /// </summary>
        public void SetRow(int y, int band, double[] values)
        {
            if (y < 0 || y >= _height)
                throw new ArgumentOutOfRangeException(nameof(y));
            if (values.Length != _width)
                throw new ArgumentException($"Values length must be {_width}");

            for (int x = 0; x < _width; x++)
            {
                SetPixelValue(x, y, band, values[x]);
            }
        }

        /// <summary>
        /// 获取一列数据
        /// </summary>
        public double[] GetColumn(int x, int band = 0)
        {
            if (x < 0 || x >= _width)
                throw new ArgumentOutOfRangeException(nameof(x));

            var column = new double[_height];
            for (int y = 0; y < _height; y++)
            {
                column[y] = GetPixelValue(x, y, band);
            }
            return column;
        }

        /// <summary>
        /// 获取整个波段的数据
        /// </summary>
        public double[,] GetBandData(int band = 0)
        {
            var data = new double[_height, _width];
            for (int y = 0; y < _height; y++)
            {
                for (int x = 0; x < _width; x++)
                {
                    data[y, x] = GetPixelValue(x, y, band);
                }
            }
            return data;
        }

        /// <summary>
        /// 设置整个波段的数据
        /// </summary>
        public void SetBandData(int band, double[,] data)
        {
            if (data.GetLength(0) != _height || data.GetLength(1) != _width)
                throw new ArgumentException("Data dimensions must match buffer dimensions");

            for (int y = 0; y < _height; y++)
            {
                for (int x = 0; x < _width; x++)
                {
                    SetPixelValue(x, y, band, data[y, x]);
                }
            }
        }

        /// <summary>
        /// 获取子区域
        /// </summary>
        public PixelBuffer GetSubRegion(int startX, int startY, int regionWidth, int regionHeight)
        {
            if (startX < 0 || startY < 0 || 
                startX + regionWidth > _width || startY + regionHeight > _height)
                throw new ArgumentOutOfRangeException("Region exceeds buffer bounds");

            var subBuffer = new PixelBuffer(regionWidth, regionHeight, _bandCount, _dataType);
            subBuffer.NoDataValue = NoDataValue;

            for (int band = 0; band < _bandCount; band++)
            {
                for (int y = 0; y < regionHeight; y++)
                {
                    for (int x = 0; x < regionWidth; x++)
                    {
                        double value = GetPixelValue(startX + x, startY + y, band);
                        subBuffer.SetPixelValue(x, y, band, value);
                    }
                }
            }

            return subBuffer;
        }

        /// <summary>
        /// 计算统计信息
        /// </summary>
        public (double min, double max, double mean, double stdDev) ComputeStatistics(int band = 0)
        {
            double min = double.MaxValue;
            double max = double.MinValue;
            double sum = 0;
            double sumSq = 0;
            int validCount = 0;

            for (int y = 0; y < _height; y++)
            {
                for (int x = 0; x < _width; x++)
                {
                    double value = GetPixelValue(x, y, band);
                    
                    // 跳过NoData值
                    if (NoDataValue.HasValue && Math.Abs(value - NoDataValue.Value) < 1e-10)
                        continue;
                    if (double.IsNaN(value) || double.IsInfinity(value))
                        continue;

                    min = Math.Min(min, value);
                    max = Math.Max(max, value);
                    sum += value;
                    sumSq += value * value;
                    validCount++;
                }
            }

            if (validCount == 0)
                return (0, 0, 0, 0);

            double mean = sum / validCount;
            double variance = (sumSq / validCount) - (mean * mean);
            double stdDev = Math.Sqrt(Math.Max(0, variance));

            return (min, max, mean, stdDev);
        }

        /// <summary>
        /// 应用函数到每个像素
        /// </summary>
        public void Apply(Func<double, double> func, int band = 0)
        {
            for (int y = 0; y < _height; y++)
            {
                for (int x = 0; x < _width; x++)
                {
                    double value = GetPixelValue(x, y, band);
                    SetPixelValue(x, y, band, func(value));
                }
            }
        }

        /// <summary>
        /// 并行应用函数
        /// </summary>
        public void ApplyParallel(Func<double, double> func, int band = 0)
        {
            System.Threading.Tasks.Parallel.For(0, _height, y =>
            {
                for (int x = 0; x < _width; x++)
                {
                    double value = GetPixelValue(x, y, band);
                    SetPixelValue(x, y, band, func(value));
                }
            });
        }

        /// <summary>
        /// 克隆缓冲区
        /// </summary>
        public PixelBuffer Clone()
        {
            var clone = new PixelBuffer(_width, _height, _bandCount, _dataType);
            Buffer.BlockCopy(_data, 0, clone._data, 0, _data.Length);
            clone.NoDataValue = NoDataValue;
            return clone;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ValidateCoordinates(int x, int y, int band)
        {
            if (x < 0 || x >= _width)
                throw new ArgumentOutOfRangeException(nameof(x), $"X must be in range [0, {_width})");
            if (y < 0 || y >= _height)
                throw new ArgumentOutOfRangeException(nameof(y), $"Y must be in range [0, {_height})");
            if (band < 0 || band >= _bandCount)
                throw new ArgumentOutOfRangeException(nameof(band), $"Band must be in range [0, {_bandCount})");
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int GetOffset(int x, int y, int band)
        {
            return (y * _width + x) * _bandCount * _bytesPerPixel + band * _bytesPerPixel;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private double ReadValue(int offset)
        {
            return _dataType switch
            {
                PixelDataType.Byte => _data[offset],
                PixelDataType.Int16 => BitConverter.ToInt16(_data, offset),
                PixelDataType.UInt16 => BitConverter.ToUInt16(_data, offset),
                PixelDataType.Int32 => BitConverter.ToInt32(_data, offset),
                PixelDataType.UInt32 => BitConverter.ToUInt32(_data, offset),
                PixelDataType.Float32 => BitConverter.ToSingle(_data, offset),
                PixelDataType.Float64 => BitConverter.ToDouble(_data, offset),
                _ => throw new InvalidOperationException()
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void WriteValue(int offset, double value)
        {
            byte[] bytes = _dataType switch
            {
                PixelDataType.Byte => [(byte)Math.Clamp(value, 0, 255)],
                PixelDataType.Int16 => BitConverter.GetBytes((short)Math.Clamp(value, short.MinValue, short.MaxValue)),
                PixelDataType.UInt16 => BitConverter.GetBytes((ushort)Math.Clamp(value, ushort.MinValue, ushort.MaxValue)),
                PixelDataType.Int32 => BitConverter.GetBytes((int)value),
                PixelDataType.UInt32 => BitConverter.GetBytes((uint)Math.Max(0, value)),
                PixelDataType.Float32 => BitConverter.GetBytes((float)value),
                PixelDataType.Float64 => BitConverter.GetBytes(value),
                _ => throw new InvalidOperationException()
            };

            Buffer.BlockCopy(bytes, 0, _data, offset, bytes.Length);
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
                    _data = null!;
                }
                _disposed = true;
            }
        }
    }
}
