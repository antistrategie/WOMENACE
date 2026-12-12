using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// The operation report (vanilla's operation result screen) under the shell. Vanilla's column, the
// missions, rating and totals on one page and the rewards to choose from on the next, stands at
// the frame's right on a dark shade drawn in from that edge, in the shell's colours. The shell's
// title and resources take the place of vanilla's header, and its two actions, under the column,
// press the window's buttons.
public sealed partial class StrategyDiorama
{
    private const string ReportClass = "wm-report";
    private const string ReportShadeName = "wm-report-shade";

    // The window's top, and its right edge in from the root's: inside vanilla's own inset its
    // contents end level with the top bar's resources and with the actions under them.
    private const float ReportTop = 80f;
    private const float ReportWindowInset = 8f;
    private const float ReportRight = BarPadding - ReportWindowInset;

    // How far the shade reaches in from the frame's right edge, and how dark the mockup draws it
    // along that width: at the edge, at the stop, and from there to nothing.
    private const float ReportShadeWidth = 752f;
    private const float ReportShadeEdge = 0.9f;
    private const float ReportShadeStop = 0.64f;
    private const float ReportShadeAtStop = 0.84f;
    private const int ReportShadeTexels = 256;

    // A row's or a card's fill, the strong line and the body ink, and the hairline's width.
    private static readonly Color ReportPanel = new(12f / 255f, 17f / 255f, 24f / 255f);
    private static readonly Color ReportLineStrong = new(67f / 255f, 83f / 255f, 106f / 255f);
    private static readonly Color ReportInkBody = new(225f / 255f, 225f / 255f, 225f / 255f);
    private const float ReportHairline = 0.8f;

    // A total's caption, by the vanilla reward it heads, the box's width and its amount's size
    // and inset.
    private static readonly (string Element, LocalisedText Caption)[] ReportTotalCaptions =
    {
        (VanillaUi.Elements.ReportPromotion, new LocalisedText("WOMENACE::ui/shell/promotion", "PROMOTION")),
        (VanillaUi.Elements.ReportOci, new LocalisedText("WOMENACE::ui/shell/oci_points", "O.C.I.")),
        (VanillaUi.Elements.ReportAuthority, new LocalisedText("WOMENACE::ui/shell/authority", "AUTHORITY")),
    };
    private const float ReportTotalWidth = 67f;
    private const float ReportTotalAmountSize = 14f;
    private const float ReportTotalAmountPad = 5f;

    private Texture2D _reportShade;

    private void LayOutReport(VisualElement root)
    {
        if (!root.ClassListContains(ReportClass))
        {
            root.AddToClassList(ReportClass);
            _shellUndo.Add(() => root.RemoveFromClassList(ReportClass));
        }
        ShadeReport(root);
        // The shade takes the place of vanilla's blur.
        HideInline(UI.Find(root, UiSelector.Name(VanillaUi.Elements.ReportBlur)));
        var window = UI.Find(root, UiSelector.Name(VanillaUi.Elements.ReportWindow));
        if (window == null)
            return;
        InlineStyle(window, s =>
        {
            s.marginRight = ReportRight;
            s.marginTop = ReportTop;
        }, s =>
        {
            s.marginRight = StyleKeyword.Null;
            s.marginTop = StyleKeyword.Null;
        });
        // Vanilla's buttons stay where they are, out of sight, for the shell's actions to press.
        HideInline(UI.Find(window, UiSelector.Name(VanillaUi.Elements.ReportButtons)));
        DressReport(window);
    }

    // The shade behind the column, from the frame's right edge however wide the screen is.
    private void ShadeReport(VisualElement root)
    {
        var shade = UI.Find(root, UiSelector.Name(ReportShadeName));
        if (shade == null)
        {
            shade = new VisualElement { name = ReportShadeName, pickingMode = PickingMode.Ignore };
            shade.style.position = Position.Absolute;
            shade.style.top = 0;
            shade.style.bottom = 0;
            shade.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            // Under vanilla's panels and the shell.
            root.Insert(0, shade);
            _shellUndo.Add(shade.RemoveFromHierarchy);
        }
        shade.style.backgroundImage = new StyleBackground(ReportShadeTexture());
        var beyond = _shellInset?.Right ?? 0f;
        shade.style.right = -beyond;
        shade.style.width = ReportShadeWidth + beyond;
    }

