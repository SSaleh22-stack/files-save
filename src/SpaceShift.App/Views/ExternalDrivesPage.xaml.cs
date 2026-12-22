using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.App.ViewModels;
using SpaceShift.Core.ExternalDrives;
using SpaceShift.Core.FileSystem;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace SpaceShift.App.Views;

public sealed partial class ExternalDrivesPage : Page
{
    public ExternalDrivesViewModel ViewModel => AppServices.ExternalDrives;

    public ExternalDrivesPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e) => ViewModel.RefreshSoon();

    private static DriveItemViewModel? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as DriveItemViewModel;

    private async void Scan_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) await item.ScanAsync();
    }

    private async void Measure_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) await item.MeasureAsync();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => ItemOf(sender)?.Cancel();

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) ShellActions.OpenFolder(item.Drive.Root);
    }

    private void ShowFile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string path }) ShellActions.ShowInFolder(path);
    }

    private async void OpenSecurity_Click(object sender, RoutedEventArgs e) => await ShellActions.OpenUriAsync("windowsdefender://threat/");

    private async void RemoveThreats_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;
        var dialog = Dialog(L10n.T("Ext_RemoveTitle"), L10n.F("Ext_RemoveBody", item.Name));
        dialog.PrimaryButtonText = L10n.T("Ext_RemoveThreats");
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) await item.RemoveThreatsAsync();
    }

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;
        var drive = item.Drive;

        var block = DriveReset.FindBlock(drive, AppServices.Journal);
        if (block != ResetBlock.None)
        {
            await Dialog(L10n.F("Ext_BlockedTitle", item.Name), L10n.T("Ext_Blocked_" + block)).ShowAsync();
            return;
        }
        if (AppServices.HelperPath is null && !ShellActions.IsAdministrator())
        {
            var admin = Dialog(L10n.T("Ext_AdminTitle"), L10n.T("Ext_AdminBody"));
            admin.PrimaryButtonText = L10n.T("Ext_AdminRestart");
            if (await admin.ShowAsync() == ContentDialogResult.Primary) ShellActions.RestartAsAdministrator();
            return;
        }
        if (await AskResetAsync(item) is { } options) await item.ResetAsync(options);
    }

    /// <summary>Says what will be lost and asks for the new name and format. Null when the person changed their mind.</summary>
    private async Task<DriveResetOptions?> AskResetAsync(DriveItemViewModel item)
    {
        var drive = item.Drive;
        var body = new StackPanel { Spacing = 14, Width = 440 };
        body.Children.Add(new InfoBar
        {
            IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Error,
            Title = L10n.T("Ext_ResetWarnTitle"),
            Message = drive.IsReadable ? L10n.F("Ext_ResetWarn", item.Name, Fmt.Bytes(drive.UsedBytes)) : L10n.F("Ext_ResetWarnUnreadable", item.Name),
        });

        int apps = AppServices.Inventory.Apps.Count(a => a.Locations.Any(l => PathSafety.IsSameOrUnder(l.Path, drive.Root)));
        if (apps > 0) body.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Message = L10n.F("Ext_ResetApps", apps) });
        long partition = drive.IsReadable ? drive.TotalBytes : drive.DeviceBytes;
        if (drive.DeviceBytes - partition > drive.DeviceBytes / 20)
            body.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Informational, Message = L10n.F("Ext_ResetPartOnly", Fmt.Bytes(drive.DeviceBytes), Fmt.Drive(drive.Root)) });

        var name = new TextBox { Header = L10n.T("Ext_ResetName"), Text = string.Empty, PlaceholderText = L10n.T("Ext_ResetNamePlaceholder") };
        var formats = new List<DriveFormat> { DriveFormat.ExFat, DriveFormat.Ntfs };
        if (partition <= DriveReset.Fat32MaxBytes) formats.Add(DriveFormat.Fat32);
        var format = new ComboBox { Header = L10n.T("Ext_ResetFormat"), HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var f in formats) format.Items.Add(L10n.T("Ext_Format_" + f));
        format.SelectedIndex = 0;
        var erase = new CheckBox { Content = new TextBlock { Text = L10n.T("Ext_ResetEraseAll"), TextWrapping = TextWrapping.Wrap } };
        var understood = new CheckBox { Content = new TextBlock { Text = L10n.F("Ext_ResetUnderstood", item.Name), TextWrapping = TextWrapping.Wrap } };
        var problem = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Controls.Res.Brush("SystemFillColorCriticalBrush"), Visibility = Visibility.Collapsed };
        foreach (var control in new UIElement[] { name, problem, format, erase, understood }) body.Children.Add(control);

        var dialog = Dialog(L10n.F("Ext_ResetTitle", item.Name), string.Empty);
        dialog.Content = new ScrollViewer { Content = body, MaxHeight = 520, Padding = new Thickness(0, 0, 16, 0) };
        dialog.PrimaryButtonText = L10n.T("Ext_ResetConfirm");
        dialog.CloseButtonText = L10n.T("Common_Cancel");

        DriveFormat Format() => formats[Math.Max(0, format.SelectedIndex)];
        void Check()
        {
            bool valid = DriveReset.IsValidLabel(name.Text.Trim(), Format());
            problem.Text = valid ? string.Empty : L10n.F("Ext_ResetNameBad", DriveReset.MaxLabelLength(Format()));
            problem.Visibility = valid ? Visibility.Collapsed : Visibility.Visible;
            dialog.IsPrimaryButtonEnabled = valid && understood.IsChecked == true;
        }
        name.TextChanged += (_, _) => Check();
        format.SelectionChanged += (_, _) => Check();
        understood.Click += (_, _) => Check();
        Check();

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return null;
        return new DriveResetOptions { Format = Format(), Label = name.Text.Trim(), EraseEverything = erase.IsChecked == true };
    }

    /// <summary>A dialog whose default (Enter) is to close it, since most of what is asked here can't be undone.</summary>
    private ContentDialog Dialog(string title, string text) => new()
    {
        XamlRoot = XamlRoot,
        Title = title,
        Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
        CloseButtonText = L10n.T("Common_Close"),
        DefaultButton = ContentDialogButton.Close,
        FlowDirection = L10n.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
    };
}
