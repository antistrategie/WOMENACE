---
name: enemy-authoring
description: End-to-end authoring of a new enemy unit for MENACE from a GFL2 boss, monster or humanoid rig: extraction, Unity bake, infantry squads, entity and skill KDL, runtime AoE shapes and AI weighting, sound, army lists and operation modifiers, and in-mission testing. Use when adding an enemy unit or debugging why an enemy's AI will not move, attack or use a skill.
---

# Enemy authoring

## What this covers

A new enemy unit is a cloned vanilla vehicle or infantry `EntityTemplate` with a mod-owned body, its own skills, and an entry in a faction's army lists or an operation modifier that brings it. The pieces:

1. **Model**: GFL2 rig and clips to a clean FBX, then a Unity bake to `unity/Assets/Prefabs/<enemy>/<variant>/main.prefab`.
2. **KDL**: `templates/enemies/<enemy>/` holds the animator, entity, skills, sound bank and army-list patch.
3. **Code**: `code/Systems/Enemies/<Enemy>/` holds what KDL cannot author, chiefly AoE shapes and AI rules.
4. **Testing**: a dev spawn verb plus the Unity player log.

## 1. Extract the rig

GFL2 bosses ship as real prefabs with an Animator, skinned renderers and their own clips, so the VoyExport host exports them directly (see the GFL2 extraction notes in `AGENTS.md`). Rigid parts such as hulls and weapons are single-influence skins, which the stock export collapses to no vertex groups. Export the renderer weights with `VoyExport --smrweights` (name-keyed per renderer, safe when one mesh is shared across prefabs with different bone orders) and rebuild the groups in Blender before writing the clean FBX: lod0 only, one take per clip.

GFL2 clips carry `PlayBattleSound(int)` animation events. `VoyExport --clipevents` lists them, and each id resolves through `AudioData.bytes` in the client's `Table/` directory to a `bank/cue` name. That gives the true sound for each clip. Sounds triggered by a skill timeline rather than a clip do not appear there and have to be matched by ear.

## 2. Bake

Write a per-enemy `Build<Enemy>.cs` under `unity/Assets/Authored/<enemy>/Editor/`, modelled on the existing Titan bake and calling `BuildTitan`'s internal helpers (scale measure, in-place clips, footsteps, muzzle anchoring, materials) rather than copying them. It must:

- Solve the import scale from bind-pose bounds to the GFL2 canon height times the 1.2 world factor (the Doll height policy).
- Build its own controller on the construct driver contract with a Generic avatar, `applyRootMotion` off, and every parameter the construct driver writes (`Speed`, `Movement_Initialized`, `Aiming`, `Hit`, `Vault`, `Overloaded`, `Rotation`, plus the attack triggers). The walker animator drives locomotion partly in code against the vanilla walker rig, so a non-vanilla rig cannot use it.
- Strip planar travel from the top skeleton bone only, so MENACE owns the tile move.
- Under `DeathBehaviour DeathAnimations`, `ElementAnimator.OnDeath` only fires the `OnDeath` trigger. Declare it and add an any-state transition into the death state, or the unit freezes in its last pose when killed.
- Map attacks to native triggers: `AnimationType` `ShootSingle` sets `Shoot_Single`, `SpecialAttack1` sets `Special_Attack_1`, `SpecialAttack2` sets `Special_Attack_2`.
- Stamp `OnAnimationEvent` with int 4 (`MovementStep`) on each foot plant of the walk clip, or the unit's `SoundOnMovementStep` never plays.
- Add the named transforms skills resolve: `muzzle` (and `muzzle2`, `muzzle3`) at the barrel tip facing +Z, and `damage` for self-centred skills with `MuzzleType Damage`. A missing `damage` child logs "Required muzzle 'damage'" and the skill applies nothing. A thrown attack on a non-humanoid rig launches from a `muzzle2` on the throwing hand (`MuzzleType Muzzle2`), since vanilla's `HandL` expects a humanoid hand.
- Log the muzzle or hand through each attack clip and set the skill's `DelayAfterAnimationTrigger` to the moment it is aimed or released.
- Add a solid `BoxCollider` named `ColliderDestroyProps` under the root, sized to the body, for vehicle prop crushing.

Body loading goes through `VehicleModels.AssetFor`, so the entity carries no eager bundle reference.

## 3. Entity KDL

Clone the closest vanilla enemy. For a vehicle, clone its `ModularVehicleTemplate` with `clear "Slots"`, clear `Items`, `Loot` and `AttachedPrefabs`, and remove the extra `Prefabs` skins so the swapped body always wins. The loader logs a swallowed `VisuallyMountWeapons` exception for a weaponless modular vehicle, which is expected.

