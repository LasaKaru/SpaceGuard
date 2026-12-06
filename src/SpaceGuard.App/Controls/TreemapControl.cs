using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Utilities;
using SpaceGuard.ViewModels.Pages;

namespace SpaceGuard.App.Controls;

/// <summary>
/// Squarified treemap of the current folder's children. Click a folder to drill in, a file to show it in Explorer.
/// The list view stays available as the keyboard and screen-reader friendly alternative.
/// </summary>
public sealed class TreemapControl : FrameworkElement
{
    private const double Gap = 3;
    private const double Radius = 6;

    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource), typeof(IEnumerable), typeof(TreemapControl), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnItemsSourceChanged));

    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(
        nameof(Command), typeof(ICommand), typeof(TreemapControl));

    public IEnumerable? ItemsSource { get => (IEnumerable?)GetValue(ItemsSourceProperty); set => SetValue(ItemsSourceProperty, value); }
    public ICommand? Command { get => (ICommand?)GetValue(CommandProperty); set => SetValue(CommandProperty, value); }

    private readonly List<(FolderNodeViewModel Node, Rect Rect)> _cells = new();
    private int _hover = -1;
    private bool _layoutDirty = true;
    private Size _layoutSize;

    public TreemapControl()
    {
        Cursor = Cursors.Hand;
        ClipToBounds = true;
        Focusable = false;
        ToolTipService.SetInitialShowDelay(this, 250);
        ToolTipService.SetBetweenShowDelay(this, 0);
    }

    private static void OnItemsSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var t = (TreemapControl)d;
        if (e.OldValue is INotifyCollectionChanged oldC) oldC.CollectionChanged -= t.OnCollectionChanged;
        if (e.NewValue is INotifyCollectionChanged newC) newC.CollectionChanged += t.OnCollectionChanged;
        t.Invalidate();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => Invalidate();

    private void Invalidate()
    {
        _layoutDirty = true;
        _hover = -1;
        InvalidateVisual();
    }

    private void EnsureLayout()
    {
        var size = new Size(ActualWidth, ActualHeight);
        if (!_layoutDirty && size == _layoutSize) return;
        _layoutDirty = false;
        _layoutSize = size;
        _cells.Clear();

        var nodes = ItemsSource?.OfType<FolderNodeViewModel>().Where(n => n.Size > 0).ToList() ?? new List<FolderNodeViewModel>();
        if (nodes.Count == 0 || size.Width <= 0 || size.Height <= 0) return;

        var rects = TreemapLayout.Squarify(nodes.Select(n => (double)n.Size).ToList(), new LayoutRect(0, 0, size.Width, size.Height));
        for (var i = 0; i < nodes.Count; i++)
        {
            var r = rects[i];
            var w = r.Width - Gap;
            var h = r.Height - Gap;
            if (w < 2 || h < 2) continue;
            _cells.Add((nodes[i], new Rect(r.X + Gap / 2, r.Y + Gap / 2, w, h)));
        }
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        Invalidate();
    }

    private Brush Res(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    private Brush FillFor(FolderNodeViewModel node)
    {
        if (node.IsDirectory) return Res("Brush.Accent", Brushes.SteelBlue);
        return node.Kind switch
        {
            FileKind.Video or FileKind.Audio => Res("Brush.Danger", Brushes.IndianRed),
            FileKind.Image => Res("Brush.Success", Brushes.SeaGreen),
            FileKind.Archive or FileKind.DiskImage or FileKind.Executable => Res("Brush.Warning", Brushes.Goldenrod),
            _ => Res("Brush.TextTertiary", Brushes.SlateGray),
        };
    }

    protected override void OnRender(DrawingContext dc)
    {
        // Transparent background so the whole area receives mouse input.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        EnsureLayout();
        if (_cells.Count == 0) return;

        var label = Res("Brush.OnAccent", Brushes.White);
        var outline = Res("Brush.Text", Brushes.White);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var typefaceLight = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var max = _cells.Max(c => c.Node.Ratio);

        for (var i = 0; i < _cells.Count; i++)
        {
            var (node, rect) = _cells[i];
            // Bigger items are more saturated; everything stays readable.
            var strength = max > 0 ? 0.55 + 0.4 * Math.Sqrt(node.Ratio / max) : 0.8;
            dc.PushOpacity(i == _hover ? 1 : strength);
            dc.DrawRoundedRectangle(FillFor(node), null, rect, Radius, Radius);
            dc.Pop();

            if (i == _hover)
                dc.DrawRoundedRectangle(null, new Pen(outline, 2), new Rect(rect.X + 1, rect.Y + 1, Math.Max(0, rect.Width - 2), Math.Max(0, rect.Height - 2)), Radius, Radius);

            if (rect.Width < 54 || rect.Height < 22) continue;

            dc.PushClip(new RectangleGeometry(new Rect(rect.X + 8, rect.Y + 4, Math.Max(0, rect.Width - 16), Math.Max(0, rect.Height - 8))));
            var nameSize = rect.Width > 220 && rect.Height > 90 ? 15 : 12.5;
            var name = new FormattedText(node.Name, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, nameSize, label, dpi)
            {
                MaxTextWidth = Math.Max(1, rect.Width - 16),
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis,
            };
            dc.DrawText(name, new Point(rect.X + 8, rect.Y + 6));

            if (rect.Height >= 42)
            {
                var detail = new FormattedText($"{ByteSize.Format(node.Size)} · {node.PercentText}", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typefaceLight, 11.5, label, dpi)
                {
                    MaxTextWidth = Math.Max(1, rect.Width - 16),
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis,
                };
                dc.PushOpacity(0.85);
                dc.DrawText(detail, new Point(rect.X + 8, rect.Y + 8 + name.Height));
                dc.Pop();
            }
            dc.Pop();
        }
    }

    private int HitTest(Point p)
    {
        for (var i = 0; i < _cells.Count; i++)
            if (_cells[i].Rect.Contains(p)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hit = HitTest(e.GetPosition(this));
        if (hit == _hover) return;
        _hover = hit;
        if (hit >= 0)
        {
            var node = _cells[hit].Node;
            ToolTip = $"{node.Name}\n{ByteSize.Format(node.Size)} · {node.PercentText} · {node.Detail}\n{(node.IsDirectory ? "Click to open" : "Click to show in Explorer")}";
        }
        else
        {
            ToolTip = null;
        }
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover < 0) return;
        _hover = -1;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var hit = HitTest(e.GetPosition(this));
        if (hit < 0) return;
        var node = _cells[hit].Node;
        if (Command?.CanExecute(node) == true) Command.Execute(node);
        e.Handled = true;
    }
}
