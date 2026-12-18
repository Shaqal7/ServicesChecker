using ServicesChecker.Domain.Enums;

namespace ServicesChecker.Domain.Entities;

/// <summary>
/// A configuration item an operation works on (<c>source:&lt;name&gt;</c>, <c>deployment:&lt;name&gt;</c>).
/// Names compare without case, like configuration keys.
/// </summary>
public sealed record OperationScope(OperationScopeKind Kind, string Name)
{
    public static OperationScope Source(string name) => new(OperationScopeKind.Source, name);

    public static OperationScope Deployment(string name) => new(OperationScopeKind.Deployment, name);

    public bool Equals(OperationScope? other) =>
        other is not null && Kind == other.Kind && string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase);

    public override int GetHashCode() => HashCode.Combine(Kind, StringComparer.OrdinalIgnoreCase.GetHashCode(Name));

    public override string ToString() => $"{(Kind == OperationScopeKind.Source ? "source" : "deployment")}:{Name}";
}
