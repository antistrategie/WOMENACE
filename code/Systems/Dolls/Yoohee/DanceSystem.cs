using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.States;
using Il2CppMenace.Strategy;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.Skills;
using Il2CppMenace.Tactical.Skills.Effects;
using Jiangyu.Game.Audio;
using Jiangyu.Game.Ui.Components;
using Jiangyu.Sdk;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// Yoohee's dances in a mission. Her starting perk's skill opens a panel of the songs in her setlist, and
// the one picked is danced through the skill's own use, so its AP and everything that listens for a skill
// work as they do for any other. Every ally takes the dance's effect.
//
// - How strong a dance is and how long it lasts come from the player's best on its song. They are written
//   into the effect's template, so its description, the panel and the game all read the same numbers.
// - A dance for the allies' own turns ends with each ally's next turn end. One that guards them holds
//   until Yoohee's next turn, since the enemies' turns come between, and she ends it herself. Its own
//   lifetime is a round longer, for when she is not there to.
// - The song plays over the mission as she dances (DanceShow).
// - Selecting a unit starts its turn, and going back to it starts it again, so what is once a round is
//   kept by the round's number.
public sealed class DanceSystem : JiangyuSystem
{
    internal const string CharacterTag = "wmgfl_yoohee";
    private const string RehearsalId = "perk.yoohee_dance_rehearsal";
    private const string VoiceBank = "wmgfl_tactical_barks_yoohee_va";

    internal static DanceSystem Instance { get; private set; }

    private readonly SkillBarPanel _panel = new("wmgfl-dances");
    private DanceShow _show;
    // Her skill's own numbers, which it hands over before she can use it.
    private DanceLimits _limits;
    // Picked on the panel, for the use of the skill that follows at once.
    private RhythmSong _chosen;

    public override void OnInit()
    {
        Instance = this;
        _show = new DanceShow(Context);
        Context.Patches.Prefix("Il2CppMenace.States.TacticalState", "TrySelectSkill", OnTrySelectSkill);
        Context.Patches.Postfix("Il2CppMenace.States.TacticalState", "OnActiveActorChanged", _ => _panel.Close());
        Context.Patches.Prefix("Il2CppMenace.UI.Tactical.SkillBar", "OnBackKeyUp", OnBackKey);
        // The end of a mission.
        Context.Patches.Prefix("Il2CppMenace.States.TacticalState", "StopAmbientSoundAndMusic", _ => _show.End());
    }

    public override void OnSceneLoaded(int buildIndex, string sceneName)
    {
        _chosen = null;
        _panel.Forget();
        _show.Forget();
    }

    public override void OnUnload() => Instance = null;

    // ---- the setlist ---------------------------------------------------------

    internal DanceSetlist SetlistOf(BaseUnitLeader leader)
        => new(Context.State.Get<DanceState>(), RhythmScores.Player, buff => DanceBook.Knows(leader, buff), _limits);

    // Hers on the roster, or null.
    internal static BaseUnitLeader HiredLeader()
    {
        var hired = StrategyState.Get()?.Roster?.m_HiredLeaders;
        for (var i = 0; hired != null && i < hired.Count; i++)
            if (Affinity.CharacterTag(hired[i]) == CharacterTag)
                return hired[i];
        return null;
    }

    private DanceSetlist SetlistOf(Actor actor) => SetlistOf(actor?.TryCast<UnitActor>()?.GetLeader());

    // For what does not ask who knows a dance.
    private DanceSetlist Setlist => SetlistOf((BaseUnitLeader)null);

    private static int Round => TacticalManager.Get()?.GetRound() ?? 0;

    // ---- a mission -----------------------------------------------------------

    internal void StartMission() => Setlist.Start();

    internal DanceShow Show => _show;

    internal bool CanDance() => Setlist.CanDance(Round);

    internal bool CanRepeat() => Setlist.Repeatable(Round) != null;

    // Takes her skill's numbers, and writes what each of her dances gives into its effect.
    internal void Prepare(Actor actor, DanceLimits limits)
    {
        _limits = limits;
        foreach (var song in SetlistOf(actor).Songs)
            Write(song);
    }

    internal void DanceChosen(Actor actor)
    {
        var setlist = SetlistOf(actor);
        // Used without the panel, she takes the first song that is open.
        var song = _chosen ?? setlist.Songs.FirstOrDefault(setlist.IsOpen);
        _chosen = null;
        if (song == null || !Perform(actor, song))
            return;
        setlist.Dance(song, Round);
        Guard(setlist, song);
    }

