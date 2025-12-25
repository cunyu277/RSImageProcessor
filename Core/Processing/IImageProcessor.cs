using System;
using System.Threading;
using System.Threading.Tasks;
using RSImageProcessor.Models;

namespace RSImageProcessor.Core.Processing
{
    /// <summary>
    /// 处理进度事件参数
    /// </summary>
    public class ProcessingProgressEventArgs : EventArgs
    {
        /// <summary>
        /// 当前进度 (0-100)
        /// </summary>
        public double Progress { get; set; }

        /// <summary>
        /// 当前处理的文件
        /// </summary>
        public string CurrentFile { get; set; } = string.Empty;

        /// <summary>
        /// 状态消息
        /// </summary>
        public string Message { get; set; } = string.Empty;

        /// <summary>
        /// 已处理数量
        /// </summary>
        public int ProcessedCount { get; set; }

        /// <summary>
        /// 总数量
        /// </summary>
        public int TotalCount { get; set; }
    }

    /// <summary>
    /// 图像处理器接口
    /// </summary>
    public interface IImageProcessor
    {
        /// <summary>
        /// 处理器名称
        /// </summary>
        string Name { get; }

        /// <summary>
        /// 处理器描述
        /// </summary>
        string Description { get; }

        /// <summary>
        /// 进度变化事件
        /// </summary>
        event EventHandler<ProcessingProgressEventArgs>? ProgressChanged;

        /// <summary>
        /// 处理单个文件
        /// </summary>
        /// <param name="inputPath">输入文件路径</param>
        /// <param name="outputPath">输出文件路径</param>
        /// <param name="cancellationToken">取消令牌</param>
        Task ProcessAsync(string inputPath, string outputPath, CancellationToken cancellationToken = default);

        /// <summary>
        /// 批量处理文件
        /// </summary>
        /// <param name="inputPaths">输入文件路径列表</param>
        /// <param name="outputDirectory">输出目录</param>
        /// <param name="cancellationToken">取消令牌</param>
        Task ProcessBatchAsync(string[] inputPaths, string outputDirectory, CancellationToken cancellationToken = default);

        /// <summary>
        /// 验证输入
        /// </summary>
        bool ValidateInput(string inputPath, out string errorMessage);
    }

    /// <summary>
    /// 图像处理器基类
    /// </summary>
    public abstract class ImageProcessorBase : IImageProcessor
    {
        public abstract string Name { get; }
        public abstract string Description { get; }

        public event EventHandler<ProcessingProgressEventArgs>? ProgressChanged;

        /// <summary>
        /// 报告进度
        /// </summary>
        protected void ReportProgress(double progress, string message = "", string currentFile = "", int processed = 0, int total = 0)
        {
            ProgressChanged?.Invoke(this, new ProcessingProgressEventArgs
            {
                Progress = progress,
                Message = message,
                CurrentFile = currentFile,
                ProcessedCount = processed,
                TotalCount = total
            });
        }

        public abstract Task ProcessAsync(string inputPath, string outputPath, CancellationToken cancellationToken = default);

        /// <summary>
        /// 批量处理（默认实现）
        /// </summary>
        public virtual async Task ProcessBatchAsync(string[] inputPaths, string outputDirectory, CancellationToken cancellationToken = default)
        {
            if (!System.IO.Directory.Exists(outputDirectory))
            {
                System.IO.Directory.CreateDirectory(outputDirectory);
            }

            int total = inputPaths.Length;
            for (int i = 0; i < total; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                string inputPath = inputPaths[i];
                string outputPath = System.IO.Path.Combine(outputDirectory, System.IO.Path.GetFileName(inputPath));

                ReportProgress((i * 100.0) / total, $"处理中 ({i + 1}/{total})", inputPath, i, total);

                await ProcessAsync(inputPath, outputPath, cancellationToken);
            }

            ReportProgress(100, "批量处理完成", "", total, total);
        }

        public virtual bool ValidateInput(string inputPath, out string errorMessage)
        {
            if (string.IsNullOrEmpty(inputPath))
            {
                errorMessage = "输入路径不能为空";
                return false;
            }

            if (!System.IO.File.Exists(inputPath))
            {
                errorMessage = $"文件不存在: {inputPath}";
                return false;
            }

            errorMessage = string.Empty;
            return true;
        }

        /// <summary>
        /// 确保输出目录存在
        /// </summary>
        protected void EnsureOutputDirectory(string outputPath)
        {
            string? dir = System.IO.Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
            {
                System.IO.Directory.CreateDirectory(dir);
            }
        }
    }
}
