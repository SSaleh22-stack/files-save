using SpaceShift.App.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace SpaceShift.App.Localization;

/// <summary>Small functions for x:Bind in XAML.</summary>
public static class Ui
{
    public static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility Collapsed(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    public static Brush HealthBrush(bool ok) => Res.Brush(ok ? "SystemFillColorSuccessBrush" : "SystemFillColorCautionBrush");

    public static bool Not(bool value) => !value;

    public static Visibility VisibleIfText(string? value) => string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility VisibleIfZero(int value) => value == 0 ? Visibility.Visible : Visibility.Collapsed;
}
