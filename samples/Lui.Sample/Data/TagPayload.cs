namespace Nordmann.LUI.Sample.Data;

/// <summary>
/// What a hit of <c>tags</c> carries: read from two columns of the application's own <c>tag</c> table (a linked
/// index with <c>WithPayload(columns, map)</c>, ADR-0015) — LUI stores nothing of it, and the registry has no entry for it.
/// The name is still declared: every payload type of the application has one.
/// </summary>
[LuiPayloadName("tag")]
internal sealed record TagPayload(string Kind, string Color);
