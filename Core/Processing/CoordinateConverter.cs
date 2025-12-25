using System;
using System.Threading;
using System.Threading.Tasks;
using OSGeo.GDAL;
using RSImageProcessor.Models;

namespace RSImageProcessor.Core.Processing
{
    /// <summary>
    /// 坐标系转换处理器
    /// 对应Python代码: batch convert.py
    /// </summary>
    public class CoordinateConverter : ImageProcessorBase
    {
        public override string Name => "坐标系转换";
        public override string Description => "将栅格数据从源坐标系转换到目标坐标系";

        /// <summary>
        /// 目标坐标系EPSG代码
        /// </summary>
        public string TargetCRS { get; set; } = "EPSG:4326";

        /// <summary>
        /// 重采样方法
        /// </summary>
        public ResampleAlg ResampleMethod { get; set; } = ResampleAlg.GRA_NearestNeighbour;

        public CoordinateConverter() { }

        public CoordinateConverter(string targetCRS)
        {
            TargetCRS = targetCRS;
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

                ReportProgress(20, "正在计算转换参数...");

                // 获取源坐标系
                string srcWkt = srcDs.GetProjection();
                using var srcSrs = new OSGeo.OSR.SpatialReference(srcWkt);

                // 创建目标坐标系
                using var dstSrs = GdalManager.CreateSpatialReference(TargetCRS);
                string dstWkt = string.Empty;
                dstSrs.ExportToWkt(out dstWkt, null);

                // 获取源影像信息
                double[] srcGeoTransform = new double[6];
                srcDs.GetGeoTransform(srcGeoTransform);

                // 计算目标范围和分辨率
                ReportProgress(30, "正在计算目标范围...");

                // 使用GDAL的Warp功能进行坐标转换
                var warpOptions = new string[]
                {
                    "-t_srs", TargetCRS,
                    "-r", GetResampleMethodString(ResampleMethod),
                    "-co", "COMPRESS=LZW",
                    "-co", "TILED=YES",
                    "-co", "BIGTIFF=YES"
                };

                ReportProgress(50, "正在执行坐标转换...");

                // 使用GDALWarp进行转换
                using var dstDs = Gdal.Warp(outputPath, new Dataset[] { srcDs }, 
                    new GDALWarpAppOptions(warpOptions), null, null);

                if (dstDs == null)
                    throw new InvalidOperationException("坐标转换失败");

                ReportProgress(100, "坐标转换完成");
            }, cancellationToken);
        }

        /// <summary>
        /// 获取重采样方法字符串
        /// </summary>
        private string GetResampleMethodString(ResampleAlg method)
        {
            return method switch
            {
                ResampleAlg.GRA_NearestNeighbour => "near",
                ResampleAlg.GRA_Bilinear => "bilinear",
                ResampleAlg.GRA_Cubic => "cubic",
                ResampleAlg.GRA_CubicSpline => "cubicspline",
                ResampleAlg.GRA_Lanczos => "lanczos",
                ResampleAlg.GRA_Average => "average",
                ResampleAlg.GRA_Mode => "mode",
                _ => "near"
            };
        }

        public override bool ValidateInput(string inputPath, out string errorMessage)
        {
            if (!base.ValidateInput(inputPath, out errorMessage))
                return false;

            if (string.IsNullOrEmpty(TargetCRS))
            {
                errorMessage = "目标坐标系不能为空";
                return false;
            }

            return true;
        }
    }
}
