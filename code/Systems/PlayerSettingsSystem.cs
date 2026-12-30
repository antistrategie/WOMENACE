using System.Globalization;
using System.IO;
using Jiangyu.Sdk;
using MelonLoader;
using UnityEngine;

namespace WOMENACE.Code;

// Player-facing preferences, kept in MelonLoader's own preferences file
// (UserData/MelonPreferences.cfg) under a [WOMENACE] heading. Not campaign
// state: these are per-player, persist across every save, and touch
// presentation only.
//
// MelonLoader writes each entry with its default the first time it is made,
// so a player looking for a knob finds it in the file with its current value
// and a line saying what it does. A value the game changes itself (a view the
// player chose) is written back as it changes.
//
// A UserData/womenace-settings file, one `key=value` per line, is read once,
// its values carried over, and removed.
public sealed class PlayerSettingsSystem : JiangyuSystem
{
    // Mouse feel inside Cheyanne's aim trainer, multiplying the raw mouse
    // delta. Raw desktop speed reads far too fast for a scoped rifle.
    private const float AimSensitivityDefault = 0.4f;
    public static float AimSensitivity => _aimSensitivity is { Value: > 0f } entry ? entry.Value : AimSensitivityDefault;

    // Whether mission preparation opens on vanilla's flat map in place of the
    // hologram. The player chooses with the view's own button.
    public static bool DeploymentFlatView
    {
        get => _deploymentFlatView?.Value ?? false;
        set => Write(_deploymentFlatView, value);
    }

    // How late the rhythm game's music is heard, in milliseconds, or null until the player has said.
    public static int? RhythmMusicOffset
    {
        get => _rhythmMusicOffset is { } entry && entry.Value != RhythmOffsetUnset ? entry.Value : null;
        set => Write(_rhythmMusicOffset, value ?? RhythmOffsetUnset);
    }

    // How late the player usually presses, in milliseconds, below nought for early.
    public static int RhythmPressOffset
    {
        get => _rhythmPressOffset?.Value ?? 0;
        set => Write(_rhythmPressOffset, value);
    }

    // How fast its notes fall.
    public static float RhythmSpeed
    {
        get => _rhythmSpeed?.Value ?? RhythmSpeedDefault;
        set => Write(_rhythmSpeed, value);
    }

    // What a key press sounds like over the music: off, click, clap, tick or rim.
    public static string RhythmHitSound
    {
        get => _rhythmHitSound?.Value ?? RhythmHitSoundDefault;
        set => Write(_rhythmHitSound, value);
    }

    // How loud its music and its hits are, in percent of how the songs and sounds are made.
    public static int RhythmMusicVolume
    {
        get => _rhythmMusicVolume?.Value ?? RhythmMusicVolumeDefault;
        set => Write(_rhythmMusicVolume, value);
    }

    public static int RhythmHitVolume
    {
        get => _rhythmHitVolume?.Value ?? 100;
        set => Write(_rhythmHitVolume, value);
    }

    // Whether the screen behind its stage shows the song's cover and bars.
    public static bool RhythmStageScreen
    {
        get => _rhythmStageScreen?.Value ?? true;
        set => Write(_rhythmStageScreen, value);
    }

    // Whether How to play has come up, which it does by itself once.
    public static bool RhythmHowToSeen
    {
        get => _rhythmHowToSeen?.Value ?? false;
        set => Write(_rhythmHowToSeen, value);
    }

    // Whether Yoohee's dances leave the mission's music alone. The player chooses on the card that
    // shows the song.
    public static bool DanceMusicSkipped
    {
        get => _danceMusicSkipped?.Value ?? false;
        set => Write(_danceMusicSkipped, value);
    }

    // The keys of its four lanes, left to right, by the names Unity gives them.
    public static string RhythmKeys
    {
        get => _rhythmKeys?.Value ?? RhythmKeysDefault;
        set => Write(_rhythmKeys, value);
    }

    private const int RhythmOffsetUnset = -1000;
    // A second and a half from the top to the line, about what osu!mania starts a new player on.
    private const float RhythmSpeedDefault = 2f;
    private const int RhythmMusicVolumeDefault = 60;
    private const string RhythmHitSoundDefault = "clap";
    internal const string RhythmKeysDefault = "D F J K";

    private static void Write<T>(MelonPreferences_Entry<T> entry, T value)
    {
        if (entry == null || EqualityComparer<T>.Default.Equals(entry.Value, value))
            return;
        entry.Value = value;
        _category?.SaveToFile(false);
    }

    private static MelonPreferences_Category _category;
    private static MelonPreferences_Entry<bool> _outlines, _deploymentFlatView, _rhythmStageScreen, _rhythmHowToSeen, _danceMusicSkipped;
    private static MelonPreferences_Entry<float> _aimSensitivity, _rhythmSpeed;
    private static MelonPreferences_Entry<int> _rhythmMusicOffset, _rhythmPressOffset, _rhythmMusicVolume, _rhythmHitVolume;
    private static MelonPreferences_Entry<string> _rhythmKeys, _rhythmHitSound;

