using Nordmann.LUI.Normalization;

namespace Nordmann.LUI.Schema;

/// <summary>
/// What a builder chain describes (ADR-0073): the kind, the options and — for a linked index — the link. The builders
/// hold nothing else; the catalog creates from it. A definition takes its key type from its type argument.
/// <see cref="PayloadMap"/> is the map of <c>WithPayload</c> — code of the application, runtime only, never stored and never compared.
/// </summary>
/// <param name="Source">Embedded or linked.</param>
/// <param name="Kind">Single word or multi word.</param>
/// <param name="Options">The options, the similarity (runtime only) among them.</param>
/// <param name="Link">The link, with the payload columns; <see langword="null"/> for an embedded index.</param>
/// <param name="PayloadMap">The map of <c>WithPayload</c>; <see langword="null"/> for none.</param>
/// <param name="PayloadType">The type the map builds, for the message of a payload that cannot be built (ADR-0074); <see langword="null"/> for none.</param>
internal sealed record IndexDescription(
    LuiIndexSource Source,
    LuiIndexKind Kind,
    IndexOptions Options,
    LinkDefinition? Link,
    Func<LuiPayloadRow, object?>? PayloadMap = null,
    Type? PayloadType = null)
{
    /// <summary>The definition as <c>lui_meta</c> stores it — and as the declared one is compared with the stored one.</summary>
    /// <param name="keyType">The stored name of the key type.</param>
    /// <param name="payload">The type name and the format of the payloads of an embedded index; <see langword="null"/> for none, and for a linked index.</param>
    /// <returns>The definition.</returns>
    internal IndexDefinition ToStored(string keyType, PayloadFingerprint? payload = null) =>
        Source == LuiIndexSource.Embedded
            ? new IndexDefinition(
                Kind,
                EmbeddedSource.SourceName,
                keyType,
                Options.GermanTransliteration,
                TokenizerFold.Version,
                TypoDistance: Options.TypoDistance,
                PayloadTypeName: payload?.TypeName,
                PayloadFormat: payload?.Format,
                TypoReach: StoredReach)
            : new IndexDefinition(
                Kind,
                LinkedSource.SourceName,
                keyType,
                Options.GermanTransliteration,
                TokenizerFold.Version,
                Link: Link,
                TypoDistance: Options.TypoDistance,
                TypoReach: StoredReach);

    // The default is not stored, and an index that corrects nothing has no dictionary to reach anywhere (ADR-0095).
    private LuiTypoReach? StoredReach =>
        Options.TypoDistance == LuiTypoDistance.None || Options.TypoReach == LuiTypoReach.TenLetters ? null : Options.TypoReach;
}
