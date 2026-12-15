using Il2CppMenace.Tactical.Skills;
using Jiangyu.Sdk;

namespace WOMENACE.Code;

// Throws Taryz from Path of Protection's deploy skill in place of the Falcon skybot it inherits
// (SummonLaunch).
public sealed class TaryzLaunchSystem : JiangyuSystem
{
    private static TaryzLaunchSystem _instance;

    public override void OnInit() => _instance = this;

    internal static void Ensure(SkillTemplate deploy)
    {
        if (_instance != null)
            SummonLaunch.Apply(deploy, VehicleModels.Taryz, _instance.Context);
    }
}
