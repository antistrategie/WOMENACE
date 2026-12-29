using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace WOMENACE.Editor
{
    // The Mangi jeep, from the FBXs in Assets/Authored/mangi/jeep. Its roof hatch stands open under
    // a turning ring, and one of its seats is on the gun.
    //
    //   Unity -batchmode -projectPath unity -executeMethod WOMENACE.Editor.BuildMangiJeep.Build
    //
    // BakeVehicle does the vehicle itself. This adds what it does not know of: seats and slots
    // that stand upright at scale 1, since the game parents soldiers and weapons to them as they
    // are, the colliders, the side doors, the points soldiers get in and out at, the clips a humanoid
    // body gets out with and mans the gun with, and the wreck. Element.Create looks up rotator/mesh and
    // rotator/mesh_destroyed by name, and only a vehicle with both shows its wreck on death. The
    // game then moves the gun to the slot of the same name on the wreck.
    public static class BuildMangiJeep
    {
        private const string Dir = "Assets/Authored/mangi/jeep";
        private const string Out = "Assets/Prefabs/mangi";
        private const float Length = 6.18f;

        // How far a side door swings. It stands clear of the soldier who steps out behind it.
        private const float DoorAngle = 88f;
        private const float DoorTime = 0.3f;

        public static void Build()
        {
            try
            {
                Bake("mangi_jeep_gunner", "jeep_gunner");
                AssetDatabase.SaveAssets();
                EditorApplication.Exit(0);
            }
            catch (Exception ex) { Debug.LogError("BuildMangiJeep failed: " + ex); EditorApplication.Exit(1); }
        }

        internal static void Bake(string fbx, string variant)
        {
            var manifest = Path.Combine(Path.GetTempPath(), fbx + "_materials.json");
            File.WriteAllText(manifest, Manifest());
            var bake = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Jiangyu.Mod.BakeVehicle")).First(t => t != null)
                .GetMethod("Bake", BindingFlags.NonPublic | BindingFlags.Static);
            var none = new string[0];
            bake.Invoke(null, new object[] { $"{Dir}/{fbx}.fbx", "mangi/" + variant, Length, "jeep_move", null, null,
                "DoorsOut", 2f, 0.05f, "Assets/Prefabs", none, manifest, null, none, none, null, null });

            var path = $"{Out}/{variant}/main.prefab";
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                foreach (var node in root.GetComponentsInChildren<Transform>(true).Where(IsMarker))
                {
                    node.rotation = Quaternion.identity;
                    node.localScale = Vector3.one;
                    var s = node.lossyScale;
                    node.localScale = new Vector3(1f / s.x, 1f / s.y, 1f / s.z);
                }
                var rotator = root.transform.Find("rotator");
                Box(rotator, new Vector3(0f, 1.05f, -0.27f), new Vector3(2.8f, 1.3f, 6f));
                Box(rotator, new Vector3(0f, 2.05f, -0.4f), new Vector3(2.4f, 0.8f, 2.1f));
                Wreck(rotator, fbx + "_wreck", variant);
                Doors(rotator.Find("mesh"), variant);
                DoorPoints(rotator);
                Carry(rotator, "exit_controller", ExitController());
                Carry(rotator, "gunner_controller", GunnerController());
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        // Each side door has a layer and a Bool of its own (DoorFL, DoorFR, DoorBL, DoorBR), since
        // an open rear door stands in the way out of the front one.
        private static void Doors(Transform mesh, string variant)
        {
            var controller = (AnimatorController)mesh.GetComponent<Animator>().runtimeAnimatorController;
            foreach (var side in new[] { "FL", "FR", "BL", "BR" })
            {
                var bone = mesh.GetComponentsInChildren<Transform>(true).Single(t => t.name == "Door_" + side);
                var path = AnimationUtility.CalculateTransformPath(bone, mesh);
                var turn = Quaternion.AngleAxis(side[1] == 'L' ? DoorAngle : -DoorAngle, Vector3.up);
                var open = Quaternion.Inverse(bone.parent.rotation) * turn * bone.rotation;
                AnimationClip Pose(string name, Quaternion q)
                {
                    var file = $"{Out}/{variant}/door_{side.ToLowerInvariant()}_{name}.anim";
                    var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(file);
                    if (clip == null) AssetDatabase.CreateAsset(clip = new AnimationClip(), file);
                    clip.ClearCurves();
                    foreach (var (axis, value) in new[] { ("x", q.x), ("y", q.y), ("z", q.z), ("w", q.w) })
                        clip.SetCurve(path, typeof(Transform), "localRotation." + axis, AnimationCurve.Constant(0f, 0.1f, value));
                    EditorUtility.SetDirty(clip);
                    return clip;
                }

                var parameter = "Door" + side;
                if (controller.parameters.All(p => p.name != parameter)) controller.AddParameter(parameter, AnimatorControllerParameterType.Bool);
                var old = Array.FindIndex(controller.layers, l => l.name == parameter);
                if (old >= 0) controller.RemoveLayer(old);
                var sm = new AnimatorStateMachine { name = parameter, hideFlags = HideFlags.HideInHierarchy };
                AssetDatabase.AddObjectToAsset(sm, controller);
                controller.AddLayer(new AnimatorControllerLayer { name = parameter, defaultWeight = 1f, stateMachine = sm });
                var shut = sm.AddState("Shut");
                shut.motion = Pose("shut", bone.localRotation);
                var opened = sm.AddState("Open");
                opened.motion = Pose("open", open);
                sm.defaultState = shut;
                void T(AnimatorState a, AnimatorState b, AnimatorConditionMode m)
                {
                    var t = a.AddTransition(b);
                    t.hasExitTime = false;
                    t.duration = DoorTime;
                    t.AddCondition(m, 0, parameter);
                }
                T(shut, opened, AnimatorConditionMode.If);
                T(opened, shut, AnimatorConditionMode.IfNot);
            }
            EditorUtility.SetDirty(controller);
        }

        // VehicleDoorComp looks for door01 to door08 under a node named transforms. It stands beside
        // the mesh, so the points stay when the wreck takes the mesh's place.
        private static void DoorPoints(Transform rotator)
        {
            var parent = new GameObject("transforms").transform;
            parent.SetParent(rotator, false);
            foreach (var point in rotator.Find("mesh").GetComponentsInChildren<Transform>(true).Where(IsDoorPoint).OrderBy(p => p.name, StringComparer.Ordinal).ToArray())
            {
                var at = point.position;
                point.SetParent(parent, false);
                point.localScale = Vector3.one;
                var side = Mathf.Abs(at.x) > 1f;
                point.SetPositionAndRotation(new Vector3(at.x, 0f, at.z), Quaternion.LookRotation(side ? new Vector3(Mathf.Sign(at.x), 0f, 0f) : Vector3.back));
            }
        }

        // The dolls' and vanilla soldiers' bodies are humanoid, and share clips which
        // ExtractHumanoidClips makes from the Mangi's own. Their controllers ride on nodes of the
        // jeep, where JeepExits and GunnerMountSystem find them.
        private static void Carry(Transform rotator, string name, AnimatorController controller)
        {
            var node = new GameObject(name);
            node.transform.SetParent(rotator, false);
            var animator = node.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.enabled = false;
            node.SetActive(false);
        }

        // Emptied and filled again in place, so that its GUID stays.
        private static AnimatorController Emptied(string name)
        {
            var file = $"{Out}/_bake/{name}.controller";
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(file);
            if (controller == null) return AnimatorController.CreateAnimatorControllerAtPath(file);
            foreach (var old in controller.layers[0].stateMachine.states) controller.layers[0].stateMachine.RemoveState(old.state);
            foreach (var tree in AssetDatabase.LoadAllAssetsAtPath(file).OfType<BlendTree>().ToArray()) UnityEngine.Object.DestroyImmediate(tree, true);
            foreach (var parameter in controller.parameters) controller.RemoveParameter(parameter);
            return controller;
        }

        private static AnimationClip HumanoidClip(string path)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{Dir}/{path}.anim");
            if (clip == null) throw new InvalidOperationException("no humanoid clip " + path);
            return clip;
        }

        // The gunner's rest, aim and fire, each tilted with the gun. HumanoidGunner puts the hands on the
        // handles after it.
        private static AnimatorController GunnerController()
        {
            var controller = Emptied("jeep_gunner_human");
            controller.AddParameter("GunAim", AnimatorControllerParameterType.Bool);
            controller.AddParameter("GunFire", AnimatorControllerParameterType.Trigger);
            controller.AddParameter("GunPitch", AnimatorControllerParameterType.Float);
            var sm = controller.layers[0].stateMachine;
            AnimatorState Blend(string stateName, string slot)
            {
                var tree = new BlendTree { name = stateName, blendParameter = "GunPitch", useAutomaticThresholds = false, hideFlags = HideFlags.HideInHierarchy };
                AssetDatabase.AddObjectToAsset(tree, controller);
                foreach (var (tilt, degrees) in new[] { ("down", -12f), ("level", 0f), ("up", 15f) })
                    tree.AddChild(HumanoidClip($"gunner/Gunner_{slot}_{tilt}"), degrees);
                var state = sm.AddState(stateName);
                state.motion = tree;
                return state;
            }
            var rest = Blend("Gunner_Idle", "idle");
            var aim = Blend("Gunner_Aim", "aim");
            var fire = Blend("Gunner_Fire", "fire");
            sm.defaultState = rest;
            void T(AnimatorState from, AnimatorState to, AnimatorConditionMode mode, string parameter, float time)
            {
                var t = from.AddTransition(to);
                t.hasExitTime = false;
                t.duration = time;
                t.AddCondition(mode, 0, parameter);
            }
            T(rest, aim, AnimatorConditionMode.If, "GunAim", 0.2f);
            T(aim, rest, AnimatorConditionMode.IfNot, "GunAim", 0.2f);
            foreach (var from in new[] { rest, aim, fire }) T(from, fire, AnimatorConditionMode.If, "GunFire", 0.03f);
            var done = fire.AddTransition(aim);
            done.hasExitTime = true;
            done.exitTime = 0.95f;
            done.duration = 0.05f;
            EditorUtility.SetDirty(controller);
            return controller;
        }

        private static AnimatorController ExitController()
        {
            var controller = Emptied("jeep_exit");
            // The game sets the hand on the weapon in its IK pass.
            var layers = controller.layers;
            layers[0].iKPass = true;
            controller.layers = layers;
            var sm = controller.layers[0].stateMachine;
            foreach (var name in new[] { "Exit_left", "Exit_right", "Exit_hop_back", "Exit_hop_front" })
            {
                var state = sm.AddState(name);
                state.motion = HumanoidClip("exit/" + name);
                // Bodies differ in thigh and shin, and this keeps each one's soles on the ground.
                state.iKOnFeet = true;
            }
            EditorUtility.SetDirty(controller);
            return controller;
        }

        private static bool IsDoorPoint(Transform t) => t.name.StartsWith("door0", StringComparison.Ordinal);

        private static void Wreck(Transform rotator, string fbx, string variant)
        {
            // The Animator goes down with what it drives, so its clips' paths still hold.
            var mesh = new GameObject("mesh").transform;
            mesh.SetParent(rotator, false);
            foreach (var child in rotator.Cast<Transform>().Where(c => c != mesh).ToArray())
                child.SetParent(mesh, false);
            var old = rotator.GetComponent<Animator>();
            var animator = mesh.gameObject.AddComponent<Animator>();
            EditorUtility.CopySerialized(old, animator);
            UnityEngine.Object.DestroyImmediate(old);

            var source = $"{Dir}/{fbx}.fbx";
            var importer = (ModelImporter)AssetImporter.GetAtPath(source);
            importer.useFileScale = false;
            importer.globalScale = 1f;
            importer.animationType = ModelImporterAnimationType.Generic;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.importAnimation = true;
            importer.SaveAndReimport();

            var parent = new GameObject("mesh_destroyed").transform;
            parent.SetParent(rotator, false);
            var wreck = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(source), parent, false);
            wreck.name = fbx;
            foreach (var node in wreck.GetComponentsInChildren<Transform>(true).Where(IsMarker))
            {
                node.rotation = Quaternion.identity;
                node.localScale = Vector3.one;
                var s = node.lossyScale;
                node.localScale = new Vector3(1f / s.x, 1f / s.y, 1f / s.z);
            }

            var dir = $"{Out}/{variant}";
            var body = wreck.GetComponentInChildren<SkinnedMeshRenderer>(true);
            body.sharedMaterials = new[] { Material(dir, "mangi_jeep_burnt"), Material(dir, "mangi_jeep_dark") };
            // The door ends well away from the body, outside the bounds of the intact pose.
            var bounds = body.localBounds;
            bounds.Expand(bounds.size.magnitude);
            body.localBounds = bounds;

            var clip = AssetDatabase.LoadAllAssetsAtPath(source).OfType<AnimationClip>().Single(c => !c.name.StartsWith("__preview", StringComparison.Ordinal));
            var controllerPath = $"{dir}/wreck.controller";
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
            if (controller == null)
            {
                controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
                controller.layers[0].stateMachine.AddState("Destroyed");
            }
            controller.layers[0].stateMachine.states[0].state.motion = clip;
            EditorUtility.SetDirty(controller);
            var collapse = wreck.GetComponent<Animator>();
            if (collapse == null) collapse = wreck.AddComponent<Animator>();
            collapse.runtimeAnimatorController = controller;
            collapse.applyRootMotion = false;
            parent.gameObject.SetActive(false);
        }

        // The wreck wears the baked body's own material with the burnt maps in it.
        private static Material Material(string dir, string name)
        {
            var path = $"{dir}/wreck_{name}.mat";
            var body = AssetDatabase.LoadAssetAtPath<Material>($"{dir}/baked_mangi_jeep.mat");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) AssetDatabase.CreateAsset(mat = new Material(body), path);
            else mat.CopyPropertiesFromMaterial(body);
            var burnt = name == "mangi_jeep_burnt";
            var colour = Texture(burnt ? name + "_d" : name, true);
            var mask = Texture(name + "_mask", false);
            foreach (var p in new[] { "_BaseColorMap", "_BaseMap", "_MainTex" }) if (mat.HasProperty(p)) mat.SetTexture(p, colour);
            if (mat.HasProperty("_MaskMap")) mat.SetTexture("_MaskMap", mask);
            if (!burnt && mat.HasProperty("_NormalMap")) mat.SetTexture("_NormalMap", null);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Texture2D Texture(string name, bool colour)
        {
            var path = $"{Dir}/textures/{name}.png";
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            if (importer.sRGBTexture != colour) { importer.sRGBTexture = colour; importer.SaveAndReimport(); }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static bool IsMarker(Transform t) =>
            t.name.StartsWith("mount_", StringComparison.Ordinal) || t.name.StartsWith("chassis_mount", StringComparison.Ordinal)
            || t.name == "damage" || IsDoorPoint(t) || t.name == "exhaust01";

        private static void Box(Transform parent, Vector3 centre, Vector3 size)
        {
            var box = parent.gameObject.AddComponent<BoxCollider>();
            box.center = centre;
            box.size = size;
        }

        private static string Manifest()
        {
            const string t = Dir + "/textures/s_common_JeepPC01_y01_";
            string Entry(string name) => $"{{\"name\":\"{name}\",\"base\":\"{t}d.png\",\"normal\":\"{t}n.png\",\"mask\":\"{t}mask.png\"}}";
            var entries = Entry("mangi_jeep") + "," + Entry("mangi_jeep_glass");
            entries += $",{{\"name\":\"mangi_jeep_dark\",\"base\":\"{Dir}/textures/mangi_jeep_dark.png\",\"mask\":\"{Dir}/textures/mangi_jeep_dark_mask.png\"}}";
            return $"{{\"materials\":[{entries}]}}";
        }
    }
}
