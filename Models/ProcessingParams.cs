using System;
using System.Collections.Generic;

namespace RSImageProcessor.Models
{
    /// <summary>
    /// 处理任务状态
    /// </summary>
    public enum TaskStatus
    {
        Pending,
        Running,
        Completed,
        Failed,
        Cancelled
    }

    /// <summary>
    /// 处理任务模型
    /// </summary>
    public class ProcessingTask
    {
        /// <summary>
        /// 任务ID
        /// </summary>
        public Guid Id { get; } = Guid.NewGuid();

        /// <summary>
        /// 任务名称
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// 任务描述
        /// </summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// 任务状态
        /// </summary>
        public TaskStatus Status { get; set; } = TaskStatus.Pending;

        /// <summary>
        /// 进度 (0-100)
        /// </summary>
        public double Progress { get; set; }

        /// <summary>
        /// 当前处理的文件
        /// </summary>
        public string CurrentFile { get; set; } = string.Empty;

        /// <summary>
        /// 输入文件列表
        /// </summary>
        public List<string> InputFiles { get; set; } = new();

        /// <summary>
        /// 输出目录
        /// </summary>
        public string OutputDirectory { get; set; } = string.Empty;

        /// <summary>
        /// 已处理文件数
        /// </summary>
        public int ProcessedCount { get; set; }

        /// <summary>
        /// 总文件数
        /// </summary>
        public int TotalCount { get; set; }

        /// <summary>
        /// 开始时间
        /// </summary>
        public DateTime? StartTime { get; set; }

        /// <summary>
        /// 结束时间
        /// </summary>
        public DateTime? EndTime { get; set; }

        /// <summary>
        /// 错误信息
        /// </summary>
        public string? ErrorMessage { get; set; }

        /// <summary>
        /// 耗时
        /// </summary>
        public TimeSpan? Duration => EndTime.HasValue && StartTime.HasValue 
            ? EndTime.Value - StartTime.Value 
            : (StartTime.HasValue ? DateTime.Now - StartTime.Value : null);

        /// <summary>
        /// 是否可取消
        /// </summary>
        public bool CanCancel => Status == TaskStatus.Running || Status == TaskStatus.Pending;
    }

    /// <summary>
    /// 重分类规则
    /// </summary>
    public class ReclassifyRule
    {
        /// <summary>
        /// 规则ID
        /// </summary>
        public int Id { get; set; }

        /// <summary>
        /// 最小值（包含）
        /// </summary>
        public double MinValue { get; set; }

        /// <summary>
        /// 最大值（包含）
        /// </summary>
        public double MaxValue { get; set; }

        /// <summary>
        /// 新值
        /// </summary>
        public double NewValue { get; set; }

        /// <summary>
        /// 描述/标签
        /// </summary>
        public string Label { get; set; } = string.Empty;

        /// <summary>
        /// 显示颜色 (ARGB)
        /// </summary>
        public uint Color { get; set; } = 0xFFFFFFFF;

        /// <summary>
        /// 检查值是否匹配此规则
        /// </summary>
        public bool Matches(double value)
        {
            return value >= MinValue && value <= MaxValue;
        }

        public override string ToString()
        {
            return $"[{MinValue}, {MaxValue}] -> {NewValue} ({Label})";
        }
    }

    /// <summary>
    /// 重分类参数
    /// </summary>
    public class ReclassifyParams
    {
        /// <summary>
        /// 重分类规则列表
        /// </summary>
        public List<ReclassifyRule> Rules { get; set; } = new();

        /// <summary>
        /// 需要删除（设为NoData）的原始值
        /// </summary>
        public List<double> DeleteValues { get; set; } = new();

        /// <summary>
        /// 是否保留未匹配的值
        /// </summary>
        public bool KeepUnmatchedValues { get; set; } = true;

        /// <summary>
        /// 未匹配值的替换值（当KeepUnmatchedValues为false时使用）
        /// </summary>
        public double UnmatchedValue { get; set; } = 0;

        /// <summary>
        /// 输出NoData值
        /// </summary>
        public double OutputNoData { get; set; } = 0;
    }

    /// <summary>
    /// 插值方法
    /// </summary>
    public enum InterpolationMethod
    {
        Bilinear,        // 双线性插值
        NearestNeighbor, // 最近邻
        Cubic,           // 三次卷积
        CubicSpline,     // 三次样条
        Lanczos,         // Lanczos
        IDW,             // 反距离权重
        Kriging          // 克里金
    }

    /// <summary>
    /// 插值参数
    /// </summary>
    public class InterpolationParams
    {
        /// <summary>
        /// 插值方法
        /// </summary>
        public InterpolationMethod Method { get; set; } = InterpolationMethod.Bilinear;

