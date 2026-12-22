using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.Core.DiskMap;
using Windows.Foundation;
using Windows.UI;

namespace SpaceShift.App.Controls;

/// <summary>
/// A folder as coloured blocks sized by the space they take. Pointing at a block names it; clicking picks it.
/// The blocks are one picture (there can be 50,000), with the names and outlines laid over it.
/// </summary>
public sealed partial class TreemapView : UserControl
{
    private readonly Grid _surface = new() { Background = new SolidColorBrush(Color.FromArgb(255, 0x2B, 0x2B, 0x2B)) };
    private readonly Image _image = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    private readonly Canvas _names = new() { IsHitTestVisible = false };
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private readonly Rectangle _pickedBox = Box(3, Colors.White), _folderBox = Box(1, Color.FromArgb(200, 255, 255, 255)), _hoverBox = Box(2, Colors.White);
    private readonly TextBlock _tipName = new() { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _tipPath = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.8 };
    private readonly TextBlock _tipSize = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly Border _tip;
    private readonly DispatcherTimer _resized = new() { Interval = TimeSpan.FromMilliseconds(60) };

    private DiskNode? _top, _picked;
    private FileTypeColors? _colors;
    private string? _onlyType;
    private Treemap? _map;
    private double _scale = 1;
    private CancellationTokenSource? _drawing;

