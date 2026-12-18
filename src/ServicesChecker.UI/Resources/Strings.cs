using System.Globalization;
using System.Resources;

namespace ServicesChecker.UI.Resources;

/// <summary>
/// Typed access to the texts in <c>Strings.resx</c>, usable from code and from XAML
/// (<c>{x:Static res:Strings.Name}</c>). Add a property here for every new resource entry.
/// </summary>
public static class Strings
{
    private static readonly ResourceManager Manager = new("ServicesChecker.UI.Resources.Strings", typeof(Strings).Assembly);

    /// <summary>Format with one argument: the PID list of the blocking processes.</summary>
    public static string UpdateBlockedByProcesses => Get(nameof(UpdateBlockedByProcesses));

    private static string Get(string name) =>
        Manager.GetString(name, CultureInfo.CurrentUICulture) ?? $"[{name}]";
}
