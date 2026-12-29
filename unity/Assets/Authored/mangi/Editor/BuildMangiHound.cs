using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace WOMENACE.Editor
{
    // Bakes GFL2's Mecha-Hound into a prefab on the construct animator contract, through
    // BuildTitan's helpers. The Mangi infantry are humanoid and come from Jiangyu's BakeHumanoid.
    //
    // The source FBX is the export of the GFL2 prefab with only the clips its controller plays.
    //
    //   Unity -batchmode -nographics -quit -projectPath unity \
    //     -executeMethod WOMENACE.Editor.BuildMangiHound.Build
    public static class BuildMangiHound
    {
        // Takes the export to GFL2 metres times the dolls' 1.2 world factor. The template's Scale
        // sizes the hound in the game.
        private const float ImportScale = 124.59095f;
        // The run covers 4.2 m/s at the size the template gives it, and MENACE moves the unit at 6
        // to 8 m/s.
        private const float RunRate = 2f;
        // The hound wears the Mechanist's texture set.
        private const string TextureSet = "c_AELG_ExecutionSquadMachinist_slg";

        public static void Build() => EditorApplication.Exit(Bake() ? 0 : 1);

        private static bool Bake()
        {
            const string fbx = "Assets/Authored/mangi/hound/mangi_hound.fbx";
            const string animDir = "Assets/Prefabs/mangi/_bake/hound";
            const string matDir = "Assets/Prefabs/mangi/_bake/materials";
            const string prefabDir = "Assets/Prefabs/mangi/hound";
            try
            {
                BakeAssets.EnsureFolder(animDir);
                BakeAssets.EnsureFolder(matDir);
                BakeAssets.EnsureFolder(prefabDir);

                var imp = (ModelImporter)AssetImporter.GetAtPath(fbx);
                if (imp == null) { Debug.LogError("hound: FBX not found at " + fbx); return false; }
                imp.animationType = ModelImporterAnimationType.Generic;
                imp.importAnimation = true;
                imp.materialImportMode = ModelImporterMaterialImportMode.None;
                imp.useFileScale = true;
                imp.globalScale = ImportScale;
                var defs = imp.defaultClipAnimations;
                foreach (var c in defs) c.loopTime = Is(c.name, "Idle") || Is(c.name, "Run");
                imp.clipAnimations = defs;
                AssetDatabase.ImportAsset(fbx, ImportAssetOptions.ForceUpdate);
                Debug.Log($"hound: baked height {BuildTitan.MeasureHeight(fbx):F3}");

                // Built before the prefab is put together, since building it imports its textures
                // and that can reimport the FBX under an instance.
                var material = BuildMaterial(matDir);

                var clips = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<AnimationClip>()
                    .Where(c => !c.name.StartsWith("__preview", StringComparison.Ordinal)).ToList();
                AnimationClip Find(string slot) => clips.FirstOrDefault(c => Is(c.name, slot))
                    ?? throw new InvalidOperationException($"no {slot} clip among {string.Join(", ", clips.Select(c => c.name))}");
                // GFL2 keys travel on the root bone, and MENACE owns the tile move.
                AnimationClip Local(string slot, bool loop) => BuildTitan.MakeInPlace(Find(slot), animDir, "mangi_hound_" + slot, loop);

                var inst = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(fbx));
                try
                {
                    inst.name = "mangi_hound";
                    var anim = inst.GetComponent<Animator>();
                    if (anim == null) anim = inst.AddComponent<Animator>();
                    anim.runtimeAnimatorController = BuildController($"{animDir}/mangi_hound.controller", Find("Idle"), Local);
                    anim.applyRootMotion = false;
                    var avatar = AvatarBuilder.BuildGenericAvatar(inst, "");
                    avatar.name = "mangi_hound_avatar";
                    AssetDatabase.CreateAsset(avatar, $"{animDir}/mangi_hound_avatar.asset");
                    anim.avatar = avatar;

                    foreach (var smr in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        smr.sharedMaterials = Enumerable.Repeat(material, smr.sharedMesh.subMeshCount).ToArray();
                        // Ripped skins carry bad local bounds and get frustum culled.
                        smr.updateWhenOffscreen = true;
                        // The character import leaves some renderers on an HDRP decal layer.
                        smr.renderingLayerMask = 1;
                    }

                    // The hound has no gun, so its bite applies from its own body. Self-centred
                    // skills (MuzzleType Damage) apply from a child named "damage".
                    var body = inst.GetComponentsInChildren<Transform>(true).First(t => t.name == "Root_M");
                    foreach (var anchor in new[] { "muzzle", "damage" })
                        new GameObject(anchor).transform.SetParent(body, false);

                    PrefabUtility.SaveAsPrefabAsset(inst, prefabDir + "/main.prefab");
                }
                finally { UnityEngine.Object.DestroyImmediate(inst); }
                AssetDatabase.SaveAssets();
                Debug.Log($"hound: wrote {prefabDir}/main.prefab");
                return true;
            }
            catch (Exception ex) { Debug.LogError("BuildMangiHound failed: " + ex); return false; }
        }

        private static bool Is(string take, string slot) =>
            BuildTitan.ClipKey(take).EndsWith("_slg_" + slot, StringComparison.OrdinalIgnoreCase);

        private static AnimatorController BuildController(string path, AnimationClip idleClip, Func<string, bool, AnimationClip> clip)
        {
            var ac = AnimatorController.CreateAnimatorControllerAtPath(path);
            // Every parameter the construct driver writes, so no Set call misses.
            foreach (var (name, type) in new[]
            {
                ("Speed", AnimatorControllerParameterType.Float),
                ("Movement_Initialized", AnimatorControllerParameterType.Bool),
                ("Aiming", AnimatorControllerParameterType.Bool),
                ("Hit", AnimatorControllerParameterType.Trigger),
                ("Vault", AnimatorControllerParameterType.Trigger),
                ("Overloaded", AnimatorControllerParameterType.Bool),
                ("Rotation", AnimatorControllerParameterType.Float),
                ("Shoot_Single", AnimatorControllerParameterType.Trigger),
                ("Special_Attack_1", AnimatorControllerParameterType.Trigger),
                ("Special_Attack_2", AnimatorControllerParameterType.Trigger),
                // DeathBehaviour DeathAnimations fires this trigger and nothing else
                // (ElementAnimator.OnDeath, the ON_DEATH_ID hash).
                ("OnDeath", AnimatorControllerParameterType.Trigger),
            })
                ac.AddParameter(name, type);
            var sm = ac.layers[0].stateMachine;

            AnimatorState State(string name, Motion motion)
            {
                var s = sm.AddState(name);
                s.motion = motion;
                return s;
            }
            void T(AnimatorState from, AnimatorState to, AnimatorConditionMode mode, float value, string parameter, float blend = 0.15f)
            {
                var t = from.AddTransition(to);
                t.hasExitTime = false;
                t.duration = blend;
                t.AddCondition(mode, value, parameter);
            }
            void Exit(AnimatorState from, AnimatorState to, float at)
            {
                var t = from.AddTransition(to);
                t.hasExitTime = true;
                t.exitTime = at;
                t.duration = 0.15f;
            }
            void Any(AnimatorState to, string trigger, float blend)
            {
                var t = sm.AddAnyStateTransition(to);
                t.hasExitTime = false;
                t.duration = blend;
                t.canTransitionToSelf = false;
                t.AddCondition(AnimatorConditionMode.If, 0, trigger);
            }

            // Born is the hound's drop-in hop, played as it spawns.
            var entry = State("Entry", clip("Born", false));
            sm.defaultState = entry;
            var idle = State("Idle", idleClip);
            Exit(entry, idle, 0.95f);
            var move = State("Move", clip("Run", true));
            move.speed = RunRate;
            T(idle, move, AnimatorConditionMode.Greater, 0.1f, "Speed", 0.2f);
            T(move, idle, AnimatorConditionMode.Less, 0.1f, "Speed", 0.2f);
            // Selecting a skill sets Aiming, so the ready pose loops.
            var aim = State("Aim", idleClip);
            T(idle, aim, AnimatorConditionMode.If, 0, "Aiming");
            T(aim, idle, AnimatorConditionMode.IfNot, 0, "Aiming");
            // StandFire is its pounce.
            var fire = State("Fire", clip("StandFire", false));
            Any(fire, "Shoot_Single", 0.08f);
            Exit(fire, aim, 0.95f);
            var hit = State("Hit", clip("KnockBack", false));
            T(idle, hit, AnimatorConditionMode.If, 0, "Hit", 0.05f);
            T(aim, hit, AnimatorConditionMode.If, 0, "Hit", 0.05f);
            Exit(hit, idle, 0.9f);
            var overload = State("Overload", clip("Stun", true));
            T(idle, overload, AnimatorConditionMode.If, 0, "Overloaded");
            T(overload, idle, AnimatorConditionMode.IfNot, 0, "Overloaded");
            var turnR = State("TurnR", clip("TurnR_90", false));
            var turnL = State("TurnL", clip("TurnL_90", false));
            T(idle, turnR, AnimatorConditionMode.Greater, 0.5f, "Rotation");
            T(idle, turnL, AnimatorConditionMode.Less, -0.5f, "Rotation");
            Exit(turnR, idle, 0.85f);
            Exit(turnL, idle, 0.85f);
            Any(State("Death", clip("Die", false)), "OnDeath", 0.1f);
            return ac;
        }

        private static Material BuildMaterial(string dir)
        {
            const string textures = "Assets/Authored/mangi/textures/" + TextureSet;
            var shader = Shader.Find("Menace/character") ?? Shader.Find("Standard");
            var mask = Gfl2Materials.MatteMask(dir + "/mangi_matte_mask.asset", 40);
            var alb = BakeAssets.LoadTex(textures + "_d.png", sRGB: true, isNormal: false);
            var nrm = BakeAssets.LoadTex(textures + "_n.png", sRGB: false, isNormal: true);
            var mat = Gfl2Materials.Menace(shader, "mangi_" + TextureSet, alb, nrm, mask);
            AssetDatabase.CreateAsset(mat, $"{dir}/{mat.name}.mat");
            return mat;
        }
    }
}
