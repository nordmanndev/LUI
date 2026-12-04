using System.Text.Json.Serialization;

namespace Nordmann.LUI.Benchmarks;

/// <summary>The serializer of <see cref="SuggestionPayload"/>: generated, as the payload registry of ADR-0074 asks for.</summary>
[JsonSerializable(typeof(SuggestionPayload))]
public sealed partial class SuggestionJsonContext : JsonSerializerContext;
