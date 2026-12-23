using System.Text.Json;
using System.Text.Json.Serialization;

namespace ServicesChecker.Infrastructure.Operations;

/// <summary>Serialization of operation state and reports: camelCase names, enums as camelCase text.</summary>
internal static class OperationJson
{
    public static JsonSerializerOptions Indented { get; } = Create(writeIndented: true);

    public static JsonSerializerOptions Compact { get; } = Create(writeIndented: false);

    private static JsonSerializerOptions Create(bool writeIndented) => new()
    {
        WriteIndented = writeIndented,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };
}
