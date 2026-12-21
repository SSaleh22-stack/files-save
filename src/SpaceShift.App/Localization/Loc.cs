using Microsoft.UI.Xaml.Markup;

namespace SpaceShift.App.Localization;

/// <summary>XAML markup extension for localized text: Text="{l:Loc Key=Nav_Home}".</summary>
[MarkupExtensionReturnType(ReturnType = typeof(string))]
public sealed partial class Loc : MarkupExtension
{
    public string Key { get; set; } = string.Empty;

    protected override object ProvideValue() => L10n.T(Key);
}
