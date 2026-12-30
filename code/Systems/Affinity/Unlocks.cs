using Jiangyu.Sdk;

namespace WOMENACE.Code;

// What each character unlocks as their affinity rises, declared per character. This is the single
// source the gameplay gates (skin grants, the Sinbreaker form swap) AND the badge popover read, so
// the level a feature unlocks at and the level the popover advertises can never disagree.
//
// Each Entry has a level, an optional gameplay Feature (Skins/Mech, or None for a flavour-only row),
// and its own Title. The Title is per character and per level: give every level whatever text you
// like, whether or not it unlocks anything mechanically. A character absent from the map (Lewis)
// has no entries: default outfit only, no mech, an all-placeholder popover.
public static class Unlocks
{
    public enum Feature
    {
        // A flavour-only row: shows its Title in the popover, unlocks nothing mechanically.
        None,
        // Alternate outfits. Armors lists the transmog outfit ids unlocked at this level. The
        // transmog picker greys them out until the level is reached.
        Skins,
        // A deployable mech form (gated in FormSwapSystem). Items lists the chassis vehicle ids
        // the form can wear. Missing chassis are replaced in the shared inventory after unlocking.
        Mech,
        // An SSR special weapon granted to the shared inventory at this level. The weapon id is not
        // authored: it is weapon.<doll>_ssr by the Calibration convention. Equippable by anyone, but
        // the owner-only bonus lives in SsrImprintSystem.
        Weapon,
        // A named weapon item granted to the shared inventory at this level. Items lists the weapon
        // template ids. Unlike Weapon this carries no Calibration convention and no imprint entry:
        // it is for a doll's signature piece that is an ordinary item once granted, such as
        // Asteria's particle cannon.
        SpecialWeapon,
        // A vehicle item granted to the shared inventory at this level. Items lists the vehicle item
        // ids. Once granted it is a normal armoury item, equippable by any pilot-capable unit.
        Vehicle,
        // An accessory granted once to the shared inventory at this level. Items lists the
        // accessory ids. A support team's ammo boxes are granted this way.
        Accessory,
    }

    // These features declare reward IDs in Entry.Items. SSR weapons derive their IDs from Calibration.
    public static bool UsesItemIds(Feature feature)
        => feature is Feature.Vehicle or Feature.Mech or Feature.SpecialWeapon or Feature.Accessory;

    // One unlock at a level: its gameplay Feature (if any), the data that feature needs, and the
    // popover Title for that level. Title is a LocalisedText (explicit translation key + English) so
    // it is BOTH translatable (the compiler extracts the literal into the POT) and the single source
    // the popover reads.
    public sealed class Entry
    {
        public int Level;
        public Feature Feature = Feature.None;
        public string[] Armors = Array.Empty<string>();
        public string[] Items = Array.Empty<string>();
        public LocalisedText Title;
    }

