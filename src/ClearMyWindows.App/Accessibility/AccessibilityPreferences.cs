using System.Windows;
using System.Windows.Media;

namespace ClearMyWindows.App.Accessibility;

/// <summary>
/// Reads the Windows accessibility settings the shell honours:
/// "Animation effects" (Settings → Accessibility → Visual effects) and
/// Contrast themes (Settings → Accessibility → Contrast themes).
/// </summary>
public static class AccessibilityPreferences
{
    /// <summary>True when the user turned off Windows animation effects.</summary>
    public static bool ReduceMotion => !SystemParameters.ClientAreaAnimation;

    /// <summary>True while a Windows contrast theme is active.</summary>
    public static bool HighContrast => SystemParameters.HighContrast;

    private static readonly string[] SurfaceKeys =
    {
        "ObsidianCanvasBrush", "GlassSurfaceBrush", "GlassCardBrush", "GlassCardHoverBrush",
    };

    private static readonly string[] BorderKeys = { "GlassBorderBrush", "GlassStrongBorderBrush" };

    private static readonly string[] TextKeys = { "TextPrimaryBrush", "TextSecondaryBrush", "TextMutedBrush" };

    /// <summary>
    /// Swaps the translucent glass palette for the active contrast theme's system colors.
    /// Call before the main window is created so StaticResource lookups pick it up.
    /// </summary>
    public static void ApplyContrastTheme(ResourceDictionary resources)
    {
        if (!HighContrast)
        {
            return;
        }

        foreach (string key in SurfaceKeys)
        {
            resources[key] = SystemColors.WindowBrush;
        }

        foreach (string key in BorderKeys)
        {
            resources[key] = SystemColors.WindowTextBrush;
        }

        foreach (string key in TextKeys)
        {
            resources[key] = SystemColors.WindowTextBrush;
        }
    }
}
