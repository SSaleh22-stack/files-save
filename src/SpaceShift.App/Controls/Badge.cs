using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace SpaceShift.App.Controls;

public enum BadgeTone { Success, Info, Caution, Critical, Neutral }

/// <summary>A small coloured status pill: Safe to move, Moved, Caution, Not movable...</summary>
public sealed partial class Badge : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(Badge), new PropertyMetadata(string.Empty, (d, _) => ((Badge)d).Update()));

    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone), typeof(BadgeTone), typeof(Badge), new PropertyMetadata(BadgeTone.Neutral, (d, _) => ((Badge)d).Update()));

    private readonly Border _pill;
    private readonly TextBlock _label;

    public Badge()
    {
        _label = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        _pill = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 2, 8, 3),
            Child = _label,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Content = _pill;
        IsTabStop = false;
        Update();
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public BadgeTone Tone
    {
        get => (BadgeTone)GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    private void Update()
    {
        _label.Text = Text;
        var (background, foreground) = Tone switch
        {
            BadgeTone.Success => ("SystemFillColorSuccessBackgroundBrush", "SystemFillColorSuccessBrush"),
            BadgeTone.Info => ("SystemFillColorAttentionBackgroundBrush", "AccentTextFillColorPrimaryBrush"),
            BadgeTone.Caution => ("SystemFillColorCautionBackgroundBrush", "SystemFillColorCautionBrush"),
            BadgeTone.Critical => ("SystemFillColorCriticalBackgroundBrush", "SystemFillColorCriticalBrush"),
            _ => ("SystemFillColorNeutralBackgroundBrush", "TextFillColorSecondaryBrush"),
        };
        _pill.Background = Res.Brush(background);
        _label.Foreground = Res.Brush(foreground);
    }
}

/// <summary>Looks up theme brushes from the app resources.</summary>
public static class Res
{
    public static Brush Brush(string key) =>
        Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush
            ? brush
            : new SolidColorBrush(Microsoft.UI.Colors.Gray);
}
