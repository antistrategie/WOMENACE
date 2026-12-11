---
name: weapon-pipeline
description: End-to-end weapon authoring for MENACE: OBJ + textures → Blender preprocessor → manual IK nudge → Unity bake → KDL WeaponTemplate clone, plus optional custom gunshot SoundBank + Skill clones. Use when adding a character-specific weapon model with bespoke audio or troubleshooting attach-point / IK / audio routing.
---

# Weapon pipeline

## What this covers

Adding a new weapon model + audio that a character (or anyone tag-allowed) can equip. Three sub-pipelines that chain together:

1. **Model**: OBJ → `bake_weapon.py` (Blender) → `raw.glb` with attach-point empties → manual nudge → `BakeWeapon.cs` (Unity) → addition prefab.
2. **Audio**: source WAV(s) → `bake_*_audio.py` (DSP) → close + distant variants under `assets/audio/weapons/<class>/` → SoundBank clone.
3. **KDL**: WeaponTemplate clone (model + icons + skills + tag gate) + per-fire-mode Skill clones (audio routing).

## Pick a parent weapon

Find a vanilla weapon in the right class as the clone source. Class matters because it gates which slot consumes the weapon, what fire skills are inherited, and what icon scale templates use.

```bash
dotnet ../jiangyu/src/Jiangyu.Cli/bin/Debug/net10.0/jiangyu.dll templates inspect \
  --type WeaponTemplate --name <parent_id>
```

**`weapon.*` vs `specialweapon.*`**: specialweapons consume a precious squad slot (1 per squad in most setups). For a character-locked weapon that should feel like normal equipment, prefer `weapon.*`. Vanilla MENACE has no `weapon.*` snipers. The closest normal-class equivalent is `weapon.generic_battle_rifle_tier1_crowbar_marksman` (a battle rifle with a marksman barrel + scope).

Inspect `Model` (the reference 3D prefab the parent uses), `SkillsGranted[]` (the fire skills), and `Icon`/`IconEquipment`/`IconSkillBar` to know what you'll be overriding.

## Source meshes from the GFL2 client

Pull a Doll's guns from the CN client with AssetStudio.CLI (Mesh as OBJ, Texture2D as PNG) rather than from community rips. The naming in the client: `cw_<Doll>SR01_WL` is the standard gun, `cw_<Doll>SSR01_WL` is the signature SSR weapon, shipped as a body plus Grip, Light, Sight and Silencer part meshes that a merge script seats by their socket offsets before the bake, and `cw_AR_SSR_Cla_<Doll>_WL` is a cosmetic weapon skin of the standard gun, not the SSR. The two rifles share a receiver, so after a nudge session check the mesh name and vertex count in each `raw.glb` before baking: the empties do not reveal a scene exported over the wrong file. A mesh missing from a name search is usually in one of the client's packed bundles (see Sourcing from the GFL2 client in `AGENTS.md`).

## 1. Blender preprocessor

`scripts/bake_weapon.py` driven by `scripts/.config/<weapon>.json`:

```bash
blender --background --python scripts/bake_weapon.py -- --config scripts/.config/<weapon>.json
```

What it does:

- Imports the source OBJ.
- Applies axis fixup so the gun's length lies along Blender −Y (forward) after the glTF Y-up→Z-up convention. For Sunborn-rip OBJs, use `obj_forward_axis: "X"` + `obj_up_axis: "Y"`. Counter-intuitive: `"X"` (not `"-X"`) lands the muzzle at glTF +Z post-export.
- Centres the mesh on X+Y (left/right symmetry + bbox-vertical centring). Z preserves grip-at-origin.
- Builds a Principled BSDF material with BaseColor/Normal/Roughness+Metallic wired up (Blender preview only, since Unity replaces it with the material the manifest names).
- Reads the **reference vanilla weapon's glTF**, extracts the `muzzle` and `weapon_hand_l` empty positions + rotations, and seeds two empties at those positions in the authored armature.
- Exports `raw.glb` + a `textures/` subdir, the RMO copied across untouched because `DollToon` reads its Roughness/Metallic/AO packing natively.

Config file shape (one JSON per weapon under `scripts/.config/`):