    // Black, from the mockup's darkness at the right edge to nothing at the left. The game blends
    // its UI in linear light, where an alpha lets far more of a bright room through than on the
    // mockup's canvas: the see-through part is squared, which looks as the mockup does (OpsBoxFill
    // is the same correction, measured).
    private Texture2D ReportShadeTexture()
    {
        if (_reportShade != null)
            return _reportShade;
        var pixels = new Color32[ReportShadeTexels];
        for (var x = 0; x < ReportShadeTexels; x++)
        {
            // From the frame's edge (0) to the shade's far end (1).
            var t = 1f - (x + 0.5f) / ReportShadeTexels;
            var drawn = t <= ReportShadeStop
                ? Mathf.Lerp(ReportShadeEdge, ReportShadeAtStop, t / ReportShadeStop)
                : Mathf.Lerp(ReportShadeAtStop, 0f, (t - ReportShadeStop) / (1f - ReportShadeStop));
            var through = 1f - drawn;
            pixels[x] = new Color32(0, 0, 0, (byte)Mathf.RoundToInt(255f * (1f - through * through)));
        }
        _reportShade = new Texture2D(ReportShadeTexels, 1, TextureFormat.RGBA32, false)
        {
            name = "WOMENACE_ReportShade",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontUnloadUnusedAsset,
        };
        _reportShade.SetPixels32(pixels);
        _reportShade.Apply(false, true);
        return _reportShade;
    }

    // Vanilla's captions, rows, totals and cards in the shell's colours. Vanilla fills its lists
    // in as the screen opens and again as the page turns, so the shell's drive calls this while
    // the report shows. A part already dressed is left as it is.
    private void DressReport(VisualElement window)
    {
        foreach (var caption in UI.FindAll(window, UiSelector.TypeName(VanillaUi.Elements.SectionCaption)))
            DressCaption(caption);
        foreach (var mission in UI.FindAll(window, UiSelector.TypeName(VanillaUi.Elements.ReportMission)))
            DressMission(mission);
        foreach (var (name, caption) in ReportTotalCaptions)
            DressTotal(UI.Find(window, UiSelector.Name(name)), caption);
        DressTrust(UI.Find(window, UiSelector.TypeName(VanillaUi.Elements.ReportTrust)));
        foreach (var reward in UI.FindAll(window, UiSelector.TypeName(VanillaUi.Elements.ReportReward)))
            DressReward(reward);
        // The lists scroll on the shell's slim bar.
        foreach (var scroll in UI.FindAll(window, UiSelector.Class(VanillaUi.Elements.ReportScrollClass)))
            if (!scroll.ClassListContains(SlimScrollClass))
            {
                scroll.AddToClassList(SlimScrollClass);
                _shellUndo.Add(() => scroll.RemoveFromClassList(SlimScrollClass));
            }
    }

    // A section's caption keeps vanilla's tick and words, and its rule is the strong line. The
    // operation's type and planet stand alone over the headline.
    private void DressCaption(VisualElement caption)
    {
        var tick = UI.Find(caption, UiSelector.Name(VanillaUi.Elements.CaptionTick));
        var rule = UI.Find(caption, UiSelector.Name(VanillaUi.Elements.CaptionRule));
        if (caption.name == VanillaUi.Elements.ReportBreadcrumb)
        {
            Gone(tick);
            Gone(rule);
            return;
        }
        InlineStyle(rule, s => s.borderBottomColor = ReportLineStrong, s => s.borderBottomColor = StyleKeyword.Null);
    }

    // A mission's row: its box and the cell of what it earned in the panels' fill and hairline,
    // the box's two rows on that fill, without vanilla's shading.
    private void DressMission(VisualElement mission)
    {
        Panel(UI.Find(mission, UiSelector.Name(VanillaUi.Elements.ReportMissionBox)));
        Panel(UI.Find(mission, UiSelector.Name(VanillaUi.Elements.ReportMissionEarned)));
        InlineStyle(UI.Find(mission, UiSelector.Name(VanillaUi.Elements.ReportMissionUpper)), s =>
        {
            s.backgroundColor = Color.clear;
            s.borderBottomColor = OpsBoxLine;
            s.borderBottomWidth = ReportHairline;
        }, s =>
        {
            s.backgroundColor = StyleKeyword.Null;
            s.borderBottomColor = StyleKeyword.Null;
            s.borderBottomWidth = StyleKeyword.Null;
        });
        InlineStyle(UI.Find(mission, UiSelector.Name(VanillaUi.Elements.ReportMissionLower)),
            s => s.backgroundColor = Color.clear, s => s.backgroundColor = StyleKeyword.Null);
        HideInline(UI.Find(mission, UiSelector.Name(VanillaUi.Elements.ReportMissionShade)));
    }

