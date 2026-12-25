using Microsoft.Data.Sqlite;
using Nordmann.LUI.Schema;

namespace Nordmann.LUI.Writing;

/// <summary>
/// The write statements of one index on one connection: those of a connection of the application are prepared once and
/// used again and again; those of LUI's own writes are built per call on a connection from the pool (ADR-0070) and compiled
/// again on every call — the provider finalizes the statements of a command when the connection goes back to the pool and
/// keeps none by their text (dotnet/efcore#14044); a batch uses one set for all of its rows (#248, the note on ADR-0070).
/// <para>
/// Preparing the upsert costs more than running it: SQLite compiles the
/// generated columns, the indexes and the three triggers into the statement
/// (measured: 184 µs per entry through a fresh command, 59 µs through a
/// prepared one — the number that led to ADR-0009; ADR-0070 measured what a pooled connection costs instead). A connection is used by one thread at a time, so the
/// statements are guarded by the lock of their connection: the statements of
/// every index that shares a connection share its lock.
/// </para>
/// </summary>
internal sealed class WriteStatements(SqliteConnection connection, EmbeddedSource sql, Lock gate)
{
    private Prepared? _upsert;
    private Prepared? _updateWeight;
    private SqliteCommand? _updateWeights;
    private Prepared? _updatePriority;
    private Prepared? _remove;

    internal void Upsert(string key, string text, int weight, int priority, byte[]? payload, SqliteTransaction? transaction)
    {
        lock (gate)
        {
            _upsert ??= new Prepared(connection, sql.Upsert, ("$key", SqliteType.Text), ("$text", SqliteType.Text), ("$weight", SqliteType.Integer), ("$priority", SqliteType.Integer), ("$payload", SqliteType.Blob));
            _upsert.Set(0, key);
            _upsert.Set(1, text);
            _upsert.Set(2, weight);
            _upsert.Set(3, priority);
            _upsert.Set(4, payload);
            _upsert.Run(transaction);
        }
    }

    internal bool UpdateWeight(string key, int weight, SqliteTransaction? transaction)
    {
        lock (gate)
        {
            _updateWeight ??= new Prepared(connection, sql.UpdateWeight, ("$key", SqliteType.Text), ("$weight", SqliteType.Integer));
            _updateWeight.Set(0, key);
            _updateWeight.Set(1, weight);
            return _updateWeight.Run(transaction) > 0;
        }
    }

    /// <summary>
    /// The weights of many entries (ADR-0094). The pairs are gathered in pieces of <see cref="EmbeddedSource.WeightsOfAPiece"/>
    /// keys; a full piece is written with one statement (issue #435), and the keys that are left at the end each with the statement
    /// of <see cref="UpdateWeight"/> — so a call of fewer pairs than a piece runs what it ran before. A key that comes again in a
    /// piece keeps the weight of its last pair and counts for each of them.
    /// </summary>
    /// <param name="weights">The pairs of a key and a weight.</param>
    /// <param name="transaction">The transaction the statements run in.</param>
    /// <param name="keepWhatCame">
    /// In a transaction of the application the pairs before a failure are part of it (ADR-0094, decision 5): the pairs that were
    /// gathered are written before the failure goes on. In a transaction of the call itself nothing is kept, and nothing is
    /// written for it.
    /// </param>
    /// <param name="cancellationToken">Asked before every pair.</param>
    /// <returns>How many pairs named an entry of the index.</returns>
    internal int UpdateWeights(
        IEnumerable<KeyValuePair<string, int>> weights,
        SqliteTransaction transaction,
        bool keepWhatCame,
        CancellationToken cancellationToken)
    {
        var piece = new Dictionary<string, (int Weight, int Pairs)>(EmbeddedSource.WeightsOfAPiece, StringComparer.Ordinal);
        var updated = 0;
        try
        {
            foreach (var (key, weight) in weights)
            {
                cancellationToken.ThrowIfCancellationRequested();
                RowId.ValidateWeight(weight);
                piece[key] = (weight, piece.TryGetValue(key, out var before) ? before.Pairs + 1 : 1);
                if (piece.Count == EmbeddedSource.WeightsOfAPiece)
                {
                    // the piece is empty before it is written: a statement that fails is not run again by the catch below
                    var full = piece;
                    piece = new Dictionary<string, (int Weight, int Pairs)>(EmbeddedSource.WeightsOfAPiece, StringComparer.Ordinal);
                    updated += WritePiece(full, transaction);
                }
            }
        }
        catch (Exception) when (keepWhatCame && piece.Count > 0)
        {
            try
            {
                WriteEach(piece, transaction);
            }
            catch (SqliteException)
            {
                // the failure that goes on is the first one
            }

            throw;
        }

        return updated + WriteEach(piece, transaction);
    }

