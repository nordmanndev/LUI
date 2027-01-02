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
/// The steps and their end are the ones of a linked sync, in one place for both (<see cref="MergeSteps"/>): the merge is through when
/// a step finds nothing left, or after as many steps as the bytes of the whole file take — the rule that ends it beside writers.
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

    /// <summary>The phase a step reports to <see cref="DatabaseSeams.AfterSyncTransaction"/> with.</summary>
    internal const string Phase = "merge";

    /// <summary>
    /// Merges the segments of the search index into one, on the connection of the caller. It takes no cancellation: a sync whose batches
    /// are through ends merged, as it did with one <c>optimize</c>. A step that fails — the file or the write lock was busy for the whole
    /// busy timeout — ends the merge where it is: the index is whole and answers every query, with more than one segment.
    /// </summary>
    /// <param name="writer">The connection of the run; no transaction is open on it.</param>
    internal void Run(SqliteConnection writer)
    {
        var steps = new MergeSteps(source.Statements, database.Seams.MergePages ?? DefaultPages);
        while (true)
        {
            bool done;
            using (database.EnterWriter())
            {
                using var transaction = writer.BeginTransaction(deferred: false);
                guard?.Check(writer, transaction);
                done = steps.Step(writer, transaction);
                transaction.Commit();
            }

            database.Seams.AfterSyncTransaction?.Invoke(Phase);
            if (done)
            {
                return;
            }
        }
    }
}