    // A total as the top bar shows a resource: its name on gold over the amount, in a gold line
    // on black. The name stands in for vanilla's icon.
    private void DressTotal(VisualElement total, LocalisedText caption)
    {
        var box = total != null ? UI.Find(total, UiSelector.Name(VanillaUi.Elements.Pickable)) : null;
        if (box == null)
            return;
        InlineStyle(box, s =>
        {
            s.flexDirection = FlexDirection.Column;
            s.alignItems = Align.Stretch;
            s.width = ReportTotalWidth;
            s.backgroundImage = StyleKeyword.None;
            s.backgroundColor = Color.black;
            Border(s, ReportHairline, Gold);
            Pad(s, 0f);
        }, s =>
        {
            s.flexDirection = StyleKeyword.Null;
            s.alignItems = StyleKeyword.Null;
            s.width = StyleKeyword.Null;
            s.backgroundImage = StyleKeyword.Null;
            s.backgroundColor = StyleKeyword.Null;
            Border(s, null, null);
            Pad(s, null);
        });
        Gone(UI.Find(box, UiSelector.Name(VanillaUi.Elements.ReportTotalIcon)));
        InlineStyle(UI.Find(box, UiSelector.Name(VanillaUi.Elements.ReportTotalAmount)), s =>
        {
            s.marginLeft = 0;
            s.fontSize = ReportTotalAmountSize;
            s.unityTextAlign = TextAnchor.MiddleCenter;
            s.paddingTop = ReportTotalAmountPad;
            s.paddingBottom = ReportTotalAmountPad;
        }, s =>
        {
            s.marginLeft = StyleKeyword.Null;
            s.fontSize = StyleKeyword.Null;
            s.unityTextAlign = StyleKeyword.Null;
            s.paddingTop = StyleKeyword.Null;
            s.paddingBottom = StyleKeyword.Null;
        });
        // Taken off with the top bar's captions when the shell comes off (RemoveShell).
        if (UI.Find(box, UiSelector.Class(CaptionClass)) != null)
            return;
        var label = new Label(caption.Resolve()) { pickingMode = PickingMode.Ignore };
        label.AddToClassList(CaptionClass);
        VanillaNavigation.ApplyGameFont(label);
        box.Insert(0, label);
    }

    // The client's trust: its card in the panels' fill and hairline, its caption in the label ink,
    // and its level's diamond in the strong line. The bar and the gain keep vanilla's colours.
    private void DressTrust(VisualElement trust)
    {
        if (trust == null)
            return;
        InlineStyle(UI.Find(trust, UiSelector.Name(VanillaUi.Elements.Pickable)),
            s => Border(s, null, OpsBoxLine), s => Border(s, null, null));
        InlineStyle(UI.Find(trust, UiSelector.Name(VanillaUi.Elements.ReportTrustBacking)),
            s => s.backgroundColor = ReportPanel, s => s.backgroundColor = StyleKeyword.Null);
        InlineStyle(UI.Find(trust, UiSelector.Name(VanillaUi.Elements.ReportTrustIcon)),
            s => s.borderRightColor = OpsBoxLine, s => s.borderRightColor = StyleKeyword.Null);
        InlineStyle(UI.Find(trust, UiSelector.Name(VanillaUi.Elements.ReportTrustCaption)),
            s => s.color = InkLabel, s => s.color = StyleKeyword.Null);
        InlineStyle(UI.Find(trust, UiSelector.Name(VanillaUi.Elements.ReportTrustLevel)),
            s => Border(s, null, ReportLineStrong), s => Border(s, null, null));
    }

    // A reward on offer: its box in the panels' fill and hairline, without vanilla's shading or
    // the gold wash over the chosen one, which vanilla's gold border marks. Its description, the
    // box's one unnamed label, is in the body ink.
    private void DressReward(VisualElement reward)
    {
        Panel(UI.Find(reward, UiSelector.Name(VanillaUi.Elements.ReportRewardBox)));
        HideInline(UI.Find(reward, UiSelector.Name(VanillaUi.Elements.ReportRewardShade)));
        HideInline(UI.Find(reward, UiSelector.Name(VanillaUi.Elements.ReportRewardSelected)));
        foreach (var label in UI.FindAll(reward, UiSelector.Type<Label>()))
            if (string.IsNullOrEmpty(label.name))
                InlineStyle(label, s => s.color = ReportInkBody, s => s.color = StyleKeyword.Null);
    }

    // A box in the panels' fill with a hairline all round.
    private void Panel(VisualElement element) =>
        InlineStyle(element, s =>
        {
            s.backgroundColor = ReportPanel;
            Border(s, ReportHairline, OpsBoxLine);
        }, s =>
        {
            s.backgroundColor = StyleKeyword.Null;
            Border(s, null, null);
        });

    // A vanilla part the shell has no use for, out of the layout.
    private void Gone(VisualElement element) =>
        InlineStyle(element, s => s.display = DisplayStyle.None, s => s.display = StyleKeyword.Null);

    // The report's window, while the report wears the shell.
    private VisualElement ReportWindow() =>
        _policyScreen == VanillaUi.Screens.OperationResult && _shellRoot != null
            ? UI.Find(_shellRoot, UiSelector.Name(VanillaUi.Elements.ReportWindow))
            : null;

    // The report's forward action presses whichever of Next and Continue vanilla shows: Next on
    // the summary when a reward is to be chosen, Continue on the last page.
    private string ReportForward()
    {
        var next = _shellRoot != null ? UI.Find(_shellRoot, UiSelector.Name(VanillaUi.Elements.ReportNext)) : null;
        return next != null && next.resolvedStyle.display != DisplayStyle.None
            ? VanillaUi.Elements.ReportNext
            : VanillaUi.Elements.ReportContinue;
    }
}
