namespace Nordmann.LUI.Sample.Api;

/// <summary>A session as the page or an import sends it: a <see cref="Guid"/> key, a text to find it by, a weight.</summary>
internal sealed record SessionRow(Guid Id, string Text, int Weight = 0);
