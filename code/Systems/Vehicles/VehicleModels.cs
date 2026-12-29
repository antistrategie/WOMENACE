namespace WOMENACE.Code;

internal static class VehicleModels
{
    public const string Sinner = "player_vehicle.koleda_car";
    public const string Sinbreaker = "player_vehicle.voymastina_mech";
    public const string SinbreakerErwin = "player_vehicle.voymastina_mech_erwin";
    public const string SinbreakerConstruct = "construct.voymastina_mech";
    public const string SinbreakerErwinConstruct = "construct.voymastina_mech_erwin";
    // Springfield's summon, spawned by her Path of Protection perk.
    public const string Taryz = "player_springfield_taryz";
    public const string FalconerUav = "player_falconer_uav";
    public const string FalconerLoiterDrone = "player_falconer_loiter_drone";
    public const string FalconerSwarmDrone = "player_falconer_swarm_drone";
    public const string TitanSupport = "enemy.wmgfl_titan_support";
    public const string Oljefat = "enemy.wmgfl_oljefat";
    public const string MangiJeep = "player_vehicle.wmgfl_mangi_jeep";
    public const string MangiJeepEnemy = "enemy.wmgfl_mangi_jeep";
    // The same jeep, one for each Mangi squad that can arrive in it.
    public const string MangiJeepOperators = "enemy.wmgfl_mangi_jeep_operators";
    public const string MangiJeepCaptain = "enemy.wmgfl_mangi_jeep_captain";
    public const string MangiJeepSpotter = "enemy.wmgfl_mangi_jeep_spotter";
    public const string MangiHound = "enemy.wmgfl_mangi_hound";

    public static string AssetFor(string templateId) => templateId switch
    {
        Sinbreaker or SinbreakerConstruct => "voymastina_mech/default/main",
        SinbreakerErwin or SinbreakerErwinConstruct => "voymastina_mech/erwin/main",
        Sinner => "koleda_car/default/main",
        Taryz => "springfield/taryz/main",
        FalconerUav or FalconerLoiterDrone or FalconerSwarmDrone => "falconer/uav/main",
        TitanSupport => "titan/support/main",
        Oljefat => "oljefat/default/main",
        MangiJeep or MangiJeepEnemy or MangiJeepOperators or MangiJeepCaptain or MangiJeepSpotter
            => "mangi/jeep_gunner/main",
        MangiHound => "mangi/hound/main",
        _ => null,
    };
}
