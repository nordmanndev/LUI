using Microsoft.Data.Sqlite;
using Nordmann.LUI.Schema;

namespace Nordmann.LUI.Indexes;

/// <summary>
/// Checks, when a <c>Linked</c> index is created, that the application's table is what the link says — and changes
/// nothing (ADR-0015): the table, its columns, and a key that is its <c>INTEGER PRIMARY KEY</c>, the rowid of the
/// table and with it the document id of the index — or, for an index with text keys, its primary key of a text type (ADR-0080).
/// </summary>
internal static class LinkedTable
{
    internal static void Verify(
        SqliteConnection connection,
        SqliteTransaction transaction,
        LinkDefinition link,
        IReadOnlyList<string> payloadColumns,
        bool textKeys = false)
    {
        var columns = Columns(connection, transaction, link.Table);
        if (columns.Count == 0)
        {
            throw new LuiLinkedTableException($"The table '{link.Table}' that the index is linked to is not there.");
        }

        if (textKeys)
        {
            VerifyTextKey(connection, transaction, link, columns);
        }
        else if (!columns.TryGetValue(link.Key, out var key) || key.PrimaryKey != 1
            || columns.Values.Count(column => column.PrimaryKey > 0) != 1
            || !string.Equals(key.Type, "INTEGER", StringComparison.OrdinalIgnoreCase)
            || WithoutRowId(connection, transaction, link.Table)
            || HasPrimaryKeyIndex(connection, transaction, link.Table))
        {
            throw new LuiLinkedTableException(
                $"The key '{link.Key}' of the table '{link.Table}' must be its INTEGER PRIMARY KEY — the rowid of the table, "
                + "which is the document id of the index. A table with a text key is linked with a LuiLinkedIndexDefinition<string>; "
                + "a table with another key can be indexed as an embedded index.");
        }

        string[] named = [link.Text, .. new[] { link.Weight, link.Priority }.OfType<string>(), .. payloadColumns];
        var missing = named.Where(column => !columns.ContainsKey(column)).ToArray();
        if (missing.Length > 0)
        {
            throw new LuiLinkedTableException(
                $"The table '{link.Table}' has no column {string.Join(", ", missing.Select(column => $"'{column}'"))}.");
        }
    }

    /// <summary>
    /// The key of a linked index with text keys (issue #267, ADR-0080): the single column of the primary key, of a text type, compared
    /// with the collation <c>BINARY</c> — with or without a rowid. The sync walks the table in the order of the key and selects its own
    /// entries by the same ranges; under another collation the two orders would differ.
    /// </summary>
    private static void VerifyTextKey(
        SqliteConnection connection,
        SqliteTransaction transaction,
        LinkDefinition link,
        Dictionary<string, (string Type, long PrimaryKey)> columns)
    {
        if (!columns.TryGetValue(link.Key, out var key) || key.PrimaryKey != 1
            || columns.Values.Count(column => column.PrimaryKey > 0) != 1
            || !HasTextAffinity(key.Type))
        {
            throw new LuiLinkedTableException(
                $"The key '{link.Key}' of the table '{link.Table}' must be its primary key, one column of a text type (TEXT, VARCHAR, CHAR, CLOB) "
                + "— the index is declared with string keys. A table with an INTEGER PRIMARY KEY is linked with a "
                + "LuiLinkedIndexDefinition<long>; a table with a key of several columns can be indexed as an embedded index.");
        }

        var collation = PrimaryKeyCollation(connection, transaction, link.Table);
        if (!string.Equals(collation, "BINARY", StringComparison.OrdinalIgnoreCase))
        {
            throw new LuiLinkedTableException(
                $"The key '{link.Key}' of the table '{link.Table}' is compared with the collation {collation ?? "(unknown)"}; a linked index "
                + "needs the collation BINARY on the key — the default. Declare the primary key without COLLATE, or index the table as an "
                + "embedded index.");
        }
    }

    /// <summary>SQLite's rule of the affinity (the declared type): INT wins, then CHAR, CLOB or TEXT make a text.</summary>
    private static bool HasTextAffinity(string declaredType) =>
        !declaredType.Contains("INT", StringComparison.OrdinalIgnoreCase)
        && (declaredType.Contains("CHAR", StringComparison.OrdinalIgnoreCase)
            || declaredType.Contains("CLOB", StringComparison.OrdinalIgnoreCase)
            || declaredType.Contains("TEXT", StringComparison.OrdinalIgnoreCase));

    /// <summary>The collation of the first column of the index of the primary key; <see langword="null"/> when there is none.</summary>
    private static string? PrimaryKeyCollation(SqliteConnection connection, SqliteTransaction transaction, string table)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "SELECT x.coll FROM pragma_index_list($table) l JOIN pragma_index_xinfo(l.name) x WHERE l.origin = 'pk' AND x.seqno = 0;";
        command.Parameters.AddWithValue("$table", table);
        return command.ExecuteScalar() as string;
    }

    private static Dictionary<string, (string Type, long PrimaryKey)> Columns(
        SqliteConnection connection, SqliteTransaction transaction, string table)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT name, type, pk FROM pragma_table_info($table);";
        command.Parameters.AddWithValue("$table", table);

        var columns = new Dictionary<string, (string, long)>(StringComparer.OrdinalIgnoreCase);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            columns[reader.GetString(0)] = (reader.GetString(1), reader.GetInt64(2));
        }

        return columns;
    }

    /// <summary>
    /// A primary key with an index of its own is no alias of the rowid — <c>INTEGER PRIMARY KEY DESC</c> is such a key,
    /// and its column may hold text (review of pull request 16, S3).
    /// </summary>
    private static bool HasPrimaryKeyIndex(SqliteConnection connection, SqliteTransaction transaction, string table)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT count(*) FROM pragma_index_list($table) WHERE origin = 'pk';";
        command.Parameters.AddWithValue("$table", table);
        return (long)command.ExecuteScalar()! > 0;
    }

    private static bool WithoutRowId(SqliteConnection connection, SqliteTransaction transaction, string table)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT wr FROM pragma_table_list WHERE schema = 'main' AND name = $table;";
        command.Parameters.AddWithValue("$table", table);
        return command.ExecuteScalar() is long withoutRowId && withoutRowId != 0;
    }
}