```json
{
  "obj_path": "/path/to/Gun.obj",
  "textures": {
    "base_map":   "/path/to/Gun_d.tga",
    "normal_map": "/path/to/Gun_n.tga",
    "mask_map":   "/path/to/Gun_rmo.tga"
  },
  "reference_weapon_gltf": "/tmp/<vanilla_weapon>/model.gltf",
  "output_path": "unity/Assets/Authored/weapon/<name>/raw.glb",
  "obj_forward_axis": "X",
  "obj_up_axis": "Y",
  "centre_axes": ["X", "Y"],
  "flip_uv_v": false,
  "mesh_basename": "<name>"
}
```

An optional `"attach_points"` map (empty name to reference node name, default `{"muzzle": "muzzle", "weapon_hand_l": "weapon_hand_l"}`) seeds the empties from a reference whose nodes carry other names. A vanilla pistol names them `muzzle5` and `weapon_hand_l_pistol`, and one reference node can seed several empties.

An optional `"mesh_offset"` (glTF-space `[x, y, z]`, applied after centring) moves the mesh against the Hand_R origin, for a source whose origin is not at the grip.

The reference glTF is the vanilla weapon's mesh + attach-points, exported once via:

```bash
dotnet ../jiangyu/src/Jiangyu.Cli/bin/Debug/net10.0/jiangyu.dll \
  unity import-prefab <vanilla_weapon>
dotnet ../jiangyu/src/Jiangyu.Cli/bin/Debug/net10.0/jiangyu.dll \
  assets export model <vanilla_weapon> --output /tmp/<vanilla_weapon> --path-id <id>
```

The `--path-id` comes from a search, and `import-prefab` is what makes the reference available to `BakeWeapon` in the Unity step.

## 2. Manual IK nudge in Blender

`raw.glb` lands with seeded attach-point empties at the REFERENCE weapon's positions, i.e. they fit the parent gun's geometry, not yours. Open in Blender, nudge `muzzle` and `weapon_hand_l` to the right places on the new mesh:

- `muzzle`: where bullet trace lines start + muzzle flash spawns. Set to the front face of the barrel exit, oriented along the barrel axis (empty Y axis → out the barrel).
- `weapon_hand_l`: where the soldier's left hand grips the foregrip. Position is the palm centre, and rotation defines the wrist orientation. It is seeded as the reference's rotation with a quarter turn about the hand's length, which lays a doll's palm against the handguard where the reference's own rotation puts her thumb under the weapon. `"left_grip_turn": false` in the config seeds the reference's rotation as it comes, for the weapons of a rig that skips the converter's palm calibration.

`scripts/weapon/hold_scene.sh <weapon> [doll]` opens `raw.glb` with a doll holding the weapon as the game holds it: her body in the aiming stance recorded from a mission, her right hand where the game puts the weapon's root, and her left hand as a child of `weapon_hand_l`, so it goes where the empty goes. Place the weapon against her hands and press Save placement in the sidebar's WOMENACE tab, which writes the positions of the root's children into `raw.glb` and leaves the rest of the file as it was. The game turns the left hand to the empty's rotation and then by a fixed turn of its own, which the scene applies, so the empty's rotation is not the hand's. The stance is `scripts/weapon/holds/aim.txt`, written by the `Rig.Record` dev verb, and `Womenace.EditorTools.WeaponHoldCheck` stands a doll in it. A doll's fingers have no bones, so her right hand keeps one shape in every animation.

A blade is made the usual way round, its handle at the file's origin and its blade along +Z, and a doll's own blade carries one more empty under its root, `weapon_hold`, which starts at the origin. Placing the blade by moving its root moves the empty with it, so the empty comes to say where a blade made that way round sits in her hand. A skin is one model for every doll of its class, so a blade's skin is authored at the origin with no hold of its own, and `WeaponSkinSystem` gives its parts the hold of the weapon it is worn over. A doll who holds her weapon her own way (her own controller) is posed in the scene from her own stance, `scripts/weapon/holds/<doll>.txt`.

**The mesh and empties are siblings under a `<name>_root` empty**, so moving the mesh shifts the right-hand grip (the prefab parents under Hand_R at runtime) without dragging the muzzle / left-hand IK targets. Move the empties and leave the mesh alone unless the right-hand grip is also wrong.

