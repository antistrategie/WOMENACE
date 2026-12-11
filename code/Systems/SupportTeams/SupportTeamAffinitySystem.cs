using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.Strategy;
using Il2CppMenace.Tactical;
using Jiangyu.Game;
using Jiangyu.Game.Ui;
using Jiangyu.Sdk;

namespace WOMENACE.Code;

// The bonus a support team earns from its affinity, the same for every team: +1 maximum action
// point and +1 accuracy a level. The accuracy counts for whatever it fires, since a team has one
// weapon and no class to match, and it climbs more slowly than a Doll's proficiency, which gives
// +2 a level up to level 5. The affinity itself is kept under the team's own tag
// (Affinity.AffinityKeyFor), so gifts and the Fairy Lodge raise it as they do a Doll's.
public static class SupportTeamAffinity
{
    public static int ActionPointsForLevel(int level) => level <= 0 ? 0 : level;

    public static int AccuracyForLevel(int level) => level <= 0 ? 0 : level;

    public static int LevelFor(ModContext context, SupportTeams.Team team)
        => team == null ? 0 : Affinity.LevelFor(context, Affinity.KeyForTag(team.Tag));
}

// The action points land where a leader's attributes become its properties
// (UnitLeaderAttributes.UpdateProperties), which assigns them afresh on every call, so the add
// never stacks, and the stat panels and the mission read the same number. The accuracy rides on
// WeaponProficiencySystem, which adds it to each attack and to the Accuracy rows.
public sealed class SupportTeamAffinitySystem : JiangyuSystem
{
    public override void OnInit()
    {
        Context.Patches.Postfix("Il2CppMenace.Strategy.UnitLeaderAttributes", "UpdateProperties", OnUpdateProperties);
        AffinityTooltip.Register("support_team", Rewards);
    }

    private void OnUpdateProperties(PatchInfo info)
    {
        try
        {
            var attributes = (info.Instance as Il2CppObjectBase)?.TryCast<UnitLeaderAttributes>();
            var team = SupportTeams.Of(attributes?.LeaderTemplate);
            if (team == null)
                return;
            var props = (info.Args is { Count: > 0 } ? info.Args[0] as Il2CppObjectBase : null)?.TryCast<EntityProperties>();
            if (props == null)
                return;
            props.ActionPoints += SupportTeamAffinity.ActionPointsForLevel(SupportTeamAffinity.LevelFor(Context, team));
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"support team affinity: action points failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // A team's rows in the affinity levels: what each level adds.
    private static IEnumerable<AffinityTooltip.Reward> Rewards(AffinityTooltip.Info info)
    {
        if (SupportTeams.OfTag(info.CharacterTag) == null)
            yield break;
        for (var lvl = 1; lvl <= Affinity.MaxLevel; lvl++)
        {
            var ap = SupportTeamAffinity.ActionPointsForLevel(lvl) - SupportTeamAffinity.ActionPointsForLevel(lvl - 1);
            if (ap > 0)
                yield return new AffinityTooltip.Reward(lvl,
                    Locale.Format("WOMENACE::ui/affinity/team_action_points", "+{0} max AP", ap),
                    AffinityTooltip.RewardKind.Other);
            var accuracy = SupportTeamAffinity.AccuracyForLevel(lvl) - SupportTeamAffinity.AccuracyForLevel(lvl - 1);
            if (accuracy > 0)
                yield return new AffinityTooltip.Reward(lvl,
                    Locale.Format("WOMENACE::ui/affinity/team_accuracy", "+{0} accuracy", accuracy),
                    AffinityTooltip.RewardKind.Proficiency);
        }
    }
}
