using Microsoft.Data.Sqlite;
using Nordmann.LUI.Schema;
using Nordmann.LUI.Storage;

namespace Nordmann.LUI.Indexes;

/// <summary>
/// The merge of the search index of an <c>Embedded</c> index (ADR-0093): down to one segment, as FTS5's <c>optimize</c> leaves it,
/// in steps — each step in a transaction of its own, with the write lock of the catalog taken for that step only. One <c>optimize</c>
/// writes the whole search index anew in one transaction: the write lock is held for all of it and the write-ahead log grows by the size
/// of the search index, whatever the number of entries that changed.
/// <para>
/// The steps are the ones of a linked sync (ADR-0077, <see cref="LinkedSource.MergeSql"/>): the first gives FTS5 a negative number, which
/// puts every segment into one merge; every later one a positive number, which goes on with that merge, with <c>usermerge</c> 2, so that
/// a segment another writer commits between two steps neither starts the merge over nor ends it early.
/// </para>
/// </summary>
internal sealed class EmbeddedMerge(Database database, EmbeddedSource source, IConnectionGuard? guard = null)
{
    /// <summary>
    /// The pages of FTS5 that one step merges: about 4 MB, the size at which SQLite checkpoints the write-ahead log on its own
    /// (<c>wal_autocheckpoint</c>, 1,000 pages). Measured (ADR-0093): the log stays at about 5 MB beside a search index of 14 MB and of
    /// 57 MB, and a step is shorter than a batch of the sync.
    /// </summary>
    internal const int DefaultPages = 1_024;

    /// <summary>The phase a step reports to <see cref="Database.AfterSyncTransaction"/> with.</summary>
    internal const string Phase = "merge";

    /// <summary>Merges the search index down to one segment, on the connection of the caller.</summary>
    /// <param name="writer">The connection of the run; no transaction is open on it.</param>
    /// <param name="cancellationToken">Looked at before every step. A merge that ends early leaves an index that is whole and searchable, with more than one segment.</param>
    internal void Run(SqliteConnection writer, CancellationToken cancellationToken)
    {
        var pages = database.MergePages ?? DefaultPages;
        var first = true;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool done;
            using (database.EnterWriter())
            {
                using var transaction = writer.BeginTransaction(deferred: false);
                guard?.Check(writer, transaction);
                if (first)
                {
                    // the positive steps merge a level from two segments on: a segment that another writer commits beside the merge
                    // does not end it early (ADR-0077)
                    Execute(writer, transaction, LinkedSource.UserMergeSql(source.FtsTable));
                }

                done = Step(writer, transaction, first ? LinkedSource.MergeSql(source.FtsTable) : LinkedSource.LevelMergeSql(source.FtsTable), pages);
                transaction.Commit();
            }

            first = false;
            database.AfterSyncTransaction?.Invoke(Phase);
            if (done)
            {
                return;
            }
        }
    }

    /// <summary>One step of the merge; whether it found nothing left.</summary>
    private static bool Step(SqliteConnection connection, SqliteTransaction transaction, string sql, int pages)
    {
        // FTS5 does its work in its own tables: what it changed shows in total_changes(), not in changes() (LinkedMergeStepTests)
        var before = Total(connection, transaction);
        using (var merge = Command(connection, transaction, sql))
        {
            merge.Parameters.AddWithValue("$pages", pages);
            merge.ExecuteNonQuery();
        }

        return Total(connection, transaction) - before <= 1;
    }

    private static long Total(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var command = Command(connection, transaction, LinkedSource.TotalChangesSql);
        return (long)command.ExecuteScalar()!;
    }

    private static void Execute(SqliteConnection connection, SqliteTransaction transaction, string sql)
    {
        using var command = Command(connection, transaction, sql);
        command.ExecuteNonQuery();
    }

    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction transaction, string sql)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }
}
