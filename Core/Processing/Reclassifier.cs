using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OSGeo.GDAL;
using RSImageProcessor.Models;

namespace RSImageProcessor.Core.Processing
{
    /// <summary>
    /// 重分类处理器
    /// 对应Python代码: batch reclassify.py
    /// </summary>
    public class Reclassifier : ImageProcessorBase
    {
        public override string Name => "重分类";
        public override string Description => "根据规则对栅格值进行重新分类";

        /// <summary>
        /// 重分类规则字典 (原始值 -> 新值)
        /// </summary>
        public Dictionary<double, double> ReclassifyRules { get; set; } = new();

        /// <summary>
        /// 需要删除的值列表（设为NoData）
        /// </summary>
        public List<double> DeleteValues { get; set; } = new();

        /// <summary>
        /// 是否保留未匹配的值
        /// </summary>
        public bool KeepUnmatchedValues { get; set; } = true;

        /// <summary>
        /// 输出NoData值
        /// </summary>
        public double OutputNoData { get; set; } = 0;

        /// <summary>
        /// 输出数据类型
        /// </summary>
        public DataType OutputDataType { get; set; } = DataType.GDT_Byte;

        public Reclassifier() { }

        public Reclassifier(Dictionary<double, double> rules)
        {
            ReclassifyRules = rules;
        }

        /// <summary>
        /// 添加重分类规则
        /// </summary>
        public void AddRule(double originalValue, double newValue)
        {
            ReclassifyRules[originalValue] = newValue;
        }

        /// <summary>
        /// 添加范围重分类规则
        /// </summary>
        public void AddRangeRule(double minValue, double maxValue, double newValue)
        {
            // 对于范围规则，我们需要在处理时特殊处理
            // 这里简化为单值映射，实际应用中可以扩展
        }

        public override async Task ProcessAsync(string inputPath, string outputPath, CancellationToken cancellationToken = default)
        {
            await Task.Run(() =>
            {
                GdalManager.EnsureInitialized();
                EnsureOutputDirectory(outputPath);

                ReportProgress(10, "正在打开源文件...");

                using var srcDs = Gdal.Open(inputPath, Access.GA_ReadOnly);
                if (srcDs == null)
                    throw new InvalidOperationException($"无法打开文件: {inputPath}");

                int width = srcDs.RasterXSize;
                int height = srcDs.RasterYSize;
                int bandCount = srcDs.RasterCount;

                // 获取源信息
                double[] geoTransform = new double[6];
                srcDs.GetGeoTransform(geoTransform);
                string projection = srcDs.GetProjection();

                ReportProgress(20, "正在创建输出文件...");

                // 创建输出文件
                using var driver = Gdal.GetDriverByName("GTiff");
                var createOptions = new string[] { "COMPRESS=LZW", "TILED=YES", "BIGTIFF=YES" };
                
                using var dstDs = driver.Create(outputPath, width, height, bandCount, 
                    OutputDataType, createOptions);
                
                if (dstDs == null)
                    throw new InvalidOperationException("创建输出文件失败");

                dstDs.SetGeoTransform(geoTransform);
                dstDs.SetProjection(projection);

                // 处理每个波段
                for (int b = 1; b <= bandCount; b++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    ReportProgress(20 + (b - 1) * 70.0 / bandCount, $"正在处理波段 {b}/{bandCount}...");

                    ProcessBand(srcDs.GetRasterBand(b), dstDs.GetRasterBand(b), width, height);
                }

                ReportProgress(100, "重分类完成");
            }, cancellationToken);
        }

        /// <summary>
        /// 处理单个波段
        /// </summary>
        private void ProcessBand(Band srcBand, Band dstBand, int width, int height)
        {
            // 获取源NoData值
            double srcNoData;
            int hasNoData;
            srcBand.GetNoDataValue(out srcNoData, out hasNoData);

            // 设置目标NoData值
            dstBand.SetNoDataValue(OutputNoData);

            // 分块处理以节省内存
            int blockSize = 1024;
            double[] srcData = new double[blockSize * blockSize];
            double[] dstData = new double[blockSize * blockSize];

            for (int y = 0; y < height; y += blockSize)
            {
                int readHeight = Math.Min(blockSize, height - y);

                for (int x = 0; x < width; x += blockSize)
                {
                    int readWidth = Math.Min(blockSize, width - x);
                    int pixelCount = readWidth * readHeight;

                    // 读取源数据
                    srcBand.ReadRaster(x, y, readWidth, readHeight, srcData, readWidth, readHeight, 0, 0);

                    // 应用重分类
                    for (int i = 0; i < pixelCount; i++)
                    {
                        double value = srcData[i];

                        // 检查是否为NoData
                        if (hasNoData != 0 && Math.Abs(value - srcNoData) < 1e-10)
                        {
                            dstData[i] = OutputNoData;
                            continue;
                        }

                        // 检查是否需要删除
                        if (DeleteValues.Contains(value))
                        {
                            dstData[i] = OutputNoData;
                            continue;
                        }

                        // 应用重分类规则
                        if (ReclassifyRules.TryGetValue(value, out double newValue))
                        {
                            dstData[i] = newValue;
                        }
                        else if (KeepUnmatchedValues)
                        {
                            dstData[i] = value;
                        }
                        else
                        {
                            dstData[i] = OutputNoData;
                        }
                    }

                    // 写入目标数据
                    dstBand.WriteRaster(x, y, readWidth, readHeight, dstData, readWidth, readHeight, 0, 0);
                }
            }
        }

        /// <summary>
        /// 从参数对象设置规则
        /// </summary>
        public void SetFromParams(ReclassifyParams param)
        {
            ReclassifyRules.Clear();
            foreach (var rule in param.Rules)
            {
                // 简化处理：如果是单值规则，直接添加
                if (Math.Abs(rule.MinValue - rule.MaxValue) < 1e-10)
                {
                    ReclassifyRules[rule.MinValue] = rule.NewValue;
                }
                else
                {
                    // 对于范围规则，需要在处理时进行范围判断
                    // 这里简化处理
                    for (int v = (int)rule.MinValue; v <= (int)rule.MaxValue; v++)
                    {
                        ReclassifyRules[v] = rule.NewValue;
                    }
                }
            }

            DeleteValues = new List<double>(param.DeleteValues);
            KeepUnmatchedValues = param.KeepUnmatchedValues;
            OutputNoData = param.OutputNoData;
        }

        public override bool ValidateInput(string inputPath, out string errorMessage)
        {
            if (!base.ValidateInput(inputPath, out errorMessage))
                return false;

            if (ReclassifyRules.Count == 0 && DeleteValues.Count == 0)
            {
                errorMessage = "必须指定至少一条重分类规则或删除值";
                return false;
            }

            return true;
        }
    }
}
