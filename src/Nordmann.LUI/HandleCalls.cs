using Microsoft.Data.Sqlite;
using Nordmann.LUI.Indexes;
using Nordmann.LUI.Storage;

namespace Nordmann.LUI;

/// <summary>
/// The one place where an operation of a typed handle learns that its index was dropped (ADR-0075): every operation of a
/// handle runs through <see cref="Run{TState, TResult}"/> or <see cref="Run{TState}"/>, and an error that means "the index is
/// gone" leaves as a <see cref="LuiIndexNotFoundException"/>. A new operation of a handle cannot forget the translation: it
/// has no other way to its index.
/// <para>
/// The call is a <see langword="static"/> lambda and what it needs is handed over as a value: running through here
/// allocates no closure and no delegate per call — the query runs through here too.
/// </para>
/// </summary>
/// <param name="database">The database of the handle.</param>
/// <param name="name">The name of the index.</param>
internal sealed class HandleCalls(Database database, string name)
{
    /// <summary>Runs an operation of a handle that returns something.</summary>
    /// <typeparam name="TState">What the operation needs: the index and the arguments of the call.</typeparam>
    /// <typeparam name="TResult">What the operation returns.</typeparam>
    /// <param name="state">The index and the arguments of the call.</param>
    /// <param name="call">The operation.</param>
    /// <returns>What the operation returned.</returns>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    internal TResult Run<TState, TResult>(TState state, Func<TState, TResult> call)
    {
        try
        {
            return call(state);
        }
        catch (Exception exception) when (IsDropped(exception))
        {
            throw Dropped();
        }
    }

    /// <summary>Runs an operation of a handle that returns nothing.</summary>
    /// <typeparam name="TState">What the operation needs: the index and the arguments of the call.</typeparam>
    /// <param name="state">The index and the arguments of the call.</param>
    /// <param name="call">The operation.</param>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    internal void Run<TState>(TState state, Action<TState> call)
    {
        try
        {
            call(state);
        }
        catch (Exception exception) when (IsDropped(exception))
        {
            throw Dropped();
        }
    }

    /// <summary>A report that says the index is broken may say it because the index is gone: the check reports a missing table, it does not throw.</summary>
    /// <param name="report">The report of the check.</param>
    /// <returns>The report, when the index exists.</returns>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    internal LuiIntegrityReport StillThere(LuiIntegrityReport report) =>
        report.IsHealthy || Exists() ? report : throw Dropped();

    /// <summary>Whether an error means that the index is gone: a table of it is missing (or the transaction of the application says so) and the definition is no longer in <c>lui_meta</c>.</summary>
    private bool IsDropped(Exception exception) =>
        (exception is LuiLinkedTableException
            || exception is ArgumentException { ParamName: "transaction" } // a write with the transaction of the application: its check names the missing table
            || exception is SqliteException { SqliteErrorCode: 1 } sqlite && sqlite.Message.Contains("no such table", StringComparison.Ordinal))
        && !Exists();

    /// <summary>Whether the definition of the index is in <c>lui_meta</c>: an answer that looks like "nothing there" may mean that the index is gone.</summary>
    /// <returns><see langword="true"/> when the index exists.</returns>
    internal bool Exists() => IndexStore.Exists(database, name);

    /// <summary>The exception of an operation on a handle whose index was dropped.</summary>
    /// <returns>The exception.</returns>
    internal LuiIndexNotFoundException Dropped() => new(name);
}
