using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using RSImageProcessor.Core;
using RSImageProcessor.DataStructures;
using RSImageProcessor.Models;
using SkiaSharp;

namespace RSImageProcessor.ViewModels
{
    /// <summary>
    /// 主视图模型
    /// </summary>
    public partial class MainViewModel : ViewModelBase
    {
        private readonly RasterReader _rasterReader;
        private readonly ImageRenderer _imageRenderer;

        #region 属性

        [ObservableProperty]
        private RasterImage? _currentImage;

        [ObservableProperty]
        private SKBitmap? _displayBitmap;

        [ObservableProperty]
        private double _zoomLevel = 1.0;

        [ObservableProperty]
        private double _offsetX = 0;

        [ObservableProperty]
        private double _offsetY = 0;

        [ObservableProperty]
        private string _cursorPosition = "X: -- Y: --";

        [ObservableProperty]
        private string _pixelValue = "原值: --\n显示值: --";

        [ObservableProperty]
        private string _geoCoordinate = "坐标: --";

        [ObservableProperty]
        private string _imageInfo = "未打开图像";

        [ObservableProperty]
        private bool _isImageLoaded;

        [ObservableProperty]
        private ObservableCollection<RasterImage> _openedImages = new();

        [ObservableProperty]
        private int _selectedBandIndex = 1;

        [ObservableProperty]
        private RenderMode _currentRenderMode = RenderMode.Grayscale;

        [ObservableProperty]
        private StretchType _currentStretchType = StretchType.MinMax;

        [ObservableProperty]
        private double _progress;

        [ObservableProperty]
        private string _progressText = "";

        [ObservableProperty]
        private bool _showProgress;

        #endregion

        #region 缩放相关常量

        public const double MinZoom = 0.01;
        public const double MaxZoom = 100.0;
        public const double ZoomStep = 1.2;

        #endregion

        #region 视口尺寸

        private int _viewportWidth = 1920;
        private int _viewportHeight = 1080;

        /// <summary>
        /// 更新视口尺寸（由View调用）
        /// </summary>
        public void UpdateViewportSize(int width, int height)
        {
            if (width > 0 && height > 0)
            {
                _viewportWidth = width;
                _viewportHeight = height;
            }
        }

        #endregion

        public MainViewModel()
        {
            _rasterReader = new RasterReader();
            _imageRenderer = new ImageRenderer();

            // 初始化GDAL
            Task.Run(() =>
            {
                try
                {
                    GdalManager.Initialize();
                    Application.Current?.Dispatcher.Invoke(() =>
                    {
                        StatusMessage = $"GDAL {GdalManager.Version} 已就绪";
                    });
                }
                catch (Exception ex)
                {
                    Application.Current?.Dispatcher.Invoke(() =>
                    {
                        StatusMessage = $"GDAL初始化失败: {ex.Message}";
                    });
                }
            });
        }

        #region 命令

        /// <summary>
        /// 打开文件命令
        /// </summary>
        [RelayCommand]
        private async Task OpenFileAsync()
        {
            var dialog = new OpenFileDialog
            {
                Title = "打开遥感图像",
                Filter = "遥感图像文件|*.tif;*.tiff;*.img;*.hdf;*.nc;*.jp2;*.dat;*.bsq;*.bil;*.bip|" +
                        "GeoTIFF文件|*.tif;*.tiff|" +
                        "ERDAS Imagine|*.img|" +
                        "ENVI文件|*.dat;*.bsq;*.bil;*.bip|" +
                        "HDF文件|*.hdf;*.hdf4;*.hdf5;*.h5|" +
                        "NetCDF文件|*.nc;*.nc4|" +
                        "所有文件|*.*",
                Multiselect = false
            };

            if (dialog.ShowDialog() == true)
            {
                await OpenImageAsync(dialog.FileName);
            }
        }

        /// <summary>
        /// 从指定路径打开图像（供外部调用，如拖放）
        /// </summary>
        public async Task OpenImageFromPathAsync(string filePath)
        {
            await OpenImageAsync(filePath);
        }