**Don't apply transform to the empties**: they have no geometry, so apply zeroes the position. Save the GLB and re-bake without applying. The mesh transform can be applied if you moved the mesh, but the empties cannot.

**Mirrored rotation gotcha**: `bake_weapon.py` seeds each empty with the reference's rotation, though the export may negate the whole quaternion (`q` and `-q` are the same rotation, so compare up to overall sign). A rotation that differs from the intended one by the sign of x and w only (e.g. `(+0.597, +0.253, +0.761, +0.025)` against the reference's `(-0.597, +0.253, +0.761, -0.025)`) is mirrored about X and puts the left hand 180° around the barrel. `scripts/weapon/fix_hand_grip.py` negates x and w in the GLB, so run it only on a rotation that has that exact mismatch, then re-bake.

## 3. Unity bake

```bash
python3 scripts/weapon/shade_weapons.py --bake <name>
```

That writes the weapon's `materials.json` and runs `Jiangyu.Mod.BakeWeapon.BakeBatch` over it, putting the weapon on `Womenace/DollToon` with the shared weapon ramp so the gun a doll carries is shaded like the doll. The mask it binds is the Sunborn `_rmo`, which is the packing `DollToon` reads natively.

A single-material weapon keeps its d / n / rmo trio flat in `textures/`. A weapon whose GLB carries several materials keeps one trio per material in `textures/<material name>/`, and the manifest gets one entry per material.

`BakeWeapon.cs` (in `unity/Assets/Jiangyu/Editor/`) clones a material from the reference vanilla weapon and applies the manifest over it, so a manifest naming a shader and all four maps leaves nothing of the reference behind and one reference serves every weapon. Unset texture slots fall back to neutral 1×1 defaults, which matters for `_MaskMap` because Unity's default white would read as Metallic=1 and turn the gun chrome-blue.

Output:

- `unity/Assets/Prefabs/weapon/<name>/main.prefab`: the authored prefab
- `unity/Assets/Prefabs/weapon/<name>/baked.mat`: the cloned material with new textures

The `asset="weapon/<name>/main"` KDL ref points at this prefab.

## 4. Icons

A WeaponTemplate takes five icons, all painted from a lit side render of the weapon's own model:

| Icon | Size |
|---|---|
| `Icon` | 144×144, the square catalogue icon |
| `IconEquipment`, `IconEquipmentDisabled` | 912×318 |
| `IconSkillBar`, `IconSkillBarDisabled` | 465×111 |

`scripts/weapon/weapon_icons.py <name>` makes all five from `unity/Assets/Authored/weapon/<name>/` and writes them to `assets/sprites/weapon/<name>/`. The asset names become `weapon/<name>/Icon` etc in KDL. An Armed Echelon's weapon takes its team's name and is drawn from the team's installed default state, as the support-team skill describes.

The game's own weapon icons are painted: dark, with bright edges, thin near-black ink on the outline and panel seams, and restrained colour. Two scripts imitate them:

- `render_icon_passes.py` (Blender, Cycles) lights the model in its own d, n and rmo textures from `materials.json`. A normal map is read as GFL2's AG packing or as an ordinary one by which of its red and alpha varies. A high key leaves flat sides dark and the shading's rounded edges catch it. The render is a multilayer EXR with depth, the shading normal and the smooth geometric normal.
- `paint_icon.py` draws ink where the depth steps and where the normals turn sharply, runs a rim round the silhouette, and grades the colour toward the game's values. A model whose median brightness falls below the game's darkest icons is lifted to that floor.

The render is posed and framed from the asset alone:

- Only meshes wearing a material in `materials.json` are drawn, which leaves out a bare helper mesh in the GLB.
- A weapon whose `controller.json` has a `Fire` state is drawn in the clip of the state that fires, as it stands when it shoots.
- A weapon modelled standing up (its longest extent not along its forward axis) is laid along its length in its mesh's own frame, seen from whichever side puts its `muzzle` empty to the right.

