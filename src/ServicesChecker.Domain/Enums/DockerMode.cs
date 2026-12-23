using System.Text.Json.Serialization;
using ServicesChecker.Domain.Serialization;

namespace ServicesChecker.Domain.Enums;

/// <summary>Controls whether Docker features are shown.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<DockerMode>))]
public enum DockerMode
{
    Auto,
    Enabled,
    Disabled
}
