using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.UI.Strategy;
using Jiangyu.Sdk;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// An O.C.I. module under a basic one is drawn with a slot for its own upgrade beside it. Every
// vanilla module has one, and the slot comes with the layout, so a module without an upgrade shows
// the layout's sample. It is hidden and not taken out, which keeps the rows in line.
public sealed class LoneUpgradeSystem : JiangyuSystem
{
    public override void OnInit()
        => Context.Patches.Postfix("Il2CppMenace.UI.Strategy.ShipUpgradeTechTreeUpgrades", "Init", OnRowInit);

    private void OnRowInit(PatchInfo info)
    {
        try
        {
            var row = (info.Instance as Il2CppObjectBase)?.TryCast<ShipUpgradeTechTreeUpgrades>();
            if (row?.m_ChildUpgradeSlot == null || row.m_ChildUpgradeSlots == null)
                return;
            row.m_ChildUpgradeSlot.style.visibility = row.m_ChildUpgradeSlots.Count == 0
                ? Visibility.Hidden
                : StyleKeyword.Null;
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"lone upgrade: hiding the empty slot failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}