Weapons share one scale, 1000 pixels per metre on the 912 icon and 440 on the 465, which draws an assault rifle as long as the game's own. A weapon too long for the frame is fitted to it, as the game's snipers are, and none is drawn shorter than 400 and 176 pixels, which keeps a pistol readable. The 144 catalogue icon is a close crop of the 912 render, 0.24 m of weapon turned 33 degrees muzzle up, centred on its busiest stretch of detail. A disabled icon is its enabled one in grey at 55% brightness, as the game's own are.

A team's weapon is a heavy weapon, longer than the frame at that scale. It is fitted to the frame by its length and kept to the frame's top, so a tripod taller than the frame runs off the icon's foot, as the game's tripod weapons do. Its catalogue icon shows 0.36 m of it.

A Doll weapon's calibration component (`commodity.wmgfl_component_<name>` in her `weapon_ranks.kdl`) has an icon of its own: the weapon's outline as line art, in the workshop icons' cream, or in the interface's gold for an SSR weapon (a name ending `_ssr`). `scripts/weapon/component_icon.py <name>` draws it to `assets/sprites/weapon/<name>/component.png`, and the component sets `Icon` to `weapon/<name>/component`.

## 5. WeaponTemplate clone

```kdl
clone "WeaponTemplate" from="<parent_weapon>" id="weapon.<character>_<name>" {
    set "Title" { set "m_DefaultTranslation" "<weapon name>" }
    set "ShortName" { set "m_DefaultTranslation" "<class label>" }   // e.g. "Sniper Rifle"
    set "Description" { set "m_DefaultTranslation" "<flavour>" }
    set "Model" asset="weapon/<name>/main"
    set "SkillsGranted" index=0 "active.fire_<character>_<name>"           // primary fire
    set "SkillsGranted" index=1 "active.fire_<character>_<name>_<mode>"   // aimed/sustained/burst
    set "Icon" asset="weapon/<name>/Icon"
    set "IconEquipment" asset="weapon/<name>/IconEquipment"
    set "IconEquipmentDisabled" asset="weapon/<name>/IconEquipmentDisabled"
    set "IconSkillBar" asset="weapon/<name>/IconSkillBar"
    set "IconSkillBarDisabled" asset="weapon/<name>/IconSkillBarDisabled"
}
```

`SkillsGranted` indices match the parent's positions, typically [0] = primary semi-auto/burst and [1] = aimed/sustained/marksman. Inspecting the parent reveals what's at each index.

## 6. Custom gunshot audio (optional)

Skip if you want the weapon to use the vanilla parent's gunshot SFX, as `SkillsGranted` already inherits the parent's `SoundsOnAttack`.

For custom audio:

### Source clips

One clip is enough, and two gives a bit of variety. For a bolt-action sniper, you only need single-shot variants (no burst concatenation). For an automatic weapon, concatenate 4, 3 and 2 shots, each offset by `60s/RPM`, for the three burst variants.

Bake script (per-weapon): converts source WAV(s) to 96 kHz mono, derives a distant variant via lowpass(4 kHz) + 5 early reflections at 38/75/135/220/310 ms. Pattern in `/tmp/bake_m200_audio.py` for the M200 / `rf` class.

Output lands at `assets/audio/weapons/<class>/<name>_NN.wav`. The `weapons/` subdir keeps weapon SFX grouped separately from character voice barks.

### SoundBank clone

`templates/weapons/soundbank.kdl` collects all weapon-class banks side by side:

```kdl
clone "SoundBank" from="weapons_soundbank" id="weapons_<class>_addition_bank" {
    clear "sounds"
    clear "busIndices"

    append "sounds" {
        set "name" "<class>_shot"
        set "fixedPitch" 1.0
        append "variations" {
            set "clip" asset="weapons/<class>/<class>_shot_01"
        }
        append "variations" {
            set "clip" asset="weapons/<class>/<class>_shot_02"
        }
    }
    append "busIndices" 0

    append "sounds" {
        set "name" "<class>_shot_distant"
        set "fixedPitch" 1.0
        append "variations" {
            set "clip" asset="weapons/<class>/<class>_shot_distant_01"
        }
        append "variations" {
            set "clip" asset="weapons/<class>/<class>_shot_distant_02"
        }
    }
    append "busIndices" 0
}
```

