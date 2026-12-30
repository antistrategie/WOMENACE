using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.Skills;
using Jiangyu.Sdk;
using UnityEngine;

namespace WOMENACE.Code;

// GFL2's own effects for her dances. The burst of her ultimate opens a dance, the light it leaves round
// her follows her for as long as she has what the dance gives, whether its song is still on or not, and
// every ally's tile gets one of GFL2's lit floors for a moment: the orange one for a dance that helps them
// attack, the lavender one for a dance that guards them.
internal sealed class DanceEffects
{
    private const string Folder = "yoohee/dance/";
    // GFL2 plays the burst once in a battle, over the whole of its field. Hers comes with every dance.
    private const float BurstScale = 0.5f;
    // Its rings lie in the ground at the smaller size without this.
    private const float BurstLift = 0.15f;
    private const float BurstSeconds = 5f;
    // GFL2's floors are made for one doll, and a tile here holds a squad.
    private const float FloorScale = 1.6f;
    private const float FloorSeconds = 3f;
    // How long the last particles of a looping effect take to go out.
    private const float FadeSeconds = 3f;
    private const float CheckSeconds = 0.25f;

    private readonly ModContext _context;
    private GameObject _aura;
    private Actor _dancer;
    private Transform _body;
    private SkillTemplate _effect;
    private float _nextCheck;
    // The floors still lit, and when each goes out.
    private readonly List<(GameObject Floor, float Until)> _floors = new();

    internal DanceEffects(ModContext context) => _context = context;

    internal bool Busy => _aura != null || _floors.Count > 0;

    // Effect is what the dance has left on her and on every ally.
    internal void Start(Actor dancer, IEnumerable<Actor> allies, SkillTemplate effect, bool guards)
    {
        EndAura();
        (_dancer, _body, _effect) = (dancer, dancer.GetElement(0)?.transform, effect);
        if (_body == null)
            return;
        var at = _body.position;
        if (Place("burst", at + Vector3.up * BurstLift, BurstScale) is { } burst)
            UnityEngine.Object.Destroy(burst, BurstSeconds);
        _aura = Place("aura", at, 1f);
        _nextCheck = Time.time + CheckSeconds;

        // Units riding in another stand on its tile.
        var lit = new HashSet<IntPtr>();
        foreach (var ally in allies)
            if (ally.Pointer != dancer.Pointer && ally.GetTile() is { } tile && lit.Add(tile.Pointer)
                && Place(guards ? "floor_guard" : "floor_attack", tile.GetPos(), FloorScale) is { } floor)
                _floors.Add((floor, Time.time + FloorSeconds));
    }

    // Once a frame while Busy.
    internal void Tick()
    {
        if (_aura != null)
        {
            if (_body == null || Lapsed())
                EndAura();
            else
                _aura.transform.position = _body.position;
        }
        for (var i = _floors.Count - 1; i >= 0; i--)
        {
            if (Time.time < _floors[i].Until)
                continue;
            PutOut(_floors[i].Floor);
            _floors.RemoveAt(i);
        }
    }

    // Whether she has lost what the dance gave her, which is looked at a few times a second.
    private bool Lapsed()
    {
        if (Time.time < _nextCheck)
            return false;
        _nextCheck = Time.time + CheckSeconds;
        return !_dancer.IsAlive() || SkillEffects.FindInstance(_dancer.GetSkills(), _effect) == null;
    }

    internal void EndAura()
    {
        PutOut(_aura);
        _aura = null;
    }

    // The scene took the effects with it.
    internal void Forget()
    {
        _aura = null;
        (_dancer, _body, _effect) = (null, null, null);
        _floors.Clear();
    }

    private GameObject Place(string name, Vector3 at, float scale)
    {
        var prefab = _context.Assets.Load<GameObject>(Folder + name);
        if (prefab == null)
        {
            _context.Log.Warn($"dance: effect {Folder}{name} is not in the mod bundles");
            return null;
        }
        var effect = UnityEngine.Object.Instantiate(prefab, at, Quaternion.identity);
        effect.transform.localScale *= scale;
        effect.SetActive(true);
        return effect;
    }

    private static void PutOut(GameObject effect)
    {
        if (effect == null)
            return;
        effect.GetComponent<ParticleSystem>()?.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        UnityEngine.Object.Destroy(effect, FadeSeconds);
    }
}
