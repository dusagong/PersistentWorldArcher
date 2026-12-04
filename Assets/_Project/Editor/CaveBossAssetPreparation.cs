using System;
using System.IO;
using System.Linq;
using PersistentWorld.Networking;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PersistentWorld.Editor
{
    public sealed class AbyssTextureImporter : AssetPostprocessor
    {
        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith("Assets/_Project/Resources/Boss/Abyss/", StringComparison.Ordinal) && !assetPath.EndsWith("/material3.png", StringComparison.Ordinal) && !assetPath.EndsWith("/Portraits/Abyss.png", StringComparison.Ordinal)) return;
            var t = (TextureImporter)assetImporter;
            t.textureType = TextureImporterType.Sprite; t.spriteImportMode = SpriteImportMode.Single;
            t.isReadable = true; t.mipmapEnabled = false; t.alphaIsTransparency = true;
            t.textureCompression = TextureImporterCompression.Uncompressed; t.maxTextureSize = 4096;
            t.npotScale = TextureImporterNPOTScale.None; t.wrapMode = TextureWrapMode.Clamp;
            t.filterMode = assetPath.Contains("Environment") || assetPath.Contains("Chamber") || assetPath.Contains("material3") ? FilterMode.Point : FilterMode.Bilinear;
        }
    }
    public static class CaveBossAssetPreparation
    {
        [MenuItem("Tools/Persistent World/Dungeon/Prepare Cave Three Assets and World")]
        public static void RunBatch()
            => Prepare(false);
        public static void RunMapPreviewBatch()
            => Prepare(true);
        private static void Prepare(bool preview)
        {
            try
            {
                PrepareInEditor();
                if (preview) CaptureMap();
                Debug.Log("CAVE_BOSS_PREPARE_OK");
                if (Application.isBatchMode) EditorApplication.Exit(0);
            }
            catch (Exception e) { Debug.LogException(e); if (Application.isBatchMode) EditorApplication.Exit(1); else throw; }
        }
        public static void PrepareInEditor()
        {
            GenerateMasks(); AssetDatabase.Refresh();
            CaveBossFloorBuilder.Build();
            IntegrateExistingWorld();
        }
        private static void CaptureMap()
        {
            EditorSceneManager.OpenScene(CaveBossFloorBuilder.ScenePath);
            var camera = Camera.main;
            camera.transform.position = new Vector3(0, 2.25f, -10); camera.orthographicSize = 10.5f;
            var target = RenderTexture.GetTemporary(1280, 960, 24);
            var old = RenderTexture.active;
            var image = new Texture2D(1280, 960, TextureFormat.RGBA32, false);
            try
            {
                camera.targetTexture = target; camera.Render(); RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, 1280, 960), 0, 0); image.Apply();
                Directory.CreateDirectory("Library/Validation/CaveBoss");
                File.WriteAllBytes("Library/Validation/CaveBoss/ChamberApplied.png", image.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = null; RenderTexture.active = old; RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.DestroyImmediate(image);
            }
        }
        private static void GenerateMasks()
        {
            const int n = 256;
            var texture = new Texture2D(n * 6, n, TextureFormat.RGBA32, false);
            var pixels = new Color32[n * 6 * n];
            for (int cell = 0; cell < 6; cell++) for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            {
                float u = (x + .5f) / n, v = (y + .5f) / n;
                Vector2 q = new(u * 2 - 1, v * 2 - 1); float r = q.magnitude;
                bool inside = false; float alpha = .45f;
                if (cell == 0) { float angle = Mathf.Abs(Mathf.Atan2(q.y, q.x) * Mathf.Rad2Deg); inside = r <= 1 && angle <= 70; if (r > .96f || angle > 68) alpha = 1; }
                else if (cell == 1) { inside = r <= 1 && r >= 1.8f / 4.6f; if (r > .96f || r < .43f) alpha = 1; }
                else if (cell == 2) { inside = u >= .5f; if (v < .06f || v > .94f || u > .98f) alpha = 1; }
                else if (cell == 3) { inside = r <= 1; alpha = r > .94f ? 1 : .25f; }
                else
                {
                    Vector2 p = new((u - .5f) * CaveBossFloorBuilder.ArenaSize.x, (v - .5f) * CaveBossFloorBuilder.ArenaSize.y);
                    Vector2 safe = new(cell == 4 ? -3.2f : 3.2f, 0);
                    inside = Vector2.Distance(p, safe) > 2.4f;
                    alpha = .8f + .2f * Mathf.Sin(p.x * 4 + Mathf.Sin(p.y * 3));
                }
                pixels[y * n * 6 + cell * n + x] = new Color(1, 1, 1, inside ? alpha : 0);
            }
            texture.SetPixels32(pixels); texture.Apply();
            File.WriteAllBytes("Assets/_Project/Resources/Boss/Abyss/Masks.png", texture.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(texture);
        }
        private static void IntegrateExistingWorld()
        {
            var setup = EditorSceneManager.GetSceneManagerSetup();
            var scene = EditorSceneManager.OpenScene(NetworkGameBuild.ScenePath, OpenSceneMode.Single);
            var world = UnityEngine.Object.FindFirstObjectByType<NetworkGameWorld>();
            if (world == null) throw new InvalidOperationException("Existing NetworkGame world is missing.");
            int index = (int)GameArea.CaveFloor3;
            Array.Resize(ref world.maps, index + 1); Array.Resize(ref world.mapSpawns, index + 1);
            Array.Resize(ref world.mapBackgrounds, index + 1); Array.Resize(ref world.mapCameraSizes, index + 1);
            if (world.maps[index] != null) UnityEngine.Object.DestroyImmediate(world.maps[index].gameObject);
            var map = new GameObject("CaveFloor3 World"); SceneManager.MoveGameObjectToScene(map, scene);
            world.maps[index] = map.transform;
            var source = EditorSceneManager.OpenScene(CaveBossFloorBuilder.ScenePath, OpenSceneMode.Additive);
            foreach (var root in source.GetRootGameObjects())
            {
                if (root.GetComponent<Camera>() != null) continue;
                SceneManager.MoveGameObjectToScene(root, scene); root.transform.position += (Vector3)NetworkGameWorld.Origin(GameArea.CaveFloor3);
                root.transform.SetParent(map.transform, true);
                foreach (var entity in root.GetComponentsInChildren<ServerWorldEntity>(true)) entity.SetSimulation(false);
            }
            EditorSceneManager.CloseScene(source, true); SceneManager.SetActiveScene(scene);
            world.mapSpawns[index] = CaveBossFloorBuilder.Entrance; world.mapCameraSizes[index] = 5.5f; world.mapBackgrounds[index] = new Color(.024f, .022f, .035f);
            var registry = world.assets;
            var paths = registry.textures.Where(t => t != null).Select(AssetDatabase.GetAssetPath)
                .Concat(AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/_Project/Resources/Boss/Abyss", "Assets/_Project/Resources/Items/Materials" }).Select(AssetDatabase.GUIDToAssetPath))
                .Distinct().OrderBy(p => p, StringComparer.Ordinal).ToArray();
            registry.textures = paths.Select(AssetDatabase.LoadAssetAtPath<Texture2D>).ToArray(); registry.ids = paths.Select(NetworkGameAssets.IdOf).ToArray();
            EditorUtility.SetDirty(registry); EditorUtility.SetDirty(world);
            EditorSceneManager.SaveScene(scene); AssetDatabase.SaveAssets();
            if (setup.Length > 0 && setup.Any(s => s.isLoaded && s.isActive) && setup.All(s => !string.IsNullOrEmpty(s.path))) EditorSceneManager.RestoreSceneManagerSetup(setup);
        }
    }
}