**Variations-per-Sound** is the weapon-bank convention (different from voice banks' filename-as-name). The engine picks a random variation per fire, so back-to-back shots don't sound identical. The Sound name is the logical event (`<class>_shot`), the variations are the file refs.

### Skill clone(s)

Per fire mode in the Doll's `templates/dolls/<doll>/weapon.kdl`:

```kdl
clone "SkillTemplate" from="<parent_fire_skill>" id="active.fire_<character>_<name>" {
    clear "SoundsOnAttack"
    append "SoundsOnAttack" {
        set "bankId" "weapons_<class>_addition_bank"
        set "itemId" "<class>_shot"
    }
    append "SoundsOnAttack" {
        set "bankId" "weapons_<class>_addition_bank"
        set "itemId" "<class>_shot_distant"
    }
    clear "SoundsOnAttackFar"
    append "SoundsOnAttackFar" {
        set "bankId" "weapons_<class>_addition_bank"
        set "itemId" "<class>_shot_distant"
    }
}
```

`SoundsOnAttack` is the layered close-range audio (close + distant tail mixed, and the engine attenuates the distant layer for nearby observers). `SoundsOnAttackFar` is what distant observers hear: single layer, just the distant variant.

Optionally keep a vanilla brass layer (`bankId "weapons_soundbank"; itemId "small_caliber_brass_burst"`) in the close-range stack for character. The AK-15 setup does this. The M200 (bolt-action) skips it since the click is part of the recorded shot.

`SoundsOnAttack` and `SoundsOnAttackFar` are inherited from the parent until you `clear` + `append`. If the parent's other entries (e.g. magazine clatter) are what you want to keep, don't `clear`, just `set "SoundsOnAttack" index=N {...}` to override a specific layer.

Update the WeaponTemplate's `SkillsGranted` index to reference your new skill clone IDs.

## Animated weapons (moving parts)

A weapon whose parts move (rails that unfold, a rocket that shows and hides) ships a skinned mesh with its own Animator. No runtime code: MENACE's `ElementAnimator` collects every Animator under the element at creation, the mounted weapon prefab included, and forwards each parameter it sets on the soldier to every attachment Animator declaring the same name. The vanilla `rpg_t1` prefab hides its rocket on `Shoot_Single` this way, and every tripod weapon is a skinned rig on the same contract. Parameters worth declaring:

- `Shoot_Single` / `Shoot_Burst` (Trigger): the skill's `AnimationType` (ShootSingle, ShootBurst, ThrowGrenade, SpecialAttack1..4 map to `Throw_Grenade`, `Special_Attack_1`, ...).
- `Stance` (Int): `ActorStance` Default 0, Deployed 1, PinnedDown 2. A skill with `IsDeploymentRequired` fires from stance 1, so an unfold driven by `Stance == 1` opens the weapon as the soldier deploys.
- `AmmoCount` (Int): from a `ReportAmmoToAnimator` handler on the skill. `CustomSkillEffect` (Trigger): from a `SetAnimatorTrigger { Parameter = TriggerCustomSkillEffect }` handler, for a clip one particular skill should play.

Authoring, done by the weapon's own build script under `scripts/weapon/`:

1. Build the rig in Blender with the same object layout as a rigid weapon: `<name>_root` empty holding the armature, the skinned mesh (armature modifier) and the `muzzle` / `weapon_hand_l` empties as siblings. One action per clip, each on its own muted NLA track named after the clip (the exporter writes one glTF animation per track). Every clip keys the full pose.
2. Export with `export_animation_mode="NLA_TRACKS"`, `export_skins=True`, `export_force_sampling=True`. The exporter can flip the sign of x and w on an empty's rotation, so pin `weapon_hand_l` to its intended glTF quaternion after export (`pin_node_rotation` there does this with `fix_hand_grip.py`'s GLB reader).
3. Write `controller.json` beside `raw.glb`: parameters, states (each naming a clip, `loop`, one `default`) and transitions (`conditions` as `[parameter, mode, value]` with Equals / NotEqual / Greater / Less / If / IfNot / Trigger, or an `exitTime` in normalised clip time, optional `duration`).
4. `python3 scripts/weapon/shade_weapons.py --bake <name>` picks the controller up and passes `-controller` to `BakeWeapon`, which copies the clips into a `weapon.controller` beside the prefab, builds the state machine and puts the Animator on the prefab root. glTFast wraps an animated scene in one extra root node, and the bake lifts the authored root back out (clip paths lose that segment) so `muzzle` and `weapon_hand_l` sit directly under the prefab root like every rigid weapon.

