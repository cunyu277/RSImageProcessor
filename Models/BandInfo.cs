using System;
using RSImageProcessor.DataStructures;

namespace RSImageProcessor.Models
{
    /// <summary>
    /// 波段颜色解释
    /// </summary>
    public enum ColorInterpretation
    {
        Undefined,
        GrayIndex,
        PaletteIndex,
        RedBand,
        GreenBand,
        BlueBand,
        AlphaBand,
        HueBand,
        SaturationBand,
        LightnessBand,
        CyanBand,
        MagentaBand,
        YellowBand,
        BlackBand
    }

    /// <summary>
    /// 波段统计信息
    /// </summary>
    public class BandStatistics
    {
        /// <summary>
        /// 最小值
        /// </summary>
        public double Minimum { get; set; }

        /// <summary>
        /// 最大值
        /// </summary>
        public double Maximum { get; set; }

        /// <summary>
        /// 平均值
        /// </summary>
        public double Mean { get; set; }

        /// <summary>
        /// 标准差
        /// </summary>
        public double StandardDeviation { get; set; }

        /// <summary>
        /// 有效像素数量
        /// </summary>
        public long ValidPixelCount { get; set; }

        /// <summary>
        /// 是否已计算
        /// </summary>
        public bool IsComputed { get; set; }

        /// <summary>
        /// 值域范围
        /// </summary>
        public double Range => Maximum - Minimum;

        public override string ToString()
        {
            return $"Statistics[Min={Minimum:F2}, Max={Maximum:F2}, Mean={Mean:F2}, StdDev={StandardDeviation:F2}]";
        }
    }

    /// <summary>
    /// 波段信息
    /// </summary>
    public class BandInfo
    {
        /// <summary>
        /// 波段索引（从1开始）
        /// </summary>
        public int Index { get; set; }

        /// <summary>
        /// 波段名称
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// 波段描述
        /// </summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// 数据类型
        /// </summary>
        public PixelDataType DataType { get; set; }

        /// <summary>
        /// 颜色解释
        /// </summary>
        public ColorInterpretation ColorInterpretation { get; set; } = ColorInterpretation.Undefined;

        /// <summary>
        /// NoData值
        /// </summary>
        public double? NoDataValue { get; set; }

        /// <summary>
        /// 统计信息
        /// </summary>
        public BandStatistics? Statistics { get; set; }

        /// <summary>
        /// 缩放因子
        /// </summary>
        public double Scale { get; set; } = 1.0;

        /// <summary>
        /// 偏移量
        /// </summary>
        public double Offset { get; set; } = 0.0;

        /// <summary>
        /// 单位
        /// </summary>
        public string Unit { get; set; } = string.Empty;

        /// <summary>
        /// 波长（nm，仅多光谱/高光谱数据）
        /// </summary>
        public double? Wavelength { get; set; }

        /// <summary>
        /// 波段宽度（nm）
        /// </summary>
        public double? Bandwidth { get; set; }

        /// <summary>
        /// 概览级别数量
        /// </summary>
        public int OverviewCount { get; set; }

        /// <summary>
        /// 块大小X
        /// </summary>
        public int BlockSizeX { get; set; } = 256;

        /// <summary>
        /// 块大小Y
        /// </summary>
        public int BlockSizeY { get; set; } = 256;

        /// <summary>
        /// 应用缩放和偏移
        /// </summary>
        public double ApplyScaleOffset(double rawValue)
        {
            return rawValue * Scale + Offset;
        }

        /// <summary>
        /// 反向缩放和偏移
        /// </summary>
        public double ReverseScaleOffset(double scaledValue)
        {
            return (scaledValue - Offset) / Scale;
        }

        /// <summary>
        /// 获取数据类型的显示名称
        /// </summary>
        public string DataTypeDisplayName => DataType switch
        {
            PixelDataType.Byte => "8位无符号整数",
            PixelDataType.Int16 => "16位有符号整数",
            PixelDataType.UInt16 => "16位无符号整数",
            PixelDataType.Int32 => "32位有符号整数",
            PixelDataType.UInt32 => "32位无符号整数",
            PixelDataType.Float32 => "32位浮点数",
            PixelDataType.Float64 => "64位浮点数",
            _ => "未知"
        };

        public override string ToString()
        {
            string name = !string.IsNullOrEmpty(Name) ? Name : $"Band {Index}";
            return $"{name} ({DataTypeDisplayName})";
        }

        /// <summary>
        /// 克隆波段信息
        /// </summary>
        public BandInfo Clone()
        {
            return new BandInfo
            {
                Index = Index,
                Name = Name,
                Description = Description,
                DataType = DataType,
                ColorInterpretation = ColorInterpretation,
                NoDataValue = NoDataValue,
                Statistics = Statistics != null ? new BandStatistics
                {
                    Minimum = Statistics.Minimum,
                    Maximum = Statistics.Maximum,
                    Mean = Statistics.Mean,
                    StandardDeviation = Statistics.StandardDeviation,
                    ValidPixelCount = Statistics.ValidPixelCount,
                    IsComputed = Statistics.IsComputed
                } : null,
                Scale = Scale,
                Offset = Offset,
                Unit = Unit,
                Wavelength = Wavelength,
                Bandwidth = Bandwidth,
                OverviewCount = OverviewCount,
                BlockSizeX = BlockSizeX,
                BlockSizeY = BlockSizeY
            };
        }
    }
}
