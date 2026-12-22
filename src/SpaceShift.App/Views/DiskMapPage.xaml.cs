using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using SpaceShift.App.Controls;
using SpaceShift.App.Localization;
using SpaceShift.App.Services;
using SpaceShift.App.ViewModels;
using SpaceShift.Core.DiskMap;
using Windows.Foundation;
using Windows.System;

namespace SpaceShift.App.Views;

/// <summary>Shows what fills a drive. Files and folders can be sent to the Recycle Bin, one at a time and after a question.</summary>
public sealed partial class DiskMapPage : Page
{
    private sealed record Crumb(string Text, DiskNode Node)
    {
        public override string ToString() => Text;
    }

    private DiskNode? _picked;
    private bool _syncing;

    public DiskMapViewModel ViewModel => AppServices.DiskMap;

    public DiskMapPage()
    {
        InitializeComponent();
        Map.Hovered += (_, node) => ShowPointed(node ?? _picked);
        Map.Picked += (_, node) => Pick(node, fromMap: true);
        Map.ZoomRequested += (_, node) => ViewModel.ZoomTo(node);
        Map.MenuRequested += (_, at) => ShowMenu(at.Node, at.Target, at.At);
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        ViewModel.MapChanged += OnMapChanged;
        ViewModel.Relocalize(); // The language may have changed since the lines were made.
        OnMapChanged(this, EventArgs.Empty);
        await ViewModel.LoadDrivesAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => ViewModel.MapChanged -= OnMapChanged;

    private async void Scan_Click(object sender, RoutedEventArgs e) => await ViewModel.ScanAsync();

    private void Cancel_Click(object sender, RoutedEventArgs e) => ViewModel.Cancel();

    // ---- map

    private void OnMapChanged(object? sender, EventArgs e)
    {
        var top = ViewModel.Top;
        if (top is null || _picked is not null && !_picked.IsSameOrUnder(top)) _picked = null;
        _syncing = true;
        TypeList.SelectedItem = null;
        AllTypes.Visibility = Visibility.Collapsed;
        _syncing = false;
        Map.Show(top, ViewModel.Colors, null);
        Map.Pick(_picked);
        ShowPointed(_picked);
        DeleteButton.IsEnabled = CanAskToDelete(_picked);

        var crumbs = new List<Crumb>();
        for (var n = top; n is not null; n = n.Parent) crumbs.Insert(0, new Crumb(n.Parent is null ? Fmt.Drive(n.Name) : Fmt.Isolate(n.Name), n));
        Crumbs.ItemsSource = crumbs;
        UpButton.IsEnabled = top?.Parent is not null;
    }

    private void Up_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Top?.Parent is { } parent) ViewModel.ZoomTo(parent);
    }

    private void Crumb_Clicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Item is Crumb crumb && !ReferenceEquals(crumb.Node, ViewModel.Top)) ViewModel.ZoomTo(crumb.Node);
    }

    private void ShowPointed(DiskNode? node) => Pointed.Text = node switch
    {
        null => L10n.T("Map_Hint"),
        { Kind: DiskNodeKind.Hidden or DiskNodeKind.Recycled } => Fmt.Line($"{TreemapView.NameOf(node)} · {Fmt.Bytes(node.Bytes)}"),
        _ => Fmt.Line($"{Fmt.Ltr(node.Path)} {Fmt.Line("· ")}{TreemapView.Describe(node)}"),
    };

    private void Pick(DiskNode node, bool fromMap)
    {
        _picked = node;
        if (fromMap && ViewModel.Reveal(node) is { } row)
        {
            _syncing = true;
            Tree.SelectedItem = row;
            _syncing = false;
            Tree.ScrollIntoView(row, ScrollIntoViewAlignment.Default);
            Tree.Focus(FocusState.Programmatic); // So the arrow and Delete keys go on from here.
        }
        // Picked in the list, outside the folder on the map: go back to where it can be seen.
        else if (!fromMap && ViewModel.Top is { } top && !node.IsSameOrUnder(top) && !top.IsSameOrUnder(node))
        {
            var show = node;
            while (show.Parent is not null && !top.IsSameOrUnder(show)) show = show.Parent;
            ViewModel.ZoomTo(show);
        }
        Map.Pick(node);
        ShowPointed(node);
        DeleteButton.IsEnabled = CanAskToDelete(node);
    }

    // ---- folder list

    private void Tree_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncing && Tree.SelectedItem is DiskRow { IsMore: false } row) Pick(row.Node, fromMap: false);
    }

    private void Chevron_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is DiskRow row) ViewModel.Toggle(row);
    }

    private void Tree_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is DiskRow row) Open(row);
    }

    private void Open(DiskRow row)
    {
        if (row.IsMore) ViewModel.ShowMore(row);
        else ViewModel.Toggle(row);
    }

    private void Tree_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (Tree.SelectedItem is not DiskRow row) return;
        var (open, close) = L10n.IsRightToLeft ? (VirtualKey.Left, VirtualKey.Right) : (VirtualKey.Right, VirtualKey.Left);
        if (e.Key == VirtualKey.Enter) Open(row);
        else if (e.Key == VirtualKey.Delete && _picked is { } picked && !row.IsMore && ReferenceEquals(picked, row.Node)) _ = AskToDeleteAsync(picked);
        else if (e.Key == open && !row.IsMore) ViewModel.Expand(row);
        else if (e.Key == close && row.IsExpanded) ViewModel.Collapse(row);
        else if (e.Key == close && !row.IsMore && row.Node.Parent is { } parent) Tree.SelectedItem = ViewModel.Reveal(parent);
        else return;
        e.Handled = true;
    }

    private void Tree_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is not DiskRow { IsMore: false } row) return;
        Tree.SelectedItem = row;
        ShowMenu(row.Node, Tree, e.GetPosition(Tree));
    }

    private void ShowMenu(DiskNode node, UIElement target, Point at)
    {
        var menu = new MenuFlyout();
        void Add(string key, string glyph, Action action)
        {
            var item = new MenuFlyoutItem { Text = L10n.T(key), Icon = new FontIcon { Glyph = glyph } };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        if (node.Kind is DiskNodeKind.File or DiskNodeKind.Folder)
        {
            Add("Map_ShowInExplorer", "\uE838", () => ShellActions.ShowInFolder(node.Path));
            Add("Map_CopyPath", "\uE8C8", () => ShellActions.CopyText(node.Path));
        }
        var folder = node.IsFolder ? node : node.Parent;
        if (folder is { Bytes: > 0 } && !ReferenceEquals(folder, ViewModel.Top)) Add("Map_ZoomIn", "\uE8A3", () => ViewModel.ZoomTo(folder));
        if (ViewModel.Top?.Parent is { } parent) Add("Map_ZoomOut", "\uE71F", () => ViewModel.ZoomTo(parent));
        if (CanAskToDelete(node))
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            Add("Map_Delete", "\uE74D", () => _ = AskToDeleteAsync(node));
        }
        if (menu.Items.Count > 0) menu.ShowAt(target, new FlyoutShowOptions { Position = at });
    }

    // ---- deleting

    private bool _asking;

    private bool CanAskToDelete(DiskNode? node) => node is { Kind: DiskNodeKind.File or DiskNodeKind.Folder, Parent: not null } && !ViewModel.IsDeleting;

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_picked is { } node) await AskToDeleteAsync(node);
    }

    private void OpenBin_Click(object sender, RoutedEventArgs e) => ShellActions.OpenRecycleBin();

    private async Task AskToDeleteAsync(DiskNode node)
    {
        if (_asking || !CanAskToDelete(node)) return;
        _asking = true;
        try
        {
            var check = await ViewModel.CheckDeleteAsync(node);
            var lines = new StackPanel { Spacing = 12 };
            void Line(string text, string style = "BodyTextBlockStyle") =>
                lines.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources[style] });
            void Warn(string text) => lines.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Message = text });

            bool allowed = check.Block == DeleteBlock.None;
            Line(Fmt.Line(Fmt.Ltr(node.Path)), "CaptionSecondaryStyle");
            if (allowed)
            {
                Line(node.IsFolder ? L10n.F("Map_DeleteFolder", node.Files.ToString("N0"), Fmt.Bytes(node.Bytes)) : L10n.F("Map_DeleteFile", Fmt.Bytes(node.Bytes)));
                if (check.App is not null) Warn(L10n.F("Map_Warn_App", Fmt.Isolate(check.App)));
                else if (check.Warnings.HasFlag(DeleteWarnings.AppData)) Warn(L10n.T("Map_Warn_AppData"));
                if (check.Warnings.HasFlag(DeleteWarnings.Cloud)) Warn(L10n.T("Map_Warn_Cloud"));
                if (check.Warnings.HasFlag(DeleteWarnings.MakesRoom)) Warn(L10n.T("Map_Warn_MakesRoom"));
            }
            else
            {
                Line(L10n.T("Map_Block_" + check.Block));
            }
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = L10n.F(allowed ? "Map_DeleteTitle" : "Map_CantDeleteTitle", Fmt.Isolate(node.Name)),
                Content = lines,
                CloseButtonText = L10n.T(allowed ? "Common_Cancel" : "Common_Close"),
                DefaultButton = ContentDialogButton.Close,
                FlowDirection = L10n.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            };
            if (allowed) dialog.PrimaryButtonText = L10n.T("Map_DeleteConfirm");
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            var parent = node.Parent!;
            DeleteButton.IsEnabled = false;
            await ViewModel.DeleteAsync(node);
            // Nothing is picked now, so pressing Delete again does nothing.
            _picked = null;
            _syncing = true;
            Tree.SelectedItem = null;
            _syncing = false;
            Map.Pick(null);
            ShowPointed(null);
            DeleteButton.IsEnabled = false;
            var row = ViewModel.Reveal(parent);
            UpdateLayout(); // The result bar just made the list shorter.
            if (row is not null) Tree.ScrollIntoView(row, ScrollIntoViewAlignment.Default);
        }
        finally
        {
            _asking = false;
        }
    }

    // ---- file types

    private void Types_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        var type = (TypeList.SelectedItem as FileTypeRow)?.Extension;
        AllTypes.Visibility = type is null ? Visibility.Collapsed : Visibility.Visible;
        Map.Show(ViewModel.Top, ViewModel.Colors, type);
    }

    private void AllTypes_Click(object sender, RoutedEventArgs e) => TypeList.SelectedItem = null;
}
