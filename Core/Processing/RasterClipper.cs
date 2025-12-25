using System;
using System.Threading;
using System.Threading.Tasks;
using OSGeo.GDAL;
using RSImageProcessor.DataStructures;
using RSImageProcessor.Models;

namespace RSImageProcessor.Core.Processing
{
    /// <summary>
    /// 栅格裁剪处理器
    /// 对应Python代码: batch cutting.py
    /// </summary>
    public class RasterClipper : ImageProcessorBase
    {
        public override string Name => "栅格裁剪";
        public override string Description => "使用矢量边界或指定范围裁剪栅格数据";

        /// <summary>
        /// 矢量文件路径
        /// </summary>
        public string? VectorPath { get; set; }

        /// <summary>
        /// 裁剪边界（如果不使用矢量）
        /// </summary>
        public BoundingBox? ClipBounds { get; set; }

        /// <summary>
        /// 是否严格按矢量边界裁剪
        /// </summary>
        public bool CropToPolygon { get; set; } = true;

        /// <summary>
        /// NoData值
        /// </summary>
        public double NoDataValue { get; set; } = 0;

        /// <summary>
        /// 是否包含边界接触的像素
        /// </summary>
        public bool AllTouched { get; set; } = false;

        public RasterClipper() { }

        public RasterClipper(string vectorPath)
        {
            VectorPath = vectorPath;
        }

        public RasterClipper(BoundingBox bounds)
        {
            ClipBounds = bounds;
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

                // 构建裁剪参数
                var warpOptions = BuildWarpOptions();

                ReportProgress(30, "正在执行裁剪...");

                // 执行裁剪
                using var dstDs = Gdal.Warp(outputPath, new Dataset[] { srcDs },
                    new GDALWarpAppOptions(warpOptions), null, null);

                if (dstDs == null)
                    throw new InvalidOperationException("裁剪失败");

                ReportProgress(90, "正在设置NoData值...");

                // 如果需要，设置NoData值
                if (CropToPolygon)
                {
                    SetNoDataValues(dstDs);
                }

                ReportProgress(100, "裁剪完成");
            }, cancellationToken);
        }

        /// <summary>
        /// 构建Warp选项
        /// </summary>
        private string[] BuildWarpOptions()
        {
            var options = new System.Collections.Generic.List<string>
            {
                "-co", "COMPRESS=LZW",
                "-co", "TILED=YES",
                "-dstnodata", NoDataValue.ToString()
            };

            // 使用矢量裁剪
            if (!string.IsNullOrEmpty(VectorPath))
            {
                options.Add("-cutline");
                options.Add(VectorPath);
                
                if (CropToPolygon)
                {
                    options.Add("-crop_to_cutline");
                }

                if (AllTouched)
                {
                    options.Add("-wo");
                    options.Add("CUTLINE_ALL_TOUCHED=TRUE");
                }
            }
            // 使用边界框裁剪
            else if (ClipBounds.HasValue)
            {
                var bounds = ClipBounds.Value;
                options.Add("-te");
                options.Add(bounds.MinX.ToString());
                options.Add(bounds.MinY.ToString());
                options.Add(bounds.MaxX.ToString());
                options.Add(bounds.MaxY.ToString());
            }

            return options.ToArray();
        }

        /// <summary>
        /// 设置NoData值
        /// </summary>
        private void SetNoDataValues(Dataset ds)
        {
            for (int i = 1; i <= ds.RasterCount; i++)
            {
                using var band = ds.GetRasterBand(i);
                band.SetNoDataValue(NoDataValue);
            }
        }

        public override bool ValidateInput(string inputPath, out string errorMessage)
        {
            if (!base.ValidateInput(inputPath, out errorMessage))
                return false;

            if (string.IsNullOrEmpty(VectorPath) && !ClipBounds.HasValue)
            {
                errorMessage = "必须指定矢量文件或裁剪边界";
                return false;
            }

            if (!string.IsNullOrEmpty(VectorPath) && !System.IO.File.Exists(VectorPath))
            {
                errorMessage = $"矢量文件不存在: {VectorPath}";
                return false;
            }

            return true;
        }
    }
}
