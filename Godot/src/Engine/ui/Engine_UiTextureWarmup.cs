using System;

namespace Refii.Ui;

/// <summary>
/// Which UI textures are decoded and uploaded ahead of their first use, behind the loading screen.
/// </summary>
/// <remarks>
/// What is warmed stays for the rest of the session: <see cref="Engine_UiTextureCache"/> never lets
/// a texture go. On a PC that is video memory it can spare. A phone's GPU shares the game's own
/// memory, where every world map, quest picture, minimap and loading screen came to 2.4 GB
/// that nothing was drawing, and Android closed the game for it a few regions later.
/// </remarks>
public static class Engine_UiTextureWarmup
{
    private const string UiRoot = "art/gui/";

    /// <summary>The front end's art, which its own prebuild warms (<see cref="Engine_UiFrontEndPrebuild"/>).</summary>
    private const string FrontEndRoot = UiRoot + "frontend";

    /// <summary>
    /// The small icons the HUD shows by the hash the guest states while playing, so the ones a
    /// first use would otherwise read from storage in the middle of play. About 100 MB in all.
    /// </summary>
    private static readonly string[] HudIconRoots =
    {
        UiRoot + "hud/",
        UiRoot + "wheelicons/",
        UiRoot + "expressions/",
        UiRoot + "controller/",
        UiRoot + "abxy/",
    };

    /// <summary>
    /// Warms only the HUD's icons. Off unless the platform's start-up turns it on, because its GPU
    /// shares the game's memory; the full-size sheets then load when their screen first opens.
    /// </summary>
    public static bool IconsOnly { get; set; }

    /// <summary>True when the texture at <paramref name="path"/> is worth loading before anything asks for it.</summary>
    public static bool Wants(string path) => Wants(path, IconsOnly);

    /// <summary>The rule for either setting, so a test needs no shared state to check both.</summary>
    /// <param name="path">A bank path, with either separator and in any case.</param>
    /// <param name="iconsOnly"><see cref="IconsOnly"/>.</param>
    internal static bool Wants(string path, bool iconsOnly)
    {
        string normalised = path.Replace('\\', '/');
        if (!iconsOnly)
        {
            return normalised.StartsWith(UiRoot, StringComparison.OrdinalIgnoreCase) &&
                !normalised.StartsWith(FrontEndRoot, StringComparison.OrdinalIgnoreCase);
        }

        foreach (string root in HudIconRoots)
        {
            if (normalised.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
