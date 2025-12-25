using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ClosedXML.Excel;
using OSGeo.GDAL;
using RSImageProcessor.Models;

namespace RSImageProcessor.Core.Processing.Export
{
    /// <summary>
    /// 数据导出器 - 将栅格数据导出为表格格式
    /// 对应Python代码: batch xlsx.py, batch csv.py, batch txt.py
    /// </summary>
    public class DataExporter : ImageProcessorBase
    {
        public override string Name => "数据导出";
        public override string Description => "将栅格数据导出为Excel/CSV/TXT格式";

        public ExportParams Params { get; set; } = new();

        public override Task ProcessAsync(string inputPath, string outputPath, CancellationToken cancellationToken = default)
        {
            return ExportAsync(inputPath, outputPath, Params, cancellationToken);
        }

        /// <summary>
        /// 导出栅格数据
        /// </summary>
        public async Task ExportAsync(string inputPath, string outputPath, ExportParams param, CancellationToken cancellationToken = default)
        {
            await Task.Run(() =>
            {
                GdalManager.EnsureInitialized();
                EnsureOutputDirectory(outputPath);

                ReportProgress(5, "正在打开栅格文件...");

                using var ds = Gdal.Open(inputPath, Access.GA_ReadOnly);
                if (ds == null)
                    throw new InvalidOperationException($"无法打开文件: {inputPath}");

                int width = ds.RasterXSize;
                int height = ds.RasterYSize;
                int bandCount = ds.RasterCount;

                // 获取地理变换
                double[] geoTransform = new double[6];
                ds.GetGeoTransform(geoTransform);

                // 确定要导出的波段
                int startBand = param.BandIndex > 0 ? param.BandIndex : 1;
                int endBand = param.BandIndex > 0 ? param.BandIndex : bandCount;

                ReportProgress(10, "正在读取栅格数据...");

                // 根据格式导出
                switch (param.Format)
                {
                    case ExportFormat.XLSX:
                        ExportToExcel(ds, outputPath, param, geoTransform, width, height, startBand, endBand, cancellationToken);
                        break;
                    case ExportFormat.CSV:
                    case ExportFormat.TXT:
                        ExportToText(ds, outputPath, param, geoTransform, width, height, startBand, endBand, cancellationToken);
                        break;
                }

                ReportProgress(100, "导出完成");
            }, cancellationToken);
        }

        /// <summary>
        /// 导出到Excel
        /// </summary>
        private void ExportToExcel(Dataset ds, string outputPath, ExportParams param,
            double[] geoTransform, int width, int height, int startBand, int endBand,
            CancellationToken cancellationToken)
        {
            using var workbook = new XLWorkbook();
            var worksheet = workbook.Worksheets.Add("RasterData");

            // 写入表头
            int col = 1;
            if (param.IncludeRowCol)
            {
                worksheet.Cell(1, col++).Value = "Row";
                worksheet.Cell(1, col++).Value = "Col";
            }
            if (param.IncludeCoordinates)
            {
                worksheet.Cell(1, col++).Value = "X";
                worksheet.Cell(1, col++).Value = "Y";
            }
            
            for (int b = startBand; b <= endBand; b++)
            {
                worksheet.Cell(1, col++).Value = $"Band{b}";
            }

            // 读取每个波段的数据
            var bandData = new double[endBand - startBand + 1][];
            var noDataValues = new double?[endBand - startBand + 1];

            for (int b = startBand; b <= endBand; b++)
            {
                using var band = ds.GetRasterBand(b);
                bandData[b - startBand] = new double[width * height];
                band.ReadRaster(0, 0, width, height, bandData[b - startBand], width, height, 0, 0);

                double noData;
                int hasNoData;
                band.GetNoDataValue(out noData, out hasNoData);
                noDataValues[b - startBand] = hasNoData != 0 ? noData : null;
            }

            // 写入数据
            int row = 2;
            int totalPixels = (height / param.SampleInterval) * (width / param.SampleInterval);
            int processed = 0;

            for (int y = 0; y < height; y += param.SampleInterval)
            {
                cancellationToken.ThrowIfCancellationRequested();

                for (int x = 0; x < width; x += param.SampleInterval)
                {
                    int idx = y * width + x;

                    // 检查是否跳过NoData
                    if (param.SkipNoData)
                    {
                        bool isNoData = false;
                        for (int b = 0; b < bandData.Length; b++)
                        {
                            if (noDataValues[b].HasValue && 
                                Math.Abs(bandData[b][idx] - noDataValues[b].Value) < 1e-10)
                            {
                                isNoData = true;
                                break;
                            }
                        }
                        if (isNoData) continue;
                    }

                    col = 1;

                    if (param.IncludeRowCol)
                    {
                        worksheet.Cell(row, col++).Value = y;
                        worksheet.Cell(row, col++).Value = x;
                    }

                    if (param.IncludeCoordinates)
                    {
                        double geoX = geoTransform[0] + x * geoTransform[1] + y * geoTransform[2];
                        double geoY = geoTransform[3] + x * geoTransform[4] + y * geoTransform[5];
                        worksheet.Cell(row, col++).Value = geoX;
                        worksheet.Cell(row, col++).Value = geoY;
                    }

                    for (int b = 0; b < bandData.Length; b++)
                    {
                        worksheet.Cell(row, col++).Value = bandData[b][idx];
                    }

                    row++;
                    processed++;

                    if (processed % 10000 == 0)
                    {
                        ReportProgress(10 + 80.0 * processed / totalPixels, $"已处理 {processed}/{totalPixels} 像素");
                    }
                }
            }

            ReportProgress(90, "正在保存Excel文件...");
            workbook.SaveAs(outputPath);
        }

