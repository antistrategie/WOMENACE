# WOMENACE

WOMENACE is a Girls' Frontline overhaul mod for MENACE, built with [Jiangyu](https://github.com/antistrategie/jiangyu). It adds Dolls as squad leaders and pilots with custom models, voices, perk trees, weapons, outfits, alternate forms, affinity progression, weapon proficiency and calibration, SSR imprint mechanics, elemental Phase damage, Fairy O.C.I. modules, and other Doll-specific systems.

Most content is authored as KDL in `templates/`. Runtime behaviour that templates cannot express lives in the C# mod under `code/`. Models and other bundled visuals are authored in the Unity project under `unity/`.

## Start here

Read Jiangyu's own [AGENTS.md](https://github.com/antistrategie/jiangyu/blob/main/AGENTS.md) for SDK concepts, KDL grammar, asset bundles, loader hooks, and current CLI behaviour. Do not duplicate those contracts here.

Use the pipeline skill that matches the work:

- [`.agents/skills/character-authoring/SKILL.md`](.agents/skills/character-authoring/SKILL.md) for a Doll's KDL spine.
- [`.agents/skills/pmx-to-menace/SKILL.md`](.agents/skills/pmx-to-menace/SKILL.md) for PMX to humanoid prefab conversion.
- [`.agents/skills/doll-shading/SKILL.md`](.agents/skills/doll-shading/SKILL.md) for GFL-style materials, face SDFs, hair UVs, and outlines.
- [`.agents/skills/voice-pipeline/SKILL.md`](.agents/skills/voice-pipeline/SKILL.md) for voice audio, subtitles, SoundBanks, and conversations.
- [`.agents/skills/weapon-pipeline/SKILL.md`](.agents/skills/weapon-pipeline/SKILL.md) for weapon models, audio, templates, and skills.
- [`.agents/skills/enemy-authoring/SKILL.md`](.agents/skills/enemy-authoring/SKILL.md) for enemy units: GFL2 rig to prefab, entity and skill KDL, AoE shapes, AI weighting, sound, and army lists.
- [`.agents/skills/diorama-pipeline/SKILL.md`](.agents/skills/diorama-pipeline/SKILL.md) for the strategy diorama's rooms, effects, props, doll poses and holograms, from the GFL2 scene export to the baked prefabs.
- [`.agents/skills/support-team-pipeline/SKILL.md`](.agents/skills/support-team-pipeline/SKILL.md) for Armed Echelons (support teams): GFL2 client extraction, per-state animation bake, Unity prefab, sprites, KDL, and the `SupportTeams` registry.

[`docs/ONBOARDING.md`](docs/ONBOARDING.md) is the longer human-oriented introduction.

## Repository map

- `templates/dolls/<name>/` contains each Doll's leader, entity, armour, perk tree, weapon, calibration ranks, voice, and any Doll-specific KDL.
- `templates/perks/` contains perks shared by several Dolls, one file per perk. `templates/enemies/<enemy>/` holds each added enemy unit with its skills, sound bank, and army-list placement. `templates/support_teams/<team>/` holds each Armed Echelon's speaker, leader, squad, weapon, ammunition and unlock event. `templates/fairies/`, `templates/gifts/`, `templates/vehicles/`, `templates/procurement/` and `templates/workshop/` hold those features' content. `templates/common/` has the marker tags other features read, `templates/campaign/` the starting leaders, dossier unlocks and starting items, `templates/elements/` the Phase effects, `templates/equipment/` the remolding patterns, `templates/weapons/` the weapon sound banks and the Dolls' weapon filter, `templates/strategy/` the strategy layer's music and table sound banks, and `templates/text/` the patches that only change vanilla's text (loading quotes, keyword tooltips, and squaddies named as dummies). Nothing sits at the root of `templates/`.
- `code/Systems/` contains runtime systems grouped by feature. `code/Perks/` contains custom perk behaviour. `code/Dev/` contains development-only verbs excluded from release builds.
- `assets/` contains added sprites, textures, and audio. Logical asset names preserve the path below the asset-type directory.
- `unity/Assets/Authored/` contains source assets. `unity/Assets/Prefabs/` contains bundle-ready prefabs. `unity/Assets/Shaders/` contains the mod's `Womenace/` shaders. `unity/Assets/Editor/` holds the mod's own batch-mode tools (asset checks, clip extraction, prefab splitting) next to the Jiangyu-managed scripts.
- `scripts/` contains the Blender, asset-preparation, shading, voice, and weapon pipelines. Local pipeline configuration under `scripts/.config/` is gitignored.
- `compiled/`, `.jiangyu/`, and exported game data are generated or local working state and are not source.

