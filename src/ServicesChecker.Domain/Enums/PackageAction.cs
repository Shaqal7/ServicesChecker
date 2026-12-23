using System.Text.Json.Serialization;
using ServicesChecker.Domain.Serialization;

namespace ServicesChecker.Domain.Enums;

/// <summary>What is done with the picked package.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<PackageAction>))]
public enum PackageAction
{
    Copy,
    Extract
}
