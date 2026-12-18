namespace ServicesChecker.Domain.Enums;

/// <summary>Where a merged configuration item comes from.</summary>
public enum ItemOrigin
{
    /// <summary>Defined only by the team profile (read-only).</summary>
    Profile,

    /// <summary>Defined only locally.</summary>
    Local,

    /// <summary>Defined locally and replacing a profile item with the same key.</summary>
    LocalOverride
}
