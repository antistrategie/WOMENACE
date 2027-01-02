using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Womenace.EditorTools
{
    // Builds a GFL2 cutscene from the source.json that scripts/vfx/extract_gfl2_cutscene.py writes
    // beside its spec: GFL2's own skeleton with the meshes skinned to it, and one Animator on the
    // root whose one state, "play", holds every clip of the cutscene, the camera's among them. The
    // code that plays it is Gfl2Cutscene. A disabled Camera on the node named "camera" carries the
    // lens. Meshes, the clip and its controller are saved under the source directory.
    //
    // A builder of the cutscene's own calls Build, adds what the scene needs around it and saves
    // the prefab.
    public static class BuildGfl2Cutscene
    {
        private const string CameraNode = "camera";
        private const string State = "play";

        [Serializable] private sealed class Source
        {
            public float length;
            public float fieldOfView;
            public Node[] nodes;
            public Skin[] renderers;
            public MeshSource[] meshes;
            public Curve[] curves;
        }

        [Serializable] private sealed class Node
        {
            public string path;
            public Vector3 position;
            public Quaternion rotation;
            public Vector3 scale;
        }

        [Serializable] private sealed class Skin
        {
            public string path;
            public string mesh;
            public string[] bones;
            public string rootBone;
        }

        [Serializable] private sealed class MeshSource
        {
            public string name;
            public Vector3[] vertices;
            public Vector3[] normals;
            public Vector2[] uv;
            public int[] boneIndices;
            public float[] boneWeights;
            public Pose[] bindPoses;
            public Submesh[] submeshes;
        }

        [Serializable] private sealed class Pose { public float[] values; }
        [Serializable] private sealed class Submesh { public int[] triangles; }

        [Serializable] private sealed class Curve
        {
            public string path;
            public string property;
            public Key[] keys;
        }

        [Serializable] private sealed class Key
        {
            public float time;
            public float value;
            public float inSlope;
            public float outSlope;
        }

        // `material` gives each renderer its material, by the renderer's name. The caller destroys
        // the object once it is saved.
        public static GameObject Build(string directory, string name, Func<string, Material> material)
        {
            var source = JsonUtility.FromJson<Source>(File.ReadAllText(directory + "/source.json"));
            Directory.CreateDirectory(directory + "/meshes");
            AssetDatabase.Refresh();

            var root = new GameObject(name);
            var nodes = new Dictionary<string, Transform> { [""] = root.transform };
            // A node's parent comes before it. The root stands where the code puts it, not where
            // GFL2's scene has it.
            foreach (var node in source.nodes.Where(node => node.path != ""))
            {
                var cut = node.path.LastIndexOf('/');
                var transform = new GameObject(node.path.Substring(cut + 1)).transform;
                transform.SetParent(nodes[cut < 0 ? "" : node.path.Substring(0, cut)], false);
                transform.localPosition = node.position;
                transform.localRotation = node.rotation;
                transform.localScale = node.scale;
                nodes[node.path] = transform;
            }

            var lens = nodes[CameraNode].gameObject.AddComponent<Camera>();
            lens.enabled = false;
            lens.fieldOfView = source.fieldOfView;

            var meshes = source.meshes.ToDictionary(mesh => mesh.name, mesh => MakeMesh(mesh, directory));
            foreach (var skin in source.renderers)
            {
                var renderer = nodes[skin.path].gameObject.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = meshes[skin.mesh];
                renderer.bones = skin.bones.Select(bone => nodes[bone]).ToArray();
                renderer.rootBone = nodes[skin.rootBone];
                renderer.sharedMaterials = Enumerable.Repeat(material(renderer.name), meshes[skin.mesh].subMeshCount).ToArray();
                // A bone may carry part of a mesh far from where the mesh was modelled.
                renderer.updateWhenOffscreen = true;
            }

            var animator = root.AddComponent<Animator>();
            animator.runtimeAnimatorController = MakeController(source, directory, name);
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            return root;
        }

        private static Mesh MakeMesh(MeshSource source, string directory)
        {
            var mesh = new Mesh
            {
                name = source.name, vertices = source.vertices, normals = source.normals, uv = source.uv,
                subMeshCount = source.submeshes.Length,
            };
            for (var i = 0; i < source.submeshes.Length; i++)
                mesh.SetTriangles(source.submeshes[i].triangles, i);
            var weights = new BoneWeight[source.vertices.Length];
            for (var i = 0; i < weights.Length; i++)
                weights[i] = new BoneWeight
                {
                    boneIndex0 = source.boneIndices[i * 4], weight0 = source.boneWeights[i * 4],
                    boneIndex1 = source.boneIndices[i * 4 + 1], weight1 = source.boneWeights[i * 4 + 1],
                    boneIndex2 = source.boneIndices[i * 4 + 2], weight2 = source.boneWeights[i * 4 + 2],
                    boneIndex3 = source.boneIndices[i * 4 + 3], weight3 = source.boneWeights[i * 4 + 3],
                };
            mesh.boneWeights = weights;
            mesh.bindposes = source.bindPoses.Select(pose =>
            {
                var matrix = new Matrix4x4();
                for (var i = 0; i < 16; i++)
                    matrix[i / 4, i % 4] = pose.values[i];
                return matrix;
            }).ToArray();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return Save(mesh, $"{directory}/meshes/{source.name}.asset");
        }

        private static AnimatorController MakeController(Source source, string directory, string name)
        {
            var clip = new AnimationClip { name = name, frameRate = 60f };
            foreach (var curve in source.curves)
            {
                var keys = curve.keys.Select(key => new Keyframe(key.time, key.value, key.inSlope, key.outSlope)).ToArray();
                var binding = EditorCurveBinding.FloatCurve(curve.path, typeof(Transform), curve.property);
                AnimationUtility.SetEditorCurve(clip, binding, new AnimationCurve(keys));
            }
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = false;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            if (Mathf.Abs(clip.length - source.length) > 0.01f)
                throw new InvalidOperationException($"{name} plays for {clip.length} s, where GFL2's lasts {source.length} s");
            clip = Save(clip, $"{directory}/{name}.anim");

            var path = $"{directory}/{name}.controller";
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if (controller == null)
            {
                controller = AnimatorController.CreateAnimatorControllerAtPath(path);
                controller.layers[0].stateMachine.AddState(State);
            }
            controller.layers[0].stateMachine.states.Single(state => state.state.name == State).state.motion = clip;
            EditorUtility.SetDirty(controller);
            return controller;
        }

        // Overwrites in place, so what refers to the asset keeps its reference.
        internal static T Save<T>(T value, string path) where T : Object
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(value, path);
                return value;
            }
            EditorUtility.CopySerialized(value, existing);
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(value);
            return existing;
        }
    }
}
