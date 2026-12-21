using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SpaceShift.App.Controls;

/// <summary>The Simple / Advanced switch shown in page headers.</summary>
public sealed partial class ModeSwitch : UserControl
{
    private readonly Button _simple;
    private readonly Button _advanced;

    public ModeSwitch()
    {
        _simple = MakeSegment(L10n.T("Mode_Simple"), AppMode.Simple);
        _advanced = MakeSegment(L10n.T("Mode_Advanced"), AppMode.Advanced);
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        panel.Children.Add(_simple);
        panel.Children.Add(_advanced);
        Content = new Border
        {
            Background = Res.Brush("ControlAltFillColorSecondaryBrush"),
            BorderBrush = Res.Brush("ControlStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(2),
            Child = panel,
        };
        Loaded += (_, _) => { AppServices.ModeChanged += OnModeChanged; Refresh(); };
        Unloaded += (_, _) => AppServices.ModeChanged -= OnModeChanged;
        ToolTipService.SetToolTip(this, L10n.T("Mode_Tooltip"));
    }

    private Button MakeSegment(string text, AppMode mode)
    {
        var button = new Button
        {
            Content = text,
            Padding = new Thickness(14, 4, 14, 5),
            MinWidth = 72,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(4),
        };
        button.Click += (_, _) => AppServices.SetMode(mode);
        AutomationHelper.SetName(button, text);
        return button;
    }

    private void OnModeChanged(object? sender, EventArgs e) => Refresh();

    private void Refresh()
    {
        ApplyLook(_simple, AppServices.Settings.Mode == AppMode.Simple);
        ApplyLook(_advanced, AppServices.Settings.Mode == AppMode.Advanced);
    }

    private static void ApplyLook(Button button, bool selected)
    {
        button.Background = selected ? Res.Brush("ControlFillColorDefaultBrush") : Res.Brush("SubtleFillColorTransparentBrush");
        button.Foreground = selected ? Res.Brush("TextFillColorPrimaryBrush") : Res.Brush("TextFillColorSecondaryBrush");
        button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
    }
}

internal static class AutomationHelper
{
    public static void SetName(DependencyObject element, string name) =>
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(element, name);
}
