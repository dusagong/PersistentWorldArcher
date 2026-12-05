using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PersistentWorld.Combat;
using PersistentWorld.Items;
using PersistentWorld.Networking;
using PersistentWorld.Player;
using PersistentWorld.World;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PersistentWorld.Editor
{
    public static class NetworkGameBuild
    {
        public const string Folder = "Assets/_Project/Networking";
        public const string ScenePath = Folder + "/NetworkGame.unity";
        [MenuItem("Tools/Persistent World/Multiplayer/Prepare Cooperative World")]
        public static void Prepare()
        {
            NetworkFrameCodegen.Validate();
            GameAudioBuilder.Generate();
            ServerSpriteAlphaBuild.Bake();
            const string materials = "Assets/Cainos/Pixel Art Top Down - Basic/Material/";
            foreach (string name in new[] { "MT Tileset", "MT Shadow" })
            {
                Material material = AssetDatabase.LoadAssetAtPath<Material>(materials + name + ".mat");
                if (material == null || material.shader == null || material.shader.name == "Hidden/InternalErrorShader")
                    throw new InvalidOperationException("Import the Cainos tileset and shadow materials with their shaders before building the cooperative world.");
            }
            NetworkSandboxBuild.Prepare();
            Scene destination = SceneManager.GetActiveScene();
            UnityEngine.Object.DestroyImmediate(GameObject.Find("Test Field"));
            NetworkSandbox sandbox = UnityEngine.Object.FindFirstObjectByType<NetworkSandbox>();
            NetworkGameWorld world = sandbox.gameObject.AddComponent<NetworkGameWorld>();
            sandbox.gameObject.AddComponent<NetworkCoopValidation>();
            world.manager = sandbox.Manager; world.gameCamera = Camera.main; world.gameCamera.orthographicSize = 6;
            int areaCount = Enum.GetValues(typeof(GameArea)).Length;
            world.maps = new Transform[areaCount];
            world.mapBackgrounds = new Color[areaCount];
            world.mapCameraSizes = new float[areaCount];
            world.mapSpawns = new Vector2[areaCount];
            foreach (GameArea area in Enum.GetValues(typeof(GameArea)))
            {
                // 두 번째 필드는 Scenes/Field2.unity, 연습장은 첫 번째 필드를 바탕으로 만든다
                GameArea template = area == GameArea.Tutorial ? GameArea.Field : area;
                Scene source = EditorSceneManager.OpenScene("Assets/_Project/Scenes/" + template + ".unity", OpenSceneMode.Additive);
                GameObject map = new GameObject(area + " World"); SceneManager.MoveGameObjectToScene(map, destination);
                world.maps[(int)area] = map.transform;
                foreach (GameObject root in source.GetRootGameObjects())
                {
                    if (root.TryGetComponent(out Camera sourceCamera))
                    {
                        world.mapBackgrounds[(int)area] = sourceCamera.backgroundColor;
                        world.mapCameraSizes[(int)area] = sourceCamera.orthographicSize;
                        UnityEngine.Object.DestroyImmediate(root);
                        continue;
                    }
                    if (root.GetComponent<PrototypeHud>() != null)
                    { UnityEngine.Object.DestroyImmediate(root); continue; }
                    // The cooperative server already manages field enemy respawns.
                    foreach (MonsterRespawner respawner in root.GetComponentsInChildren<MonsterRespawner>(true))
                        UnityEngine.Object.DestroyImmediate(respawner);
                    if (root.GetComponent<ArcherController>() != null)
                    {
                        world.mapSpawns[(int)area] = root.transform.position;
                        if (area == GameArea.Town)
                        {
                            root.AddComponent<NetworkActorContext>();
                            if (root.GetComponent<PlayerEquipment>() == null) root.AddComponent<PlayerEquipment>();
                            world.actorPrefab = PrefabUtility.SaveAsPrefabAsset(root, Folder + "/CooperativeActor.prefab");
                        }
                        UnityEngine.Object.DestroyImmediate(root); continue;
                    }
                    SceneManager.MoveGameObjectToScene(root, destination);
                    root.transform.position += (Vector3)NetworkGameWorld.Origin(area);
                    BossController boss = root.GetComponent<BossController>();
                    WolfBossController wolf = root.GetComponent<WolfBossController>();
                    if (wolf != null)
                    {
                        // 늑대는 아레나 가운데 좌표를 구역 위치만큼 옮긴다 (골렘 표시용 BossController는 그대로 꺼 둔다)
                        SerializedObject serialized = new SerializedObject(wolf);
                        serialized.FindProperty("wipeCenter").vector2Value += NetworkGameWorld.Origin(area);
                        serialized.ApplyModifiedPropertiesWithoutUndo();
                    }
                    else if (boss != null)
                    {
                        SerializedObject serialized = new SerializedObject(boss);
                        serialized.FindProperty("arenaCenter").vector2Value += NetworkGameWorld.Origin(area);
                        serialized.FindProperty("homingLifetime").floatValue = 4.25f;
                        serialized.ApplyModifiedPropertiesWithoutUndo();
                    }
                    if (area == GameArea.CaveFloor3)
                    {
                        // The 3F boss has its own gate: the terrain root must remain ordinary scenery.
                        foreach (var entity in root.GetComponentsInChildren<ServerWorldEntity>(true))
                        { entity.area = area; entity.SetSimulation(false); }
                    }
                    else if (root.GetComponentsInChildren<Health>(true).Length > 0)
                    {
                        ServerWorldEntity gate = root.AddComponent<ServerWorldEntity>(); gate.area = area;
                        // 늑대에 붙은 골렘 두뇌(BossController)는 보스라는 표시로만 남긴다: 켜지 않는다
                        gate.serverBehaviours = root.GetComponentsInChildren<MonoBehaviour>(true)
                            .Where(b => b != gate && b.enabled && !(wolf != null && b is BossController)).ToArray();
                        if (wolf != null && root.GetComponent<BossController>() is BossController marker) marker.enabled = false;
                        foreach (MonoBehaviour behaviour in gate.serverBehaviours) behaviour.enabled = false;
                        if (wolf != null) world.wolfPrefab = PrefabUtility.SaveAsPrefabAsset(root, Folder + "/CooperativeWolf.prefab");
                        else if (boss != null) world.bossPrefab = PrefabUtility.SaveAsPrefabAsset(root, Folder + "/CooperativeBoss.prefab");
                    }
                    root.transform.SetParent(map.transform, true);
                }
                EditorSceneManager.CloseScene(source, true);
                CooperativeMapLayouts.Configure(world, area);
                // Cave scenes contain no source player: their entrances must survive every client/server preparation.
                if (area == GameArea.CaveFloor1) world.mapSpawns[(int)area] = new Vector2(-25, -15) * CaveFloorBuilder.MapScale;
                else if (area == GameArea.CaveFloor2) world.mapSpawns[(int)area] = CaveSecondFloorBuilder.Entrance;
                else if (area == GameArea.CaveFloor3) world.mapSpawns[(int)area] = CaveBossFloorBuilder.Entrance;
            }
            string registryPath = Folder + "/NetworkGameAssets.asset";
            NetworkGameAssets registry = AssetDatabase.LoadAssetAtPath<NetworkGameAssets>(registryPath);
            if (registry == null) { registry = ScriptableObject.CreateInstance<NetworkGameAssets>(); AssetDatabase.CreateAsset(registry, registryPath); }
            // 그림마다 프로젝트 경로로 고유 번호를 붙인다 (빌드한 PC마다 그림 개수가 달라도 같은 그림은 같은 번호)
            string[] paths = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath)
                .Distinct().OrderBy(p => p, StringComparer.Ordinal).Where(p => AssetDatabase.LoadAssetAtPath<Texture2D>(p) != null).ToArray();
            registry.textures = paths.Select(AssetDatabase.LoadAssetAtPath<Texture2D>).ToArray();
            registry.ids = paths.Select(NetworkGameAssets.IdOf).ToArray();
            foreach (var clash in paths.GroupBy(NetworkGameAssets.IdOf).Where(g => g.Count() > 1))
                Debug.LogError("Texture id clash: " + string.Join(", ", clash));
            EditorUtility.SetDirty(registry); world.assets = registry;
            if (world.actorPrefab == null || world.bossPrefab == null || world.wolfPrefab == null) throw new InvalidOperationException("Missing cooperative actor or boss template.");
            SceneManager.SetActiveScene(destination); EditorSceneManager.SaveScene(destination, ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log("PWA_COOPERATIVE_WORLD_READY textures=" + registry.textures.Length);
        }
        [MenuItem("Tools/Persistent World/Multiplayer/Build Cooperative Windows Client")]
        public static void BuildWindows() { Prepare(); Build(BuildTarget.StandaloneWindows64, StandaloneBuildSubtarget.Player, Environment.GetEnvironmentVariable("PWA_WINDOWS_BUILD_PATH") ?? "Builds/CooperativeWindows/PwaCoop.exe"); }
        [MenuItem("Tools/Persistent World/Multiplayer/Build Cooperative Linux Server")]
        public static void BuildLinux()
        {
            Prepare();
            bool optimizations = PlayerSettings.dedicatedServerOptimizations;
            try
            {
                // Renderer metadata is used for visual snapshots, although the server never draws.
                PlayerSettings.dedicatedServerOptimizations = false;
                Build(BuildTarget.StandaloneLinux64, StandaloneBuildSubtarget.Server, Environment.GetEnvironmentVariable("PWA_LINUX_BUILD_PATH") ?? "Builds/Railway/Server/PwaServer");
            }
            finally { PlayerSettings.dedicatedServerOptimizations = optimizations; }
        }
        private static void Build(BuildTarget target, StandaloneBuildSubtarget subtarget, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            { scenes = new[] { ScenePath }, target = target, subtarget = (int)subtarget, locationPathName = path, options = BuildOptions.None });
            if (report.summary.result != BuildResult.Succeeded) throw new InvalidOperationException("Cooperative build failed: " + report.summary.result);
            Debug.Log("PWA_COOPERATIVE_BUILD_OK " + target);
        }
    }
}
