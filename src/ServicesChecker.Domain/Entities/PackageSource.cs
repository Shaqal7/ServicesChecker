using System.Text.Json.Serialization;
using ServicesChecker.Domain.Enums;

namespace ServicesChecker.Domain.Entities;

/// <summary>
/// Describes where a package is downloaded from and where it lands in the working folder.
/// </summary>
public class PackageSource
{
    public string Name { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public PackagePick Pick { get; set; }
    public string? Pattern { get; set; }
    public PackageOrderBy? OrderBy { get; set; }
    public string? Inner { get; set; }
    public PackageAction Action { get; set; }
    public string Target { get; set; } = string.Empty;

    /// <summary>Pattern used to find candidates: <c>*</c> for folders, <c>*.zip</c> for files.</summary>
    [JsonIgnore]
    public string EffectivePattern =>
        !string.IsNullOrWhiteSpace(Pattern) ? Pattern : Pick == PackagePick.NewestFile ? "*.zip" : "*";

    /// <summary>Ordering used to find the newest candidate: created for folders, modified for files.</summary>
    [JsonIgnore]
    public PackageOrderBy EffectiveOrderBy =>
        OrderBy ?? (Pick == PackagePick.NewestFile ? PackageOrderBy.Modified : PackageOrderBy.Created);
}
