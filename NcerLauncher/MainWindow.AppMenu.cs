using System.Globalization;
using System.Text;
using Microsoft.UI.Xaml.Controls;
using NcerLauncher.Core;
using NcerLauncher.Services;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private int contextRequestVersion;

    private void TileContextRequested(Microsoft.UI.Xaml.UIElement sender, Microsoft.UI.Xaml.Input.ContextRequestedEventArgs args)
    {
        if (sender is not Button { Tag: string id } tile) return;
        ShowAppMenu(tile, id, args);
    }

    private async void ShowAppMenu(Microsoft.UI.Xaml.FrameworkElement tile, string id,
        Microsoft.UI.Xaml.Input.ContextRequestedEventArgs args)
    {
        args.Handled = true;
        if (dragId is not null) return;

        int request = ++contextRequestVersion;
        string? folder = folderId;
        bool positioned = args.TryGetPosition(tile, out var position);
        RecentItems.MenuEntries? entries = null;
        if (VM.Find(id) is { } app)
        {
            try { entries = await RecentItems.GetMenuAsync(app); }
            catch (Exception ex) when (RecentItems.IsReadFailure(ex)) { }
        }

        if (request != contextRequestVersion || !tile.IsLoaded || folder != folderId || dragId is not null) return;
        if (tile is ListViewItem row && (row.Content is not SearchResult { Source: "app" } result || result.Id != id)) return;
        var menu = BuildMenu(id, entries);
        if (positioned) menu.ShowAt(tile, position);
        else menu.ShowAt(tile);
    }

    private MenuFlyoutItem CreateJumpItem(AppEntry app, RecentItems.Destination destination, bool isRecent)
    {
        var item = new MenuFlyoutItem { Text = CompactJumpTitle(destination.Title), MaxWidth = 320 };
        ToolTipService.SetToolTip(item, destination.Title);
        SetJumpIcon(item, app, destination);
        item.Click += async (_, _) =>
        {
            try { if (await RecentItems.OpenAsync(destination, hwnd, isRecent)) HideLauncher(); }
            catch (Exception ex) { VM.Report(TextError("OpenFailed", ex)); }
        };
        return item;
    }

    private async void SetJumpIcon(MenuFlyoutItem item, AppEntry app, RecentItems.Destination destination)
    {
        item.Icon = new SymbolIcon(Symbol.Document) { Width = 16, Height = 16 };
        if (destination.PackagedAppId is { } packaged && Uri.TryCreate(destination.LogoUri, UriKind.Absolute, out var logo)
            && logo.Scheme == "ms-appx" && logo.Host.Length == 0)
        {
            try
            {
                string family = packaged.Split('!')[0];
                var filePath = await Task.Run(() =>
                {
                    var package = new Windows.Management.Deployment.PackageManager().FindPackagesForUser("", family).FirstOrDefault();
                    if (package is null) return null;
                    string root = package.InstalledPath;
                    string path = Path.GetFullPath(Uri.UnescapeDataString(logo.AbsolutePath.TrimStart('/')), root);
                    return path.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) ? path : null;
                });
                if (filePath is not null)
                {
                    var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(filePath);
                    using var stream = await file.OpenReadAsync();
                    var image = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage { DecodePixelWidth = 32 };
                    await image.SetSourceAsync(stream);
                    item.Icon = new ImageIcon { Width = 16, Height = 16, Source = image };
                    return;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException)
            { /* The per-entry asset may be absent or resource-qualified. Use the application icon. */ }
        }
        var target = destination.IconTarget ?? destination.Path;
        var source = app;
        if (!string.IsNullOrEmpty(destination.IconLocation) ||
            target is not null && Path.IsPathFullyQualified(target))
        {
            target ??= app.Location ?? app.Target;
            source = new AppEntry("jump:" + target, "", target, "File", target) { IconLocation = destination.IconLocation };
        }
        var bitmap = await GetIconAsync(source);
        if (bitmap is null && source != app) bitmap = await GetIconAsync(app);
        if (bitmap is not null) item.Icon = new ImageIcon { Width = 16, Height = 16, Source = bitmap };
    }

    private static string CompactJumpTitle(string title)
    {
        string label = string.Join(" ", title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (Uri.TryCreate(label, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            label = uri.IdnHost;
        if (label.Length == 0) return T("OpenItem");

        const int maxWidth = 32;
        var text = new StringBuilder();
        int width = 0;
        var elements = StringInfo.GetTextElementEnumerator(label);
        while (elements.MoveNext())
        {
            string element = elements.GetTextElement();
            width += element[0] <= 0x7f ? 1 : 2;
            if (width > maxWidth) return text.ToString().TrimEnd() + "…";
            text.Append(element);
        }
        return text.ToString();
    }
}
