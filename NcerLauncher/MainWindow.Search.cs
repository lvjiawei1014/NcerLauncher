using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using NcerLauncher.Core;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private readonly System.Collections.ObjectModel.ObservableCollection<SearchResult> visibleResults = [];
    private SearchCoordinator search = null!;
    private bool refreshingResults, activatingResult;

    private void InitializeSearch()
    {
        search = new(new AppSearchProvider(VM.Search, VM.Name, id => VM.Launch(id)),
            new SettingsSearch(T, OpenSettingAsync), new CalculatorSearch(T, value =>
            {
                var package = new DataPackage();
                package.SetText(value);
                Clipboard.SetContent(package);
                Clipboard.Flush();
            }));
        SearchList.ItemsSource = visibleResults;
        search.Changed += () =>
        {
            refreshingResults = true;
            try
            {
                ReconcileSearchRows(search.Results);
                SearchList.SelectedIndex = search.Selected is { } selected
                    ? visibleResults.IndexOf(VisibleRow(selected)!) : -1;
                SearchEmpty.Visibility = Searching && search.Results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            finally { refreshingResults = false; }
        };
    }

    private static (string, string) Key(SearchResult row) => (row.Source, row.Id);

    private SearchResult? VisibleRow(SearchResult result) =>
        visibleResults.FirstOrDefault(row => Key(row) == Key(result));

    private SearchResult? CurrentResult(SearchResult row) =>
        search.Results.FirstOrDefault(result => Key(result) == Key(row));

    private void ReconcileSearchRows(IReadOnlyList<SearchResult> results)
    {
        var keys = results.Select(Key).ToHashSet();
        for (int i = visibleResults.Count - 1; i >= 0; i--)
            if (!keys.Contains(Key(visibleResults[i]))) visibleResults.RemoveAt(i);

        for (int i = 0; i < results.Count; i++)
        {
            var next = results[i];
            if (i == visibleResults.Count) { visibleResults.Add(next); continue; }
            if (Key(visibleResults[i]) != Key(next))
            {
                if (VisibleRow(next) is { } existing)
                    visibleResults.Move(visibleResults.IndexOf(existing), i);
                else { visibleResults.Insert(i, next); continue; }
            }

            var previous = visibleResults[i];
            // Rank influences ordering only. Keep the realized container for identical content.
            if (previous != next && previous with { Rank = next.Rank } != next)
                visibleResults[i] = next;
        }
    }

    private void UpdateQuery() => _ = search.QueryAsync(SearchBox.Text);

    private void SearchSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!refreshingResults && SearchList.SelectedItem is SearchResult row && CurrentResult(row) is { } result) search.Select(result);
    }

    private void SearchIconChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        var host = (ContentControl)sender;
        if (args.NewValue is SearchResult { IconId: { } id })
        {
            host.Content = CreateIcon(id, 28);
            host.Margin = new Thickness(0, 0, 10, 0);
            host.Visibility = Visibility.Visible;
        }
        else { host.Content = null; host.Visibility = Visibility.Collapsed; }
    }

    private void SearchContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        var source = args.OriginalSource as DependencyObject;
        while (source is not null && source != SearchList && source is not ListViewItem)
            source = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(source);
        if (source is not ListViewItem { Content: SearchResult row } item ||
            CurrentResult(row) is not { Actionable: true } result) return;

        SearchList.SelectedItem = row;
        if (result.Source == "app")
        {
            ShowAppMenu(item, result.Id, args);
            return;
        }

        args.Handled = true;
        var menu = new MenuFlyout();
        bool copy = result.Source == "calculator";
        var action = new MenuFlyoutItem
        {
            Text = T(copy ? "SearchCopyResult" : "Open"),
            Icon = new SymbolIcon(copy ? Symbol.Copy : Symbol.OpenWith)
        };
        action.Click += (_, _) => ActivateResult(result);
        menu.Items.Add(action);
        StyleMenu(menu);
        if (args.TryGetPosition(item, out var point)) menu.ShowAt(item, point);
        else menu.ShowAt(item);
    }

    private void SearchItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is SearchResult row && CurrentResult(row) is { } result) ActivateResult(result);
    }

    private async void ActivateResult(SearchResult result)
    {
        if (activatingResult || hiding || !result.Actionable) return;
        activatingResult = true;
        try { if (await search.ActivateAsync(result)) HideLauncher(); }
        catch (Exception ex) { VM.Report(ex.Message); }
        finally { activatingResult = false; }
    }

    private void Search_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!Searching || composing || Environment.TickCount64 - compositionEndedAt < 100) return;
        if (e.Key == VirtualKey.Enter && search.Selected is { } selected)
        {
            e.Handled = true;
            ActivateResult(selected);
        }
        else if (e.Key is VirtualKey.Up or VirtualKey.Down && search.Results.Count > 0)
        {
            SearchList.SelectedIndex = Math.Clamp(SearchList.SelectedIndex + (e.Key == VirtualKey.Down ? 1 : -1),
                0, search.Results.Count - 1);
            SearchList.ScrollIntoView(SearchList.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Escape) { SearchBox.Text = ""; e.Handled = true; }
    }

    private async Task<bool> OpenSettingAsync(string target)
    {
        if (target != "environment")
        {
            if (await Launcher.LaunchUriAsync(new Uri(target))) return true;
            throw new InvalidOperationException(T("SearchOpenFailed"));
        }
        var system = Environment.SystemDirectory;
        var library = Path.Combine(system, "sysdm.cpl");
        if (NativeLibrary.TryLoad(library, out var handle))
        {
            try
            {
                if (NativeLibrary.TryGetExport(handle, "EditEnvironmentVariables", out _))
                {
                    try
                    {
                        using var process = Process.Start(new ProcessStartInfo(Path.Combine(system, "rundll32.exe"))
                            { Arguments = $"\"{library}\",EditEnvironmentVariables", UseShellExecute = false });
                        if (process is not null) return true;
                    }
                    catch (System.ComponentModel.Win32Exception) { /* Try the advanced settings page. */ }
                }
            }
            finally { NativeLibrary.Free(handle); }
        }
        using var fallback = Process.Start(new ProcessStartInfo(Path.Combine(system, "SystemPropertiesAdvanced.exe"))
            { UseShellExecute = true });
        VM.Report(T("SearchEnvironmentFallback"));
        return fallback is not null;
    }
}
