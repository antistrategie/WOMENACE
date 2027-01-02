using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using WOMENACE.Editor;
using Object = UnityEngine.Object;

namespace Womenace.EditorTools
{
    // Builds the Missile Drone's two prefabs from what scripts/vfx/extract_gfl2_cutscene.py took out
    // of GFL2: "launch", its launch cutscene, which BuildGfl2Cutscene makes and this puts a sky and an
    // exhaust to, and "missile", the one that flies to its target. Run BuildGfl2Effects on the effects
    // first, since the missile carries the exhaust it builds.
    //
    //   Unity -batchmode -quit -projectPath unity/ \
    //     -executeMethod Womenace.EditorTools.BuildGfl2Effects.Build \
    //     -source Assets/Authored/missile_drone/effects -output Assets/Prefabs/missile_drone
    //   Unity -batchmode -quit -projectPath unity/ \
    //     -executeMethod Womenace.EditorTools.BuildMissileDrone.Build
    //
    // The launch brings its own sky: what a mission shows above its map is whatever the map's author
    // left there, and the camera looks level from far above it.
    public static class BuildMissileDrone
    {
        private const string Source = "Assets/Authored/missile_drone";
        private const string Output = "Assets/Prefabs/missile_drone";
        private const string Hud = "Assets/UI/missile_drone";
        private const string MissileMesh = "Missile_LOD0";
        private const string Ramp = "Assets/Authored/shared/ramps/ramp_weapon.png";
        private const float SkyRadius = 900f;
        // The strike hits five tiles across, 40 metres, where GFL2's blast is some 11 metres wide.
        private const float ExplosionScale = 3f;
        // Of the launch's own timeline, in which the motor lights after the missile has dropped clear.
        private const float MotorDelay = 0.9f;

        // Below the horizon, at it, and overhead.
        private static readonly Color Haze = new(0.50f, 0.57f, 0.62f);
        private static readonly Color Horizon = new(0.72f, 0.76f, 0.78f);
        private static readonly Color Zenith = new(0.20f, 0.33f, 0.50f);

        public static void Build()
        {
            foreach (var folder in new[] { Source + "/materials", Output }) Directory.CreateDirectory(folder);
            AssetDatabase.Refresh();
            var dronePaint = Paint("missile_drone", "Drone_a_01");
            var missilePaint = Paint("missile", "Missile");

            // The drone is seen for a second in its cutscene, so only its colour keeps the full size,
            // and the blast is seen from the drone's height or the tactical camera's.
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { Source }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                if (path.EndsWith("_d.png") || importer.maxTextureSize == 1024) continue;
                importer.maxTextureSize = 1024;
                importer.SaveAndReimport();
            }

            // The exhaust stands on the missile's one bone, as in GFL2. The missile that flies has no
            // bones, so there it stands where that bone is in the mesh.
            var launch = BuildGfl2Cutscene.Build(Source, "launch", part => part == MissileMesh ? missilePaint : dronePaint);
            var carried = launch.GetComponentsInChildren<SkinnedMeshRenderer>().Single(skin => skin.name == MissileMesh);
            var mesh = carried.sharedMesh;
            var bone = mesh.bindposes.Single().inverse;
            AddExhaust(carried.bones.Single(), Vector3.zero, Quaternion.identity, flying: false);
            AddSky(launch.transform);
            SavePrefab(launch, "launch");

            var missile = new GameObject("missile");
            var body = AddMesh(missile.transform, "missile", mesh, missilePaint);
            AddExhaust(body, bone.GetPosition(), bone.rotation, flying: true);
            SavePrefab(missile, "missile");

            var explosionPath = Output + "/explosion.prefab";
            var explosion = PrefabUtility.LoadPrefabContents(explosionPath);
            explosion.transform.localPosition = Vector3.zero;
            explosion.transform.localScale = Vector3.one * ExplosionScale;
            PrefabUtility.SaveAsPrefabAsset(explosion, explosionPath);
            PrefabUtility.UnloadPrefabContents(explosion);
            ImportHud();
            AssetDatabase.SaveAssets();
        }

        private static Material Paint(string name, string textures) =>
            BuildGfl2Cutscene.Save(Gfl2Materials.Doll("Womenace/DollToon", name, Source + "/textures", textures, Ramp),
                $"{Source}/materials/{name}.mat");

