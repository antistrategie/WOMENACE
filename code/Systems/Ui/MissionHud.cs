using Il2CppMenace.UI;
using Jiangyu.Game.Ui;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// The HUD of a mission, for what the mod adds to it.
internal static class MissionHud
{
    internal static UITactical Screen() => UIManager.Get()?.GetActiveScreen()?.TryCast<UITactical>();

    // What the HUD's parts stand in, which goes away with them when the game hides the HUD. The screen's
    // GetRootElement looks for an element the HUD does not have, and gives null.
    internal static VisualElement Root() => Screen()?.GetRootParent();

    // Adds an element over the HUD's own parts and under the game's permanent layers: tooltips, dialogs, the
    // menu and the loading screen, which are the last thing in the root during a mission.
    internal static void Add(VisualElement element)
    {
        if (Root() is not { } root)
            return;
        root.Add(element);
        if (UIManager.Get()?.GetPermanentLayersRoot() is { } layers && layers.parent?.Pointer == root.Pointer)
            element.PlaceBehind(layers);
    }

    // Sets the HUD's font on an element and everything in it. Vanilla sets it on each of its own labels,
    // so an added one has the engine's.
    internal static void UseFont(VisualElement element)
    {
        if (Root() is { } root && UI.Find(root, UiSelector.Name("MissionName")) is { } label)
            element.style.unityFontDefinition = label.resolvedStyle.unityFontDefinition;
    }
}
