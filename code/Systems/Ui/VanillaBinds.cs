using Il2CppMenace.PlayerSettings;
using UnityEngine.InputSystem;

namespace WOMENACE.Code;

// Reads vanilla's own key binds for a view that takes over the screen, so a player's rebinds in
// vanilla's Controls menu carry over and the keys sit where vanilla puts them on any layout.
//
// A view raises KeyBinding.IsInputFocused to keep the tactical camera and hotkeys still, and while
// it is raised vanilla's own KeyBinding.IsPressed and IsJustReleased answer false. So the bind's
// keys are read here through vanilla's static KeyBinding.IsPressed(Key) and its siblings, which
// read the keyboard with no focus gate. A Key is a physical position, as everywhere in vanilla,
// and a label comes from KeyBinding.GetKeyName, which names the key on the player's layout.
//
// Vanilla also refuses a bind with no modifier while Shift, Ctrl or Alt is held, so that Shift+W
// can be a bind of its own. Flight wants keys held together, so here a bind with no modifier
// counts whatever else is held, and a bind with one needs it.
internal static class VanillaBinds
{
    internal static bool IsPressed(KeyBindPlayerSetting setting)
    {
        var bind = setting.Get();
        return Held(bind.BoundKey, bind.BoundKeyMod)
            || Held(bind.AlternativeKey, bind.AlternativeKeyMod)
            || bind.IsBoundToMouseButton && KeyBinding.IsPressed(bind.BoundMouseButton);
    }

    internal static bool WasPressed(KeyBindPlayerSetting setting)
    {
        var bind = setting.Get();
        return Pressed(bind.BoundKey, bind.BoundKeyMod)
            || Pressed(bind.AlternativeKey, bind.AlternativeKeyMod)
            || bind.IsBoundToMouseButton && KeyBinding.WasPressedThisFrame(bind.BoundMouseButton);
    }

    internal static bool WasReleased(KeyBindPlayerSetting setting)
    {
        var bind = setting.Get();
        return Released(bind.BoundKey, bind.BoundKeyMod)
            || Released(bind.AlternativeKey, bind.AlternativeKeyMod)
            || bind.IsBoundToMouseButton && KeyBinding.WasReleasedThisFrame(bind.BoundMouseButton);
    }

    // -1, 0 or 1 from a pair of binds, as vanilla's KeyBinding.UpdateAxis reads a pan axis.
    internal static float Axis(KeyBindPlayerSetting negative, KeyBindPlayerSetting positive)
        => (IsPressed(positive) ? 1f : 0f) - (IsPressed(negative) ? 1f : 0f);

    // The bind's keys as vanilla's Controls menu shows them, its alternative after a slash.
    internal static string Label(KeyBindPlayerSetting setting)
    {
        var bind = setting.Get();
        var primary = bind.IsBoundToMouseButton ? KeyBinding.GetMouseButtonName(bind.BoundMouseButton) : setting.GetKeyAndModAsString();
        if (bind.AlternativeKey == Key.None)
            return Upper(primary);
        var alternative = bind.GetAlternativeKeyAndModAsString();
        return string.IsNullOrEmpty(primary) ? Upper(alternative) : $"{Upper(primary)} / {Upper(alternative)}";
    }

    // Two binds that work as a pair, such as zoom in and out, labelled together.
    internal static string Label(KeyBindPlayerSetting first, KeyBindPlayerSetting second)
        => Columns(new[] { first, second });

    // The four pan binds labelled as one cluster.
    internal static string PanLabel()
        => Columns(new[] { KeyBindPlayerSetting.CamPanUp, KeyBindPlayerSetting.CamPanLeft, KeyBindPlayerSetting.CamPanDown, KeyBindPlayerSetting.CamPanRight });

    // A key no vanilla bind covers, named on the player's layout.
    internal static string Label(Key key) => Upper(KeyBinding.GetKeyName(key));

    private static string Columns(KeyBindPlayerSetting[] settings)
    {
        var primary = new Key[settings.Length];
        var alternative = new Key[settings.Length];
        for (var i = 0; i < settings.Length; i++)
        {
            var bind = settings[i].Get();
            primary[i] = bind.BoundKeyMod == Key.None ? bind.BoundKey : Key.None;
            alternative[i] = bind.AlternativeKeyMod == Key.None ? bind.AlternativeKey : Key.None;
        }
        // A cluster with a modifier, a mouse button or a gap is listed bind by bind.
        if (Array.IndexOf(primary, Key.None) >= 0)
        {
            var labels = new string[settings.Length];
            for (var i = 0; i < settings.Length; i++)
                labels[i] = Label(settings[i]);
            return string.Join(" / ", labels);
        }
        var text = Column(primary);
        return Array.IndexOf(alternative, Key.None) >= 0 ? text : $"{Column(alternative)} / {text}";
    }

    // Arrow keys read as ARROWS, a four-key cluster of single letters runs together (WASD), and
    // anything else is joined with slashes.
    private static string Column(Key[] keys)
    {
        var arrows = true;
        foreach (var key in keys)
            arrows &= key is Key.UpArrow or Key.DownArrow or Key.LeftArrow or Key.RightArrow;
        if (arrows)
            return "ARROWS";
        var names = new string[keys.Length];
        var single = keys.Length == 4;
        for (var i = 0; i < keys.Length; i++)
        {
            names[i] = Label(keys[i]);
            single &= names[i].Length == 1;
        }
        return string.Join(single ? "" : "/", names);
    }

    private static bool Held(Key key, Key mod)
        => key != Key.None && KeyBinding.IsPressed(key) && (mod == Key.None || KeyBinding.IsPressed(mod));

    private static bool Pressed(Key key, Key mod)
        => key != Key.None && KeyBinding.WasPressedThisFrame(key) && (mod == Key.None || KeyBinding.IsPressed(mod));

    private static bool Released(Key key, Key mod)
        => key != Key.None && KeyBinding.WasReleasedThisFrame(key) && (mod == Key.None || KeyBinding.IsPressed(mod));

    private static string Upper(string text) => string.IsNullOrEmpty(text) ? "?" : text.ToUpperInvariant();
}
