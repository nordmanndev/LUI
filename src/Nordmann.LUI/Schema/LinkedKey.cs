namespace Nordmann.LUI.Schema;

/// <summary>
/// A key of the application's table, as a linked index handles it (issue #267): a whole number today — the <c>INTEGER PRIMARY KEY</c>,
/// which is the document id — and a text when the key of the table is one. <c>LinkedIndex</c> and <c>LinkedSync</c> hold keys
/// as this value and ask the source for what depends on the kind of key (the type of the parameter, the reading of a key from a result,
/// the range of a valid key, the ends of a sync), so that a source with text keys needs no change of them.
/// </summary>
/// <param name="Number">The key of a table with whole-number keys.</param>
/// <param name="Text">The key of a table with text keys; <see langword="null"/> for a number.</param>
internal readonly record struct LinkedKey(long Number, string? Text = null)
{
    /// <summary>A key that is a whole number.</summary>
    /// <param name="number">The key.</param>
    /// <returns>The key.</returns>
    internal static LinkedKey Of(long number) => new(number);

    /// <summary>Whether the key is a text.</summary>
    internal bool IsText => Text is not null;

    /// <summary>The value of a parameter of a statement: the number or the text.</summary>
    internal object Value => Text is { } text ? text : Number;

    /// <summary>The key as the messages and the report of a check show it.</summary>
    /// <returns>The key.</returns>
    internal string Display() => Text ?? Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
