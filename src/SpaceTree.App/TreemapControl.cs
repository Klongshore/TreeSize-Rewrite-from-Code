using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SpaceTree.Core.Treemap;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.App;

/// <summary>
/// Draws a <see cref="TreemapViewModel"/>'s boxes: files filled by File Type, folders with a thin border in the theme's stroke
/// colour. Its DataContext is the view model; hovering a box shows its tooltip.
/// </summary>
public sealed class TreemapControl : FrameworkElement
{
    private static readonly DependencyProperty StrokeBrushProperty = DependencyProperty.Register(
        nameof(StrokeBrush), typeof(Brush), typeof(TreemapControl), new FrameworkPropertyMetadata(null, OnThemeBrushChanged));

    private static readonly DependencyProperty NoteBrushProperty = DependencyProperty.Register(
        nameof(NoteBrush), typeof(Brush), typeof(TreemapControl), new FrameworkPropertyMetadata(null, OnThemeBrushChanged));

    private readonly ToolTip _tip = new();
    private readonly Typeface _typeface = new("Segoe UI");
    private TreemapViewModel? _viewModel;
    private Pen? _folderPen;
    private TreemapBox? _hovered;

    public TreemapControl()
    {
        SnapsToDevicePixels = true;
        ClipToBounds = true;
        SetResourceReference(StrokeBrushProperty, "ControlStrokeColorDefaultBrush");
        SetResourceReference(NoteBrushProperty, "TextFillColorSecondaryBrush");
        DataContextChanged += (_, e) => Attach(e.NewValue as TreemapViewModel);
        SizeChanged += (_, _) => _viewModel?.Resize(CurrentBounds());
        ToolTipService.SetInitialShowDelay(this, 300);
    }

    private Brush? StrokeBrush => (Brush?)GetValue(StrokeBrushProperty);

    private Brush? NoteBrush => (Brush?)GetValue(NoteBrushProperty);

    private TreemapRect CurrentBounds() => new(0, 0, ActualWidth, ActualHeight);

    private static void OnThemeBrushChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (TreemapControl)d;
        control._folderPen = null;
        control.InvalidateVisual();
    }

    private void Attach(TreemapViewModel? viewModel)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= ViewModel_PropertyChanged;
        }

        _viewModel = viewModel;
        _hovered = null;
        ToolTip = null;
        if (viewModel is not null)
        {
            viewModel.PropertyChanged += ViewModel_PropertyChanged;
            if (ActualWidth > 0 && ActualHeight > 0)
            {
                viewModel.Resize(CurrentBounds());
            }
        }

        InvalidateVisual();
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TreemapViewModel.Result) or nameof(TreemapViewModel.TopTypes))
        {
            _hovered = null;
            ToolTip = null;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        // A transparent fill makes the empty parts of the control hit-testable too.
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        var pen = _folderPen ??= CreateFolderPen();
        var topTypes = viewModel.TopTypes;
        foreach (var box in viewModel.Result.Boxes)
        {
            var rect = new Rect(box.Bounds.X, box.Bounds.Y, box.Bounds.Width, box.Bounds.Height);
            if (box.FileTypeKey is null)
            {
                drawingContext.DrawRectangle(null, pen, rect);
            }
            else
            {
                drawingContext.DrawRectangle(HexToBrushConverter.BrushFor(TreemapPalette.ColourOf(box.FileTypeKey, topTypes)), null, rect);
            }
        }

        if (viewModel.Result.Truncated)
        {
            var text = new FormattedText("Some small items aren't drawn", CultureInfo.CurrentUICulture, FlowDirection,
                _typeface, 11, NoteBrush ?? Brushes.Gray, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            var background = new Rect(0, ActualHeight - text.Height - 4, text.Width + 8, text.Height + 4);
            drawingContext.DrawRectangle(Background(), null, background);
            drawingContext.DrawText(text, new Point(4, background.Y + 2));
        }
    }

    private Brush Background() => TryFindResource("ControlFillColorDefaultBrush") as Brush ?? Brushes.Transparent;

    private Pen CreateFolderPen()
    {
        var brush = StrokeBrush ?? Brushes.Gray;
        if (brush is SolidColorBrush solid)
        {
            brush = new SolidColorBrush(solid.Color);
        }

        if (brush.CanFreeze)
        {
            brush.Freeze();
        }

        var pen = new Pen(brush, 1);
        if (pen.CanFreeze)
        {
            pen.Freeze();
        }

        return pen;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        var point = e.GetPosition(this);
        var box = TreemapHitTest.Find(viewModel.Result.Boxes, point.X, point.Y);
        if (ReferenceEquals(box, _hovered))
        {
            return;
        }

        _hovered = box;
        if (box is null)
        {
            ToolTip = null;
            return;
        }

        _tip.Content = viewModel.TooltipFor(box);
        ToolTip = _tip;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hovered = null;
        ToolTip = null;
    }
}