        /// <summary>
        /// 目标分辨率（米）
        /// </summary>
        public double TargetResolution { get; set; } = 30;

        /// <summary>
        /// 目标宽度（像素）
        /// </summary>
        public int? TargetWidth { get; set; }

        /// <summary>
        /// 目标高度（像素）
        /// </summary>
        public int? TargetHeight { get; set; }

        /// <summary>
        /// 搜索半径（仅IDW和Kriging）
        /// </summary>
        public double SearchRadius { get; set; } = 100;

        /// <summary>
        /// 幂次参数（仅IDW）
        /// </summary>
        public double Power { get; set; } = 2;

        /// <summary>
        /// 最小采样点数
        /// </summary>
        public int MinPoints { get; set; } = 3;

        /// <summary>
        /// 最大采样点数
        /// </summary>
        public int MaxPoints { get; set; } = 12;

        /// <summary>
        /// 变异函数模型（仅Kriging）
        /// </summary>
        public string VariogramModel { get; set; } = "spherical";
    }

    /// <summary>
    /// 裁剪参数
    /// </summary>
    public class ClipParams
    {
        /// <summary>
        /// 矢量文件路径
        /// </summary>
        public string VectorPath { get; set; } = string.Empty;

        /// <summary>
        /// 裁剪边界（如果不使用矢量文件）
        /// </summary>
        public DataStructures.BoundingBox? ClipBounds { get; set; }

        /// <summary>
        /// 是否严格按矢量边界裁剪
        /// </summary>
        public bool StrictClip { get; set; } = true;

        /// <summary>
        /// 是否触及边界的像素也包含在内
        /// </summary>
        public bool AllTouched { get; set; } = false;

        /// <summary>
        /// 输出NoData值
        /// </summary>
        public double OutputNoData { get; set; } = 0;
    }

    /// <summary>
    /// 坐标转换参数
    /// </summary>
    public class CoordinateConvertParams
    {
        /// <summary>
        /// 目标坐标系
        /// </summary>
        public CoordinateSystem TargetCRS { get; set; } = new();

        /// <summary>
        /// 目标EPSG代码
        /// </summary>
        public string TargetEPSG { get; set; } = "EPSG:4326";

        /// <summary>
        /// 重采样方法
        /// </summary>
        public InterpolationMethod ResampleMethod { get; set; } = InterpolationMethod.NearestNeighbor;

        /// <summary>
        /// 是否保持原始分辨率
        /// </summary>
        public bool KeepResolution { get; set; } = true;

        /// <summary>
        /// 目标分辨率（当KeepResolution为false时使用）
        /// </summary>
        public double? TargetResolution { get; set; }
    }

    /// <summary>
    /// 导出格式
    /// </summary>
    public enum ExportFormat
    {
        CSV,
        Excel,
        TXT,
        JSON,
        XLSX
    }

    /// <summary>
    /// 导出参数
    /// </summary>
    public class ExportParams
    {
        /// <summary>
        /// 导出格式
        /// </summary>
        public ExportFormat Format { get; set; } = ExportFormat.CSV;

        /// <summary>
        /// 是否包含坐标
        /// </summary>
        public bool IncludeCoordinates { get; set; } = true;

        /// <summary>
        /// 是否包含行列号
        /// </summary>
        public bool IncludeRowCol { get; set; } = false;

        /// <summary>
        /// 要导出的波段（空表示全部）
        /// </summary>
        public List<int> Bands { get; set; } = new();

        /// <summary>
        /// 采样间隔（1表示不采样）
        /// </summary>
        public int SampleInterval { get; set; } = 1;

        /// <summary>
        /// 是否跳过NoData值
        /// </summary>
        public bool SkipNoData { get; set; } = true;

        /// <summary>
        /// 小数位数
        /// </summary>
        public int DecimalPlaces { get; set; } = 6;

        /// <summary>
        /// 分隔符（CSV/TXT）
        /// </summary>
        public string Delimiter { get; set; } = ",";
        public int BandIndex { get; internal set; }
    }

    /// <summary>
    /// 坡度计算参数
    /// </summary>
    public class SlopeParams
    {
        /// <summary>
        /// 输出单位：度或百分比
        /// </summary>
        public bool OutputInDegrees { get; set; } = true;

        /// <summary>
        /// Z因子（高程单位与XY单位的比值）
        /// </summary>
        public double ZFactor { get; set; } = 1.0;

        /// <summary>
        /// 是否计算坡向
        /// </summary>
        public bool CalculateAspect { get; set; } = false;
    }
}