Stats live in `Properties`: `HitpointsPerElement`, `Armor`, `ArmorSide`, `ArmorBack`, `ArmorDurabilityPerElement` (the armour's own pool that `DamageToArmorDurability` wears down), `Accuracy`, `Vision`. `ArmyPointCost` sits on the entity itself. Vanilla enemy walkers run 150 to 250 HP, 100 to 140 armour and 250 to 400 durability. A boss sits a step above that.

### Infantry squads

A humanoid enemy is an infantry squad on vanilla's own soldier rig, not a baked unit.

- **Body**: rig the model as a Doll is, bake it with `Jiangyu.Mod.BakeHumanoid` to `unity/Assets/Prefabs/<enemy>/<variant>/main.prefab`, and put it on a cloned `ArmorTemplate` in `MaleModels`. Null `ModelSecondary` if the source armour adds a backpack. A leader with a body of their own sits in `SquadLeaderModelFixed` with `SquadLeaderMode` `Fixed`.
- **Controller**: set the unit's `OverrideAnimatorController` to the game's own soldier controller from a system. The compile empties every clip with an animation event in a prefab's copy of it, and the body then sinks and jitters.
- **Size**: pin `Scale` to `(1, 1)`, and set `ChanceForFemaleElements` 0 when there is only one set of models.
- **Weapons**: a cloned vanilla weapon with the numbers it needs. Do not clone a Doll's weapon, whose tags make it hers to the affinity and calibration systems. Name the model in `WeaponModels`. Tag the clone `jy_no_sell` and set `BlackMarketMaxQuantity` 0.
- **Loot**: list items the player can use, not the enemy's clones.

## 4. Skills

Clone a vanilla skill whose handler chain already does the job, then retune. Skill handlers are separate objects, readable offline: inspect the skill as JSON for the handler `pathId`, then `jiangyu templates inspect --collection resources.assets --path-id <id>`. The Attack handler carries `Damage`, `ArmorPenetration`, `DamageToArmorDurability`, `Suppression`, `ElementsHit`, `ElementsHitPercentage` (a fixed count or a share of the squad), `AccuracyBonus` and `AccuracyDropoff`. A gun skill's Attack handler has `Damage` 0 because weapon damage comes from its weapon item, so a weaponless clone deals only what KDL sets on the handler.

- Grenade and AoE clones roll to hit and can scatter. `IsAlwaysHitting`, `CanHitAnotherTile #false`, `ScatterChance 0` and `AoEChanceToHitCenter 100` make a blast land where aimed.
- `IsLimitedUses` with `Uses N` refills every turn on an entity-granted skill. Item-granted uses last the mission, so a limited skill rides a cloned vehicle accessory in `Items` (`SkillsGranted`). A cloned item keeps its source's shop and reward settings, so give it its own `Title` and set `Rarity 0`, `TradeValue 0` and `BlackMarketMaxQuantity 0` as vanilla's enemy-only gear does, or it turns up in the black market and rewards disguised as the vanilla item.
- A turn cooldown is a hidden marker effect with a `LifetimeLimit` handler (`OnRoundStart`), planted through the tag-plus-`ApplySkillToSelf` charge pattern, and gated on the skill with `LimitUsability`.
- AP cost sets attacks per turn against the unit's 100 AP. Movement costs 16 AP a tile for a medium walker, so 60 AP attacks leave room for one attack plus a two-tile walk.
- A burst skill's `OnAfterSkillUse` fires after the first repetition, so an AI turn ends mid-burst and the remaining rounds play during the next unit's turn. `DelayAfterSkillUse` long enough to cover the burst holds the turn.

## 5. What KDL cannot author

`CustomAoEShape` is Odin-serialised, so a system assigns it in `OnTemplatesApplied` and `OnSceneLoaded`. A clone of a vanilla skill whose own footprint and AI already fit, such as a flamethrower cone (`ConeAngle`) or a thrown grenade, keeps both and needs no system. An AI config can be given in KDL with `set "AIConfig" type="<class>"`.

- **AoE shapes**: an `ICustomAoEShape` injected with `[JiangyuType(Interfaces=...)]`, `GetAoERadius` returning 0. During AI tile scoring the origin tile can be empty, so resolve the attacker from `TacticalManager.GetActiveActor()` when the origin holds no entity, or the shape counts no hostiles from any tile the unit has not reached.
- **AI configs from code**: assign a fresh `Il2CppMenace.Tactical.AI.Behaviors.Data.InflictDamage` (base `Il2CppMenace.Tactical.AI.Data.SkillBehavior`) with `ScoreMult` and `InfluencesPositioning`, leaving the vanilla skill's own config untouched.

## 6. How the AI decides

The AI scores every move plus attack it can afford this turn and takes the best. It never plans a walk this turn to attack next turn.

- It positions only from skills whose `AIConfig` has `InfluencesPositioning`, and it reads the skill's targeting range, not its blast radius. A self-centred pulse with range 0 never pulls a unit in. Make such a skill targeted (`IsTargeted`, `TargetsAllowed Attack`, a real range) and let the shape recentre the blast on the user.
- A melee-range skill out of reach this turn contributes nothing. Pair it with a ranged skill whose range brings the unit within one turn's walk of it.
- The entity's `AIRole` weighs the rest. `ThreatFromOpponents` must stay on for a ranged unit, since it is how the AI finds tiles to attack from. Melee bosses can turn it off. `SafetyScale`, `IsAllowedToEvadeEnemies` and `CoverAgainstOpponents` govern kiting and cover.

- An opponent is known in the round it is seen and in the next one. A unit that knows of none is moved only by the mission's zones: advance orders count only then, capture and hold orders always. `ZoneImportanceWeight` scales both. In a mission without zones it stands still.
- `RoleData` is shared by every unit of a template, so a rule for one unit weighs that unit's own scores instead.

### Steering it from code

A system can change what vanilla's AI picks without replacing it:

- **Where to stand**: a postfix on `Agent.PostProcessTileScores` adds to `UtilityScore` of the tiles wanted, by more than the highest score on the map. A tile left out of it can still win on vanilla's score, however far off it is.
- **What to do**: a postfix on a behaviour's `OnEvaluate` with one parameter changes `info.Result`. The game caps it at 21,474, and never picks a behaviour that scores under about half of its best.
- **Who goes first**: a postfix on `Agent.GetScoreMultForPickingThisAgent`.
- Units plan several times a turn, and several at once on worker threads. State kept between calls goes in concurrent collections, and no Unity object is touched.
- Move heads for `UltimateTile` but stops at `Tile` when the action points run out, so a rule that wants cover has to look at the stop.
- Hook a method that runs once per unit or behaviour. A hook on one the AI calls for every tile and target, such as `Skill.IsUsable`, slows every enemy turn.

## 7. Sound

Unpack the boss's CriWare `.acb` with `vgmstream-cli` (names collide, so index the output), and the large-mech foley from the common foley bank. Clone `weapons_soundbank` into the enemy's bank under `templates/enemies/<enemy>/sound.kdl`. A burst skill plays its sound once through `SoundsOnAttackPerElement` with `IsSoundOnAttackPerElementPlayingAfterAnimationDelay`, and a self-centred skill's impact goes there too so it lands on the delay rather than at the animation start. Null `SoundOnMovementStepOverrides2` so the walker's surface sounds do not replace the unit's footstep.

## 8. Army lists

A faction's `ArmyTemplate` lists (`army.<faction>_list_*`) hold `PossibleUnits` entries of `Template`, `Weight`, `WeightMultAfterPick` and `MaxConcurrentPctOfArmyPoints`, each list gated by `ReqCampaignProgress`. A mission fills its army-point budget by weighted picks. Append the enemy with a `patch "ArmyTemplate"` block. Bosses use a low weight, a small repeat multiplier and a budget cap so they always arrive with escorts. `WeightMultAfterPick 0` limits a unit to one per army. Each starting list has a `_reinforcements` twin with the same units, which supplies the enemies that arrive mid-mission. A unit appears there only if it is appended to that list as well.

A fixed weight dilutes when another mod adds units to the same list. `ArmyShareSystem` holds an entry at a target share of picks instead: list the army, the unit and the fraction in its `Shares` table, and it solves the weight from the other entries in a prefix on `Army.CreateArmy`, after every template mod has finished. The KDL weight only applies until then.

### Hired by an operation modifier

A cloned `EnemyActivityTemplate` with `AddAuxiliaryUnitsToMissionsEffect` brings units to an operation in place of a list entry, gated by `ReqCampaignProgress`. The game adds them for free and scatters them over the map. The contract system charges the host's starting army for them and places them together, for modifiers whose id starts with its prefix.

## 9. Testing

A dev spawn verb (`code/Dev/<Enemy>.Dev.cs`) spawns the unit near the squad on the mission's enemy side, or on the player side to fire its skills by hand. The Unity player log at `<Proton prefix>/AppData/LocalLow/Overhype Studios/Menace/Player.log` records every `OnTurnStart`, `OnMovementFinished`, `OnSkillUse` and `OnDeath` per actor, which is the trace for what the AI actually did each turn. `Contracts.Add` and `Contracts.Activate` start an operation with a modifier, and `AiTimers.Report` gives the time the enemy's planning took and the share of the mod's own rules in it. The bridge `aiscore` command reports skill scores only during the AI's own turn and reads 0 otherwise.