    /// <summary>The keys after the last full piece, each with the statement of <see cref="UpdateWeight"/>.</summary>
    private int WriteEach(Dictionary<string, (int Weight, int Pairs)> piece, SqliteTransaction transaction)
    {
        var updated = 0;
        foreach (var (key, (weight, pairs)) in piece)
        {
            updated += UpdateWeight(key, weight, transaction) ? pairs : 0;
        }

        return updated;
    }

    /// <summary>Writes the weights of a full piece with one statement.</summary>
    /// <returns>How many pairs of the piece named an entry of the index.</returns>
    private int WritePiece(Dictionary<string, (int Weight, int Pairs)> piece, SqliteTransaction transaction)
    {
        lock (gate)
        {
            _updateWeights ??= PieceOfWeights();
            var slot = 0;
            foreach (var (key, (weight, _)) in piece)
            {
                _updateWeights.Parameters[2 * slot].Value = key;
                _updateWeights.Parameters[(2 * slot) + 1].Value = weight;
                slot++;
            }

            var updated = 0;
            _updateWeights.Transaction = transaction;
            using var found = _updateWeights.ExecuteReader();
            while (found.Read())
            {
                updated += piece[found.GetString(0)].Pairs;
            }

            return updated;
        }
    }

    private SqliteCommand PieceOfWeights()
    {
        var command = connection.CreateCommand();
        command.CommandText = sql.UpdateWeightsSql;
        for (var slot = 0; slot < EmbeddedSource.WeightsOfAPiece; slot++)
        {
            command.Parameters.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"$k{slot}"), SqliteType.Text);
            command.Parameters.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"$w{slot}"), SqliteType.Integer);
        }

        return command;
    }

    internal bool UpdatePriority(string key, int priority, SqliteTransaction? transaction)
    {
        lock (gate)
        {
            _updatePriority ??= new Prepared(connection, sql.UpdatePriority, ("$key", SqliteType.Text), ("$priority", SqliteType.Integer));
            _updatePriority.Set(0, key);
            _updatePriority.Set(1, priority);
            return _updatePriority.Run(transaction) > 0;
        }
    }

    internal bool Remove(string key, SqliteTransaction? transaction)
    {
        lock (gate)
        {
            _remove ??= new Prepared(connection, sql.Remove, ("$key", SqliteType.Text));
            _remove.Set(0, key);
            return _remove.Run(transaction) > 0;
        }
    }

    private sealed class Prepared
    {
        private readonly SqliteCommand _command;
        private readonly SqliteParameter[] _parameters;

        internal Prepared(SqliteConnection connection, string text, params (string Name, SqliteType Type)[] parameters)
        {
            _command = connection.CreateCommand();
            _command.CommandText = text;
            _parameters = new SqliteParameter[parameters.Length];

            for (var i = 0; i < parameters.Length; i++)
            {
                _parameters[i] = _command.Parameters.Add(parameters[i].Name, parameters[i].Type);
            }
        }

        internal void Set(int index, string value) => _parameters[index].Value = value;

        internal void Set(int index, int value) => _parameters[index].Value = value;

        internal void Set(int index, byte[]? value) => _parameters[index].Value = (object?)value ?? DBNull.Value;

        internal int Run(SqliteTransaction? transaction)
        {
            _command.Transaction = transaction;
            return _command.ExecuteNonQuery();
        }
    }
}
