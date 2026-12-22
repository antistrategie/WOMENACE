using Il2CppInterop.Runtime;
using Il2CppMenace.Tools;
using Jiangyu.Game;
using Jiangyu.Sdk;
using UnityEngine;

namespace WOMENACE.Code;

// Read game DataTemplates. Shared by every system that looks a template up (skin grants, the form
// swap, gift discovery), so the array-backed GetAll/TryCast/IsAlive idiom and its gotchas live in
// one place rather than being recopied, slightly differently, by each.
public static class Templates
{
    // Whether a system's lookup on this scene's load may go ahead. The splash and title scenes
    // load before any mod's template edits are in, and a lookup there makes Jiangyu run its
    // whole template pass on the spot, ahead of the game's own loading bar. OnTemplatesApplied
    // follows on the title scene and does the same work. Every later scene is ready either way:
    // the event waits on every installed mod, and one that edits a type the game never loads
    // holds it back for the whole session.
    public static bool ReadyIn(string sceneName) => _applied || sceneName is not ("Splash" or "Title");

    private static bool _applied;

    internal static void MarkApplied() => _applied = true;

    // Resources reads packaged game assets. The live DataTemplate catalogue also
    // contains runtime mod clones and cannot establish base-game provenance.
    // JIANGYU-CONTRACT: GetBaseFolder (RVA 0x5029D0) maps BaseItemTemplate and its subclasses to Data/Items/,
    // covering weapons, armour and vehicles. Confirmed from native code and metadata.
    public static IEnumerable<T> Packaged<T>() where T : DataTemplate
    {
        var folder = DataTemplateLoader.GetBaseFolder(Il2CppType.Of<T>());
        foreach (var template in Resources.LoadAll<T>(folder))
            if (template != null && template.IsAlive())
                yield return template;
    }

    // Every live template of type T. GetAll is array-backed, so it is an IReadOnlyList: index it.
    // The Il2Cpp enumerator path does not advance (its boxed struct enumerator stays put), so never
    // foreach the raw collection. Dead (non-alive) templates are skipped.
    public static IEnumerable<T> All<T>() where T : DataTemplate
    {
        var all = DataTemplateLoader.GetAll<T>();
        var list = all?.TryCast<Il2CppSystem.Collections.Generic.IReadOnlyList<T>>();
        if (list == null)
            yield break;
        var count = all.Count;
        for (var i = 0; i < count; i++)
        {
            var t = list[i];
            if (t != null && t.IsAlive())
                yield return t;
        }
    }

    // The default-locale text of a template's localised line (Title / ShortName / Description),
    // or the fallback when it is empty or unreadable. Reading a dead Il2Cpp object's field can
    // throw, so this swallows and falls back. Shared by the transmog picker and gift catalogue,
    // which all pull a display name off a BaseLocalizedString the same way.
    public static string DefaultText(Il2CppMenace.Tools.BaseLocalizedString line, string fallback = "")
    {
        try
        {
            var text = line?.m_DefaultTranslation;
            if (!string.IsNullOrEmpty(text))
                return text;
        }
        catch { }
        return fallback;
    }

    // A template by id, or null if none matches. DataTemplateLoader.TryGet is the game's own id
    // map (one dictionary read, and it answers for Jiangyu clones too), so it is asked first. The
    // scan below stays as the fallback for anything the map does not hold, so this never resolves
    // less than a walk of the collection would.
    public static T ById<T>(string id, Action<string> onError = null) where T : DataTemplate
    {
        if (id == null)
            return null;
        try
        {
            if (DataTemplateLoader.TryGet<T>(id, out var direct) && direct.IsAlive())
                return direct;
            foreach (var t in All<T>())
                if (t.GetID() == id)
                    return t;
        }
        catch (Exception ex) { onError?.Invoke($"template resolve <{typeof(T).Name}> '{id}' failed: {ex.Message}"); }
        return null;
    }

    // Whether a template with this id exists, without asking the game loader. DataTemplateLoader.TryGet
    // writes a Debug.LogError for every miss, so a speculative probe (does a doll tag exist for this
    // weapon name?) must go through the registry scan alone or it litters Player.log per candidate.
    public static bool Exists<T>(string id) where T : DataTemplate
    {
        if (id == null)
            return false;
        try
        {
            foreach (var t in All<T>())
                if (t.GetID() == id)
                    return true;
        }
        catch { }
        return false;
    }

    // A template by id, memoised in the caller's cache. Cache a HIT ONLY: caching a miss would pin the
    // id as unresolvable for the whole session if the lookup ran before the template was registered, so
    // the thing that id gates (a skin/weapon unlock, an imprint boost) would then never resolve.
    public static T Resolve<T>(string id, Dictionary<string, T> cache, Action<string> onError = null) where T : DataTemplate
    {
        if (id == null)
            return null;
        if (cache.TryGetValue(id, out var cached))
            return cached;
        var found = ById<T>(id, onError);
        if (found != null)
            cache[id] = found;
        return found;
    }
}

// Tells Templates when every mod's template edits are in.
public sealed class TemplatesAppliedSystem : JiangyuSystem
{
    public override void OnTemplatesApplied() => Templates.MarkApplied();
}