    private static string Find(string path, string key)
    {
        foreach (var rawLine in File.ReadAllLines(path))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var separator = line.IndexOf('=');
            if (separator < 0) continue;
            if (!line.Substring(0, separator).Trim().Equals(key, System.StringComparison.OrdinalIgnoreCase))
                continue;
            return line.Substring(separator + 1).Trim();
        }
        return null;
    }

    // Carries a womenace-settings file's values into the preferences and removes it.
    private void CarryOver(string path)
    {
        if (!File.Exists(path))
            return;
        if (Find(path, "outlines") is { } outlines)
            _outlines.Value = !outlines.Equals("false", System.StringComparison.OrdinalIgnoreCase)
                && outlines != "0" && !outlines.Equals("off", System.StringComparison.OrdinalIgnoreCase);
        if (Find(path, "cheyanne-ssr-sens") is { } sensitivity
            && float.TryParse(sensitivity, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && parsed > 0f)
            _aimSensitivity.Value = parsed;
        _category.SaveToFile(false);
        File.Delete(path);
        Log.Info($"player settings: carried {path} over to MelonPreferences.cfg");
    }

    public override void OnInit()
    {
        // The doll and mech contour. Applied as the inverted shader global
        // _WomenaceOutlinesOff, which the outline hull collapses on, so an
        // environment that never runs this code shows outlines unchanged.
        var outlines = true;
        try
        {
            _category = MelonPreferences.CreateCategory("WOMENACE");
            _outlines = _category.CreateEntry("Outlines", true, "Outlines",
                "The cel outline on dolls, the mech and vehicles. false turns it off.");
            _aimSensitivity = _category.CreateEntry("CheyanneSsrSensitivity", AimSensitivityDefault, "Cheyanne SSR sensitivity",
                "Mouse sensitivity in Cheyanne's SSR aim trainer. 1.0 is raw desktop speed, lower is steadier.");
            _deploymentFlatView = _category.CreateEntry("DeploymentFlatView", false, "Deployment flat view",
                "Deployment opens on the flat 2D map in place of the hologram. Set by the view's button on that screen.");
            _rhythmMusicOffset = _category.CreateEntry("RhythmMusicOffset", RhythmOffsetUnset, "Rhythm game music offset",
                $"How late the music reaches you, in milliseconds. {RhythmOffsetUnset} works it out from the sound settings.");
            _rhythmPressOffset = _category.CreateEntry("RhythmPressOffset", 0, "Rhythm game press offset",
                "How late you usually press, in milliseconds, below 0 for early. The results of a song can set it.");
            _rhythmSpeed = _category.CreateEntry("RhythmSpeed", RhythmSpeedDefault, "Rhythm game note speed",
                "How fast the notes fall, from 1 to 12.");
            _rhythmHitSound = _category.CreateEntry("RhythmHitSound", RhythmHitSoundDefault, "Rhythm game hit sound",
                "What each press sounds like over the music: off, click, clap, tick or rim.");
            _rhythmMusicVolume = _category.CreateEntry("RhythmMusicVolume", RhythmMusicVolumeDefault, "Rhythm game music volume",
                "In percent, from 0 to 150, on top of the game's own volume settings.");
            _rhythmHitVolume = _category.CreateEntry("RhythmHitVolume", 100, "Rhythm game hit volume",
                "In percent, from 0 to 200, on top of the game's own volume settings.");
            _rhythmStageScreen = _category.CreateEntry("RhythmStageScreen", true, "Rhythm game visualiser",
                "The song's cover and moving bars on the screen behind the stage. false leaves it dark.");
            _rhythmHowToSeen = _category.CreateEntry("RhythmHowToSeen", false, "Rhythm game how to play seen",
                "How to play opens by itself with the rhythm game until this is true.");
            _danceMusicSkipped = _category.CreateEntry("DanceMusicSkipped", false, "Always skip dance music",
                "true keeps a mission's own music on when Yoohee dances.");
            _rhythmKeys = _category.CreateEntry("RhythmKeys", RhythmKeysDefault, "Rhythm game keys",
                "The keys of the four lanes from left to right.");
            CarryOver(Path.GetFullPath(Path.Combine(Application.dataPath, "..", "UserData", "womenace-settings")));
            outlines = _outlines.Value;
        }
        catch (System.Exception e)
        {
            Log.Warn($"player settings unreadable, using defaults: {e.Message}");
        }

        Shader.SetGlobalFloat("_WomenaceOutlinesOff", outlines ? 0f : 1f);
        Log.Info($"player settings: outlines {(outlines ? "on" : "off")}, aim sensitivity {AimSensitivity}, deployment {(DeploymentFlatView ? "flat" : "hologram")} view");
    }
}
