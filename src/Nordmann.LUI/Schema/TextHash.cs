using System.IO.Hashing;
using Microsoft.Data.Sqlite;

namespace Nordmann.LUI.Schema;

/// <summary>
/// The fingerprint of the text of a row of a linked index (issue #298, ADR-0081): XxHash3, 64 bits, over the bytes of the text as the
/// file stores them. LUI's table of a linked index keeps it in <c>text_hash</c>, and a sync writes the search entry of a row again only
/// when the fingerprint or the packed rowid of the row changed — the search index of a linked index holds no text to compare with.
/// <para>
/// The batches of a sync compare it in SQL, with a function that the sync registers on <b>its own</b> connection (<see cref="Register"/>) —
/// not on every connection of the catalog: a write of an embedded index does not pay for it. A refresh computes it here
/// (<see cref="Compute"/>) from the bytes it read and binds it, so it needs no function on the connection — which may be the
/// application's. Nothing the file stores calls the function — no generated column, no trigger, no check —, so any SQLite still reads
/// and writes the file, the triggers of <c>CreateTriggers()</c> included.
/// </para>
/// </summary>
internal static class TextHash
{
    /// <summary>The name of the SQL function.</summary>
    internal const string FunctionName = "lui_text_hash";

    /// <summary>The fingerprint of <paramref name="text"/> (an SQL expression): the function over the bytes of the text.</summary>
    /// <param name="text">The expression of the text.</param>
    /// <returns>The expression of the fingerprint.</returns>
    internal static string Of(string text) => $"{FunctionName}(CAST({text} AS BLOB))";

    /// <summary>The fingerprint of the bytes of a text; <see langword="null"/> for none.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <returns>The fingerprint, as SQLite stores an integer.</returns>
    internal static long? Compute(byte[]? bytes) =>
        bytes is null ? null : unchecked((long)XxHash3.HashToUInt64(bytes));

    /// <summary>Registers the function on a connection.</summary>
    /// <param name="connection">The connection.</param>
    internal static void Register(SqliteConnection connection) =>
        connection.CreateFunction<byte[]?, long?>(FunctionName, Compute, isDeterministic: true);
}
