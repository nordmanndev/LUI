namespace Nordmann.LUI.Schema;

/// <summary>
/// The key types an index definition may have (ADR-0073) — one place. An embedded definition has <c>long</c>, <c>int</c>,
/// <c>string</c> or <see cref="Guid"/> keys; a linked one <c>long</c> or <c>int</c> — the <c>INTEGER PRIMARY KEY</c> of the
/// application's table — or <c>string</c> — its <c>TEXT PRIMARY KEY</c> (ADR-0080). A <see cref="Guid"/> key of a linked index is #307.
/// </summary>
internal static class KeyTypes
{
    /// <summary>The stored name of a key type, or an error when a definition may not have it.</summary>
    /// <param name="keyType">The type argument of the definition.</param>
    /// <param name="source">The source of the definition.</param>
    /// <returns>The name the definition stores: <c>long</c>, <c>int</c>, <c>string</c> or <c>guid</c>.</returns>
    /// <exception cref="LuiConfigurationException">The key type is not allowed.</exception>
    internal static string Validate(Type keyType, LuiIndexSource source)
    {
        if (keyType == typeof(long))
        {
            return KeyCodec.Name(LuiKeyType.Long);
        }

        if (keyType == typeof(int))
        {
            return KeyCodec.Name(LuiKeyType.Int);
        }

        if (keyType == typeof(string))
        {
            // a linked index with text keys: the TEXT PRIMARY KEY of the application's table (issue #267, ADR-0080)
            return KeyCodec.Name(LuiKeyType.String);
        }

        if (keyType == typeof(Guid))
        {
            if (source == LuiIndexSource.Embedded)
            {
                return KeyCodec.Name(LuiKeyType.Guid);
            }

            throw new LuiConfigurationException(
                "The key type Guid of a linked index definition is not supported: a linked index reads the rows of the application's table by "
                + "the key as the table stores it, and LUI cannot know the form a GUID was stored in (upper or lower case, with or without "
                + "hyphens, or a blob). Declare the definition as LuiLinkedIndexDefinition<string> and pass the key in the form the table holds "
                + "— guid.ToString(…) in that form. Guid and binary keys of a linked index are issue #307.");
        }

        throw new LuiConfigurationException(
            $"The key type {Display(keyType)} of an index definition is not supported: the keys are long, int, string or Guid"
            + (source == LuiIndexSource.Linked ? " (a linked index: long, int or string)." : ".")
            + " Declare the definition as LuiIndexDefinition<long>, LuiIndexDefinition<int>, LuiIndexDefinition<string> or "
            + "LuiIndexDefinition<Guid> (a linked one: LuiLinkedIndexDefinition<long>, LuiLinkedIndexDefinition<int> or LuiLinkedIndexDefinition<string>).");
    }

    /// <summary>The name of a key type as C# writes it: <c>long</c>, <c>int</c>, <c>string</c>, <c>Guid</c>.</summary>
    /// <param name="keyType">The type.</param>
    /// <returns>The name.</returns>
    internal static string Display(Type keyType)
    {
        if (keyType == typeof(long))
        {
            return "long";
        }

        if (keyType == typeof(int))
        {
            return "int";
        }

        return keyType == typeof(string) ? "string" : keyType.Name;
    }
}