        /// <summary>
        /// 打开图像
        /// </summary>
        private async Task OpenImageAsync(string filePath)
        {
            // 先关闭之前的图像
            if (CurrentImage != null)
            {
                CloseCurrentImage();
            }

            ShowProgress = true;
            Progress = 0;
            ProgressText = "正在打开文件...";

            try
            {
                await Task.Run(() =>
                {
                    Application.Current?.Dispatcher.Invoke(() =>
                    {
                        StatusMessage = $"正在打开: {Path.GetFileName(filePath)}...";
                        Progress = 10;
                        ProgressText = "正在读取图像元数据...";
                    });

                    // 打开图像
                    var image = _rasterReader.Open(filePath);

                    Application.Current?.Dispatcher.Invoke(() =>
                    {
                        Progress = 30;
                        ProgressText = "正在配置显示参数...";
                    });

                    Application.Current?.Dispatcher.Invoke(() =>
                    {
                        CurrentImage = image;
                        OpenedImages.Add(image);
                        IsImageLoaded = true;

                        // 根据波段数自动设置渲染模式
                        if (image.BandCount >= 3)
                        {
                            // 多波段图像默认使用RGB彩色合成
                            image.DisplaySettings.RenderMode = RenderMode.RGB;
                            // 设置默认RGB波段（如果是4波段以上，可能是Landsat等，使用4,3,2）
                            if (image.BandCount >= 4)
                            {
                                image.SetRGBBands(4, 3, 2);  // 假彩色合成
                            }
                            else
                            {
                                image.SetRGBBands(1, 2, 3);  // 真彩色合成
                            }
                            CurrentRenderMode = RenderMode.RGB;
                        }
                        else
                        {
                            // 单波段或双波段使用灰度
                            image.DisplaySettings.RenderMode = RenderMode.Grayscale;
                            image.SetGrayscale(1);
                            CurrentRenderMode = RenderMode.Grayscale;
                        }

                        Progress = 50;
                        ProgressText = "正在更新图像信息...";

                        // 更新图像信息
                        UpdateImageInfo();

                        Progress = 60;
                        ProgressText = "正在生成预览图像...";
                    });

                    // 生成预览（在后台线程）
                    Application.Current?.Dispatcher.Invoke(() =>
                    {
                        GeneratePreviewWithProgress();
                    });

                    Application.Current?.Dispatcher.Invoke(() =>
                    {
                        Progress = 95;
                        ProgressText = "正在调整视图...";

                        // 适应窗口
                        ZoomToFit();

                        Progress = 100;
                        ProgressText = "加载完成";
                        StatusMessage = $"已打开: {image.FileName} ({image.Metadata.DimensionDisplay})";
                    });
                });
            }
            finally
            {
                await Task.Delay(300); // 短暂显示完成状态
                ShowProgress = false;
            }
        }

        /// <summary>
        /// 关闭当前图像
        /// </summary>
        [RelayCommand]
        private void CloseImage()
        {
            CloseCurrentImage();
        }

        /// <summary>
        /// 关闭当前图像（内部方法）
        /// </summary>
        private void CloseCurrentImage()
        {
            if (CurrentImage != null)
            {
                OpenedImages.Remove(CurrentImage);
                CurrentImage.Dispose();
                CurrentImage = null;
            }
            
            if (DisplayBitmap != null)
            {
                DisplayBitmap.Dispose();
                DisplayBitmap = null;
            }
            
            // 重置状态
            IsImageLoaded = false;
            ImageInfo = "未打开图像";
            ZoomLevel = 1.0;
            OffsetX = 0;
            OffsetY = 0;
            _lastPreviewZoom = 0;
            
            // 重置鼠标信息
            CursorPosition = "像素: --";
            GeoCoordinate = "坐标: --";
            PixelValue = "原值: --\n显示值: --";
            
            // 释放定时器
            _zoomDebounceTimer?.Dispose();
            _zoomDebounceTimer = null;
            _panDebounceTimer?.Dispose();
            _panDebounceTimer = null;
            
            // 强制GC回收
            GC.Collect();
            GC.WaitForPendingFinalizers();
            
            StatusMessage = "图像已关闭";
        }

