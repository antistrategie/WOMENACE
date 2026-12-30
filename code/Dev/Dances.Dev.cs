using Jiangyu.Sdk;

namespace WOMENACE.Code;

// Dev verbs for Yoohee's dances, over the dev-loader bridge. Sortie.Use with perk.yoohee_dance_rehearsal
// dances the first song that is open, without the panel.
//
//   {"verb":"Dances.State"}                                         the setlist and how far through it she is
//   {"verb":"Dances.Toggle","args":["one_hit_kill"],"mutate":true}  puts a song in the setlist or takes it out
//   {"verb":"Dances.Clear","args":["one_hit_kill",93,true],"mutate":true}
//       clears a song in this campaign and keeps the score as the player's best, with a full combo or without
//   {"verb":"Dances.Show","args":["one_hit_kill"],"mutate":true}    the effects, the song and its card, without the dance.
//       The light round her goes out at once unless she has what the dance gives.
//   {"verb":"Dances.Skip","mutate":true}                            skips the song that is on
//   {"verb":"Dances.AlwaysSkip","args":[true],"mutate":true}        the setting on its card
[DevVerb]
public static class Dances
{
    public static object State()
    {
        if (DanceSystem.Instance is not { } system)
            return new { error = "no dance system" };
        var setlist = system.SetlistOf(DanceSystem.HiredLeader());
        var state = system.Context.State.Get<DanceState>();
        return new
        {
            songs = setlist.Songs.Select(song => $"{song.Id} {RhythmSongs.BuffOf(song)} strength {RhythmScores.Player.DanceStrength(song)}, "
                + $"{RhythmScores.Player.Turns(song)} turn(s), {(setlist.IsOpen(song) ? "open" : "danced")}").ToArray(),
            cleared = state.Cleared.ToArray(),
            chosen = state.Setlist.ToArray(),
            last = state.Last,
            lastRound = state.LastRound,
            restsFrom = state.RestsFrom,
            timesThrough = state.TimesThrough,
            repeated = state.Repeated,
            guards = state.Guards.Select(guard => $"{guard.Key} until round {guard.Value}").ToArray(),
        };
    }

    [MutatingVerb]
    public static object Toggle(string song)
    {
        if (DanceSystem.Instance is not { } system)
            return new { error = "no dance system" };
        if (RhythmSongs.Find(song) is not { } found)
            return new { error = $"no song '{song}'" };
        var setlist = system.SetlistOf(DanceSystem.HiredLeader());
        var refusal = setlist.Refusal(found);
        setlist.Toggle(found);
        return new { refusal = refusal.ToString(), songs = setlist.Songs.Select(kept => kept.Id).ToArray() };
    }

    [MutatingVerb]
    public static object Clear(string song, double score, bool fullCombo = false)
    {
        if (DanceSystem.Instance is not { } system)
            return new { error = "no dance system" };
        if (RhythmSongs.Find(song) is not { } found)
            return new { error = $"no song '{song}'" };
        system.SetlistOf(DanceSystem.HiredLeader()).Clear(found);
        RhythmScores.Player.Add(found, new RhythmBest(score, fullCombo));
        return new { best = RhythmScores.Player.Of(found)?.ToString(), strength = RhythmScores.Player.Strength(found) };
    }

    [MutatingVerb]
    public static object Show(string song)
    {
        if (DanceSystem.Instance is not { } system)
            return new { error = "no dance system" };
        if (RhythmSongs.Find(song) is not { } found)
            return new { error = $"no song '{song}'" };
        if (Il2CppMenace.Tactical.TacticalManager.Get()?.GetActiveActor() is not { } actor)
            return new { error = "no active unit" };
        var entry = DanceBook.Of(RhythmSongs.BuffOf(found));
        system.Show.Start(actor, DanceSystem.Allies(actor), found, Templates.ById<Il2CppMenace.Tactical.Skills.SkillTemplate>(entry.Effect), entry.Guards);
        return Song();
    }

    [MutatingVerb]
    public static object Skip()
    {
        DanceSystem.Instance?.Show.End();
        return Song();
    }

    [MutatingVerb]
    public static object AlwaysSkip(bool on)
    {
        PlayerSettingsSystem.DanceMusicSkipped = on;
        return new { on = PlayerSettingsSystem.DanceMusicSkipped };
    }

    public static object Song()
    {
        var music = Il2CppMenace.Audio.AudioManager.Get()?.m_CurrentMusicInstance;
        return new
        {
            song = DanceSystem.Instance?.Show.Song?.Id,
            seconds = DanceSystem.Instance?.Show.Seconds,
            missionMusicPaused = music?.Paused,
            missionMusicVolume = music?.Volume,
        };
    }
}
