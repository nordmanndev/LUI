using Microsoft.Data.Sqlite;
using Nordmann.LUI.Schema;
using Nordmann.LUI.Storage;

namespace Nordmann.LUI.Indexes;

/// <summary>
/// The one place that says what an error of SQLite means for a write to an index, and that makes the exception of LUI for it
/// (issue #350): the database may not be written (ADR-0068), or the index has used up its document ids. An operation that
/// writes asks <see cref="Is"/> in the filter of its <c>catch</c> and throws what <see cref="Of"/> makes — it decides nothing
/// itself, so a new kind of refusal is added here and reaches every operation.
/// </summary>
internal static class WriteRefusal
{
    /// <summary>SQLITE_CONSTRAINT_CHECK: a CHECK constraint failed.</summary>
    private const int SqliteCheckConstraintFailed = 275;

    /// <summary>Whether an error of SQLite is a refusal of a write that LUI explains.</summary>
    /// <param name="exception">The error of SQLite.</param>
    /// <returns><see langword="true"/> when <see cref="Of"/> has an exception for it.</returns>
    internal static bool Is(SqliteException exception) => Database.IsReadOnlyRefusal(exception) || IsDocIdExhausted(exception);

    /// <summary>The exception of LUI for a refusal: it names the reason, the operation and the index, and the error of SQLite is its inner exception.</summary>
    /// <param name="exception">The error of SQLite, one that <see cref="Is"/> said yes to.</param>
    /// <param name="database">The database the write was meant for.</param>
    /// <param name="operation">What was refused, in words: "writing an entry".</param>
    /// <param name="indexName">The index the write was meant for.</param>
    /// <param name="linked">Whether the index is a linked one: the way out of used-up document ids differs.</param>
    /// <returns>The exception to throw.</returns>
    internal static InvalidOperationException Of(
        SqliteException exception, Database database, string operation, string indexName, bool linked = false) =>
        IsDocIdExhausted(exception)
            ? DocIdsExhausted(indexName, linked, exception)
            : database.ReadOnlyRefusal(operation, indexName, exception);

    private static bool IsDocIdExhausted(SqliteException exception) =>
        exception.SqliteExtendedErrorCode == SqliteCheckConstraintFailed
        && exception.Message.Contains("doc_id", StringComparison.Ordinal);

    private static InvalidOperationException DocIdsExhausted(string indexName, bool linked, SqliteException exception) =>
        new(
            $"The index '{indexName}' has used up its document ids (0 … {RowId.MaxDocId:N0}); a new entry gets the "
            + "highest id plus one. "
            + (linked
                ? "Drop the index (LuiCatalog.DropIndex), create it again and sync it"
                : "Export the entries, drop the index (LuiCatalog.DropIndex), create it again and load them")
            + ": the ids start from 1 again.",
            exception);
}