        /// <summary>
        /// 放大
        /// </summary>
        [RelayCommand]
        private void ZoomIn()
        {
            ZoomLevel = Math.Min(MaxZoom, ZoomLevel * ZoomStep);
            UpdatePreviewForZoom();
        }

        /// <summary>
        /// 缩小
        /// </summary>
        [RelayCommand]
        private void ZoomOut()
        {
            ZoomLevel = Math.Max(MinZoom, ZoomLevel / ZoomStep);
            UpdatePreviewForZoom();
        }

        /// <summary>
        /// 适应窗口
        /// </summary>
        [RelayCommand]
        private void ZoomToFit()
        {
            if (CurrentImage == null) return;

            // 使用实际视口尺寸
            double viewportWidth = _viewportWidth > 0 ? _viewportWidth : 800;
            double viewportHeight = _viewportHeight > 0 ? _viewportHeight : 600;

            double scaleX = viewportWidth / CurrentImage.Width;
            double scaleY = viewportHeight / CurrentImage.Height;
            ZoomLevel = Math.Min(scaleX, scaleY) * 0.9;

            OffsetX = 0;
            OffsetY = 0;
        }

        /// <summary>
        /// 1:1显示
        /// </summary>
        [RelayCommand]
        private void ZoomToActual()
        {
            ZoomLevel = 1.0;
            OffsetX = 0;
            OffsetY = 0;
            // 1:1显示时强制更新到高分辨率
            _lastPreviewZoom = 0;
            UpdatePreviewForZoom();
        }

        /// <summary>
        /// 刷新显示
        /// </summary>
        [RelayCommand]
        private void RefreshDisplay()
        {
            if (CurrentImage != null)
            {
                _lastPreviewZoom = 0; // 强制刷新
                GeneratePreview();
            }
        }

        /// <summary>
        /// 设置RGB波段
        /// </summary>
        [RelayCommand]
        private void SetRGBBands(string bands)
        {
            if (CurrentImage == null) return;

            var parts = bands.Split(',');
            if (parts.Length == 3 &&
                int.TryParse(parts[0], out int r) &&
                int.TryParse(parts[1], out int g) &&
                int.TryParse(parts[2], out int b))
            {
                CurrentImage.SetRGBBands(r, g, b);
                CurrentRenderMode = RenderMode.RGB;
                GeneratePreview();
            }
        }

        /// <summary>
        /// 设置灰度显示
        /// </summary>
        [RelayCommand]
        private void SetGrayscale(int bandIndex)
        {
            if (CurrentImage == null) return;

            CurrentImage.SetGrayscale(bandIndex);
            CurrentRenderMode = RenderMode.Grayscale;
            SelectedBandIndex = bandIndex;
            GeneratePreview();
        }

