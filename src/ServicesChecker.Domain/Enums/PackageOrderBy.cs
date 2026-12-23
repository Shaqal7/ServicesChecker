using System.Text.Json.Serialization;
using ServicesChecker.Domain.Serialization;

namespace ServicesChecker.Domain.Enums;

/// <summary>Ordering used to find the newest candidate.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<PackageOrderBy>))]
public enum PackageOrderBy
{
    Created,
    Modified,
    Name
}
