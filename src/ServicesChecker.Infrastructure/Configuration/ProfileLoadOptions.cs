namespace ServicesChecker.Infrastructure.Configuration;

/// <summary>Tuning for loading the team profile.</summary>
public sealed class ProfileLoadOptions
{
    /// <summary>How long to wait for the profile file (a network share may hang).</summary>
    public TimeSpan LoadTimeout { get; init; } = TimeSpan.FromSeconds(10);
}
