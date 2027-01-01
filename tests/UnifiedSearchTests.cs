using NcerLauncher.Core;

internal static class UnifiedSearchTests
{
    public static async Task Run(Action<bool,string> check)
    {
        string? copied = null, opened = null;
        var index = new SearchService();
        var state = new LauncherState();
        index.Rebuild([new("zip", "7-Zip", "zip"), new("proxy", "Proxy", "proxy")], state);
        var slow = new DeferredProvider();
        var search = new SearchCoordinator(new AppSearchProvider(index, id => id, _ => true),
            new SettingsSearch(k => k, uri => { opened = uri; return Task.FromResult(true); }),
            new CalculatorSearch(k => k, value => copied = value), slow);
        await search.QueryAsync("(128+64)/3");
        await search.ActivateAsync(search.Selected!);
        check(copied == "64", "Calculation and default copy action");
        foreach (var (expression, expected) in new[] { ("=-(2+.5)*4", "-10"), ("=1/0", "SearchDivideZero"),
            ("=(1+2", "SearchParen"), ("=79228162514264337593543950335+1", "SearchOverflow") })
        {
            await search.QueryAsync(expression);
            check(search.Selected?.Title == expected, expression);
        }
        foreach (var input in new[] { "123", @"C:\Temp", "7-Zip", "1/0" })
        {
            await search.QueryAsync(input);
            check(search.Results.All(r => r.Source != "calculator"), "Plain text " + input);
        }
        foreach (var (query, key) in new[] { ("huanjingbianliang", "Environment"), ("setting:HJBL", "Environment"),
            ("xssz", "Display"), ("shengyin", "Sound"), ("wldl", "Proxy"), ("mryy", "DefaultApps"), ("xtgx", "Update") })
        {
            await search.QueryAsync(query);
            check(search.Results.Any(row => row.Source == "setting" && row.Id == key), "Setting pinyin " + query);
        }
        await search.QueryAsync("PATH");
        await search.ActivateAsync(search.Selected!);
        check(opened == "environment", "PATH activates environment settings");
        await search.QueryAsync("Pathfinder");
        check(!search.Results.Any(), "Exact-only setting alias");
        await search.QueryAsync("proxy");
        check(search.Results.Select(r => r.Source).SequenceEqual(["app","setting"]), "Equal match prefers apps");
        foreach (var (q, source) in new[] { ("APP:proxy","app"), ("setting:proxy","setting") })
        {
            await search.QueryAsync(q);
            check(search.Results.Single().Source == source, "Scoped query " + q);
        }
        var first = search.QueryAsync("slow:old");
        var old = slow.Pending;
        var oldToken = slow.Token;
        await search.QueryAsync("");
        old.SetResult([new("slow","old","old")]);
        await first;
        check(oldToken.IsCancellationRequested && search.Results.Count == 0, "Clearing invalidates late batches");
        var mixed = search.QueryAsync("proxy slow");
        var stale = slow.Pending;
        await search.QueryAsync("app:proxy");
        stale.SetResult([new("slow","outdated","outdated")]);
        await mixed;
        check(search.Results.Single().Source == "app", "New query rejects stale results");
        slow.MatchAll = true;
        var ranked = search.QueryAsync("proxy");
        search.Select(search.Results.Single(r => r.Source == "setting"));
        slow.Pending.SetResult([new("slow","first","first", Rank: -1)]);
        await ranked;
        check(search.Results[0].Source == "slow" && search.Selected?.Source == "setting", "Late results preserve selection");
        var custom = search.QueryAsync("slow:demo");
        slow.Pending.SetResult([new("slow","demo","demo")]);
        await custom;
        check(await search.ActivateAsync(search.Selected!) && slow.Activated == "demo", "Registered source activation");
        var failed = search.QueryAsync("slow:failure");
        slow.Pending.SetException(new InvalidOperationException("source unavailable"));
        await failed;
        check(search.Selected is { Actionable: false, Title: "source unavailable" }, "Explicit source failure");
    }

    private sealed class DeferredProvider : ISearchProvider
    {
        public string Id => "slow";
        public string Prefix => "slow:";
        public bool MatchAll;
        public string? Activated;
        public CancellationToken Token;
        public TaskCompletionSource<IReadOnlyList<SearchResult>> Pending = new();
        public bool Matches(string text) => MatchAll || text.EndsWith(" slow");
        public Task<IReadOnlyList<SearchResult>> SearchAsync(SearchQuery query, CancellationToken token)
        {
            Token = token;
            Pending = new();
            return Pending.Task;
        }
        public Task<bool> ActivateAsync(SearchResult result)
        {
            Activated = result.Id;
            return Task.FromResult(true);
        }
    }
}
