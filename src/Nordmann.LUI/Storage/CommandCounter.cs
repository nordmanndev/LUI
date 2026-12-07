using Microsoft.Data.Sqlite;

namespace Nordmann.LUI.Storage;

/// <summary>
/// A count of the commands that LUI creates on its own connections — a seam for the tests of the thin handle (ADR-0075):
/// "after the first call <c>catalog.Index(definition)</c> creates no <c>SqliteCommand</c>" is a number that is counted, not
/// an impression. A <see cref="Database"/> that has a counter opens its connections as <see cref="CountingConnection"/>;
/// one without opens plain ones and pays nothing.
/// </summary>
internal sealed class CommandCounter
{
    private long _count;

    /// <summary>How many commands were created since the counter was set.</summary>
    internal long Count => Interlocked.Read(ref _count);

    /// <summary>
    /// Called with every command right before it runs, on the thread that runs it — the tests record every statement of LUI with its
    /// query plan through it (issue #330). <see langword="null"/>: the commands are the plain ones of the provider.
    /// </summary>
    internal Action<SqliteCommand>? Running { get; init; }

    internal void Increment() => Interlocked.Increment(ref _count);
}
