using System.Text.Json.Serialization;
using ServicesChecker.Domain.Serialization;

namespace ServicesChecker.Domain.Enums;

/// <summary>How the package to download is chosen in the source directory.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<PackagePick>))]
public enum PackagePick
{
    NewestFolder,
    NewestFile,
    WholeFolder
}
