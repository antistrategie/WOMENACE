using System.Collections;
using Jiangyu.Game.Audio;
using Jiangyu.Game.Ui;
using Jiangyu.Game.Ui.Components;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// The button on Yoohee's squad window that opens the rhythm game, where her songs are played and her
// setlist is chosen. It stands with the window's own buttons on the squad screen, not on the one a mission is
// planned on, in the rhythm game's orange, and glows until the game has been opened once.
public sealed class DanceButtonSystem : JiangyuSystem
{
    private const string ButtonName = "wmgfl-dance-open", LabelName = "wmgfl-dance-open-label";
    // How fast it glows, in turns of a sine a second.
    private const float GlowRate = 0.8f;

    private static readonly Color Orange = new(255f / 255f, 91f / 255f, 31f / 255f);
    private static readonly Color Lit = new(255f / 255f, 158f / 255f, 104f / 255f);

    public override void OnInit()
    {
        UI.InjectEach(
            UiTarget.Screen<Il2CppMenace.UI.Strategy.ArmoryUIScreen>()
                .Each(UiSelector.TypeName(VanillaUi.Elements.UnitWindow))
                .After(UiSelector.Name(VanillaUi.Elements.UnitWindowButton)),
            Build,
            (_, window) => Refresh(window));
        Context.Patches.Postfix(VanillaUi.Targets.UnitWindowSetLeader.Type, VanillaUi.Targets.UnitWindowSetLeader.Method, OnWindowChanged);
        Context.Patches.Postfix(VanillaUi.Targets.UnitWindowRefresh.Type, VanillaUi.Targets.UnitWindowRefresh.Method, OnWindowChanged);
    }

    private void OnWindowChanged(PatchInfo info)
    {
        if (info.Instance is VisualElement window)
            Refresh(window);
    }

    private VisualElement Build(VisualElement window)
    {
        var button = new VisualElement { name = ButtonName };
        button.style.flexDirection = FlexDirection.Row;
        button.style.alignItems = Align.Center;
        button.style.flexShrink = 0;
        button.style.height = 24;
        button.style.marginRight = 5;
        button.style.paddingLeft = 7;
        button.style.paddingRight = 10;
        button.style.backgroundColor = Orange;

        var icon = new VisualElement { pickingMode = PickingMode.Ignore };
        icon.style.width = icon.style.height = 15;
        icon.style.marginRight = 5;
        if (Context.Assets.Load<Texture2D>("dance_icon") is { } picture)
            icon.style.backgroundImage = new StyleBackground(picture);
        else
            Context.Log.Warn("dance button: texture dance_icon is not in the mod bundles");
        button.Add(icon);

        var label = new Label(Locale.Text("WOMENACE::ui/dance_rehearse", "REHEARSE")) { name = LabelName, pickingMode = PickingMode.Ignore };
        label.style.fontSize = 11;
        label.style.color = Color.white;
        label.style.marginLeft = label.style.marginRight = label.style.marginTop = label.style.marginBottom = 0;
        label.style.paddingLeft = label.style.paddingRight = label.style.paddingTop = label.style.paddingBottom = 0;
        button.Add(label);

        button.RegisterCallback<PointerEnterEvent>((Action<PointerEnterEvent>)(_ => button.style.backgroundColor = Lit));
        button.RegisterCallback<PointerLeaveEvent>((Action<PointerLeaveEvent>)(_ => button.style.backgroundColor = Orange));
        button.RegisterCallback<ClickEvent>((Action<ClickEvent>)(_ =>
        {
            Sound.Click();
            RhythmSystem.Instance?.Enter(Affinity.LeaderOf(window));
        }));
        Tooltip.OnHover(button, () => new Tooltip("wm-dance-open", 240)
            .Subheading(Locale.Text("WOMENACE::ui/rhythm/title", "Dance Rehearsal"))
            .Line()
            .Paragraph(Locale.Text("WOMENACE::ui/dance_button", "Play songs to strengthen Yoohee's dances, and choose the setlist she takes into missions.")));
        if (!PlayerSettingsSystem.RhythmHowToSeen)
            Context.Coroutines.Start(Glow(button));
        return button;
    }

    // Goes on until the game has been opened, which shows how to play the first time.
    private static IEnumerator Glow(VisualElement button)
    {
        // It is given its place in the window after it is built.
        yield return null;
        yield return null;
        while (button.panel != null && !PlayerSettingsSystem.RhythmHowToSeen)
        {
            button.style.backgroundColor = Color.Lerp(Orange, Lit, 0.5f + 0.5f * MathF.Sin(Time.unscaledTime * GlowRate * MathF.Tau));
            yield return null;
        }
        button.style.backgroundColor = Orange;
    }

    private static void Refresh(VisualElement window)
    {
        if (UI.Find(window, UiSelector.Name(ButtonName)) is not { } button)
            return;
        var hers = Affinity.CharacterTag(Affinity.LeaderOf(window)) == DanceSystem.CharacterTag;
        button.SetVisible(hers);
        // Vanilla sets its font on each label, so there is none for the button's to take from the window.
        if (hers && UI.Find(button, UiSelector.Name(LabelName)) is { } label && UI.Find(window, UiSelector.Name(VanillaUi.Elements.LeaderName)) is { } name)
            label.style.unityFontDefinition = name.resolvedStyle.unityFontDefinition;
    }
}
