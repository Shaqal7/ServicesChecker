using ServicesChecker.Domain.Enums;

namespace ServicesChecker.UI.Resources;

/// <summary>Display text of the place a configuration item comes from.</summary>
public static class OriginTexts
{
    public static string For(ItemOrigin origin) => origin switch
    {
        ItemOrigin.Profile => Strings.OriginProfile,
        ItemOrigin.LocalOverride => Strings.OriginLocalOverride,
        _ => Strings.OriginLocal
    };
}
