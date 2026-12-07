using System.Data;
using Microsoft.Data.Sqlite;

namespace Nordmann.LUI.Storage;

/// <summary>
/// A connection that counts the commands it creates (<see cref="CommandCounter"/>) and, when the counter asks for it, shows each of them
/// to the counter right before it runs.
/// </summary>
internal sealed class CountingConnection(string connectionString, CommandCounter counter) : SqliteConnection(connectionString)
{
    /// <summary>Creates the command and counts it.</summary>
    /// <returns>The command.</returns>
    public override SqliteCommand CreateCommand()
    {
        counter.Increment();
        if (counter.Running is not { } running)
        {
            return base.CreateCommand();
        }

        // what the provider gives a command it creates: the connection, its timeout and its transaction
        return new WatchedCommand(running) { Connection = this, CommandTimeout = DefaultTimeout, Transaction = Transaction };
    }

    /// <summary>A command that is shown before it runs. Every way to run a command of the provider ends in this one call.</summary>
    private sealed class WatchedCommand(Action<SqliteCommand> running) : SqliteCommand
    {
        public override SqliteDataReader ExecuteReader(CommandBehavior behavior)
        {
            running(this);
            return base.ExecuteReader(behavior);
        }
    }
}
