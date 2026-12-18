using System.Text.Json;
using System.Text.Json.Serialization;

namespace ServicesChecker.Domain.Serialization;

/// <summary>
/// Reads and writes an enum as a camelCase string. Reading ignores case and rejects numbers,
/// so a configuration file with an unknown value is reported instead of silently accepted.
/// </summary>
public sealed class CamelCaseEnumConverter<TEnum> : JsonStringEnumConverter<TEnum>
    where TEnum : struct, Enum
{
    public CamelCaseEnumConverter() : base(JsonNamingPolicy.CamelCase, allowIntegerValues: false)
    {
    }
}