## Runtime system routing

Use the implementation and its adjacent comments as the authority for current behaviour. The main cross-cutting systems are:

- `Systems/Affinity/` and `Systems/Gifts/` for affinity, gift drops, rewards, and unlock presentation.
- `Systems/Calibration/` for six-rank Doll weapon progression, affinity-earned components, workshop duplicates, and calibration UI.
- `Systems/Proficiency/` for affinity-scaled accuracy with a Doll's trained weapon class.
- `Systems/Transmog/` for outfits and the shared outfit and weapon skin picker. `Systems/Dolls/FormSwapSystem.cs` handles infantry, pilot, or mech form changes.
- `Systems/Procurement/` for reward pools, pity, limited claims, and permanent Curios unlocks.
- `Systems/Ssr/` and `Systems/Elements/` for imprint bonuses, elemental build-up, Phase effects, and HUD gauges. A kit that makes a victim take more damage from an element registers the multiplier with `ElementsSystem.RegisterVictimDamageMult`, which both the hit path and the hover preview read.
- `Systems/Dolls/` for bespoke per-Doll kits, one folder per Doll, plus the form-swap system they share. `DummyLinkNameSystem` names the squaddies in a Doll's squad by her GFL2 body model (`BodyModels`) and a serial.
- `Systems/Fairies/` for Fairy Lodge unlocks and off-map abilities.
- `Systems/SupportTeams/` for GFL2's Armed Echelons, roster leaders whose one element is the whole crew. `SupportTeams` is the registry and identity check. A team's speaker carries no `wmgfl` token, so the Doll systems skip it. A team keeps affinity under its own tag through `Affinity.AffinityKeyFor`, and its levels add max AP and accuracy (`SupportTeamAffinitySystem`). Each team has its own perk tree and starting perk, and `SupportTeamPerks.cs` holds their handlers and points the shared Crew Drill at the teams' own weapons. `Affinity.KeyFor` stays the Dolls' alone, because the Doll systems read a non-zero `KeyFor` as a Doll. The support-team skill covers the team's squad, equipment and UI rules. A team that names an `AmmoBaseFire` has a Loadout (`SupportTeams/Ammo/`): four ammo boxes in its special-weapon slot, each adding uses to a fire skill its weapon grants. The weapon shows one fire skill at a time through `Skill.IsHidden`, and Switch Ammo opens a panel that changes it. A hidden skill takes no button on the bar, whose weapon slot shows three. Team kit never reaches the black market (no stock, `jy_no_sell`). Kalina's shop, Procurement and affinity hand it out by each box's `AmmoLoadout.Tier`.
- `Systems/Enemies/` for added enemy units: the AoE shapes and skill AI configs their templates cannot author, and `ArmyShareSystem`, which keeps each unit at a fixed share of its army lists when other mods grow them.
- `Systems/NewGame/` for WOMENACE campaign options, Doll roster selection, vanilla leader filtering, and dummy-link limits.
- `Systems/Vehicles/` and `Systems/Weapons/` for signature vehicles, weapon skins, and weapon presentation.
- `Systems/CampaignMap/` for the GFL1-inspired mission-board reskin.
- `Systems/Strategy/` for the strategy layer's rooms and screens. `StrategyDiorama` is one partial class split into a folder per feature (`Shell/`, `Rooms/`, `Prep/`, `Missions/`, `WeaponRoom/`, `Oci/`, `Shop/`, `Staging/`, `Holograms/`). Each feature keeps its fields in a state object that `DioramaScene` owns, and `Remove()` replaces the scene on every scene change, so a field added to a feature's state object starts afresh with each scene and is never reset by hand. What a feature makes at run time that Unity does not free with its objects (a renderer's copy of its material, a mesh, a texture) is destroyed by the feature's clear, through an `Owned` list where it has one. The room's per-frame work runs in `RoomDriver` for as long as the room stands, and the shell's in `DriveShell`. Mission select shows the operation's planet from vanilla's own video on a part of a globe, placed from the circle the planet's edge is a part of in that video. That circle is recorded per planet in `PlanetEdges` (`StrategyDiorama.Planet.cs`), and a planet without an entry, or without a video, keeps the land view on the table. The Workshop is in the weapon room: its three tabs are three stations (`StrategyDiorama.Workshop.cs`), the camera goes between them, and what is worked on is shown at each, a weapon by its model and anything else by its icon on a hologram card. O.C.I. stands the ship as a hologram over the holotable (`StrategyDiorama.Oci.cs`): the camera goes round it, vanilla's module slots stay in vanilla's holder and are placed over a group for each kind, and each group's line follows its part of the hull, which is recorded per slot kind in `OciAnchors`. A slot moved to another parent resets to its UXML sample, so slots are placed and never reparented. The black market lays the barter out on the same table (`StrategyDiorama.Market.cs`): each side's trade value is a block of hologram cubes in one mesh, read from vanilla's own totals, and the balance is a label drawn into a texture on a quad lying between them. A Procurement pull runs at GFL2's capsule machine, a hologram over the same table (`StrategyDiorama.Machine.cs`): the shop steps aside, the ops room shows for as long as the machine's clip, camera, effects and sounds play on GFL2's timeline for the pull's rarity, and the shop's result cards follow. The skit on the machine's screen is drawn from sheets of GFL2's chibi rigs (`scripts/doll/chibi_frames.py`), each placed by its rig's origin where GFL2's prefab stands the rig. The table's own animations each start with a sound from `wmgfl_table_soundbank` (`TableSounds`), one a frame where several start together, and a screen that shows a room has the ops room's bed in place of the ambient sounds vanilla gives the screen. A room whose furniture GFL2 leaves out of its lightmap sets an ambient occlusion strength in its `RoomLook`, which `Womenace/BakedScene` takes from the depth prepass.
- `Systems/SpringBones/` for hair and cloth physics on Doll outfits. Each outfit's profile under `Profiles/` is written once by the PMX converter and tuned in place. `SpringBody` is the single frame driver for both the live rig and the offline replay in `tests/SpringBones/`.

Persisted cross-system state belongs in `Context.State.Get<T>()`. Reusable rules and ID conventions belong in small shared models rather than being copied between systems.

## Content and asset rules

- WOMENACE adds content instead of replacing vanilla assets. Additions belong under `assets/` or in mod-owned Unity bundles, then templates point to them.
- Character prefabs use `unity/Assets/Prefabs/<character>/<variant>/main.prefab` and KDL asset names such as `<character>/<variant>/main`. Outfit templates (`armor.<character>_<variant>`) carry no body: `TransmogSystem` loads `<character>/<variant>/main` the first time a doll wears the outfit, so a doll nobody fields costs no memory.
- Weapon prefabs use `unity/Assets/Prefabs/weapon/<name>/main.prefab`. A Doll weapon's template (`weapon.<name>`) carries no model and keeps the one of the vanilla weapon it is cloned from: `WeaponModelSystem` installs `weapon/<name>/main` the first time a unit's items are asked what they look like, so a weapon nobody holds costs no memory. `WeaponModels` names the weapons and the ones carried in two parts, and code that reads a weapon template's model calls `WeaponModelSystem.Ensure` first.
- The film the game opens on is a VP8 clip under `unity/Assets/Authored/video/`. A template field cannot name a video clip, so `Womenace.EditorTools.BuildVideos` puts each clip there on a prefab (`video/<name>/main`) and `BootVideoSystem` gives it to vanilla's video template.
- `VehicleModelSystem` loads the bodies of signature vehicles and summoned drones on first preview or tactical spawn. Their entity templates inherit a fallback prefab and carry no eager bundle reference.
- Asset references preserve nested paths. For example, `assets/audio/weapons/rf/rf_shot_01.wav` is `asset="weapons/rf/rf_shot_01"`.
- The camouflage `media/promotion_unique.png` template is for a Doll's starting `UnitLeaderTemplate.InitialPerk`. Perks learned through promotion use `media/promotion.png`, including unique and active perks. Vanilla Command: Rally's tapered tan backing is an artwork exception.
- Music is played looped, which repeats a whole clip end to start. A track under `assets/audio/music/` that should open on its own beginning and then go round without a break is cut by `scripts/music/loop_track.py` into the track up to the end of its loop's first pass and a ten-second tail, and is named in `ModMusic.Loops` with the length of one pass. `StrategyMusicSystem` moves such a track back by one pass once it plays into its tail.
- Audio under `assets/audio/` compiles to Vorbis held compressed in memory. Clips above 48 kHz keep PCM, which is how the 96 kHz weapon effects stay uncompressed without a per-asset setting. Portraits compile to DXT5 and sprites to BC7. Block formats need dimensions that divide by four: a sprite that has none is padded in its texture and keeps its own rectangle, so code draws the sprite and never its whole texture, and a texture is scaled up to the next size that does.
- Run `scripts/pmx_to_menace.py` before the scripts under `scripts/doll/`. The PMX conversion regenerates the mesh and discards later doll-preparation work.
- Doll squads normally pin `EntityTemplate.Scale` to `(1, 1)` and disable the squad-leader scale override. Every element uses the same Doll body, so vanilla random scale variation looks like inconsistent character height.
- Collision-prone IDs use the `wmgfl_` prefix. IDs already namespaced by a Doll or Jiangyu's cross-mod contract tags do not need another prefix.
- A KDL file never starts with a comment. The formatter drops the first node of such a file and everything after it, and format and compile both pass. Put the comment inside the first block.
- Generated KDL (voice conversations, a spine from a CSV) is generated once. After that it is hand-edited in place, never regenerated.

## Tooling

Install locations differ on every machine. Find the game, Jiangyu and editor paths on the machine you are working on and never copy them from this repository.

- **Jiangyu CLI.** It does all compilation and deployment:
  - `jiangyu compile` builds templates, code and bundles into `compiled/`. It is a dev build, so the `*.Dev.cs` dev verbs are included. `jiangyu compile --release` leaves them out, and that is the build that ships.
  - `jiangyu deploy` copies `compiled/` into the game's Mods folder. `jiangyu package --output <dir>` zips it as `WOMENACE-<version>.zip`. Neither one compiles, so run compile first.
  - `jiangyu templates` provides `index`, `search`, `query`, `inspect`, `baseline audit` and `format` for reading game templates offline (see Inspecting MENACE).
  - `jiangyu code sync` writes the gitignored `code/local.props` (game folder and SDK folder) from Jiangyu's global config. `jiangyu unity sync` refreshes the Jiangyu-managed Unity Editor scripts.
- **mise.** The tasks in `mise.toml` (`compile`, `deploy`, `format`, `lint`, `test`) wrap the CLI. They assume a Jiangyu checkout next to this one at `../jiangyu`, built in Debug, which `JIANGYU_DIR` and `JIANGYU_BUILD` override. Without that layout, call the CLI directly and read the `test` task for the test projects it runs.
- **.NET 10 SDK.** `dotnet build code/WOMENACE.Code.csproj -c Release` compiles the code against the installed game's interop assemblies in `MelonLoader/Il2CppAssemblies/`, which is the quickest check for game API breaks. Add `-p:JiangyuDev=true` to include the dev verbs. `dotnet format` with `JiangyuDev=true` set in the environment formats and lints them.
- **MENACE with MelonLoader and the Jiangyu loader.** `jiangyu loader deploy --variant dev` installs the dev loader, which carries a TCP bridge and the dev verbs.
- **`scripts/bridge.py`.** This client drives a running dev build. It finds the bridge through `<game>/UserData/jiangyu-bridge.json`. Dev verbs are called as `verb "<Class>.<Method>" --args '[...]' --mutate`, with class names taken from `code/Dev/` (for example `ProcurementDev.Curio` or `Weapons.Give`).
- **Logs.**
  - `<game>/MelonLoader/Latest.log` carries loader and mod output, and older runs are in `MelonLoader/Logs/`. Its `Template self-check` line counts patch ops that no longer match the game.
  - Unity's `Player.log` is under `AppData/LocalLow/Overhype Studios/Menace/`, inside the Proton prefix on Linux. It records engine-side exceptions.
- **Unity Editor.** The exact version named in `unity/ProjectSettings/ProjectVersion.txt` is required, because compile refuses any other. The mod's editor tools under `unity/Assets/Editor/` run in batch mode through `-executeMethod`.
- **Blender and Python.** These run the `scripts/` pipelines. Python scripts run through `uv run` and use numpy, OpenCV and UnityPy.
- **GFL2 extraction.** It uses AssetStudio and the VoyExport host (see the pipeline skills and Sourcing from the GFL2 client).
- **Reading game code.** Use an IL decompiler such as ILSpy, or `System.Reflection.Metadata` or AsmResolver, for signatures and fields in the interop assemblies. Use the Cpp2IL dump and a disassembler for method bodies (see Inspecting MENACE).

## After a MENACE update

1. Boot the game once with the mod and read `Latest.log`: the `Game Version` line, the `Template self-check` counts, any `[WARNING]` that names a template patch, and the `strategy UI self-check` line. A clone whose `source template not found` warning names a vanilla template means the update removed or renamed that template, and the clone and everything built on it are missing from the game.
2. Rebuild the code against the new interop assemblies. A clean compile does not prove the shipped DLL works. An old build calls the old signatures, and a missing method throws when its caller is JIT-compiled, which disables the whole calling method. Resolve every game member reference in the built DLL against the new assemblies, for example with a short AsmResolver program. Resolve the deployed `Jiangyu.Loader.dll` and the SDK's `Jiangyu.Sdk.Menace.dll` the same way, because the SDK's wrappers call game members too. A game type that changes kind (a struct that becomes a static class) breaks the declarations that name it, and the compiler reports those before any error inside a method body, so rebuild until the build is clean. A field of such a type stops its whole class from loading, which takes down every feature of a partial class such as `StrategyDiorama`.
3. Check that every string-registered Harmony target still exists (`Context.Patches.Prefix("Il2Cpp...", "<Method>", ...)`). The compiler cannot see them.
4. Run `jiangyu templates index`, then `jiangyu templates baseline audit` for template field changes. Event handler types are not in that baseline. `jiangyu templates query <Handler>` shows a handler's current fields.
5. Check description placeholder paths (`path="EventHandlers[n]..."`) into any handler whose fields changed. Placeholders resolve when the text is shown and render as `?` once the path is gone, and nothing reports it at boot.
6. Check every `index=` patch into a list the game owns (`grep -rn 'index=' templates`). The self-check reports only an index past the end of its list. An update that inserts or reorders entries moves the patch onto another entry with no warning. Inspect each list and confirm the entry at each index is still the intended one, by a field that names it.
7. Read the warnings of the first full `jiangyu compile`. A hollow animation clip with no matching game clip is one the update took out of a vanilla controller the mod carries a copy of (`unity/Assets/Imported/`), and that copy also lacks whatever the update added to the controller, such as new parameters the game now sets.
8. If the update adds a planet with a mission select video, fit its edge with `scripts/diorama/planet_edge.py` and add its line to `PlanetEdges`. Until then the planet shows the land view and nothing else is affected.
9. Ship with `jiangyu compile --release` and then `jiangyu package`. Before shipping, check that the DLL carries no dev verb classes.

If the Unity version changed, compile is blocked until the matching editor is installed. If no mods load and `Latest.log` is tiny, MelonLoader has mixed stale Cpp2IL output with the new game. Delete `MelonLoader/Dependencies/Il2CppAssemblyGenerator/Cpp2IL/cpp2il_out` and boot again.

Run verification in proportion to the change. At minimum, compile after KDL, C#, prefab, shader, or asset-reference changes. Build and exercise the relevant in-game path for runtime patches or UI changes.

## Inspecting MENACE

Use the least expensive source that can answer the question:

1. Use `jiangyu templates search`, `query`, and `inspect` for template types, members, and live template values. A skill's event handlers are separate objects: `inspect --output json` gives each handler's `pathId`, and `inspect --collection resources.assets --path-id <id>` prints its fields.
2. Use the generated `cpp2il_out/Assembly-CSharp.dll` for metadata, attributes, offsets, and method RVAs. Its method bodies are stubs.
3. Disassemble `GameAssembly.dll` at the recorded RVA only when behaviour cannot be established from templates, metadata, or a live probe.

Record expensive findings next to the code they constrain. Add a short repository-level note here only when the finding applies across features or is difficult to locate from the implementation.

## Hard-won constraints

- Infantry badge fields are split across templates. `EntityTemplate.Badge` and `BadgeWhite` drive the mission badge and turn-bar squad list. `UnitLeaderTemplate.BadgeMini` and `BadgeDragged` drive mission-preparation previews. `BadgeUnitWindow`, `BigBadge`, `Slot`, `SlotInactive`, and `SlotBadge` each feed distinct UI surfaces. `EntityTemplate.PreviewMapIcon` does not drive the mission-preparation preview. `UnitLeaderTemplate.FactionBackground` and `SlotFactionBackground` are the faction disc behind the portraits, inherited from the parent leader unless set. `scripts/doll/make_doll_sprites.py` and `scripts/doll/make_faction_backgrounds.py` build these sprites from GFL2 client art (see the character-authoring skill).
- A combat entity drops its `EntityTemplate` tags but keeps its speaker. Doll identity during missions must come from `Entity.GetSpeakerTemplate()`, normally through `Affinity.CharacterTag(Entity)`.
- `SkillTemplate.Repetitions` is read asynchronously after `Skill.Use` returns. An owner-specific repetition override cannot be restored in a `Use` postfix without collapsing the attack to one shot.
- Attachment animators are collected when the element is created. Animators mounted later are not included. Mounted weapon clips can receive the soldier's declared animator parameters, and heavy-weapon clips can raise MENACE animation events through `AnimatorEventRelay`.
- Tactical element creation checks renderer materials through `BuildingShaderDamageState.NeedsMaterialDamageInfo` (RVA `0x6356C0`), which throws for null materials. Weapon attachments need valid material slots even on disabled particle renderers or ones that render only trails.
- `ShipUpgradeTemplate` with `ParentUnlocked` checks whether any parent is unlocked, not installed. Installation-gated Fairy children use `EventOnly` plus the runtime gate. A second-level O.C.I. row needs exactly one `ChildUpgrades` entry or the authored UXML sample slot appears.
- Offmap ability uses are one pool per operation on `OffmapAbilityInstance.m_RemainingUses`, refilled only by `Operation.StartOperation`, `EndOperation` and the ship-upgrades dialog. Fairy abilities are a per-mission budget through `FairyUsesSystem` (refill on `Operation.EndMission`, skill-card usage line reworded). Fairy `OffmapAbilityTemplate.UpgradeType` carries the mod-owned fairy type so `ChangeOffmapAbilityUsesEffect` (Arsenal) never matches them. Vanilla module cards never state uses, the skill card does.
- The mission board is outside `GetActiveScreen().GetRootElement()`. Reach `MissionPoi` and `MissionPoisContainer` through their instances or inspect the complete `UIDocument` panels. Mission completion is `Mission.GetStatus() == Played`, not the `mission_icon_played` sprite.
- The deployed `Jiangyu.Loader.dll` and the CLI used to compile must come from the same Jiangyu commit. A mismatch can make valid addition prefabs fail asset lookup at runtime.
- `jiangyu loader deploy` copies a staged loader, not a fresh build, and the SDK ships inside it. After an SDK or loader change, run `mise run build:loader` in the Jiangyu checkout first and check the deployed DLL's timestamp, or the game keeps running the old code.
- `mise` uses the Jiangyu CLI from `${JIANGYU_BUILD:-Debug}`. Treat Unity Editor script drift warnings as actionable. Build the configuration `mise` will use, then run `jiangyu unity sync` when managed scripts differ.
- Bundles target `StandaloneWindows64` with D3D11 shader variants for MENACE under Proton and DXVK. After installing missing Windows build support or correcting the target, run one clean compile so bad cached bundles are replaced.
- Extracted `Menace/*` shader stubs may render magenta in the Editor but are rebound to the game's shaders by name at runtime. Mod-owned shaders live under `Womenace/` and must retain needed runtime keyword variants with `multi_compile`.
- `BakeVehicle -targetLength` scales from measured renderer bounds. Check the logged measured length because a stray or double-transformed renderer silently rescales the whole vehicle.
- `scripts/vehicle/vehicle_icons.py` draws a signature vehicle's chassis icons from the FBX it bakes from, laid out as the game's own chassis icons are, wheeled or walker. A mesh whose skin collapsed in export is rebuilt as the bake rebuilds it, from its `.skin` sidecar or else on its skin's first bone, so the render is posed as the game poses it.
- A summoned drone standing in for the vanilla recon skybot bakes with `BakeVehicle`, then `Womenace.EditorTools.BuildSummonPrefab` gives it the skybot's animator parameters, hover height and collider. The deploy skill throws the drone as an arc projectile whose prefab lives in Odin-serialised `ProjectileData`, so a system sets it at runtime.
- UnityEngine maths (`Vector3`, `Quaternion`, `Mathf`) called from mod code is a native interop call under IL2CPP. Per-frame hot paths do their maths in `System.Numerics` and touch Unity only to read and write transforms.
- Vanilla pistols are `AccessoryTemplate`s drawn from the `Pistol_Holster` slot. A skill with `UsePistolAnimation` makes `Element.SetAiming` call `TargetAimComp.DrawPistol`, which hides the main weapon and swaps the holster attachment into the hand. A handgun authored as a main `WeaponTemplate` has no holster attachment, so its fire skills keep `UsePistolAnimation` off, the weapon carries the `wmgfl_class_hg` tag, and `HandgunPoseSystem` raises the animator's `IsPistol` pose while the element aims.
- `SkillContainer` defers removals while it is dispatching to handlers (`m_UpdateStack` is raised for every OnMovementFinished, OnTurnEnd and OnUpdate). In that state `Remove(SkillTemplate)` only flags the first match as garbage and returns true, and the next call finds the same flagged skill again, so `while (container.Remove(template))` hangs the game with a clean log. Remove through `SkillEffects.RemoveInstances`, never in a loop on the return value.
- `TacticalManager.InvokeOnTurnEnd` fires from `Actor.SetTurnDone`, before the actor's `SkillContainer.OnTurnEnd` runs the `LifetimeLimit` countdown. An effect refreshed from an `InvokeOnTurnEnd` postfix is counted down straight after and expires a turn early. Refresh from an `Actor.OnTurnEnd` postfix instead.
- `TacticalPreloader.PreloadSkill` indexes the 14-entry `ImpactOnSurface` table of every fire skill during map generation. `clear "ImpactOnSurface"` on a weapon-fire clone leaves the mission stuck loading. Override the entries by index.
- `SkillTemplate.CustomAoEShape` and `AOETiles` are Odin-serialised and cannot be authored in KDL. A footprint other than a radius needs an `ICustomAoEShape` assigned by a system, with `GetAoERadius` returning 0 or the generic radius ring is drawn too. A handler template's fields read through a fresh interop wrapper come back as their initialisers, so read authored numbers off the handler instance the skill carries.
- `SpawnTileEffect.ChancePerTileFromCenter` is a per-tile falloff (-100 spawns on the aimed tile only, 0 spawns on every tile). A tile holds one spawned object effect, so when two handlers spawn on the same tile the later handler wins.
- `IsLimitedUses` with `Uses N` is a per-turn budget, on a perk-granted skill too. A per-mission charge is a hidden marker effect added on first use with `LimitUsability` on the skill.
- `VisualElement.RemoveAt`, `.hierarchy` and `styleSheets` go through value types the interop boxes, and a garbage collection can free the box while it is in use: `ObjectCollectedException`, and on the planets screen a crash. Remove an element with its own `RemoveFromHierarchy()`, reach a scroll view's parts through its named properties (`contentViewport`, `contentContainer`), and read stylesheets through `styleSheetList`.
- A vault's crossing is the clip's root motion, applied by the game: `ElementAnimator.OnAnimatorMove` puts the element at `Animator.rootPosition` while the mover is vaulting, with the height from the map. A Generic clip's root motion is read in its motion node's frame, and a node exported from Blender keeps the Z-up turn, so travel keyed forward in Blender comes out vertical and is dropped. Step the Animator in the editor and check `deltaPosition` points along +Z (`BuildSupportTeam.ForwardTravel`).
- Localised text substitutes only `$1` to `$6`. `BaseLocalizedString` builds its token table once with six entries (static constructor, RVA `0x501F70`), so a seventh placeholder renders as a literal `$7`. Compile and format do not catch it. Name a vanilla effect whose own tooltip carries the number instead of binding a seventh value.

## Sourcing from the GFL2 client

About 50,000 of the GFL2 client's asset bundles are stored end to end inside other bundle files, indexed by a single `GFF`-format file in `AssetBundles_Windows`. AssetStudio reads only the first bundle in each pack file, so an asset missing from an asset map or a name search is usually in a pack piece. Cut the piece out through the GFF index into a standalone bundle, which AssetStudio then reads normally. `scripts/gfl2/client.py` reads a pack's pieces by walking their own archive headers, which finds the same pieces the GFF index lists. `scripts/support_team/gfl2_client.py index` opens every piece to list the objects in it, which the GFF index does not record, and `cut` writes one piece out as a standalone bundle.

## Writing conventions

- Use British English in code, comments, and documentation.
- Do not use em dashes or semicolons in prose, comments, or string literals.
- Describe only the current working state. Avoid historical narration, future promises, and stale plans.
- Prefer comments that explain why a constraint exists. Let names and nearby code explain what ordinary logic does.
