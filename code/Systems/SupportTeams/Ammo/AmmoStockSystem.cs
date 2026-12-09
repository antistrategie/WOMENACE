using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.Items;
using Il2CppMenace.Strategy;
using Jiangyu.Sdk;

namespace WOMENACE.Code;

// Makes the boxes in a team's Load Out read as in use. They stay in stock and sit in no
// container, so to vanilla they would look free. The guards are those of OTs-14's bay
// (Ots14BayStockSystem), kept apart so neither feature's rules can change the other's:
//
// - The black market's sell list drops loaded boxes, at open and on every draw.
// - OwnedItems.GetUsers names the team as the user of each loaded box, so the list's used counts
//   and used-by labels agree with the Load Out.
// - OwnedItems.GetUnusedInstance never hands out a loaded box: it gives a free copy instead, or
//   null when every copy is loaded.
public sealed class AmmoStockSystem : JiangyuSystem
{
    public override void OnInit()
    {
        AmmoLoadout.Context = Context;
        Context.Patches.Postfix("Il2CppMenace.UI.Strategy.BlackMarketUIScreen", "OnOpened", OnMarketOpened);
        Context.Patches.Prefix("Il2CppMenace.UI.Strategy.BlackMarketUIScreen", "UpdateItemSlots", OnMarketItemSlots);
        Context.Patches.Postfix("Il2CppMenace.Strategy.OwnedItems", "GetUsers", OnGetUsers);
        Context.Patches.Postfix("Il2CppMenace.Strategy.OwnedItems", "GetUnusedInstance", OnGetUnusedInstance);
        Context.Patches.Postfix("Il2CppMenace.Strategy.OwnedItems", "GetUnusedDefaultItemInstance", OnGetUnusedInstance);
    }

    private void OnMarketOpened(PatchInfo info)
    {
        try
        {
            foreach (var team in SupportTeams.All)
                if (team.HasAmmoLoadout)
                    AmmoLoadout.Prune(Context, team);
            var screen = (info.Instance as Il2CppObjectBase)?.TryCast<Il2CppMenace.UI.Strategy.BlackMarketUIScreen>();
            Strip(screen?.m_SellItems, "sell list at open");
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"load out market open failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void OnMarketItemSlots(PatchInfo info)
    {
        try
        {
            if (info.Args == null || info.Args.Count < 1)
                return;
            Strip((info.Args[0] as Il2CppObjectBase)?.TryCast<Il2CppSystem.Collections.Generic.List<BaseItem>>(), "view draw");
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"load out market draw filter failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void Strip(Il2CppSystem.Collections.Generic.List<BaseItem> list, string where)
    {
        if (list == null)
            return;
        var removed = 0;
        for (var i = list.Count - 1; i >= 0; i--)
        {
            if (AmmoLoadout.SlottedBy(list[i]?.GetGuid()) == null)
                continue;
            list.RemoveAt(i);
            removed++;
        }
        if (removed > 0)
            Context.Log.Debug($"load out: kept {removed} loaded box(es) off the black market ({where})");
    }

    private void OnGetUsers(PatchInfo info)
    {
        try
        {
            var users = (info.Result as Il2CppObjectBase)?.TryCast<Il2CppSystem.Collections.Generic.List<BaseUnitLeader>>();
            if (users == null || info.Args == null || info.Args.Count < 1)
                return;
            var items = (info.Args[0] as Il2CppObjectBase)?.TryCast<Il2CppSystem.Collections.Generic.List<Item>>();
            for (var i = 0; items != null && i < items.Count; i++)
            {
                var team = AmmoLoadout.SlottedBy(items[i]?.GetGuid());
                var leader = team == null ? null : LeaderOf(team);
                if (leader != null)
                    users.Add(leader);
            }
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"load out users report failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void OnGetUnusedInstance(PatchInfo info)
    {
        try
        {
            var result = (info.Result as Il2CppObjectBase)?.TryCast<Item>();
            var team = AmmoLoadout.SlottedBy(result?.GetGuid());
            if (team == null)
                return;
            info.Result = AmmoLoadout.FreeCopy(result.GetTemplate(), AmmoLoadout.Loadout(Context, team));
            Context.Log.Debug($"load out: unused-instance lookup redirected off a loaded '{result.GetID()}'");
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"load out unused-instance guard failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static BaseUnitLeader LeaderOf(SupportTeams.Team team)
    {
        try
        {
            var leaders = Il2CppMenace.States.StrategyState.Get()?.Roster?.m_HiredLeaders;
            for (var i = 0; leaders != null && i < leaders.Count; i++)
                if (SupportTeams.Of(leaders[i]) == team)
                    return leaders[i];
        }
        catch
        {
            // no strategy roster in this scene
        }
        return null;
    }
}
