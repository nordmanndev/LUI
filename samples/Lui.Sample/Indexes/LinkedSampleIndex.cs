using Microsoft.Data.Sqlite;
using Nordmann.LUI.Sample.Api;
using Nordmann.LUI.Sample.Data;

namespace Nordmann.LUI.Sample.Indexes;

/// <summary>
/// A <c>Linked</c> index (ADR-0014, ADR-0015, ADR-0015): the text lives in the application's own table, and LUI only
/// reads it. The page writes to that table, as the application would; the index follows through the triggers the
/// application asked for (<c>catalog.Initialize()</c> installs them at the start; they note the key in LUI's outbox) and the
/// loop of <c>AddLuiOutbox</c> that applies the outbox, or by <c>Refresh</c> when the application tells it.
/// </summary>
internal sealed class LinkedSampleIndex(
    LuiCatalog catalog,
    LuiLinkedIndexDefinition<long, TagPayload> definition,
    string path,
    string payloadDescription,
    string description) : ILinkedSampleIndex
{
    /// <summary>The handle of the index — asked for where it is used: the call is a lookup, 0 bytes and no SQL (ADR-0075).</summary>
    private LuiLinkedIndex<long, TagPayload> Index => catalog.Index(definition);

    /// <summary>The connection to the table of the application — LUI's own connections do not write to it (ADR-0066).</summary>
    private string ConnectionString => $"Data Source={path}";

    public string Name => definition.Name;

    public IndexInfo Describe() => new(
        Index.Name,
        Index.Kind.ToString(),
        "Linked",
        Index.TypoDistance.ToString(),
        Index.TypoDictionaryState.ToString(),
        Index.Count(),
        payloadDescription,
        description,
        Index.Pending(),
        Index.Triggers().ToString());

    public SuggestResponse Suggest(string text, LuiQueryOptions options, CancellationToken cancellationToken) =>
        SuggestMapper.Run(Index, text, options, cancellationToken);

    public long UpsertRow(TagRowRequest request)
    {
        Validate(request);

        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            INSERT INTO {SampleDatabase.TagTable} (id, name, usage_count, rank, kind, color)
            VALUES ($id, $name, $usage, $rank, $kind, $color)
            ON CONFLICT(id) DO UPDATE SET
                name = excluded.name, usage_count = excluded.usage_count, rank = excluded.rank,
                kind = excluded.kind, color = excluded.color
            RETURNING id
            """;
        command.Parameters.AddWithValue("$id", request.Id is { } id ? id : DBNull.Value);
        command.Parameters.AddWithValue("$name", request.Name.Trim());
        command.Parameters.AddWithValue("$usage", request.UsageCount);
        command.Parameters.AddWithValue("$rank", request.Rank);
        command.Parameters.AddWithValue("$kind", request.Kind.Trim());
        command.Parameters.AddWithValue("$color", request.Color);
        return (long)command.ExecuteScalar()!;
    }

    public bool DeleteRow(long id)
    {
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"DELETE FROM {SampleDatabase.TagTable} WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteNonQuery() > 0;
    }

    public int Refresh(IReadOnlyCollection<long> keys, CancellationToken cancellationToken) =>
        Index.RefreshMany(keys, transaction: null, cancellationToken);

    public int ApplyPending(CancellationToken cancellationToken) => Index.ApplyPending(cancellationToken);

    public void SetTriggers(bool create)
    {
        if (create)
        {
            Index.CreateTriggers();
        }
        else
        {
            Index.DropTriggers();
        }
    }

    public LuiIntegrityReport Check() => Index.Check();

    public void Optimize() => Index.Optimize();

    public void WarmUpTypoDictionary(CancellationToken cancellationToken) => Index.WarmUpTypoDictionary(cancellationToken);

    public void RebuildTypoDictionary(CancellationToken cancellationToken) => Index.RebuildTypoDictionary(cancellationToken);

    public object Sync(CancellationToken cancellationToken) => Index.Sync(options: null, cancellationToken);

    private static void Validate(TagRowRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 80)
        {
            throw new ArgumentException("name is 1 … 80 characters.", nameof(request));
        }

        if (string.IsNullOrWhiteSpace(request.Kind) || request.Kind.Trim().Length > 40)
        {
            throw new ArgumentException("kind is 1 … 40 characters.", nameof(request));
        }

        if (!IsColor(request.Color))
        {
            throw new ArgumentException("color is #rrggbb.", nameof(request));
        }

        if (request.Rank is < 0 or > 3)
        {
            throw new ArgumentException("rank is 0 (System) … 3 (Normal).", nameof(request));
        }

        if (request.UsageCount is < 0 or > 536_870_911)
        {
            throw new ArgumentException("usageCount is 0 … 536,870,911.", nameof(request));
        }
    }

    private static bool IsColor(string color) =>
        color.Length == 7 && color[0] == '#' && color.Skip(1).All(char.IsAsciiHexDigit);
}
