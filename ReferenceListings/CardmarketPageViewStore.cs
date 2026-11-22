using System.Text.RegularExpressions;
using Cassandra;

namespace Coflnet.Ane.ReferenceListings;

public sealed record CardmarketPageView(string Url, string Html, DateTimeOffset CapturedAt)
{
    public DateTimeOffset ExpiresAt => CapturedAt.AddDays(1);

    public ReferenceListingPreviewResponse? Preview(Uri uri, ReferenceListingPreviewService service, string? selector = null,
        List<string>? extras = null)
    {
        if (ExpiresAt <= DateTimeOffset.UtcNow || !TryGetProductUrl(uri.AbsoluteUri, out var product) || product.AbsoluteUri != Url
            || extras is { Count: > 0 }
            || selector is not (null or "" or "cardmarket:trend" or "cardmarket:avg30" or "cardmarket:avg7" or "cardmarket:avg1"))
            return null;
        var preview = service.Build(uri, Html, selector, extras);
        if (preview.SelectedReference is null)
            return null;
        foreach (var price in preview.PriceCandidates)
            price.Source = "cardmarket-browser";
        preview.SandboxHtml = null;
        return preview;
    }

    private static readonly Regex SinglesPath = new(@"^/[a-z]{2}/[^/]+/Products/Singles/[^/]+/[^/]+/?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex FinishFilter = new(@"^(?:isFoil|isReverseHolo|isFirstEd|isSigned|isAltered)=[YN]$", RegexOptions.Compiled);

    public static bool TryGetProductUrl(string? value, out Uri product)
    {
        product = null!;
        if (!ReferenceListingUrlPolicy.TryCreateWebUri(value, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || uri.Host is not ("cardmarket.com" or "www.cardmarket.com") || !SinglesPath.IsMatch(uri.AbsolutePath))
            return false;
        var filters = uri.Query.TrimStart('?').Split('&').Where(value => FinishFilter.IsMatch(value)).Order(StringComparer.Ordinal);
        product = new UriBuilder(uri) { Host = "www.cardmarket.com", Path = uri.AbsolutePath.TrimEnd('/'),
            Query = string.Join('&', filters), Fragment = "" }.Uri;
        return true;
    }
}

public interface ICardmarketPageViewStore
{
    Task SaveAsync(string userId, CardmarketPageView view, CancellationToken ct);
    Task<CardmarketPageView?> ReadAsync(string userId, CancellationToken ct);
    Task DeleteAsync(string userId, CancellationToken ct = default);
}

public sealed class CassandraCardmarketPageViewStore : ICardmarketPageViewStore
{
    private const string Table = "cardmarket_last_page_views";
    private readonly ISession session;

    public CassandraCardmarketPageViewStore(ISession session)
    {
        this.session = session;
        session.Execute($"CREATE TABLE IF NOT EXISTS {Table} (user_id text PRIMARY KEY, url text, html text, captured_at timestamp) WITH default_time_to_live = 86400");
    }

    public async Task SaveAsync(string userId, CardmarketPageView view, CancellationToken ct) =>
        await Execute(new SimpleStatement($"INSERT INTO {Table} (user_id, url, html, captured_at) VALUES (?, ?, ?, ?) USING TTL 86400",
            userId, view.Url, view.Html, view.CapturedAt), ct);

    public async Task<CardmarketPageView?> ReadAsync(string userId, CancellationToken ct)
    {
        var row = (await Execute(new SimpleStatement($"SELECT url, html, captured_at FROM {Table} WHERE user_id = ?", userId), ct)).FirstOrDefault();
        if (row == null || row.IsNull("captured_at") || row.IsNull("url") || row.IsNull("html"))
            return null;
        var view = new CardmarketPageView(row.GetValue<string>("url"), row.GetValue<string>("html"), row.GetValue<DateTimeOffset>("captured_at"));
        return view.ExpiresAt > DateTimeOffset.UtcNow ? view : null;
    }

    public async Task DeleteAsync(string userId, CancellationToken ct = default) =>
        await Execute(new SimpleStatement($"DELETE FROM {Table} WHERE user_id = ?", userId), ct);

    private Task<RowSet> Execute(IStatement statement, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return session.ExecuteAsync(statement).WaitAsync(ct);
    }
}