        // The display's pictures are thin strokes, drawn near their own size, so none is resized,
        // blended down or block compressed.
        private static void ImportHud()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { Hud }))
            {
                var importer = (TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GUIDToAssetPath(guid));
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
            }
        }

        private static Transform AddMesh(Transform parent, string name, Mesh mesh, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            return go.transform;
        }

        // The one in flight is lit from the start and smokes all the way, where the launch's is timed
        // to its cutscene.
        private static void AddExhaust(Transform missile, Vector3 position, Quaternion rotation, bool flying)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(Output + "/exhaust.prefab")
                ?? throw new InvalidOperationException("Build the effects before the prefabs.");
            var exhaust = Object.Instantiate(source, missile, false);
            exhaust.name = "exhaust";
            exhaust.transform.localPosition = position;
            exhaust.transform.localRotation = rotation;
            if (!flying) return;
            foreach (var particles in exhaust.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = particles.main;
                var name = particles.gameObject.name;
                // The flash of the motor lighting, which would fill the drone's camera.
                if (name == "baodian") particles.gameObject.SetActive(false);
                main.startDelay = Mathf.Max(0f, main.startDelay.constant - (name is "smoke" or "fire" ? 1.5f : MotorDelay + 0.05f));
                if (name is not ("smoke" or "fire")) continue;
                main.loop = true;
                main.maxParticles = 200;
                var emission = particles.emission;
                emission.rateOverTime = name == "smoke" ? 60f : 90f;
                // The drone's camera looks along the trail, so the smoke thins before it hides the target.
                main.startLifetime = name == "smoke" ? 0.7f : 0.3f;
            }
            var root = exhaust.GetComponent<ParticleSystem>().main;
            root.loop = true;
            root.stopAction = ParticleSystemStopAction.None;
        }

        private static void AddSky(Transform parent)
        {
            var dome = new Mesh { name = "sky" };
            const int rings = 24, sides = 32;
            var vertices = new Vector3[(rings + 1) * (sides + 1)];
            var colours = new Color[vertices.Length];
            var triangles = new int[rings * sides * 6];
            var t = 0;
            for (var ring = 0; ring <= rings; ring++)
            {
                var pitch = Mathf.Lerp(-90f, 90f, ring / (float)rings) * Mathf.Deg2Rad;
                var height = Mathf.Sin(pitch);
                for (var side = 0; side <= sides; side++)
                {
                    var yaw = side * 2f * Mathf.PI / sides;
                    var i = ring * (sides + 1) + side;
                    vertices[i] = new Vector3(Mathf.Cos(pitch) * Mathf.Sin(yaw), height, Mathf.Cos(pitch) * Mathf.Cos(yaw)) * SkyRadius;
                    colours[i] = height < 0f ? Color.Lerp(Horizon, Haze, -height * 3f) : Color.Lerp(Horizon, Zenith, Mathf.Sqrt(height));
                    if (ring == rings || side == sides) continue;
                    foreach (var corner in new[] { i, i + sides + 1, i + 1, i + 1, i + sides + 1, i + sides + 2 }) triangles[t++] = corner;
                }
            }
            dome.vertices = vertices;
            dome.colors = colours;
            dome.uv = vertices.Select(_ => new Vector2(0.5f, 0.5f)).ToArray();
            dome.triangles = triangles;
            dome.RecalculateNormals();
            dome.RecalculateBounds();
            // The sky and its clouds draw before every other see-through thing: the exhaust is
            // nearer than both, and the sky's middle is the camera itself.
            AddMesh(parent, "sky", BuildGfl2Cutscene.Save(dome, Source + "/meshes/sky.asset"), SkyMaterial("sky", null, 1f, 1f, 0f, 2950))
                .GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Puffs of GFL2's own smoke, all facing the camera, which looks along -Z throughout.
            var random = new System.Random(7);
            const int puffs = 26;
            var corners = new Vector3[puffs * 4];
            var uv = new Vector2[corners.Length];
            var tint = new Color[corners.Length];
            var faces = new int[puffs * 6];
            for (var i = 0; i < puffs; i++)
            {
                float Next(float from, float to) => Mathf.Lerp(from, to, (float)random.NextDouble());
                // Back to front, as they are drawn in the mesh's own order.
                var depth = Mathf.Lerp(620f, 130f, i / (puffs - 1f));
                var centre = new Vector3(depth * Next(-0.6f, 1.5f), depth * Next(-0.42f, -0.12f), depth);
                var half = depth * Next(0.10f, 0.22f);
                var turn = Next(0f, 2f * Mathf.PI);
                for (var c = 0; c < 4; c++)
                {
                    var angle = turn + c * Mathf.PI / 2f;
                    corners[i * 4 + c] = centre + new Vector3(Mathf.Cos(angle) * 1.5f, Mathf.Sin(angle), 0f) * half;
                    uv[i * 4 + c] = new Vector2(c is 0 or 3 ? 1f : 0f, c is 0 or 1 ? 1f : 0f);
                    tint[i * 4 + c] = new Color(1f, 1f, 1f, Mathf.Lerp(0.25f, 0.5f, i / (puffs - 1f)));
                }
                new[] { 0, 1, 2, 0, 2, 3 }.Select(c => i * 4 + c).ToArray().CopyTo(faces, i * 6);
            }
            var clouds = new Mesh { name = "clouds", vertices = corners, uv = uv, colors = tint, triangles = faces };
            clouds.RecalculateNormals();
            clouds.RecalculateBounds();
            var bank = AddMesh(parent, "clouds", BuildGfl2Cutscene.Save(clouds, Source + "/meshes/clouds.asset"),
                SkyMaterial("clouds", Source + "/effects/textures/smoke_057.png", 0.3f, 5f, 10f, 2960));
            bank.localRotation = Quaternion.Euler(0f, 180f, 0f);
            bank.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static Material SkyMaterial(string name, string texture, float contrast, float source, float destination, int queue)
        {
            var material = new Material(Gfl2Materials.FindShader("Womenace/WeaponParticles")) { name = name, renderQueue = queue };
            if (texture != null) material.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(texture));
            material.SetFloat("_ExposureWeight", 0f);
            // The smoke is grey to black, and a low power brings all of it up to a cloud's white.
            material.SetFloat("_Contrast", contrast);
            material.SetFloat("_SourceBlend", source);
            material.SetFloat("_DestinationBlend", destination);
            return BuildGfl2Cutscene.Save(material, $"{Source}/materials/{name}.mat");
        }

        private static void SavePrefab(GameObject root, string name)
        {
            try
            {
                if (root.GetComponentsInChildren<Renderer>(true).Any(r => r.sharedMaterials.Length == 0 || r.sharedMaterials.Any(m => m == null)))
                    throw new InvalidOperationException("Null renderer material in " + name);
                PrefabUtility.SaveAsPrefabAsset(root, $"{Output}/{name}.prefab", out var saved);
                if (!saved) throw new IOException("Could not save " + name);
                Debug.Log($"Womenace BuildMissileDrone: {name}, {root.GetComponentsInChildren<Transform>(true).Length} nodes");
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
