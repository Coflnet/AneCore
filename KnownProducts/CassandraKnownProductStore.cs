using Cassandra;
using Cassandra.Data.Linq;
using Cassandra.Mapping;
using ISession = Cassandra.ISession;

namespace Coflnet.Ane.KnownProducts;

/// <summary>
/// Cassandra-backed <see cref="IKnownProductStore"/>. The table is created with an explicit CQL
/// statement (rather than <c>Table&lt;T&gt;.CreateIfNotExistsAsync()</c>) so the nested
/// <c>map&lt;text, frozen&lt;set&lt;text&gt;&gt;&gt;</c> column type for <see cref="KnownProduct.PossibleAttributes"/>
/// is exact - the driver's POCO-&gt;DDL inference does not reliably generate nested frozen collection
/// types. The <see cref="Table{TPoco}"/> mapping below is only used for statements (insert/select/delete),
/// which serialize against the live cluster schema rather than re-deriving it from the POCO.
/// </summary>
public class CassandraKnownProductStore : IKnownProductStore
{
    private readonly ISession session;
    private readonly Table<KnownProduct> table;
    private static bool tableInitialized;
    private static readonly SemaphoreSlim InitLock = new(1, 1);

    public CassandraKnownProductStore(ISession session)
    {
        this.session = session;

        var mapping = new MappingConfiguration()
            .Define(new Map<KnownProduct>()
                .TableName("known_products")
                .PartitionKey(p => p.Id)
                .Column(p => p.Id, cm => cm.WithName("id"))
                .Column(p => p.Brand, cm => cm.WithName("brand"))
                .Column(p => p.Model, cm => cm.WithName("model"))
                .Column(p => p.Name, cm => cm.WithName("name"))
                .Column(p => p.Categories, cm => cm.WithName("categories").WithDbType<List<string>>())
                .Column(p => p.Vertical, cm => cm.WithName("vertical"))
                .Column(p => p.Aliases, cm => cm.WithName("aliases").WithDbType<HashSet<string>>())
                .Column(p => p.PossibleAttributes, cm => cm.WithName("possible_attributes"))
                .Column(p => p.ExcludeTerms, cm => cm.WithName("exclude_terms").WithDbType<HashSet<string>>())
                .Column(p => p.Source, cm => cm.WithName("source"))
                .Column(p => p.VerifiedAt, cm => cm.WithName("verified_at")));

        table = new Table<KnownProduct>(session, mapping);
    }

    /// <summary>Partition key value for the single row this store keeps its applied-seed-version marker under.</summary>
    private const string SeedVersionRowKey = "applied_seed_version";

    public async Task InitializeAsync()
    {
        if (tableInitialized) return;
        await InitLock.WaitAsync();
        try
        {
            if (tableInitialized) return;
            await session.ExecuteAsync(new SimpleStatement(@"
                CREATE TABLE IF NOT EXISTS known_products (
                    id text PRIMARY KEY,
                    brand text,
                    model text,
                    name text,
                    categories list<text>,
                    vertical text,
                    aliases set<text>,
                    possible_attributes map<text, frozen<set<text>>>,
                    exclude_terms set<text>,
                    source text,
                    verified_at timestamp
                )"));
            // Tiny key/value table for operational metadata about the catalogue as a whole - currently
            // just the applied KnownProductSeed.Version, so a seeder can skip re-upserting the full seed
            // (tens of thousands of rows once the wider catalogue is loaded) when nothing changed.
            await session.ExecuteAsync(new SimpleStatement(@"
                CREATE TABLE IF NOT EXISTS known_products_meta (
                    key text PRIMARY KEY,
                    value text
                )"));
            tableInitialized = true;
        }
        finally
        {
            InitLock.Release();
        }
    }

    public async Task<IReadOnlyList<KnownProduct>> GetAllAsync()
    {
        var products = new List<KnownProduct>();
        byte[]? pagingState = null;
        do
        {
            IPage<KnownProduct> page;
            for (var attempt = 0; ; attempt++)
            {
                var query = table.Select(p => p).SetPageSize(500);
                if (pagingState != null)
                    query = query.SetPagingState(pagingState);
                try
                {
                    page = await query.ExecutePagedAsync();
                    break;
                }
                catch (ReadTimeoutException) when (attempt < 5)
                {
                    // Back off on this cursor (250 ms to 4 s) instead of restarting a multi-minute scan.
                    await Task.Delay(TimeSpan.FromMilliseconds(250 << attempt));
                }
            }
            products.AddRange(page);
            pagingState = page.PagingState;
        } while (pagingState != null);
        return products;
    }

    public async Task<KnownProduct?> GetAsync(string id) =>
        await table.Where(p => p.Id == id).FirstOrDefault().ExecuteAsync();

    public async Task UpsertAsync(KnownProduct product) =>
        await table.Insert(product).ExecuteAsync();

    public async Task DeleteAsync(string id) =>
        await table.Where(p => p.Id == id).Delete().ExecuteAsync();

    /// <summary>Every field is compared atomically; empty multi-cell collections are stored as null.</summary>
    public static SimpleStatement BuildSeedDeleteStatement(KnownProduct p) => new(
        "DELETE FROM known_products WHERE id = ? IF source = ? AND verified_at = ? AND brand = ? AND model = ? AND name = ? AND vertical = ? AND categories = ? AND aliases = ? AND possible_attributes = ? AND exclude_terms = ?",
        p.Id, p.Source, p.VerifiedAt, p.Brand, p.Model, p.Name, p.Vertical,
        p.Categories.Count == 0 ? null : p.Categories, p.Aliases.Count == 0 ? null : p.Aliases,
        p.PossibleAttributes.Count == 0 ? null : p.PossibleAttributes, p.ExcludeTerms.Count == 0 ? null : p.ExcludeTerms);

    public async Task<bool> DeleteSeedIfUnchangedAsync(KnownProduct expected)
    {
        if (!expected.Source.StartsWith(KnownProductSeed.SourcePrefix, StringComparison.Ordinal)) return false;
        var result = await session.ExecuteAsync(BuildSeedDeleteStatement(expected));
        return result.FirstOrDefault()?.GetValue<bool>("[applied]") == true;
    }

    public async Task<string?> GetAppliedSeedVersionAsync()
    {
        var statement = new SimpleStatement("SELECT value FROM known_products_meta WHERE key = ?", SeedVersionRowKey);
        var result = await session.ExecuteAsync(statement);
        var row = result.FirstOrDefault();
        return row?.GetValue<string>("value");
    }

    public async Task SetAppliedSeedVersionAsync(string version)
    {
        var statement = new SimpleStatement(
            "INSERT INTO known_products_meta (key, value) VALUES (?, ?)", SeedVersionRowKey, version);
        await session.ExecuteAsync(statement);
    }
}
