namespace ServicesChecker.Domain.Enums;

/// <summary>State of the team profile after a load attempt.</summary>
public enum ProfileState
{
    /// <summary>No profile path is configured (or it is invalid).</summary>
    None,

    /// <summary>The profile was read from its path.</summary>
    Loaded,

    /// <summary>The profile path is unavailable; the last good copy is used.</summary>
    Cached,

    /// <summary>The profile path is unavailable and there is no usable copy.</summary>
    Unavailable
}
