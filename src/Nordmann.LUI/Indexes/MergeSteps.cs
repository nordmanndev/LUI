using Microsoft.Data.Sqlite;
using Nordmann.LUI.Schema;

namespace Nordmann.LUI.Indexes;

/// <summary>
/// The steps of one merge of a search index down to one segment, and their end — the one place for both kinds of index: the merge at
/// the end of a linked sync (ADR-0077) and the merge of an embedded index (ADR-0093). The caller owns the transaction of each step,
/// and what belongs to it: the write lock, the guard, the lease; this class owns what a step runs and when the merge is through.
/// <para>
/// <b>The steps.</b> The first gives FTS5 a negative number, which puts every segment into one merge; every later one a positive
/// number, which goes on with that merge, with <c>usermerge</c> 2, so that a segment another writer commits between two steps neither
/// starts the merge over nor ends it early.
/// </para>
/// <para>
/// <b>When it is through.</b> When a step finds nothing left — or after as many steps as the bytes of the whole file take
/// (<see cref="Most"/>). The second rule is what ends it beside writers: with <c>usermerge</c> 2 a step has work as often as two small
/// segments are on a level, and two threads that write without a pause commit two between any two steps (the write lock is handed on
/// in order, ADR-0092) — a merge that waited for a step with nothing left would not end while they write. Seen for an embedded index
/// beside single writes (issue #337) and for a linked one beside two threads that refresh (issue #428). What FTS5 calls a page is a
/// leaf of a segment, about 4,050 bytes, whatever the page size of the file. The merge the first step began writes no more leaves than
/// the search index holds, and the search index is a part of the file: after that many steps it is through, and what the writers left
/// beside the merged index stays, a few small segments.
/// </para>
/// </summary>
internal sealed class MergeSteps(string ftsTable, int pages)
{
    /// <summary>The steps a merge may take beyond those of the bytes of the file: room for what writers commit beside it.</summary>
    private const int StepsBeside = 16;

    /// <summary>
    /// Fewer bytes than a leaf of a segment that is full has: FTS5 fills a leaf to about 4,050 bytes (its <c>pgsz</c>, which LUI leaves
    /// at its default). The number of leaves a file can hold is counted with it, so it is rounded down.
    /// </summary>
    private const int LeafBytes = 4_000;

    private bool _first = true;
    private long _steps;
    private long _most = long.MaxValue;

    /// <summary>One step of the merge, in the transaction of the caller; whether the merge is through with it.</summary>
    internal bool Step(SqliteConnection connection, SqliteTransaction transaction)
    {
        if (_first)
        {
            // the positive steps merge a level from two segments on: a segment that another writer commits beside the merge neither
            // ends it early nor is taken for the merge that is in progress (ADR-0077)
            Execute(connection, transaction, LinkedSource.UserMergeSql(ftsTable));
            _most = Most(connection, transaction, pages);
        }

        var sql = _first ? LinkedSource.MergeSql(ftsTable) : LinkedSource.LevelMergeSql(ftsTable);
        _first = false;
        return NothingLeft(connection, transaction, sql, pages) || ++_steps >= _most;
    }

    /// <summary>Runs one step; whether it found nothing left.</summary>
    private static bool NothingLeft(SqliteConnection connection, SqliteTransaction transaction, string sql, int pages)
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
    /// The most steps a merge takes: the leaves that the bytes of the file could hold over the leaves of a step, and some more. A step
    /// writes at least its number of leaves, and the merge of a search index writes no more leaves than the index holds — which is a
    /// part of the file, beside the content table of an embedded index and beside the tables of the application of a linked one. The
    /// file is counted in bytes and not in its pages: a leaf of FTS5 is about 4,050 bytes in a file of any page size, so a page of
    /// 64 KB holds sixteen of them. The steps beyond those of the merge itself go to the small segments that writers commit beside it.
    /// </summary>
    private static long Most(SqliteConnection connection, SqliteTransaction transaction, int pages)
    {
        var bytes = Scalar(connection, transaction, "PRAGMA page_count;") * Scalar(connection, transaction, "PRAGMA page_size;");
        return (bytes / LeafBytes / pages) + StepsBeside;
    }

    private static long Total(SqliteConnection connection, SqliteTransaction transaction) =>
        Scalar(connection, transaction, LinkedSource.TotalChangesSql);

    private static long Scalar(SqliteConnection connection, SqliteTransaction transaction, string sql)
    {
        using var command = Command(connection, transaction, sql);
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