    public TreemapView()
    {
        var lines = new StackPanel { Spacing = 2 };
        lines.Children.Add(_tipName);
        lines.Children.Add(_tipPath);
        lines.Children.Add(_tipSize);
        _tip = new Border
        {
            Child = lines,
            Padding = new Thickness(10, 8, 10, 8),
            CornerRadius = new CornerRadius(4),
            MaxWidth = 440,
            BorderThickness = new Thickness(1),
            Background = Res.Brush("SolidBackgroundFillColorBaseBrush"),
            BorderBrush = Res.Brush("SurfaceStrokeColorDefaultBrush"),
            Visibility = Visibility.Collapsed,
        };
        foreach (var part in new UIElement[] { _pickedBox, _folderBox, _hoverBox, _tip }) _overlay.Children.Add(part);
        foreach (var layer in new UIElement[] { _image, _names, _overlay }) _surface.Children.Add(layer);
        // Positions are counted from the left, also in Arabic; the texts still pick their own direction.
        _surface.FlowDirection = FlowDirection.LeftToRight;
        Content = _surface;

        _resized.Tick += (_, _) =>
        {
            _resized.Stop();
            _ = RedrawAsync(relayout: true);
        };
        SizeChanged += (_, e) =>
        {
            _surface.Clip = new RectangleGeometry { Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
            _resized.Start();
        };
        Loaded += (_, _) =>
        {
            if (XamlRoot is not null) XamlRoot.Changed += ScaleMayHaveChanged;
        };
        Unloaded += (_, _) =>
        {
            if (XamlRoot is not null) XamlRoot.Changed -= ScaleMayHaveChanged;
            _resized.Stop();
            _drawing?.Cancel();
        };

        _surface.PointerMoved += (_, e) => Hover(e.GetCurrentPoint(_surface).Position);
        _surface.PointerExited += (_, _) => Hover(null);
        _surface.PointerCanceled += (_, _) => Hover(null);
        _surface.Tapped += (_, e) =>
        {
            if (TileAt(e.GetPosition(_surface)) is { } tile) Picked?.Invoke(this, tile.Node);
        };
        _surface.DoubleTapped += (_, e) =>
        {
            if (TileAt(e.GetPosition(_surface)) is { } tile) ZoomRequested?.Invoke(this, tile.Node);
        };
        _surface.RightTapped += (_, e) =>
        {
            if (TileAt(e.GetPosition(_surface)) is not { } tile) return;
            Hover(null);
            Picked?.Invoke(this, tile.Node);
            MenuRequested?.Invoke(this, (tile.Node, _surface, e.GetPosition(_surface)));
        };
    }

    /// <summary>The block under the pointer changed; null when the pointer left.</summary>
    public event EventHandler<DiskNode?>? Hovered;
    public event EventHandler<DiskNode>? Picked;
    public event EventHandler<DiskNode>? ZoomRequested;
    public event EventHandler<(DiskNode Node, UIElement Target, Point At)>? MenuRequested;

    /// <summary>Shows a folder; <paramref name="onlyType"/> (an extension) fades every other kind of file.</summary>
    public void Show(DiskNode? top, FileTypeColors? colors, string? onlyType)
    {
        bool relayout = !ReferenceEquals(top, _top) || _map is null;
        (_top, _colors, _onlyType) = (top, colors, onlyType);
        _ = RedrawAsync(relayout);
    }

    /// <summary>Outlines a file or folder, wherever it was picked.</summary>
    public void Pick(DiskNode? node)
    {
        _picked = node;
        ShowPicked();
    }

    private void ScaleMayHaveChanged(XamlRoot root, XamlRootChangedEventArgs args)
    {
        if (root.RasterizationScale != _scale) _resized.Start();
    }

    private async Task RedrawAsync(bool relayout)
    {
        _drawing?.Cancel();
        var stop = _drawing = new CancellationTokenSource();
        if (_top is not { } top || _colors is not { } colors || ActualWidth < 1 || ActualHeight < 1 || XamlRoot is null)
        {
            _map = null;
            _image.Source = null;
            _names.Children.Clear();
            Hover(null);
            ShowPicked();
            return;
        }
        double scale = XamlRoot.RasterizationScale;
        int width = (int)Math.Round(ActualWidth * scale), height = (int)Math.Round(ActualHeight * scale);
        var known = relayout ? null : _map;
        var type = _onlyType;
        try
        {
            var (map, pixels) = await Task.Run(() =>
            {
                var m = known ?? Treemap.Layout(top, width, height, scale, stop.Token);
                Func<DiskNode, bool>? dimmed = type is null ? null
                    : n => n.Kind != DiskNodeKind.File || !DiskScanner.ExtensionOf(n.Name).Equals(type, StringComparison.OrdinalIgnoreCase);
                return (m, m.Draw(colors.Of, dimmed, stop.Token));
            }, stop.Token);
            if (stop.IsCancellationRequested) return;

            var bitmap = new WriteableBitmap(map.Width, map.Height);
            pixels.CopyTo(bitmap.PixelBuffer);
            bitmap.Invalidate();
            _image.Source = bitmap;
            (_map, _scale) = (map, scale);
            if (known is null)
            {
                Hover(null);
                ShowNames(map);
            }
            ShowPicked();
        }
        catch (OperationCanceledException)
        {
            // A newer drawing replaces this one.
        }
        catch (Exception ex)
        {
            CrashLog.Write("Drawing the disk map failed", ex);
        }
    }

    private void ShowNames(Treemap map)
    {
        _names.Children.Clear();
        var white = new SolidColorBrush(Colors.White);
        foreach (var tile in map.Tiles)
        {
            double width = tile.Width / _scale, height = tile.Height / _scale;
            bool block = tile.IsLeaf && width >= 72 && height >= 34;
            if (tile.Header == 0 && !block) continue;
            var text = new TextBlock
            {
                // Name first, then size: an Arabic name or unit must not swap them.
                Text = $"\u200E\u2068{NameOf(tile.Node)}\u2069  \u2068{Fmt.Bytes(tile.Node.Bytes)}\u2069",
                FontSize = 11,
                Foreground = white,
                Width = Math.Max(0, width - 8),
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = block && height >= 50 ? TextWrapping.Wrap : TextWrapping.NoWrap,
                MaxLines = block && height >= 50 ? 2 : 1,
            };
            Canvas.SetLeft(text, tile.X / _scale + 4);
            Canvas.SetTop(text, tile.Y / _scale + (block ? 4 : 1));
            _names.Children.Add(text);
        }
    }

    internal static string NameOf(DiskNode node) => node.Kind == DiskNodeKind.Hidden ? L10n.T("Map_Hidden") : node.Name;

    // ---- pointing

    private TreemapTile? TileAt(Point point) => _map?.At((int)(point.X * _scale), (int)(point.Y * _scale));

    private DiskNode? _hovered;

    private void Hover(Point? at)
    {
        var tile = at is { } p ? TileAt(p) : null;
        var node = tile?.Node;
        if (!ReferenceEquals(node, _hovered))
        {
            _hovered = node;
            Place(_hoverBox, tile);
            // Also outline the folder a file is in, to show what belongs together.
            Place(_folderBox, tile is { IsLeaf: true } && node?.Parent is { } parent ? Find(parent) : null);
            if (node is not null)
            {
                _tipName.Text = NameOf(node);
                _tipPath.Text = node.Kind switch
                {
                    DiskNodeKind.Hidden => L10n.T("Map_HiddenDetail"),
                    DiskNodeKind.Recycled => L10n.T("Map_RecycledDetail"),
                    _ => Fmt.Ltr(node.Path),
                };
                _tipSize.Text = Describe(node);
                // Texts follow the app's direction even though the map itself doesn't mirror.
                _tip.FlowDirection = L10n.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            }
            Hovered?.Invoke(this, node);
        }
        _tip.Visibility = node is null ? Visibility.Collapsed : Visibility.Visible;
        if (at is not { } point || node is null) return;

        // Beside the pointer, on the side with room.
        _tip.MaxWidth = Math.Min(440, Math.Max(120, ActualWidth - 16));
        _tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double w = _tip.DesiredSize.Width, h = _tip.DesiredSize.Height;
        double x = point.X + 16 + w <= ActualWidth ? point.X + 16 : point.X - 12 - w;
        double y = point.Y + 16 + h <= ActualHeight ? point.Y + 16 : point.Y - 12 - h;
        Canvas.SetLeft(_tip, Math.Clamp(x, 0, Math.Max(0, ActualWidth - w)));
        Canvas.SetTop(_tip, Math.Clamp(y, 0, Math.Max(0, ActualHeight - h)));
    }

    /// <summary>"5.8 GB · 1,204 files" for a folder, "5.8 GB · ISO file" for a file.</summary>
    internal static string Describe(DiskNode node)
    {
        var size = Fmt.Bytes(node.Bytes);
        if (node.Kind is DiskNodeKind.Hidden or DiskNodeKind.Recycled) return size;
        if (node.IsUnreadable) return L10n.T("Map_Unreadable");
        if (node.IsFolder) return L10n.F("Map_FolderDetail", size, node.Files.ToString("N0"));
        if (node.IsCountedElsewhere) return L10n.F("Map_CountedElsewhere", Fmt.Bytes(node.Length));
        var detail = $"{size} · {FileTypeNames.Of(DiskScanner.ExtensionOf(node.Name).ToString())}";
        // Cloud-only and compressed files.
        return node.Length > 1 << 20 && node.Bytes < node.Length / 2 ? detail + " · " + L10n.F("Map_FullSize", Fmt.Bytes(node.Length)) : detail;
    }

    private TreemapTile? Find(DiskNode node)
    {
        if (_map is null) return null;
        foreach (var tile in _map.Tiles)
            if (ReferenceEquals(tile.Node, node)) return tile;
        return null;
    }

    private void ShowPicked()
    {
        // A file too small to have a block of its own: outline the folder it is in.
        TreemapTile? tile = null;
        for (var node = _picked; node is not null && tile is null && !ReferenceEquals(node, _top); node = node.Parent) tile = Find(node);
        Place(_pickedBox, tile);
    }

    private void Place(Rectangle box, TreemapTile? at)
    {
        box.Visibility = at is null ? Visibility.Collapsed : Visibility.Visible;
        if (at is not { } tile) return;
        box.Width = Math.Max(4, tile.Width / _scale);
        box.Height = Math.Max(4, tile.Height / _scale);
        Canvas.SetLeft(box, tile.X / _scale);
        Canvas.SetTop(box, tile.Y / _scale);
    }

    private static Rectangle Box(double thickness, Color color) =>
        new() { Stroke = new SolidColorBrush(color), StrokeThickness = thickness, Visibility = Visibility.Collapsed };
}
