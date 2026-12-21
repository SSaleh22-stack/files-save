using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Sizing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SpaceShift.App.Controls;

/// <summary>Lists what makes up a drive's "Other" space, biggest first, with a line on what each thing is.</summary>
public sealed partial class OtherBreakdownView : UserControl
{
    private readonly StackPanel _rows = new() { Spacing = 0 };
    private readonly StackPanel _loading;
    private readonly TextBlock _status = new() { TextTrimming = TextTrimming.CharacterEllipsis };

    public OtherBreakdownView()
    {
        _status.Style = (Style)Application.Current.Resources["CaptionSecondaryStyle"];
        _loading = new StackPanel { Spacing = 8, Padding = new Thickness(0, 8, 0, 8) };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        head.Children.Add(new ProgressRing { IsActive = true, Width = 18, Height = 18 });
        head.Children.Add(new TextBlock { Text = L10n.T("Other_Measuring"), VerticalAlignment = VerticalAlignment.Center });
        _loading.Children.Add(head);
        _loading.Children.Add(_status);
        var panel = new StackPanel();
        panel.Children.Add(_loading);
        panel.Children.Add(_rows);
        Content = panel;
    }

    /// <summary>Measures (or reuses this scan's measurement of) the drive and shows the result.</summary>
    public async Task LoadAsync(VolumeDetails drive)
    {
        _rows.Children.Clear();
        _loading.Visibility = Visibility.Visible;
        var progress = new Progress<string>(path => _status.Text = Fmt.Ltr(path));
        try
        {
            var items = await AppServices.Inventory.OtherBreakdownAsync(drive, progress);
            foreach (var item in items) _rows.Children.Add(Row(item));
        }
        catch (Exception ex)
        {
            CrashLog.Write("Measuring Other failed", ex);
            _rows.Children.Add(new TextBlock { Text = ex.Message, TextWrapping = TextWrapping.Wrap });
        }
        finally
        {
            _loading.Visibility = Visibility.Collapsed;
        }
    }

    private static UIElement Row(OtherItem item)
    {
        var (title, detail, glyph) = Describe(item);
        var grid = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 10, 0, 10) };
        grid.Style = (Style)Application.Current.Resources["CardRowStyle"];
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new Border
        {
            Width = 32, Height = 32, CornerRadius = new CornerRadius(6),
            Background = Res.Brush("SubtleFillColorSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center,
            Child = new FontIcon { Glyph = glyph, FontSize = 16, Foreground = Res.Brush("TextFillColorSecondaryBrush") },
        };
        grid.Children.Add(icon);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = title, TextTrimming = TextTrimming.CharacterEllipsis, IsTextSelectionEnabled = true,
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
        });
        text.Children.Add(new TextBlock
        {
            Text = detail, TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["CaptionSecondaryStyle"],
        });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var size = new TextBlock
        {
            Text = Fmt.Bytes(item.Bytes), TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
        };
        Grid.SetColumn(size, 2);
        grid.Children.Add(size);

        string? open = item.Kind switch
        {
            OtherKind.RecycleBin => "shell:RecycleBinFolder",
            OtherKind.Windows or OtherKind.OtherAccount or OtherKind.PhoneLink or OtherKind.Folder when item.Path is not null && Directory.Exists(item.Path) => item.Path,
            _ => null,
        };
        var button = new Button
        {
            Content = new FontIcon { Glyph = "\uE838", FontSize = 16 },
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Padding = new Thickness(8),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = open is null ? Visibility.Collapsed : Visibility.Visible,
        };
        ToolTipService.SetToolTip(button, L10n.T("Details_OpenFolder"));
        AutomationHelper.SetName(button, L10n.T("Details_OpenFolder"));
        if (open is not null)
            button.Click += (_, _) =>
            {
                if (open.StartsWith("shell:", StringComparison.Ordinal))
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", open) { UseShellExecute = true });
                else ShellActions.OpenFolder(open);
            };
        Grid.SetColumn(button, 3);
        grid.Children.Add(button);
        return grid;
    }

    /// <summary>What a person should know about each kind of thing in "Other".</summary>
    private static (string Title, string Detail, string Glyph) Describe(OtherItem item)
    {
        var name = item.Path is null ? string.Empty : Path.GetFileName(item.Path.TrimEnd('\\'));
        return item.Kind switch
        {
            OtherKind.Windows => (L10n.T("Other_Windows"), L10n.T("Other_WindowsDetail"), "\uE770"),
            OtherKind.PageFile => (L10n.T("Other_PageFile"), L10n.T("Other_PageFileDetail"), "\uE964"),
            OtherKind.HibernationFile => (L10n.T("Other_Hibernation"), L10n.T("Other_HibernationDetail"), "\uE708"),
            OtherKind.SwapFile => (L10n.T("Other_Swap"), L10n.T("Other_SwapDetail"), "\uE964"),
            OtherKind.RecycleBin => (L10n.T("Other_RecycleBin"), L10n.T("Other_RecycleBinDetail"), "\uE74D"),
            OtherKind.OtherAccount => (Fmt.Isolate(name), L10n.T("Other_OtherAccountDetail"), "\uE77B"),
            OtherKind.PhoneLink => (L10n.T("Other_PhoneLink"), L10n.T("Other_PhoneLinkDetail"), "\uE8EA"),
            OtherKind.Unexplained => (L10n.T("Other_Unexplained"), L10n.T("Other_UnexplainedDetail"), "\uE72E"),
            OtherKind.Smaller => (L10n.F("Other_Smaller", item.Count), L10n.T("Other_SmallerDetail"), "\uE8FD"),
            _ => (Fmt.Ltr(item.Path ?? name), KnownFolder(item.Path ?? name), "\uE8B7"),
        };
    }

    /// <summary>A line about a folder, from its name and where it is (programs, shared data or app data).</summary>
    private static string KnownFolder(string path)
    {
        var name = Path.GetFileName(path.TrimEnd('\\')).ToLowerInvariant();
        bool inPrograms = Under(path, Environment.SpecialFolder.ProgramFiles) || Under(path, Environment.SpecialFolder.ProgramFilesX86);
        bool inShared = Under(path, Environment.SpecialFolder.CommonApplicationData);
        if (inPrograms) return L10n.T(name == "microsoft" ? "Other_MicrosoftProgramsDetail" : "Other_ProgramFolderDetail");
        if (inShared) return L10n.T(name == "microsoft" ? "Other_MicrosoftSharedDetail" : "Other_SharedFolderDetail");
        return name switch
        {
            "temp" => L10n.T("Other_TempDetail"),
            "npm-cache" or "pip" or "nuget" or ".gradle" or ".nuget" => L10n.T("Other_CacheDetail"),
            "packages" => L10n.T("Other_StoreDataDetail"),
            "wsl" => L10n.T("Other_WslDetail"),
            ".git" => L10n.T("Other_GitDetail"),
            "microsoft" => L10n.T("Other_MicrosoftDetail"),
            _ => L10n.T("Other_FolderDetail"),
        };
    }

    private static bool Under(string path, Environment.SpecialFolder folder)
    {
        var root = Environment.GetFolderPath(folder);
        return !string.IsNullOrEmpty(root) && PathSafety.IsSameOrUnder(path, root);
    }
}
