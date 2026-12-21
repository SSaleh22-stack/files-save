using SpaceShift.App.Services;
using SpaceShift.Core.Models;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace SpaceShift.App.Controls;

/// <summary>The app's real icon, or its initials on a coloured tile until (or unless) the icon loads.</summary>
public sealed partial class AppTile : UserControl
{
    // Typed as object so the XAML compiler doesn't try to construct an InstalledApp (it has required members).
    public static readonly DependencyProperty AppProperty = DependencyProperty.Register(
        nameof(App), typeof(object), typeof(AppTile), new PropertyMetadata(null, (d, _) => ((AppTile)d).Load()));

    public static readonly DependencyProperty TileSizeProperty = DependencyProperty.Register(
        nameof(TileSize), typeof(double), typeof(AppTile), new PropertyMetadata(32.0, (d, _) => ((AppTile)d).Resize()));

    private static readonly Color[] Palette =
    [
        Color.FromArgb(255, 0x0B, 0x2A, 0x4A), Color.FromArgb(255, 0x1D, 0x63, 0xED), Color.FromArgb(255, 0x2E, 0x7D, 0x32),
        Color.FromArgb(255, 0x5B, 0x5F, 0xC7), Color.FromArgb(255, 0xC4, 0x3E, 0x1C), Color.FromArgb(255, 0x00, 0x83, 0x8F),
        Color.FromArgb(255, 0x6A, 0x1B, 0x9A), Color.FromArgb(255, 0xAD, 0x14, 0x57), Color.FromArgb(255, 0x37, 0x47, 0x4F),
        Color.FromArgb(255, 0xEF, 0x6C, 0x00),
    ];

    private readonly Border _tile;
    private readonly TextBlock _initials;
    private readonly Image _image;

    public AppTile()
    {
        _initials = new TextBlock
        {
            Foreground = new SolidColorBrush(Colors.White),
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _tile = new Border { Child = _initials };
        _image = new Image { Stretch = Stretch.Uniform };
        var root = new Grid();
        root.Children.Add(_tile);
        root.Children.Add(_image);
        Content = root;
        IsTabStop = false;
        Resize();
    }

    public object? App
    {
        get => GetValue(AppProperty);
        set => SetValue(AppProperty, value);
    }

    public double TileSize
    {
        get => (double)GetValue(TileSizeProperty);
        set => SetValue(TileSizeProperty, value);
    }

    private void Resize()
    {
        Width = Height = TileSize;
        _tile.CornerRadius = new CornerRadius(TileSize >= 48 ? 12 : 6);
        _initials.FontSize = TileSize >= 48 ? 20 : 12;
    }

    private async void Load()
    {
        var app = App as InstalledApp;
        _image.Source = null;
        _tile.Visibility = Visibility.Visible;
        if (app is null) return;

        _initials.Text = Initials(app.Name);
        _tile.Background = new SolidColorBrush(Palette[StableHash(app.Name) % Palette.Length]);

        var icon = await IconService.GetAsync(app);
        if (icon is not null && ReferenceEquals(App, app))
        {
            _image.Source = icon;
            _tile.Visibility = Visibility.Collapsed;
        }
    }

    private static string Initials(string name)
    {
        var words = name.Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => char.IsLetterOrDigit(w[0])).ToList();
        if (words.Count == 0) return "?";
        if (words.Count == 1) return words[0].Length > 1 ? char.ToUpperInvariant(words[0][0]) + words[0][1..2].ToLowerInvariant() : words[0].ToUpperInvariant();
        return string.Concat(char.ToUpperInvariant(words[0][0]), char.ToUpperInvariant(words[1][0]));
    }

    private static int StableHash(string s)
    {
        unchecked
        {
            int h = 17;
            foreach (var c in s) h = h * 31 + c;
            return Math.Abs(h);
        }
    }
}