    // The per-character unlock map. Skin outfits listed here are pure transmog carriers (no unit
    // can equip them); the transmog picker offers each once the character reaches its level.
    public static readonly Dictionary<string, Entry[]> ByCharacter = new(StringComparer.Ordinal)
    {
        ["wmgfl_voymastina"] = new[]
        {
            new Entry { Level = 2, Feature = Feature.Skins, Armors = new[] { "armor.voymastina_erwin" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_voymastina/lv2", "Outfit: Erwin") },
            new Entry { Level = 9, Feature = Feature.Mech, Items = new[] { "vehicle.voymastina_mech", "vehicle.voymastina_mech_erwin" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_voymastina/lv9", "Alternate form: Sinbreaker") },
        },
        ["wmgfl_leva"] = new[]
        {
            new Entry { Level = 2, Feature = Feature.Skins, Armors = new[] { "armor.leva_diamond_flower" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_leva/lv2", "Outfit: Diamond Flower") },
            new Entry { Level = 4, Feature = Feature.Skins, Armors = new[] { "armor.leva_sultry_tempo" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_leva/lv4", "Outfit: Sultry Tempo") },
        },
        ["wmgfl_makiatto"] = new[]
        {
            new Entry { Level = 2, Feature = Feature.Skins, Armors = new[] { "armor.makiatto_ballroom" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_makiatto/lv2", "Outfit: Ballroom Interlude") },
            new Entry { Level = 3, Feature = Feature.Weapon, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_makiatto/lv3", "SSR Weapon: Bittersweet Caramel") },
            new Entry { Level = 4, Feature = Feature.Skins, Armors = new[] { "armor.makiatto_steamy_vacance" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_makiatto/lv4", "Outfit: Steamy Vacance") },
        },
        ["wmgfl_sextans"] = new[]
        {
            new Entry { Level = 2, Feature = Feature.Skins, Armors = new[] { "armor.sextans_nocte" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_sextans/lv2", "Outfit: Nocte Bewitchment") },
            new Entry { Level = 3, Feature = Feature.Weapon, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_sextans/lv3", "SSR Weapon: Twilight Rose") },
        },
        ["wmgfl_vector"] = new[]
        {
            new Entry { Level = 2, Feature = Feature.Skins, Armors = new[] { "armor.vector_vivi" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_vector/lv2", "Outfit: Vivi Sometimes Hides Her Molotovs") },
            new Entry { Level = 3, Feature = Feature.Weapon, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_vector/lv3", "SSR Weapon: Banshee's Whisper") },
        },
        ["wmgfl_soppo"] = new[]
        {
            new Entry { Level = 2, Feature = Feature.Skins, Armors = new[] { "armor.soppo_redline" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_soppo/lv2", "Outfit: Redline Racer") },
            new Entry { Level = 3, Feature = Feature.Weapon, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_soppo/lv3", "SSR Weapon: Skysunderer's Howl") },
        },
        ["wmgfl_cheyanne"] = new[]
        {
            new Entry { Level = 2, Feature = Feature.Skins, Armors = new[] { "armor.cheyanne_maiden_debut" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_cheyanne/lv2", "Outfit: Maiden Debut") },
            new Entry { Level = 3, Feature = Feature.Weapon, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_cheyanne/lv3", "SSR Weapon: Nightwalker Cardamom") },
        },
        ["wmgfl_lenna"] = new[]
        {
            new Entry { Level = 2, Feature = Feature.Skins, Armors = new[] { "armor.lenna_vitality_magic" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_lenna/lv2", "Outfit: Vitality Magic") },
            new Entry { Level = 4, Feature = Feature.Skins, Armors = new[] { "armor.lenna_flying_phantom" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_lenna/lv4", "Outfit: Flying Phantom") },
        },
        ["wmgfl_welrod"] = new[]
        {
            new Entry { Level = 2, Feature = Feature.Skins, Armors = new[] { "armor.welrod_welwyn_mist" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_welrod/lv2", "Outfit: Welwyn Mist") },
            new Entry { Level = 7, Feature = Feature.SpecialWeapon, Items = new[] { "specialweapon.welrod_umbrella" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_welrod/lv7", "Special Weapon: Umbrella") },
        },
        ["wmgfl_yoohee"] = new[]
        {
            new Entry { Level = 2, Feature = Feature.Skins, Armors = new[] { "armor.yoohee_miracle_sweetheart" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_yoohee/lv2", "Outfit: Miracle Sweetheart") },
        },
        ["wmgfl_suomi"] = new[]
        {
            new Entry { Level = 2, Feature = Feature.Skins, Armors = new[] { "armor.suomi_sparkling_ocean" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_suomi/lv2", "Outfit: Sparkling Ocean") },
            new Entry { Level = 4, Feature = Feature.Skins, Armors = new[] { "armor.suomi_fluffy_korvatunturi" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_suomi/lv4", "Outfit: Fluffy Korvatunturi") },
        },
        ["wmgfl_nemesis"] = new[]
        {
            new Entry { Level = 2, Feature = Feature.Skins, Armors = new[] { "armor.nemesis_galaxy_interpretation" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_nemesis/lv2", "Outfit: Galaxy Interpretation") },
            new Entry { Level = 4, Feature = Feature.Skins, Armors = new[] { "armor.nemesis_training" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_nemesis/lv4", "Outfit: Training Outfit") },
        },
        ["wmgfl_helen"] = new[]
        {
            new Entry { Level = 2, Feature = Feature.Skins, Armors = new[] { "armor.helen_starlit_waltz" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_helen/lv2", "Outfit: Starlit Waltz") },
        },
        ["wmgfl_springfield"] = new[]
        {
            new Entry { Level = 2, Feature = Feature.Skins, Armors = new[] { "armor.springfield_fragrance" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_springfield/lv2", "Outfit: Enjoy the Fragrance") },
            new Entry { Level = 3, Feature = Feature.Weapon, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_springfield/lv3", "SSR Weapon: Radiance") },
            new Entry { Level = 4, Feature = Feature.Skins, Armors = new[] { "armor.springfield_swimsuit" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_springfield/lv4", "Outfit: Stirring Mermaid") },
        },
        ["wmgfl_robella"] = new[]
        {
            new Entry { Level = 2, Feature = Feature.Skins, Armors = new[] { "armor.robella_future_navigator" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_robella/lv2", "Outfit: Future Navigator") },
            new Entry { Level = 4, Feature = Feature.Skins, Armors = new[] { "armor.robella_enforcer" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_robella/lv4", "Outfit: Enforcer of the Law") },
        },
        ["wmgfl_jiangyu"] = new[]
        {
            new Entry { Level = 2, Feature = Feature.Skins, Armors = new[] { "armor.jiangyu_raindrop" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_jiangyu/lv2", "Outfit: Raindrop-Cleaving Blades") },
        },
        ["wmgfl_koleda"] = new[]
        {
            new Entry { Level = 2, Feature = Feature.Skins, Armors = new[] { "armor.koleda_spooms" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_koleda/lv2", "Outfit: Age of Spooms") },
            new Entry { Level = 6, Feature = Feature.Vehicle, Items = new[] { "vehicle.koleda_car" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_koleda/lv6", "Vehicle: The Sinner") },
        },
        ["wmgfl_klukai"] = new[]
        {
            new Entry { Level = 2, Feature = Feature.Skins, Armors = new[] { "armor.klukai_speedstar" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_klukai/lv2", "Outfit: Speed Star") },
            new Entry { Level = 4, Feature = Feature.Skins, Armors = new[] { "armor.klukai_indigo_oath" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_klukai/lv4", "Outfit: Indigo Oath") },
            new Entry { Level = 5, Feature = Feature.Skins, Armors = new[] { "armor.klukai_immaculate_service" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_klukai/lv5", "Outfit: Immaculate Service") },
        },
        ["wmgfl_ots14"] = new[]
        {
            new Entry { Level = 2, Feature = Feature.Skins, Armors = new[] { "armor.ots14_destined_love" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_ots14/lv2", "Outfit: Destined Love") },
        },
        ["wmgfl_asteria"] = new[]
        {
            new Entry { Level = 7, Feature = Feature.SpecialWeapon, Items = new[] { "specialweapon.asteria_railgun" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_asteria/lv7", "Special Weapon: Particle Cannon") },
        },
        // A support team is keyed by its own tag (SupportTeams.Team.Tag): box II at level 3, box III
        // at 5 and box IV, its Elite box, at 7.
        ["wmgfl_team_porcelain"] = new[]
        {
            new Entry { Level = 3, Feature = Feature.Accessory, Items = new[] { "accessory.porcelain_hedp_grenade" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_team_porcelain/lv3", "Ammo: HEDP Grenade Box") },
            new Entry { Level = 5, Feature = Feature.Accessory, Items = new[] { "accessory.porcelain_airburst_grenade" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_team_porcelain/lv5", "Ammo: Airburst Grenade Box") },
            new Entry { Level = 7, Feature = Feature.Accessory, Items = new[] { "accessory.porcelain_sparcs_round" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_team_porcelain/lv7", "Ammo: SPARCS Round Box") },
        },
        ["wmgfl_team_limonad"] = new[]
        {
            new Entry { Level = 3, Feature = Feature.Accessory, Items = new[] { "accessory.limonad_thermobaric_rocket" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_team_limonad/lv3", "Ammo: Thermobaric Rocket Box") },
            new Entry { Level = 5, Feature = Feature.Accessory, Items = new[] { "accessory.limonad_beehive_round" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_team_limonad/lv5", "Ammo: Beehive Round Box") },
            new Entry { Level = 7, Feature = Feature.Accessory, Items = new[] { "accessory.limonad_tandem_heat_rocket" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_team_limonad/lv7", "Ammo: Tandem HEAT Rocket Box") },
        },
        ["wmgfl_team_fabric"] = new[]
        {
            new Entry { Level = 3, Feature = Feature.Accessory, Items = new[] { "accessory.fabric_white_phosphorus_round" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_team_fabric/lv3", "Ammo: White Phosphorus Round Box") },
            new Entry { Level = 5, Feature = Feature.Accessory, Items = new[] { "accessory.fabric_guided_mortar_round" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_team_fabric/lv5", "Ammo: Guided Mortar Round Box") },
            new Entry { Level = 7, Feature = Feature.Accessory, Items = new[] { "accessory.fabric_nl_idfm_round" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_team_fabric/lv7", "Ammo: NL-IDFM Round Box") },
        },
        ["wmgfl_team_falconer"] = new[]
        {
            new Entry { Level = 3, Feature = Feature.Accessory, Items = new[] { "accessory.falconer_loitering_ambush" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_team_falconer/lv3", "Payload: Loitering Ambush Box") },
            new Entry { Level = 5, Feature = Feature.Accessory, Items = new[] { "accessory.falconer_mine_dispenser" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_team_falconer/lv5", "Payload: Smoke Dispenser Box") },
            new Entry { Level = 7, Feature = Feature.Accessory, Items = new[] { "accessory.falconer_drone_swarm" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_team_falconer/lv7", "Payload: Drone Swarm Box") },
        },
        ["wmgfl_alva"] = new[]
        {
            new Entry { Level = 2, Feature = Feature.Skins, Armors = new[] { "armor.alva_antje" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_alva/lv2", "Outfit: Antje") },
            new Entry { Level = 3, Feature = Feature.Weapon, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_alva/lv3", "SSR Weapon: 6P33") },
            new Entry { Level = 4, Feature = Feature.Skins, Armors = new[] { "armor.alva_wisteria_tidings" }, Title = new LocalisedText("WOMENACE::ui/affinity/wmgfl_alva/lv4", "Outfit: Wisteria Tidings") },
        },
    };

    public static IReadOnlyList<Entry> EntriesFor(string characterTag)
        => characterTag != null && ByCharacter.TryGetValue(characterTag, out var entries)
            ? entries
            : Array.Empty<Entry>();

    // The SSR weapon ids a character has unlocked at this level (one per Weapon entry at or below
    // it). Granted to the shared inventory, equippable by anyone regardless of who unlocked it.
    public static IEnumerable<string> UnlockedWeapons(string characterTag, int level)
    {
        foreach (var entry in EntriesFor(characterTag))
            if (entry.Feature == Feature.Weapon && level >= entry.Level)
                yield return Calibration.SsrWeaponIdFor(characterTag);
    }

    // Vehicle rewards are one-time grants. Mech forms keep one of each unlocked chassis available.
    public static IEnumerable<(string Id, bool ReplaceWhenLost)> UnlockedItems(string characterTag, int level)
    {
        foreach (var entry in EntriesFor(characterTag))
            if (entry.Feature is Feature.Vehicle or Feature.Mech && level >= entry.Level)
                foreach (var id in entry.Items)
                    yield return (id, entry.Feature == Feature.Mech);
    }

    // The accessory ids a character has unlocked at this level (every Accessory entry at or below it).
    public static IEnumerable<string> UnlockedAccessories(string characterTag, int level)
    {
        foreach (var entry in EntriesFor(characterTag))
            if (entry.Feature == Feature.Accessory && level >= entry.Level)
                foreach (var id in entry.Items)
                    yield return id;
    }

    // The named weapon ids a character has unlocked at this level (every SpecialWeapon entry at or
    // below it). Granted to the shared inventory by exact id, equippable by anyone from then on.
    public static IEnumerable<string> UnlockedSpecialWeapons(string characterTag, int level)
    {
        foreach (var entry in EntriesFor(characterTag))
            if (entry.Feature == Feature.SpecialWeapon && level >= entry.Level)
                foreach (var id in entry.Items)
                    yield return id;
    }

    // The SSR weapon id this character's Weapon unlock grants, or null when she has no SSR unlock.
    // The id itself is the Calibration convention (weapon.<doll>_ssr); only its EXISTENCE is authored
    // here, so the unlock and its consumers can never drift.
    public static string SsrWeaponFor(string characterTag)
    {
        foreach (var entry in EntriesFor(characterTag))
            if (entry.Feature == Feature.Weapon)
                return Calibration.SsrWeaponIdFor(characterTag);
        return null;
    }

    // The level at which this character's mech form unlocks, or 0 if they have no mech.
    public static int MechLevel(string characterTag)
    {
        foreach (var entry in EntriesFor(characterTag))
            if (entry.Feature == Feature.Mech)
                return entry.Level;
        return 0;
    }

    public static bool HasMech(string characterTag) => MechLevel(characterTag) > 0;

    public static bool MechUnlocked(string characterTag, int level)
    {
        var unlockLevel = MechLevel(characterTag);
        return unlockLevel > 0 && level >= unlockLevel;
    }

    // The unlock entries a character has at or below a level, newest-level first, for the affinity
    // tooltip's UNLOCKS section. Only entries with authored text (a real reward line) are returned.
    public static IEnumerable<Entry> RewardEntries(string characterTag)
    {
        foreach (var entry in EntriesFor(characterTag))
            if (entry.Title.HasText)
                yield return entry;
    }
}
