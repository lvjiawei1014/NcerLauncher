namespace NcerLauncher.Core;

public sealed record SearchResult(string Source, string Id, string Title, string Subtitle = "",
    int Rank = 0, string? IconId = null, string Hint = "", bool Actionable = true)
{
    public bool HasSubtitle => Subtitle.Length > 0;
    public override string ToString() => string.Join(", ", new[] { Title, Subtitle, Hint }
        .Where(value => !string.IsNullOrEmpty(value)));
}

public sealed record SearchQuery(string Text, bool Explicit);

public interface ISearchProvider
{
    string Id { get; }
    string? Prefix { get; }
    bool Matches(string text);
    Task<IReadOnlyList<SearchResult>> SearchAsync(SearchQuery query, CancellationToken token);
    Task<bool> ActivateAsync(SearchResult result);
}

// Query and selection changes are made on the owning UI context.
public sealed class SearchCoordinator(params ISearchProvider[] providers)
{
    private CancellationTokenSource? pending;
    private long version;
    private readonly Dictionary<string, IReadOnlyList<SearchResult>> batches = [];
    private (string, string)? chosen;
    public IReadOnlyList<SearchResult> Results { get; private set; } = [];
    public SearchResult? Selected { get; private set; }
    public event Action? Changed;

    public void Select(SearchResult result)
    {
        if (!Results.Contains(result)) return;
        Selected = result;
        chosen = (result.Source, result.Id);
    }

    public async Task QueryAsync(string input)
    {
        long current = ++version;
        pending?.Cancel();
        using var lifetime = new CancellationTokenSource();
        pending = lifetime;
        batches.Clear();
        Results = [];
        Selected = null;
        chosen = null;
        bool starting = true;
        try
        {
            var text = input.Trim();
            if (text.Length == 0) { Changed?.Invoke(); return; }
            var scoped = providers.FirstOrDefault(p => p.Prefix is { Length: > 0 } prefix &&
                text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            var query = new SearchQuery(scoped is null ? text : text[scoped.Prefix!.Length..].Trim(), scoped is not null);
            var tasks = providers.Where(p => scoped is null || p == scoped).Select(Run).ToArray();
            starting = false;
            Publish();
            await Task.WhenAll(tasks);

            void Publish()
            {
                if (current != version) return;
                Results = providers.SelectMany(p => batches.GetValueOrDefault(p.Id) ?? [])
                    .OrderBy(r => r.Rank).ToArray();
                Selected = Results.FirstOrDefault(r => chosen == (r.Source, r.Id)) ?? Results.FirstOrDefault();
                Changed?.Invoke();
            }

            async Task Run(ISearchProvider provider)
            {
                IReadOnlyList<SearchResult> batch;
                try
                {
                    if (!query.Explicit && !provider.Matches(query.Text)) return;
                    batch = await provider.SearchAsync(query, lifetime.Token);
                }
                catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { return; }
                catch (Exception ex)
                {
                    if (!query.Explicit) return;
                    batch = [new(provider.Id, "error", ex.Message, Actionable: false)];
                }
                if (current != version) return;
                batches[provider.Id] = batch;
                if (!starting) Publish();
            }
        }
        finally { if (current == version) pending = null; }
    }

    public Task<bool> ActivateAsync(SearchResult result) =>
        result.Actionable && Results.Contains(result)
            ? providers.First(p => p.Id == result.Source).ActivateAsync(result)
            : Task.FromResult(false);
}

public sealed class AppSearchProvider(SearchService index, Func<string,string> name, Func<string,bool> launch) : ISearchProvider
{
    public string Id => "app";
    public string Prefix => "app:";
    public bool Matches(string text) => true;
    public Task<IReadOnlyList<SearchResult>> SearchAsync(SearchQuery query, CancellationToken token) =>
        Task.FromResult<IReadOnlyList<SearchResult>>(index.SearchWithPaths(query.Text)
            .Select(r => new SearchResult(Id, r.App.Id, name(r.App.Id), r.FolderPath, Math.Min(3, r.Rank), r.App.Id)).ToArray());
    public Task<bool> ActivateAsync(SearchResult result) => Task.FromResult(launch(result.Id));
}
