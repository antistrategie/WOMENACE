using Jiangyu.Sdk;

namespace WOMENACE.Code;

// Two kinds of skill handler hold text of their own as a plain string: the words that pop up over a unit
// (DisplayText), and the name a conditional bonus has in a tooltip (ChangePropertyConditional). The
// catalogue only takes a template's localised lines, so every one the mod writes is listed here for it, and
// is put in place of the English as the game asks for it.
//
// A text is found by the English its template has, and one that is not listed is shown as it is.
public sealed class HandlerTextSystem : JiangyuSystem
{
    private static readonly LocalisedText[] Written =
    {
        new LocalisedText("WOMENACE::ui/handler/ignited", "Ignited!"),
        new LocalisedText("WOMENACE::ui/handler/electrified", "Electrified!"),
        new LocalisedText("WOMENACE::ui/handler/frozen", "Frozen!"),
        new LocalisedText("WOMENACE::ui/handler/corroded", "Corroded!"),
        new LocalisedText("WOMENACE::ui/handler/drenched", "Drenched!"),
        new LocalisedText("WOMENACE::ui/handler/remolding_sentinel", "Remolding Pattern (Sentinel)"),
        new LocalisedText("WOMENACE::ui/handler/remolding_vanguard", "Remolding Pattern (Vanguard)"),
        new LocalisedText("WOMENACE::ui/handler/hypothermia", "Hypothermia!"),
        new LocalisedText("WOMENACE::ui/handler/bonded", "Bonded!"),
        new LocalisedText("WOMENACE::ui/handler/slacking_off", "Slacking off"),
        new LocalisedText("WOMENACE::ui/handler/sleep_aid", "Sleep aid"),
        new LocalisedText("WOMENACE::ui/handler/overcharged", "Overcharged!"),
        new LocalisedText("WOMENACE::ui/handler/counterattack", "Counterattack ready!"),
        new LocalisedText("WOMENACE::ui/handler/overburn", "Overburn!"),
        new LocalisedText("WOMENACE::ui/handler/dance_accuracy", "Accuracy up!"),
        new LocalisedText("WOMENACE::ui/handler/dance_damage", "Damage up!"),
        new LocalisedText("WOMENACE::ui/handler/dance_damage_reduction", "Damage Reduction up!"),
        new LocalisedText("WOMENACE::ui/handler/dance_armour_penetration", "Armour Penetration up!"),
        new LocalisedText("WOMENACE::ui/handler/dance_suppression", "Suppression down!"),
        new LocalisedText("WOMENACE::ui/handler/dance_action_points", "AP up!"),
        new LocalisedText("WOMENACE::ui/handler/dance_critical_chance", "Critical Chance up!"),
        new LocalisedText("WOMENACE::ui/handler/drop_shock", "Drop shock!"),
        new LocalisedText("WOMENACE::ui/handler/ceasefire", "Ceasefire!"),
        new LocalisedText("WOMENACE::ui/handler/ceasefire_ended", "Ceasefire ended"),
        new LocalisedText("WOMENACE::ui/handler/reinforced", "Reinforced!"),
        new LocalisedText("WOMENACE::ui/handler/fire_correction", "Fire Correction!"),
        new LocalisedText("WOMENACE::ui/handler/loitering_active", "Loitering Active!"),
        new LocalisedText("WOMENACE::ui/handler/smoke_deployed", "Smoke Deployed!"),
        new LocalisedText("WOMENACE::ui/handler/swarm_deployed", "Swarm Deployed!"),
        new LocalisedText("WOMENACE::ui/handler/coordinated_strike", "Coordinated Strike!"),
        new LocalisedText("WOMENACE::ui/handler/enclosed_blast", "Enclosed blast"),
        new LocalisedText("WOMENACE::ui/handler/lemonade", "\"Lemonade\"!"),
    };

    private static readonly Dictionary<string, LocalisedText> Texts = new(StringComparer.Ordinal);

    public override void OnInit()
    {
        foreach (var text in Written)
            Texts[text.Fallback] = text;
        foreach (var handler in new[] { "DisplayText", "ChangePropertyConditional" })
            Context.Patches.Postfix("Il2CppMenace.Tactical.Skills.Effects." + handler, "GetTranslated", OnGetTranslated);
    }

    private static void OnGetTranslated(PatchInfo info)
    {
        if (info.Result is string english && Texts.TryGetValue(english, out var text))
            info.Result = text.Resolve();
    }
}
