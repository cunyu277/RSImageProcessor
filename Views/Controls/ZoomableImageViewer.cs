using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RSImageProcessor.Views.Controls
{
    /// <summary>
    /// 交互模式
    /// </summary>
    public enum InteractionMode
    {
        /// <summary>
        /// 平移模式
        /// </summary>
        Pan,
        /// <summary>
        /// 选择模式（画框）
        /// </summary>
        Select
    }

    /// <summary>
    /// 选择框完成事件参数
    /// </summary>
    public class SelectionCompletedEventArgs : EventArgs
    {
        /// <summary>
        /// 选择框在图像上的位置（像素坐标）
        /// </summary>
        public Rect ImageRect { get; set; }

        /// <summary>
        /// 起始X（像素）
        /// </summary>
        public int StartX => (int)ImageRect.X;

        /// <summary>
        /// 起始Y（像素）
        /// </summary>
        public int StartY => (int)ImageRect.Y;

        /// <summary>
        /// 宽度（像素）
        /// </summary>
        public int Width => (int)ImageRect.Width;

        /// <summary>
        /// 高度（像素）
        /// </summary>
        public int Height => (int)ImageRect.Height;
    }

    /// <summary>
    /// 可缩放的图像查看器控件
    /// 支持滚轮缩放和拖拽平移
    /// </summary>
    public class ZoomableImageViewer : SKElement
    {
        #region 依赖属性

        public static readonly DependencyProperty SourceProperty =
            DependencyProperty.Register(nameof(Source), typeof(SKBitmap), typeof(ZoomableImageViewer),
                new PropertyMetadata(null, OnSourceChanged));

        public static readonly DependencyProperty ZoomLevelProperty =
            DependencyProperty.Register(nameof(ZoomLevel), typeof(double), typeof(ZoomableImageViewer),
                new PropertyMetadata(1.0, OnZoomChanged));

        public static readonly DependencyProperty OffsetXProperty =
            DependencyProperty.Register(nameof(OffsetX), typeof(double), typeof(ZoomableImageViewer),
                new PropertyMetadata(0.0, OnOffsetChanged));

        public static readonly DependencyProperty OffsetYProperty =
            DependencyProperty.Register(nameof(OffsetY), typeof(double), typeof(ZoomableImageViewer),
                new PropertyMetadata(0.0, OnOffsetChanged));

        public static readonly DependencyProperty MinZoomProperty =
            DependencyProperty.Register(nameof(MinZoom), typeof(double), typeof(ZoomableImageViewer),
                new PropertyMetadata(0.01));

        public static readonly DependencyProperty MaxZoomProperty =
            DependencyProperty.Register(nameof(MaxZoom), typeof(double), typeof(ZoomableImageViewer),
                new PropertyMetadata(100.0));

        public static readonly DependencyProperty ZoomStepProperty =
            DependencyProperty.Register(nameof(ZoomStep), typeof(double), typeof(ZoomableImageViewer),
                new PropertyMetadata(1.2));

        public static readonly DependencyProperty BackgroundColorProperty =
            DependencyProperty.Register(nameof(BackgroundColor), typeof(SKColor), typeof(ZoomableImageViewer),
                new PropertyMetadata(new SKColor(45, 45, 48)));

        public static readonly DependencyProperty ShowGridProperty =
            DependencyProperty.Register(nameof(ShowGrid), typeof(bool), typeof(ZoomableImageViewer),
                new PropertyMetadata(false, OnVisualPropertyChanged));

        public static readonly DependencyProperty InteractionModeProperty =
            DependencyProperty.Register(nameof(InteractionMode), typeof(InteractionMode), typeof(ZoomableImageViewer),
                new PropertyMetadata(InteractionMode.Pan, OnInteractionModeChanged));

        #endregion

        #region 属性

        /// <summary>
        /// 图像源
        /// </summary>
        public SKBitmap? Source
        {
            get => (SKBitmap?)GetValue(SourceProperty);
            set => SetValue(SourceProperty, value);
        }

        /// <summary>
        /// 缩放级别
        /// </summary>
        public double ZoomLevel
        {
            get => (double)GetValue(ZoomLevelProperty);
            set => SetValue(ZoomLevelProperty, Math.Clamp(value, MinZoom, MaxZoom));
        }

        /// <summary>
        /// X方向偏移
        /// </summary>
        public double OffsetX
        {
            get => (double)GetValue(OffsetXProperty);
            set => SetValue(OffsetXProperty, value);
        }

        /// <summary>
        /// Y方向偏移
        /// </summary>
        public double OffsetY
        {
            get => (double)GetValue(OffsetYProperty);
            set => SetValue(OffsetYProperty, value);
        }

        /// <summary>
        /// 最小缩放
        /// </summary>
        public double MinZoom
        {
            get => (double)GetValue(MinZoomProperty);
            set => SetValue(MinZoomProperty, value);
        }

        /// <summary>
        /// 最大缩放
        /// </summary>
        public double MaxZoom
        {
            get => (double)GetValue(MaxZoomProperty);
            set => SetValue(MaxZoomProperty, value);
        }

        /// <summary>
        /// 缩放步长
        /// </summary>
        public double ZoomStep
        {
            get => (double)GetValue(ZoomStepProperty);
            set => SetValue(ZoomStepProperty, value);
        }

        /// <summary>
        /// 背景颜色
        /// </summary>
        public SKColor BackgroundColor
        {
            get => (SKColor)GetValue(BackgroundColorProperty);
            set => SetValue(BackgroundColorProperty, value);
        }

        /// <summary>
        /// 是否显示网格
        /// </summary>
        public bool ShowGrid
        {
            get => (bool)GetValue(ShowGridProperty);
            set => SetValue(ShowGridProperty, value);
        }

        /// <summary>
        /// 交互模式
        /// </summary>
        public InteractionMode InteractionMode
        {
            get => (InteractionMode)GetValue(InteractionModeProperty);
            set => SetValue(InteractionModeProperty, value);
        }

        #endregion

        #region 事件

        /// <summary>
        /// 鼠标位置变化事件
        /// </summary>
        public event EventHandler<ImageMouseEventArgs>? ImageMouseMove;

        /// <summary>
        /// 缩放变化事件
        /// </summary>
        public event EventHandler<double>? ZoomChanged;

        /// <summary>
        /// 选择框完成事件
        /// </summary>
        public event EventHandler<SelectionCompletedEventArgs>? SelectionCompleted;

        #endregion

        #region 字段

        private Point _lastMousePosition;
        private bool _isPanning;
        private bool _isInitialized;

        // 选择框相关
        private bool _isSelecting;
        private Point _selectionStart;      // 屏幕坐标
        private Point _selectionEnd;        // 屏幕坐标
        private Rect _currentSelection;     // 屏幕坐标的选择框

        #endregion

        public ZoomableImageViewer()
        {
            ClipToBounds = true;
            Focusable = true;

            // 设置事件处理
            MouseWheel += OnMouseWheel;
            MouseLeftButtonDown += OnMouseLeftButtonDown;
            MouseLeftButtonUp += OnMouseLeftButtonUp;
            MouseMove += OnMouseMove;
            MouseLeave += OnMouseLeave;
            SizeChanged += OnSizeChanged;

            _isInitialized = true;
        }

        #region 绘制

        protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
        {
            base.OnPaintSurface(e);

            var canvas = e.Surface.Canvas;
            var info = e.Info;

            // 清除背景
            canvas.Clear(BackgroundColor);

            if (Source == null) return;

            // 保存画布状态
            canvas.Save();

            // 应用变换
            canvas.Translate((float)OffsetX, (float)OffsetY);
            canvas.Scale((float)ZoomLevel);

            // 绘制图像
            using var paint = new SKPaint
            {
                FilterQuality = ZoomLevel < 1 ? SKFilterQuality.Medium : SKFilterQuality.None,
                IsAntialias = true
            };

            canvas.DrawBitmap(Source, 0, 0, paint);

            // 绘制网格（高缩放时）
            if (ShowGrid && ZoomLevel >= 8)
            {
                DrawPixelGrid(canvas, info);
            }

            // 恢复画布状态
            canvas.Restore();

            // 绘制选择框
            if (_currentSelection != Rect.Empty && _currentSelection.Width > 0 && _currentSelection.Height > 0)
            {
                DrawSelectionRect(canvas);
            }

            // 绘制信息覆盖层
            DrawOverlay(canvas, info);
        }

        /// <summary>
        /// 绘制选择框
        /// </summary>
        private void DrawSelectionRect(SKCanvas canvas)
        {
            // 绘制半透明遮罩（选择框外部）
            using var maskPaint = new SKPaint
            {
                Color = new SKColor(0, 0, 0, 80),
                Style = SKPaintStyle.Fill
            };

            float left = (float)_currentSelection.Left;
            float top = (float)_currentSelection.Top;
            float right = (float)_currentSelection.Right;
            float bottom = (float)_currentSelection.Bottom;
            float width = (float)ActualWidth;
            float height = (float)ActualHeight;

            // 绘制四个遮罩区域
            canvas.DrawRect(0, 0, width, top, maskPaint);                    // 上
            canvas.DrawRect(0, bottom, width, height - bottom, maskPaint);   // 下
            canvas.DrawRect(0, top, left, bottom - top, maskPaint);          // 左
            canvas.DrawRect(right, top, width - right, bottom - top, maskPaint); // 右

            // 绘制选择框边框
            using var borderPaint = new SKPaint
            {
                Color = SKColors.White,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 2,
                IsAntialias = true
            };
            canvas.DrawRect(left, top, right - left, bottom - top, borderPaint);

            // 绘制虚线边框
            using var dashPaint = new SKPaint
            {
                Color = new SKColor(30, 136, 229),  // 蓝色
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 2,
                IsAntialias = true,
                PathEffect = SKPathEffect.CreateDash(new float[] { 5, 5 }, 0)
            };
            canvas.DrawRect(left, top, right - left, bottom - top, dashPaint);

            // 绘制尺寸信息
            var imageTopLeft = ScreenToImage(new Point(_currentSelection.Left, _currentSelection.Top));
            var imageBottomRight = ScreenToImage(new Point(_currentSelection.Right, _currentSelection.Bottom));
            int imgWidth = (int)Math.Abs(imageBottomRight.X - imageTopLeft.X);
            int imgHeight = (int)Math.Abs(imageBottomRight.Y - imageTopLeft.Y);

            string sizeText = $"{imgWidth} x {imgHeight} px";

            using var textPaint = new SKPaint
            {
                Color = SKColors.White,
                TextSize = 14,
                IsAntialias = true
            };

            using var textBgPaint = new SKPaint
            {
                Color = new SKColor(30, 136, 229, 200),
                Style = SKPaintStyle.Fill
            };

            var textBounds = new SKRect();
            textPaint.MeasureText(sizeText, ref textBounds);

            float textX = left + 5;
            float textY = top - 8;
            if (textY < 20) textY = bottom + 18;

            canvas.DrawRect(textX - 3, textY - textBounds.Height - 3, textBounds.Width + 6, textBounds.Height + 6, textBgPaint);
            canvas.DrawText(sizeText, textX, textY, textPaint);
        }

        /// <summary>
        /// 绘制像素网格
        /// </summary>
        private void DrawPixelGrid(SKCanvas canvas, SKImageInfo info)
        {
            if (Source == null) return;

            using var gridPaint = new SKPaint
            {
                Color = new SKColor(128, 128, 128, 100),
                StrokeWidth = 1f / (float)ZoomLevel,
                Style = SKPaintStyle.Stroke
            };

            // 计算可见区域
            float startX = Math.Max(0, (float)(-OffsetX / ZoomLevel));
            float startY = Math.Max(0, (float)(-OffsetY / ZoomLevel));
            float endX = Math.Min(Source.Width, (float)((info.Width - OffsetX) / ZoomLevel));
            float endY = Math.Min(Source.Height, (float)((info.Height - OffsetY) / ZoomLevel));

            // 绘制垂直线
            for (int x = (int)startX; x <= endX; x++)
            {
                canvas.DrawLine(x, startY, x, endY, gridPaint);
            }

            // 绘制水平线
            for (int y = (int)startY; y <= endY; y++)
            {
                canvas.DrawLine(startX, y, endX, y, gridPaint);
            }
        }

        /// <summary>
        /// 绘制覆盖层信息
        /// </summary>
        private void DrawOverlay(SKCanvas canvas, SKImageInfo info)
        {
            // 使用支持中文的字体
            using var typeface = SKTypeface.FromFamilyName("Microsoft YaHei", SKFontStyle.Normal)
                                ?? SKTypeface.Default;

            using var textPaint = new SKPaint
            {
                Color = SKColors.White,
                TextSize = 12,
                IsAntialias = true,
                Typeface = typeface
            };

            // 绘制背景半透明条
            using var bgPaint = new SKPaint
            {
                Color = new SKColor(0, 0, 0, 128),
                Style = SKPaintStyle.Fill
            };
            canvas.DrawRect(0, info.Height - 45, 150, 45, bgPaint);

            string zoomText = $"Zoom: {ZoomLevel:P0}";
            canvas.DrawText(zoomText, 10, info.Height - 10, textPaint);

            if (Source != null)
            {
                string sizeText = $"Size: {Source.Width} x {Source.Height}";
                canvas.DrawText(sizeText, 10, info.Height - 28, textPaint);
            }
        }

        #endregion

        #region 事件处理

        private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is ZoomableImageViewer viewer && viewer._isInitialized)
            {
                // 如果是新图像，自动适应窗口并居中
                if (e.NewValue != null && e.OldValue == null)
                {
                    // 延迟执行以确保控件尺寸已更新
                    viewer.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        viewer.ZoomToFit();
                    }), System.Windows.Threading.DispatcherPriority.Loaded);
                }
                else if (e.NewValue != null)
                {
                    // 图像更新时也自动适应
                    viewer.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        viewer.ZoomToFit();
                    }), System.Windows.Threading.DispatcherPriority.Loaded);
                }
                viewer.InvalidateVisual();
            }
        }

        private static void OnZoomChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is ZoomableImageViewer viewer && viewer._isInitialized)
            {
                viewer.ZoomChanged?.Invoke(viewer, (double)e.NewValue);
                viewer.InvalidateVisual();
            }
        }

        private static void OnOffsetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is ZoomableImageViewer viewer && viewer._isInitialized)
            {
                viewer.InvalidateVisual();
            }
        }

        private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is ZoomableImageViewer viewer && viewer._isInitialized)
            {
                viewer.InvalidateVisual();
            }
        }

        private static void OnInteractionModeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is ZoomableImageViewer viewer)
            {
                var newMode = (InteractionMode)e.NewValue;
                viewer.Cursor = newMode == InteractionMode.Select ? Cursors.Cross : Cursors.Arrow;

                // 清除选择状态
                viewer._isSelecting = false;
                viewer._currentSelection = Rect.Empty;
                viewer.InvalidateVisual();
            }
        }

        private void OnMouseWheel(object sender, MouseWheelEventArgs e)
        {
            var mousePos = e.GetPosition(this);
            double oldZoom = ZoomLevel;

            // 计算新的缩放级别
            if (e.Delta > 0)
                ZoomLevel = Math.Min(MaxZoom, ZoomLevel * ZoomStep);
            else
                ZoomLevel = Math.Max(MinZoom, ZoomLevel / ZoomStep);

            // 以鼠标位置为中心缩放
            double zoomRatio = ZoomLevel / oldZoom;
            OffsetX = mousePos.X - (mousePos.X - OffsetX) * zoomRatio;
            OffsetY = mousePos.Y - (mousePos.Y - OffsetY) * zoomRatio;

            e.Handled = true;
        }

        private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _lastMousePosition = e.GetPosition(this);

            if (InteractionMode == InteractionMode.Select)
            {
                // 选择模式：开始画框
                _isSelecting = true;
                _selectionStart = _lastMousePosition;
                _selectionEnd = _lastMousePosition;
                _currentSelection = new Rect(_selectionStart, _selectionEnd);
                CaptureMouse();
                Cursor = Cursors.Cross;
            }
            else
            {
                // 平移模式
                _isPanning = true;
                CaptureMouse();
                Cursor = Cursors.Hand;
            }

            e.Handled = true;
        }

        private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_isSelecting)
            {
                // 选择模式：完成画框
                _isSelecting = false;
                ReleaseMouseCapture();
                Cursor = Cursors.Cross;

                // 计算图像坐标的选择框
                if (_currentSelection.Width > 5 && _currentSelection.Height > 5)
                {
                    // 将屏幕坐标转换为图像坐标
                    var imageTopLeft = ScreenToImage(new Point(_currentSelection.Left, _currentSelection.Top));
                    var imageBottomRight = ScreenToImage(new Point(_currentSelection.Right, _currentSelection.Bottom));

                    // 确保坐标在图像范围内
                    if (Source != null)
                    {
                        double x = Math.Max(0, Math.Min(imageTopLeft.X, imageBottomRight.X));
                        double y = Math.Max(0, Math.Min(imageTopLeft.Y, imageBottomRight.Y));
                        double width = Math.Abs(imageBottomRight.X - imageTopLeft.X);
                        double height = Math.Abs(imageBottomRight.Y - imageTopLeft.Y);

                        // 裁剪到图像边界
                        x = Math.Max(0, x);
                        y = Math.Max(0, y);
                        width = Math.Min(width, Source.Width - x);
                        height = Math.Min(height, Source.Height - y);

                        if (width > 1 && height > 1)
                        {
                            var imageRect = new Rect(x, y, width, height);
                            SelectionCompleted?.Invoke(this, new SelectionCompletedEventArgs { ImageRect = imageRect });
                        }
                    }
                }

                // 清除选择框
                _currentSelection = Rect.Empty;
                InvalidateVisual();
            }
            else if (_isPanning)
            {
                _isPanning = false;
                ReleaseMouseCapture();
                Cursor = Cursors.Arrow;
            }

            e.Handled = true;
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            var currentPos = e.GetPosition(this);

            if (_isSelecting)
            {
                // 选择模式：更新选择框
                _selectionEnd = currentPos;
                _currentSelection = new Rect(
                    Math.Min(_selectionStart.X, _selectionEnd.X),
                    Math.Min(_selectionStart.Y, _selectionEnd.Y),
                    Math.Abs(_selectionEnd.X - _selectionStart.X),
                    Math.Abs(_selectionEnd.Y - _selectionStart.Y)
                );
                InvalidateVisual();
            }
            else if (_isPanning)
            {
                // 拖拽平移
                OffsetX += currentPos.X - _lastMousePosition.X;
                OffsetY += currentPos.Y - _lastMousePosition.Y;
                _lastMousePosition = currentPos;
            }

            // 计算图像坐标
            if (Source != null)
            {
                double imageX = (currentPos.X - OffsetX) / ZoomLevel;
                double imageY = (currentPos.Y - OffsetY) / ZoomLevel;

                ImageMouseMove?.Invoke(this, new ImageMouseEventArgs
                {
                    ScreenX = currentPos.X,
                    ScreenY = currentPos.Y,
                    ImageX = imageX,
                    ImageY = imageY,
                    IsInBounds = imageX >= 0 && imageX < Source.Width &&
                                 imageY >= 0 && imageY < Source.Height
                });
            }
        }

        private void OnMouseLeave(object sender, MouseEventArgs e)
        {
            if (_isPanning)
            {
                _isPanning = false;
                ReleaseMouseCapture();
                Cursor = Cursors.Arrow;
            }

            if (_isSelecting)
            {
                _isSelecting = false;
                _currentSelection = Rect.Empty;
                ReleaseMouseCapture();
                Cursor = Cursors.Cross;
                InvalidateVisual();
            }

            // 鼠标离开时触发事件，设置坐标为无效值
            ImageMouseMove?.Invoke(this, new ImageMouseEventArgs
            {
                ScreenX = -1,
                ScreenY = -1,
                ImageX = -1,
                ImageY = -1,
                IsInBounds = false
            });
        }

        private void OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            InvalidateVisual();
        }

        #endregion

        #region 公共方法

        /// <summary>
        /// 适应窗口
        /// </summary>
        public void ZoomToFit()
        {
            if (Source == null || ActualWidth == 0 || ActualHeight == 0) return;

            double scaleX = ActualWidth / Source.Width;
            double scaleY = ActualHeight / Source.Height;
            ZoomLevel = Math.Min(scaleX, scaleY) * 0.95;

            // 居中
            OffsetX = (ActualWidth - Source.Width * ZoomLevel) / 2;
            OffsetY = (ActualHeight - Source.Height * ZoomLevel) / 2;
        }

        /// <summary>
        /// 1:1显示
        /// </summary>
        public void ZoomToActual()
        {
            if (Source == null) return;

            ZoomLevel = 1.0;

            // 居中
            OffsetX = (ActualWidth - Source.Width) / 2;
            OffsetY = (ActualHeight - Source.Height) / 2;
        }

        /// <summary>
        /// 清除选择框
        /// </summary>
        public void ClearSelection()
        {
            _isSelecting = false;
            _currentSelection = Rect.Empty;
            InvalidateVisual();
        }

        /// <summary>
        /// 缩放到指定级别
        /// </summary>
        public void ZoomTo(double level, double? centerX = null, double? centerY = null)
        {
            double cx = centerX ?? ActualWidth / 2;
            double cy = centerY ?? ActualHeight / 2;

            double oldZoom = ZoomLevel;
            ZoomLevel = Math.Clamp(level, MinZoom, MaxZoom);

            double zoomRatio = ZoomLevel / oldZoom;
            OffsetX = cx - (cx - OffsetX) * zoomRatio;
            OffsetY = cy - (cy - OffsetY) * zoomRatio;
        }

        /// <summary>
        /// 屏幕坐标转图像坐标
        /// </summary>
        public Point ScreenToImage(Point screenPoint)
        {
            return new Point(
                (screenPoint.X - OffsetX) / ZoomLevel,
                (screenPoint.Y - OffsetY) / ZoomLevel
            );
        }

        /// <summary>
        /// 图像坐标转屏幕坐标
        /// </summary>
        public Point ImageToScreen(Point imagePoint)
        {
            return new Point(
                imagePoint.X * ZoomLevel + OffsetX,
                imagePoint.Y * ZoomLevel + OffsetY
            );
        }

        #endregion
    }

    /// <summary>
    /// 图像鼠标事件参数
    /// </summary>
    public class ImageMouseEventArgs : EventArgs
    {
        public double ScreenX { get; set; }
        public double ScreenY { get; set; }
        public double ImageX { get; set; }
        public double ImageY { get; set; }
        public bool IsInBounds { get; set; }
    }
}