The bake tool is generic: the parameter names, the state graph and the clips all come from the weapon's own `controller.json`.

## Laser and beam visuals

A skill's visuals are plain prefab references on the SkillTemplate, so a beam weapon is data: `ProjectileData` set with `type="LaserProjectileData"` (a `Prefab` the engine stretches from muzzle to impact with `LaserProjectile`, fading over 0.5 s), `SecondaryProjectileData` for sparks, `MuzzleEffect`, and the surface-indexed `ImpactOnSurface` table. `asset="<vanilla prefab name>"` resolves a vanilla prefab by name. `active.tripod.fire_laser_lance` is the red large-beam reference set (`LaserTracerCapsule`, `laser_sparks`, `laser_muzzle_flash_large_01`, `impact_laser_large_*`) and transfers onto a rocket-launcher skill clone. `DecalCollection` references have no `asset=` route, so a clone keeps its parent's decals.

## File layout

```
scripts/
├── bake_weapon.py                    Blender preprocessor (shared across weapons)
├── render_weapon.py                  Renders the weapon to a transparent PNG
├── render_icon_passes.py             Lit render and passes for the painted icons
├── paint_icon.py                     Paints an icon from those passes
├── weapon_icons.py                   The WeaponTemplate's five painted icons
├── component_icon.py                 The calibration component's line-art icon
└── .config/<weapon>.json             Per-weapon config (gitignored)

unity/Assets/
├── Authored/weapon/<name>/           Blender output: raw.glb + textures/ (+ controller.json for an animated weapon)
└── Prefabs/weapon/<name>/            BakeWeapon output: main.prefab + baked.mat (+ weapon.controller)

assets/
├── audio/weapons/<class>/            Custom gunshot WAVs (96 kHz, close + distant)
└── sprites/weapon/<name>/            Icon, IconEquipment, IconSkillBar (+ Disabled) and component PNGs

templates/
├── dolls/<doll>/weapon.kdl           WeaponTemplate + Skill clones
└── weapons/soundbank.kdl             All weapon SoundBank clones in one file
```

## Common shape mistakes

- **Cloning from `specialweapon.*`** when you wanted a normal-class weapon, as it consumes the squad's precious specialweapon slot. Swap to `weapon.generic_battle_rifle_*` or similar.
- **Wrong attach-point rotation** on `weapon_hand_l`: left hand floats 180° around the barrel. Patch the rotation in `raw.glb` (see the IK nudge gotcha).
- **Skipping `set "fixedPitch" 1.0`** on SoundBank sound entries: the engine may treat `fixedPitch=0` as muted. Vanilla weapons set it explicitly.
- **Bank/skill name mismatch**: the SkillTemplate's `bankId` string must match the SoundBank's clone-ID exactly. The loader hashes (FNV-1a) the string at runtime, and a typo silently misroutes.
- **`SoundsOnAttack` populated, but `SoundsOnAttackFar` left empty** after a `clear`: distant observers hear nothing. Always populate both, or skip both clears.
- **`clear "ImpactOnSurface"` on a fire-skill clone.** `TacticalPreloader.PreloadSkill` indexes the 14-entry table during map generation and the mission never finishes loading. Override the entries by index (`set "ImpactOnSurface" index=0..13 { ... }`, one block per surface) and set `DefaultSoundOnImpact` alongside.
- **A rifle shot repurposed as a deployable.** It keeps the muzzle flash, tracer and report from the fire-skill parent: set `IsAttack #false`, `IsAlwaysHitting #true`, `Repetitions 1`, `AnimationType ShootSingle`, clear `EventHandlers` and add the `SpawnTileEffect` handlers. The footprint comes from an `ICustomAoEShape` in code, the KDL cannot author it.

## Cross-references

- [`voice-pipeline`](../voice-pipeline/SKILL.md) for the voice-bank-vs-weapon-bank distinction (filename-as-name vs variations-per-Sound).
- [`AGENTS.md`](../../../AGENTS.md) for the content and asset rules weapon additions follow.