        /// <summary>
        /// 坐标转换命令
        /// </summary>
        [RelayCommand]
        private void CoordinateConvert()
        {
            if (CurrentImage == null)
            {
                MessageBox.Show("请先打开图像", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dialog = new Views.Dialogs.CoordinateConvertDialog(CurrentImage.FilePath);
            dialog.Owner = Application.Current.MainWindow;
            dialog.ShowDialog();
        }

        /// <summary>
        /// 裁剪命令
        /// </summary>
        [RelayCommand]
        private void ClipRaster()
        {
            if (CurrentImage == null)
            {
                MessageBox.Show("请先打开图像", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dialog = new Views.Dialogs.ClipDialog(CurrentImage.FilePath);
            dialog.Owner = Application.Current.MainWindow;
            dialog.ShowDialog();
        }

        /// <summary>
        /// 重分类命令
        /// </summary>
        [RelayCommand]
        private void Reclassify()
        {
            if (CurrentImage == null)
            {
                MessageBox.Show("请先打开图像", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dialog = new Views.Dialogs.ReclassifyDialog(CurrentImage.FilePath);
            dialog.Owner = Application.Current.MainWindow;
            dialog.ShowDialog();
        }

        /// <summary>
        /// 插值命令
        /// </summary>
        [RelayCommand]
        private void Interpolate()
        {
            if (CurrentImage == null)
            {
                MessageBox.Show("请先打开图像", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dialog = new Views.Dialogs.InterpolationDialog(CurrentImage.FilePath);
            dialog.Owner = Application.Current.MainWindow;
            dialog.ShowDialog();
        }

        /// <summary>
        /// 坡度计算命令
        /// </summary>
        [RelayCommand]
        private void CalculateSlope()
        {
            if (CurrentImage == null)
            {
                MessageBox.Show("请先打开图像", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dialog = new Views.Dialogs.SlopeDialog(CurrentImage.FilePath);
            dialog.Owner = Application.Current.MainWindow;
            dialog.ShowDialog();
        }

        /// <summary>
        /// 导出数据命令
        /// </summary>
        [RelayCommand]
        private void ExportData()
        {
            if (CurrentImage == null)
            {
                MessageBox.Show("请先打开图像", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dialog = new Views.Dialogs.ExportDialog(CurrentImage.FilePath);
            dialog.Owner = Application.Current.MainWindow;
            dialog.ShowDialog();
        }

        /// <summary>
        /// 关于命令
        /// </summary>
        [RelayCommand]
        private void ShowAbout()
        {
            MessageBox.Show(
                "遥感图像处理系统 v1.0\n\n" +
                "基于WPF + HandyControl + GDAL\n\n" +
                "支持的功能：\n" +
                "• 遥感图像快速预览\n" +
                "• 鼠标滚轮缩放\n" +
                "• 坐标系转换\n" +
                "• 栅格裁剪\n" +
                "• 重分类\n" +
                "• 插值重采样\n" +
                "• 坡度计算\n" +
                "• 数据导出",
                "关于",
                MessageBoxButton.OK,
                MessageBoxImage.Information
            );
        }

        #endregion

        #region 辅助方法

        /// <summary>
        /// 生成预览图像（快速加载用小尺寸）
        /// </summary>
        private void GeneratePreview()
        {
            if (CurrentImage == null) return;

            try
            {
                DisplayBitmap?.Dispose();
                // 初始加载用视口尺寸，保证快速
                int maxPreviewSize = Math.Max(_viewportWidth, _viewportHeight);
                maxPreviewSize = Math.Max(1024, Math.Min(2048, maxPreviewSize));
                DisplayBitmap = _rasterReader.GeneratePreview(CurrentImage, maxPreviewSize);
                CurrentImage.PreviewImage = DisplayBitmap;
                _lastPreviewZoom = ZoomLevel;
            }
            catch (Exception ex)
            {
                StatusMessage = $"预览生成失败: {ex.Message}";
            }
        }

        /// <summary>
        /// 生成预览图像（带进度，快速加载）
        /// </summary>
        private void GeneratePreviewWithProgress()
        {
            if (CurrentImage == null) return;

            try
            {
                DisplayBitmap?.Dispose();
                
                Progress = 65;
                ProgressText = "正在读取栅格数据...";
                
                // 初始加载用视口尺寸，保证快速
                int maxPreviewSize = Math.Max(_viewportWidth, _viewportHeight);
                maxPreviewSize = Math.Max(1024, Math.Min(2048, maxPreviewSize));
                
                Progress = 75;
                ProgressText = "正在渲染预览...";
                
                DisplayBitmap = _rasterReader.GeneratePreview(CurrentImage, maxPreviewSize);
                CurrentImage.PreviewImage = DisplayBitmap;
                _lastPreviewZoom = ZoomLevel;
                
                Progress = 90;
                ProgressText = "预览生成完成";
            }
            catch (Exception ex)
            {
                StatusMessage = $"预览生成失败: {ex.Message}";
            }
        }

        /// <summary>
        /// 更新图像信息
        /// </summary>
        private void UpdateImageInfo()
        {
            if (CurrentImage == null)
            {
                ImageInfo = "未打开图像";
                return;
            }

            var meta = CurrentImage.Metadata;
            ImageInfo = $"{meta.FileName}\n" +
                       $"尺寸: {meta.DimensionDisplay}\n" +
                       $"分辨率: {meta.ResolutionDisplay}\n" +
                       $"坐标系: {meta.CoordinateSystem}\n" +
                       $"文件大小: {meta.FileSizeDisplay}";
        }

        /// <summary>
        /// 更新鼠标位置信息
        /// </summary>
        /// <param name="previewX">预览图像上的X坐标</param>
        /// <param name="previewY">预览图像上的Y坐标</param>
        public void UpdateMousePosition(double previewX, double previewY)
        {
            if (CurrentImage == null || CurrentImage.PreviewScale <= 0)
            {
                CursorPosition = "像素: --";
                GeoCoordinate = "坐标: --";
                PixelValue = "原值: --\n显示值: --";
                return;
            }

            // 将预览图像坐标转换为原始图像坐标
            int px = (int)(previewX / CurrentImage.PreviewScale);
            int py = (int)(previewY / CurrentImage.PreviewScale);

            if (px >= 0 && px < CurrentImage.Width && py >= 0 && py < CurrentImage.Height)
            {
                CursorPosition = $"像素: ({px}, {py})";

                // 获取地理坐标
                try
                {
                    var (geoX, geoY) = CurrentImage.Metadata.GetGeoCoordinate(px, py);
                    if (CurrentImage.CRS.IsGeographic)
                    {
                        GeoCoordinate = $"经纬度: ({geoX:F6}°, {geoY:F6}°)";
                    }
                    else
                    {
                        GeoCoordinate = $"坐标: ({geoX:F2}, {geoY:F2})";
                    }
                }
                catch
                {
                    GeoCoordinate = "坐标: --";
                }

                // 获取像素值（原始值和拉伸后的显示值）
                try
                {
                    var result = _rasterReader.GetPixelValuesWithStretch(px, py, CurrentImage.DisplaySettings);
                    if (result.HasValue)
                    {
                        var (originalValues, stretchedValues) = result.Value;

                        if (originalValues.Length == 1)
                        {
                            // 单波段
                            PixelValue = $"原值: {originalValues[0]:F2}\n显示值: {stretchedValues[0]}";
                        }
                        else if (originalValues.Length >= 3)
                        {
                            // RGB/多波段 - 显示前三个波段
                            PixelValue = $"原值: R={originalValues[0]:F1} G={originalValues[1]:F1} B={originalValues[2]:F1}\n" +
                                        $"显示值: R={stretchedValues[0]} G={stretchedValues[1]} B={stretchedValues[2]}";
                        }
                        else
                        {
                            // 其他情况
                            string origStr = string.Join(", ", Array.ConvertAll(originalValues, v => v.ToString("F1")));
                            string stretchStr = string.Join(", ", stretchedValues);
                            PixelValue = $"原值: ({origStr})\n显示值: ({stretchStr})";
                        }
                    }
                    else
                    {
                        PixelValue = "原值: --\n显示值: --";
                    }
                }
                catch
                {
                    PixelValue = "原值: --\n显示值: --";
                }
            }
            else
            {
                CursorPosition = "像素: --";
                GeoCoordinate = "坐标: --";
                PixelValue = "原值: --\n显示值: --";
            }
        }

        /// <summary>
        /// 处理滚轮缩放
        /// </summary>
        public void HandleMouseWheel(double delta, double mouseX, double mouseY)
        {
            double oldZoom = ZoomLevel;

            if (delta > 0)
                ZoomLevel = Math.Min(MaxZoom, ZoomLevel * ZoomStep);
            else
                ZoomLevel = Math.Max(MinZoom, ZoomLevel / ZoomStep);

            // 以鼠标位置为中心缩放
            double zoomRatio = ZoomLevel / oldZoom;
            OffsetX = mouseX - (mouseX - OffsetX) * zoomRatio;
            OffsetY = mouseY - (mouseY - OffsetY) * zoomRatio;

            // 动态分辨率更新：当缩放变化显著时，重新生成合适分辨率的预览
            UpdatePreviewForZoom();
        }

        // 上次更新预览的缩放级别
        private double _lastPreviewZoom = 0;
        // 防抖定时器
        private System.Threading.Timer? _zoomDebounceTimer;

        /// <summary>
        /// 根据缩放级别更新预览分辨率（带防抖）
        /// </summary>
        private void UpdatePreviewForZoom()
        {
            if (CurrentImage == null) return;

            // 1:1或放大时，每次缩放都更新
            if (ZoomLevel >= 0.8)
            {
                _zoomDebounceTimer?.Dispose();
                _zoomDebounceTimer = new System.Threading.Timer(_ =>
                {
                    Application.Current?.Dispatcher.Invoke(() =>
                    {
                        RegeneratePreviewAtCurrentZoom();
                    });
                }, null, 150, System.Threading.Timeout.Infinite);
                return;
            }

            // 缩小时：缩放变化超过30%时更新
            double zoomRatio = _lastPreviewZoom > 0 ? ZoomLevel / _lastPreviewZoom : double.MaxValue;
            if (zoomRatio > 0.7 && zoomRatio < 1.4) return;

            _zoomDebounceTimer?.Dispose();
            _zoomDebounceTimer = new System.Threading.Timer(_ =>
            {
                Application.Current?.Dispatcher.Invoke(() =>
                {
                    RegeneratePreviewAtCurrentZoom();
                });
            }, null, 200, System.Threading.Timeout.Infinite);
        }

        /// <summary>
        /// 以当前缩放级别重新生成预览
        /// </summary>
        private void RegeneratePreviewAtCurrentZoom()
        {
            if (CurrentImage == null) return;

            try
            {
                int viewportWidth = _viewportWidth > 0 ? _viewportWidth : 1920;
                int viewportHeight = _viewportHeight > 0 ? _viewportHeight : 1080;

                // 传入偏移量支持区域加载
                var newBitmap = _rasterReader.GenerateViewAtZoomWithOffset(
                    CurrentImage, ZoomLevel, viewportWidth, viewportHeight, OffsetX, OffsetY);
                
                var oldBitmap = DisplayBitmap;
                DisplayBitmap = newBitmap;
                CurrentImage.PreviewImage = newBitmap;
                oldBitmap?.Dispose();

                _lastPreviewZoom = ZoomLevel;
                StatusMessage = $"分辨率: {newBitmap.Width}×{newBitmap.Height} | 缩放: {ZoomLevel:P0}";
            }
            catch (Exception ex)
            {
                StatusMessage = $"更新预览失败: {ex.Message}";
            }
        }

        /// <summary>
        /// 处理拖拽平移
        /// </summary>
        public void HandlePan(double deltaX, double deltaY)
        {
            OffsetX += deltaX;
            OffsetY += deltaY;
            
            // 高缩放时平移需要更新区域
            if (ZoomLevel >= 1.0)
            {
                UpdatePreviewForPan();
            }
        }

        // 平移防抖定时器
        private System.Threading.Timer? _panDebounceTimer;

        /// <summary>
        /// 平移时更新预览（带防抖）
        /// </summary>
        private void UpdatePreviewForPan()
        {
            if (CurrentImage == null || ZoomLevel < 1.0) return;

            _panDebounceTimer?.Dispose();
            _panDebounceTimer = new System.Threading.Timer(_ =>
            {
                Application.Current?.Dispatcher.Invoke(() =>
                {
                    RegeneratePreviewAtCurrentZoom();
                });
            }, null, 100, System.Threading.Timeout.Infinite);
        }

        #endregion

        /// <summary>
        /// 清理资源
        /// </summary>
        public void Cleanup()
        {
            foreach (var image in OpenedImages)
            {
                image.Dispose();
            }
            OpenedImages.Clear();
            _rasterReader.Dispose();
            DisplayBitmap?.Dispose();
        }
    }
}