    internal void RepeatLast(Actor actor)
    {
        var setlist = SetlistOf(actor);
        if (setlist.Repeatable(Round) is not { } song || !Perform(actor, song))
            return;
        setlist.Repeat(Round);
        Guard(setlist, song);
    }

    private static void Guard(DanceSetlist setlist, RhythmSong song)
    {
        var buff = RhythmSongs.BuffOf(song);
        if (DanceBook.Of(buff).Guards)
            setlist.Guard(buff, Round + RhythmScores.Player.Turns(song));
    }

    private bool Perform(Actor actor, RhythmSong song)
    {
        try
        {
            var buff = RhythmSongs.BuffOf(song);
            var entry = DanceBook.Of(buff);
            if (actor == null || Templates.ById<SkillTemplate>(entry.Effect) is not { } effect)
            {
                Context.Log.Warn($"dance: no {(actor == null ? "dancer" : entry.Effect)} for {song.Id}");
                return false;
            }
            Write(song);
            var allies = Allies(actor);
            foreach (var ally in allies)
            {
                // An ally still under the effect has its lifetime started again by the refused add.
                var renewed = SkillEffects.FindInstance(ally.GetSkills(), effect) != null;
                SkillEffects.TryAddEffect(ally, effect, renewed ? null : message => Context.Log.Warn($"dance: {message}"));
                if (buff == RhythmBuff.Suppression)
                    Calm(ally, Amount(song));
            }
            Say(actor, entry.Voice);
            _show.Start(actor, allies, song, effect, entry.Guards);
            Context.Log.Debug($"dance: {song.Id} gives {buff} {Amount(song)} for {RhythmScores.Player.Turns(song)} turn(s) to {allies.Count} allies");
            return true;
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"dance: {song.Id} failed: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    // Everyone on her side, herself among them.
    internal static List<Actor> Allies(Actor actor)
    {
        var allies = new List<Actor>();
        TacticalManager.Get()?.ForEachActor((Il2CppSystem.Action<Actor>)(Action<Actor>)(other =>
        {
            if (other != null && other.IsAlive() && (other.Pointer == actor.Pointer || other.IsAlliedWith(actor)))
                allies.Add(other);
        }));
        return allies;
    }

    // Takes a share of the suppression an ally is already under.
    private static void Calm(Actor ally, double percent)
    {
        var suppression = ally.GetSuppression();
        if (suppression > 0)
            ally.ChangeSuppressionAndUpdateAP((float)(-suppression * percent / 100));
    }

    // Ends the dances that guarded everyone until this turn of hers.
    internal void EndGuards(Actor actor)
    {
        try
        {
            if (actor == null)
                return;
            foreach (var buff in Setlist.TakeOver(Round))
                if (Templates.ById<SkillTemplate>(DanceBook.Of(buff).Effect) is { } effect)
                    foreach (var ally in Allies(actor))
                        SkillEffects.RemoveInstances(ally.GetSkills(), effect);
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"dance: ending a guard failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void Say(Actor actor, string line)
        => SpecialWeaponCarry.PlaySound(VoiceBank, line, actor.GetElement(0)?.transform, message => Context.Log.Warn($"dance: {message}"));

    // ---- what a dance gives --------------------------------------------------

    private static double Amount(RhythmSong song)
        => RhythmBuffs.Amount(RhythmSongs.BuffOf(song), Math.Max(1, RhythmScores.Player.Strength(song)));

    private void Write(RhythmSong song)
    {
        var buff = RhythmSongs.BuffOf(song);
        var entry = DanceBook.Of(buff);
        var amount = Amount(song);
        var turns = RhythmScores.Player.Turns(song);
        var handlers = Templates.ById<SkillTemplate>(entry.Effect)?.EventHandlers;
        var written = false;
        for (var i = 0; handlers != null && i < handlers.Count; i++)
        {
            if (handlers[i]?.TryCast<LifetimeLimit>() is { } limit)
                limit.Lifetime = entry.Guards ? turns + 1 : turns;
            else if (handlers[i]?.TryCast<GainActionPoints>() is { } points)
                (points.ActionPoints, written) = ((int)amount, true);
            else if (handlers[i]?.TryCast<ChangeProperty>()?.Properties is { Count: > 0 } properties)
            {
                var change = properties[0];
                if (buff == RhythmBuff.CriticalChance)
                    change.Amount = (int)amount;
                else
                    change.AmountMult = (float)(1 + (entry.Guards ? -amount : amount) / 100);
                properties[0] = change;
                written = true;
            }
        }
        if (!written)
            Context.Log.Warn($"dance: {entry.Effect} has nothing to write {buff} into");
    }

    // ---- the panel -----------------------------------------------------------

    // Clicks and hotkeys on a skill both come through here.
    private void OnTrySelectSkill(PatchInfo info)
    {
        try
        {
            // A number key picks a row of the open panel, not the bar's skill that shares it.
            if (_panel.TakeKey())
            {
                (info.Skip, info.Result) = (true, false);
                return;
            }
            var skill = (info.Args is { Count: > 0 } ? info.Args[0] as Il2CppObjectBase : null)?.TryCast<Skill>();
            // One she cannot use now is refused as vanilla refuses any other.
            if (skill?.GetTemplate()?.GetID() != RehearsalId || !skill.IsUsable() || !skill.IsAffordable())
                return;
            (info.Skip, info.Result) = (true, false);
            if (_panel.IsOpen)
            {
                _panel.Close();
                Sound.Click();
                return;
            }
            var actor = skill.GetActor();
            _panel.Open(Context, ButtonOf(skill), SetlistOf(actor).IsLastTime
                ? Locale.Text("WOMENACE::ui/dances_last", "DANCES, LAST SET")
                : Locale.Text("WOMENACE::ui/dances", "DANCES"), Rows(actor, skill));
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"dance: opening the panel failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // Esc closes the panel before it does anything else.
    private void OnBackKey(PatchInfo info)
    {
        if (!_panel.IsOpen)
            return;
        _panel.Close();
        (info.Skip, info.Result) = (true, true);
    }

    private static VisualElement ButtonOf(Skill skill)
    {
        var buttons = SkillBarPanel.Bar()?.m_SkillButtons;
        for (var i = 0; buttons != null && i < buttons.Count; i++)
            if (buttons[i]?.GetSkill()?.Pointer == skill.Pointer)
                return buttons[i];
        return null;
    }

    private IEnumerable<SkillBarPanel.Row> Rows(Actor actor, Skill skill)
    {
        var setlist = SetlistOf(actor);
        foreach (var song in setlist.Songs)
        {
            var buff = RhythmSongs.BuffOf(song);
            var (name, open, turns) = (RhythmSongList.BuffName(buff), setlist.IsOpen(song), RhythmScores.Player.Turns(song));
            var amount = RhythmSongList.AmountOf(buff, Math.Max(1, RhythmScores.Player.Strength(song)));
            var lasts = turns > 1 ? RhythmSongList.TurnsText(turns) : "";
            yield return new SkillBarPanel.Row(name, Templates.ById<SkillTemplate>(DanceBook.Of(buff).Effect)?.Icon, amount, Bad: false,
                Chosen: false, open, () => Use(actor, skill, song), () => new Tooltip("wm-dances", 240)
                    .Subheading(song.Title)
                    .Line()
                    .Paragraph(turns > 1 ? $"{name} {amount}, {lasts}" : $"{name} {amount}")
                    .Paragraph(StateOf(open, setlist.IsLastTime)),
                lasts);
        }
    }

    private static string StateOf(bool open, bool lastTime) => (open, lastTime) switch
    {
        (true, false) => Locale.Text("WOMENACE::ui/dance_open", "Each song can be danced once until the setlist starts over."),
        (true, true) => Locale.Text("WOMENACE::ui/dance_open_last", "Each song can be danced one last time this mission."),
        (false, false) => Locale.Text("WOMENACE::ui/dance_done", "Already danced. The setlist starts over once every song in it has been danced."),
        _ => Locale.Text("WOMENACE::ui/dance_done_last", "Already danced for the last time this mission."),
    };

    private void Use(Actor actor, Skill skill, RhythmSong song)
    {
        _panel.Close();
        _chosen = song;
        if (!skill.Use(actor.GetTile(), UsageParameter.Default))
        {
            _chosen = null;
            Sound.RightClick();
            return;
        }
        Sound.Click();
        SkillBarPanel.Bar()?.UpdateSkills();
    }
}
