namespace Nordmann.LUI.Sample.Api;

/// <summary>An index that is not ready, and what it still needs (<see cref="LuiInitializationNeeds"/> — a flags value).</summary>
internal sealed record WaitingIndex(string Name, LuiInitializationNeeds Needs);
