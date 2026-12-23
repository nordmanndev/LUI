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
/// <para>
/// <b>When it is through.</b> When a step finds nothing left, as in a linked sync — or after as many steps as the pages of the whole
/// file take (<see cref="Steps"/>). The second rule is what ends it beside writers: with <c>usermerge</c> 2 a step has work as often
/// as two small segments are on a level, and two threads that write single entries commit two between any two steps — a merge that
/// waited for a step with nothing left would not end while they write. The merge the first step began writes no more pages than the
/// search index has, and the search index is a part of the file: after that many steps it is through, and what the writers left
/// beside the merged index stays, a few small segments.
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

    /// <summary>The steps a merge may take beyond the pages of the file: room for what writers commit beside it.</summary>
    private const int StepsBeside = 16;

    /// <summary>The phase a step reports to <see cref="Database.AfterSyncTransaction"/> with.</summary>
    internal const string Phase = "merge";

    /// <summary>
    /// Merges the segments of the search index into one, on the connection of the caller. It takes no cancellation: a sync whose batches
    /// are through ends merged, as it did with one <c>optimize</c>. A step that fails — the file or the write lock was busy for the whole
    /// busy timeout — ends the merge where it is: the index is whole and answers every query, with more than one segment.
    /// </summary>
    /// <param name="writer">The connection of the run; no transaction is open on it.</param>
    internal void Run(SqliteConnection writer)
    {
        var pages = database.MergePages ?? DefaultPages;
        var first = true;
        var steps = 0L;
        var most = long.MaxValue;
        while (true)
        {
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
                    most = Steps(writer, transaction, pages);
                }

                done = Step(writer, transaction, first ? LinkedSource.MergeSql(source.FtsTable) : LinkedSource.LevelMergeSql(source.FtsTable), pages)
                    || ++steps >= most;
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

    /// <summary>
    /// The most steps a merge takes: the pages of the file over the pages of a step, and some more. A step merges about its pages, and
    /// the merge of a search index writes no more pages than the index has — which are fewer than the file has, with its content
    /// table. The steps beyond those of the merge itself go to the small segments that writers commit beside it.
    /// </summary>
    private static long Steps(SqliteConnection connection, SqliteTransaction transaction, int pages)
    {
        using var command = Command(connection, transaction, "PRAGMA page_count;");
        return ((long)command.ExecuteScalar()! / pages) + StepsBeside;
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
