using Microsoft.Data.Sqlite;
using Nordmann.LUI.Schema;

namespace Nordmann.LUI.Writing;

/// <summary>
/// One call of <c>UpdateWeightMany</c> on one connection (ADR-0094, issue #435): a temporary table that holds the pairs of a piece,
/// and the statements that note them, count them and write them. The table is made with the first piece and dropped when the
/// call ends; in a transaction of the application that is rolled back, it goes with it.
/// </summary>
internal sealed class WeightBatch(SqliteConnection connection, EmbeddedSource sql, SqliteTransaction transaction, Lock gate) : IDisposable
{
    /// <summary>
    /// How many pairs one statement writes. A statement cannot be cancelled while it runs, and the pairs of a piece are held in
    /// memory: 10,000 pairs took half a second in the measurement of issue #435. Pieces of 1,000 were 10 to 20 per cent slower.
    /// </summary>
    internal const int WeightsOfAPiece = 10_000;

    /// <summary>
    /// A call with fewer pairs than this runs the statement of <c>UpdateWeight</c> for each: the table and the statements of a
    /// piece cost about 0.15 ms, which one statement for all rows earns back at about 20 pairs (issue #435).
    /// </summary>
    internal const int FewWeights = 20;

    private static long _tables;

    private string? _table;

    /// <summary>Whether a piece was written: the table of the call is there.</summary>
    internal bool Began => _table is not null;
    private SqliteCommand? _note;
    private SqliteCommand? _count;
    private SqliteCommand? _update;
    private SqliteCommand? _clear;

    /// <summary>Writes the weights of a piece and empties the table for the next one.</summary>
    /// <returns>How many pairs of the piece named an entry of the index.</returns>
    internal int Write(List<KeyValuePair<string, int>> piece)
    {
        lock (gate)
        {
            Prepare();
            foreach (var (key, weight) in piece)
            {
                _note!.Parameters[0].Value = key;
                _note.Parameters[1].Value = weight;
                _note.ExecuteNonQuery();
            }

            var named = Convert.ToInt32(_count!.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
            _update!.ExecuteNonQuery();
            _clear!.ExecuteNonQuery();
            return named;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            _note?.Dispose();
            _count?.Dispose();
            _update?.Dispose();
            _clear?.Dispose();
            if (_table is not null)
            {
                using var drop = Command(EmbeddedSource.DropTempSql(_table));
                drop.ExecuteNonQuery();
            }
        }
    }

    private void Prepare()
    {
        if (_table is not null)
        {
            return;
        }

        var table = $"lui_weights_{Interlocked.Increment(ref _tables)}";
        using (var create = Command(EmbeddedSource.CreateWeightsSql(table)))
        {
            create.ExecuteNonQuery();
        }

        _table = table;
        _note = Command(EmbeddedSource.NoteWeightSql(table));
        _note.Parameters.Add("$key", SqliteType.Text);
        _note.Parameters.Add("$weight", SqliteType.Integer);
        _count = Command(sql.CountWeightsSql(table));
        _update = Command(sql.UpdateWeightsSql(table));
        _clear = Command(EmbeddedSource.ClearWeightsSql(table));
    }

    private SqliteCommand Command(string text)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = text;
        return command;
    }
}
