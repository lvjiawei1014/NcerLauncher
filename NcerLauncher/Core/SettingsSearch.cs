namespace NcerLauncher.Core;

public sealed class SettingsSearch(Func<string,string> localize, Func<string,Task<bool>> open) : ISearchProvider
{
    private sealed record Entry(string Key, string Target, string[] Names, string[] Exact);
    private static readonly Entry[] entries =
    [
        new("Environment", "environment", ["编辑环境变量","环境变量","编辑系统环境变量","Edit environment variables","Environment variables"], ["PATH","env"]),
        new("Display", "ms-settings:display", ["显示设置","显示","分辨率","缩放","Display settings","Display","Resolution","Scaling"], []),
        new("Sound", "ms-settings:sound", ["声音设置","声音","音量","输出设备","Sound settings","Sound","Volume","Output device"], []),
        new("Proxy", "ms-settings:network-proxy", ["网络代理","代理","Network proxy","Proxy"], []),
        new("DefaultApps", "ms-settings:defaultapps", ["默认应用","Default apps"], []),
        new("Update", "ms-settings:windowsupdate", ["Windows 更新","系统更新","Windows Update"], [])
    ];
    public string Id => "setting";
    public string Prefix => "setting:";
    public bool Matches(string text) => true;
    public Task<IReadOnlyList<SearchResult>> SearchAsync(SearchQuery query, CancellationToken token)
    {
        var results = new List<SearchResult>();
        foreach (var entry in entries)
        {
            var rank = entry.Exact.Contains(query.Text, StringComparer.OrdinalIgnoreCase) ? 0 :
                entry.Names.Min(n => n.Equals(query.Text, StringComparison.OrdinalIgnoreCase) ? 0 :
                    n.StartsWith(query.Text, StringComparison.OrdinalIgnoreCase) ? 1 :
                    n.Contains(query.Text, StringComparison.OrdinalIgnoreCase) ? 2 : 99);
            if (rank < 99) results.Add(new(Id, entry.Key, localize("Search" + entry.Key), localize("SearchWindows"), rank));
        }
        return Task.FromResult<IReadOnlyList<SearchResult>>(results);
    }
    public Task<bool> ActivateAsync(SearchResult result) => open(entries.Single(e => e.Key == result.Id).Target);
}
