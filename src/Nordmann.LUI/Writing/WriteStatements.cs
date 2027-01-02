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
    private Prepared? _updatePriority;
    private Prepared? _remove;

    internal void Upsert(string key, string text, int weight, int priority, byte[]? payload, SqliteTransaction? transaction)
    {
        lock (gate)
        {
            _upsert ??= new Prepared(connection, sql.Statements.Upsert, ("$key", SqliteType.Text), ("$text", SqliteType.Text), ("$weight", SqliteType.Integer), ("$priority", SqliteType.Integer), ("$payload", SqliteType.Blob));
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
            _updateWeight ??= new Prepared(connection, sql.Statements.UpdateWeight, ("$key", SqliteType.Text), ("$weight", SqliteType.Integer));
            _updateWeight.Set(0, key);
            _updateWeight.Set(1, weight);
            return _updateWeight.Run(transaction) > 0;
        }
    }

    internal bool UpdatePriority(string key, int priority, SqliteTransaction? transaction)
    {
        lock (gate)
        {
            _updatePriority ??= new Prepared(connection, sql.Statements.UpdatePriority, ("$key", SqliteType.Text), ("$priority", SqliteType.Integer));
            _updatePriority.Set(0, key);
            _updatePriority.Set(1, priority);
            return _updatePriority.Run(transaction) > 0;
        }
    }

    internal bool Remove(string key, SqliteTransaction? transaction)
    {
        lock (gate)
        {
            _remove ??= new Prepared(connection, sql.Statements.Remove, ("$key", SqliteType.Text));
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
