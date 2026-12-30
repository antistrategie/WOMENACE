# Yoohee's dance effects

What plays around Yoohee and her allies when she dances in a mission, from GFL2, exposed as `yoohee/dance/burst`, `yoohee/dance/aura`, `yoohee/dance/floor_attack` and `yoohee/dance/floor_guard`. `DanceEffects` places and times them.

GFL2 names a Doll's battle effects by her character number and skill. Yoohee is 1054, so everything of hers starts with `1054`.

| Prefab | GFL2 source | Played |
| --- | --- | --- |
| `burst` | `10540401_timeline` | once on her as the dance starts |
| `aura` | `10540401_Buff` | on her for as long as the song plays |
| `floor_attack` | `10540801_Buff` | under each ally, for Accuracy, Damage, Armour Penetration, Action Points and Critical Chance |
| `floor_guard` | `10540802_Buff` | under each ally, for Damage Reduction and Suppression |

`spec.json` lists the archives of the Steam client (pack file and byte offset) and the source roots. The effects themselves are in the first archive, and the rest hold the textures, materials, meshes and shaders they refer to. Rebuild from the repository root:

```
uv run --with UnityPy --with lz4 python -I scripts/vfx/extract_gfl2_effects.py \
  --bundles "<GF2_Exilium_Data>/LocalCache/Data/AssetBundles_Windows" \
  --spec unity/Assets/Authored/yoohee/effects/spec.json

Unity -batchmode -nographics -quit -projectPath unity/ \
  -executeMethod Womenace.EditorTools.BuildGfl2Effects.Build \
  -source Assets/Authored/yoohee/effects \
  -output Assets/Prefabs/yoohee/dance -scale 1.2
```

`leave_out` in the spec drops two layers:

- `DM01_H/herat_M` in the aura is drawn by a shader that `Womenace/WeaponParticles` does not reproduce, and comes out as solid bars.
- `glow_H` in both floors is a white flash larger than the ally, which the ground cuts in half.
