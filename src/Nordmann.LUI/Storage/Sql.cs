using Microsoft.Data.Sqlite;

namespace Nordmann.LUI.Storage;

/// <summary>
/// The one helper that makes and runs a command (issue #350): a statement on a connection, in a transaction or without one.
/// The classes that write statements use it instead of a private copy each.
/// </summary>
internal static class Sql
{
    /// <summary>A command for a statement. The caller disposes it.</summary>
    /// <param name="connection">The connection the statement runs on.</param>
    /// <param name="transaction">The transaction it runs in; <see langword="null"/> for none.</param>
    /// <param name="sql">The statement.</param>
    /// <returns>The command, with its transaction and its text set.</returns>
    internal static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }

    /// <summary>Runs a statement that returns nothing.</summary>
    /// <param name="connection">The connection the statement runs on.</param>
    /// <param name="transaction">The transaction it runs in; <see langword="null"/> for none.</param>
    /// <param name="sql">The statement.</param>
    internal static void Execute(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        using var command = Command(connection, transaction, sql);
        command.ExecuteNonQuery();
    }

    /// <summary>Runs a statement that returns one whole number.</summary>
    /// <param name="connection">The connection the statement runs on.</param>
    /// <param name="transaction">The transaction it runs in; <see langword="null"/> for none.</param>
    /// <param name="sql">The statement.</param>
    /// <returns>The number.</returns>
    internal static long Scalar(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        using var command = Command(connection, transaction, sql);
        return (long)command.ExecuteScalar()!;
    }
}