        /// <summary>
        /// 导出到文本文件 (CSV/TXT)
        /// </summary>
        private void ExportToText(Dataset ds, string outputPath, ExportParams param,
            double[] geoTransform, int width, int height, int startBand, int endBand,
            CancellationToken cancellationToken)
        {
            string delimiter = param.Delimiter;

            using var writer = new StreamWriter(outputPath, false, Encoding.UTF8);

            // 写入表头
            var headers = new System.Collections.Generic.List<string>();
            if (param.IncludeRowCol)
            {
                headers.Add("Row");
                headers.Add("Col");
            }
            if (param.IncludeCoordinates)
            {
                headers.Add("X");
                headers.Add("Y");
            }
            for (int b = startBand; b <= endBand; b++)
            {
                headers.Add($"Band{b}");
            }
            writer.WriteLine(string.Join(delimiter, headers));

            // 读取波段数据
            var bandData = new double[endBand - startBand + 1][];
            var noDataValues = new double?[endBand - startBand + 1];

            for (int b = startBand; b <= endBand; b++)
            {
                using var band = ds.GetRasterBand(b);
                bandData[b - startBand] = new double[width * height];
                band.ReadRaster(0, 0, width, height, bandData[b - startBand], width, height, 0, 0);

                double noData;
                int hasNoData;
                band.GetNoDataValue(out noData, out hasNoData);
                noDataValues[b - startBand] = hasNoData != 0 ? noData : null;
            }

            // 写入数据
            int totalPixels = (height / param.SampleInterval) * (width / param.SampleInterval);
            int processed = 0;
            var values = new System.Collections.Generic.List<string>();

            for (int y = 0; y < height; y += param.SampleInterval)
            {
                cancellationToken.ThrowIfCancellationRequested();

                for (int x = 0; x < width; x += param.SampleInterval)
                {
                    int idx = y * width + x;

                    // 检查NoData
                    if (param.SkipNoData)
                    {
                        bool isNoData = false;
                        for (int b = 0; b < bandData.Length; b++)
                        {
                            if (noDataValues[b].HasValue &&
                                Math.Abs(bandData[b][idx] - noDataValues[b].Value) < 1e-10)
                            {
                                isNoData = true;
                                break;
                            }
                        }
                        if (isNoData) continue;
                    }

                    values.Clear();

                    if (param.IncludeRowCol)
                    {
                        values.Add(y.ToString());
                        values.Add(x.ToString());
                    }

                    if (param.IncludeCoordinates)
                    {
                        double geoX = geoTransform[0] + x * geoTransform[1] + y * geoTransform[2];
                        double geoY = geoTransform[3] + x * geoTransform[4] + y * geoTransform[5];
                        values.Add(geoX.ToString("F6"));
                        values.Add(geoY.ToString("F6"));
                    }

                    for (int b = 0; b < bandData.Length; b++)
                    {
                        values.Add(bandData[b][idx].ToString("G"));
                    }

                    writer.WriteLine(string.Join(delimiter, values));
                    processed++;

                    if (processed % 10000 == 0)
                    {
                        ReportProgress(10 + 80.0 * processed / totalPixels, $"已处理 {processed}/{totalPixels} 像素");
                    }
                }
            }
        }
    }
}
