using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using PersistentWorld.Combat;
using PersistentWorld.Items;
using PersistentWorld.Networking;
using PersistentWorld.Player;
using PersistentWorld.UI;
using PersistentWorld.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PersistentWorld.Editor
{
    public sealed class CaveLocalPlayWindow : EditorWindow
    {
        [SerializeField] private int floor;
        [SerializeField] private CharacterClass character;

        [MenuItem("Tools/Persistent World/Dungeon/Play Cave Locally...")]
        public static void Open()
        {
            var window = GetWindow<CaveLocalPlayWindow>("Local Cave Play");
            window.minSize = new Vector2(340, 300);
        }

        private void OnInspectorUpdate() => Repaint();

        private void OnGUI()
        {
            EditorGUILayout.LabelField("던전 직접 플레이 · 로컬 전용", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("계정 로그인 없이 기본 무기로 플레이합니다. 장비·드롭은 저장되지 않습니다.", MessageType.Info);
            floor = EditorGUILayout.Popup("시작 층", floor, new[] { "1층", "2층", "3층 · 심연 보스" });
            character = (CharacterClass)EditorGUILayout.Popup("직업", (int)character, new[] { "궁수", "전사", "힐러" });
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode && !CaveLocalPlay.Ready))
                if (GUILayout.Button(CaveLocalPlay.Ready ? "선택한 층·직업으로 다시 시작" : "직접 플레이 시작", GUILayout.Height(30)))
                {
                    GameArea area = floor == 0 ? GameArea.CaveFloor1 : floor == 1 ? GameArea.CaveFloor2 : GameArea.CaveFloor3;
                    if (CaveLocalPlay.Ready) CaveLocalPlay.Restart(area, character);
                    else CaveLocalPlay.Start(area, character);
                    GUIUtility.ExitGUI();
                }
            using (new EditorGUI.DisabledScope(!CaveLocalPlay.Active))
                if (GUILayout.Button("테스트 종료 · 원래 씬 복구")) CaveLocalPlay.Stop();
            if (!string.IsNullOrEmpty(CaveLocalPlay.Error)) EditorGUILayout.HelpBox(CaveLocalPlay.Error, MessageType.Error);
            var actor = CaveLocalPlay.Actor;
            if (actor != null)
            {
                var area = actor.GetComponent<NetworkActorContext>().Area;
                EditorGUILayout.LabelField(area == GameArea.CaveFloor3 ? "현재 3층" : area == GameArea.CaveFloor2 ? "현재 2층" : area == GameArea.CaveFloor1 ? "현재 1층" : "귀환 완료 · " + area,
                    $"HP {actor.Health.Current}/{actor.Health.Maximum} · MP {actor.Mana.Current:0}");
                EditorGUILayout.LabelField(actor.Health.IsDead ? "사망 · 전멸 시 자동 귀환까지 대기합니다." : "Game 탭을 클릭하고 조작하세요.");
                EditorGUILayout.LabelField("재료 3 (로컬 임시)", actor.GetComponent<PlayerEquipment>().Profile.Inventory.GetCount(ItemCatalog.MaterialThree) + "개 · 저장되지 않음");
            }
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("이동: WASD / 방향키 · 조준: 마우스", EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField("기본 공격: 우클릭 · 스킬: Q / E · 특수: 좌클릭", EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField("회피: Space · 상호작용/층 이동: F", EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField("Play를 끄면 원래 저장된 씬으로 돌아옵니다.", EditorStyles.wordWrappedLabel);
        }
    }

    // Editor-only launcher: existing server encounters + existing local controller, with no character reservation/save ticks.
    [InitializeOnLoad]
    public static class CaveLocalPlay
    {
        private const string Key = "PersistentWorld.CaveLocalPlay";
        private const ulong PlayerId = 64001;
        private static readonly string[] EnvironmentNames = { "PWA_DATA_DIR", "PWA_GAME_PORT", "PWA_HEALTH_PORT", "PWA_JOIN_CODE" };
        private static NetworkGameWorld world;
        private static ArcherController actor;
        private static CameraFollow follow;
        private static bool ready;
        private static double deadline;
        public static bool Active => SessionState.GetBool(Key, false);
        public static bool Ready => Active && ready && actor != null;
        public static ArcherController Actor => actor;
        public static string Error => SessionState.GetString(Key + "Error", "");
        public static string DataDirectory => SessionState.GetString(Key + "DataDirectory", "");

        [Serializable] private sealed class SavedSetup
        {
            public SceneSetup[] scenes;
            public string[] colliders;
            public bool background;
            public int frameRate;
        }

        static CaveLocalPlay()
        {
            EditorApplication.playModeStateChanged += PlayChanged;
        }

        public static void Start(GameArea area, CharacterClass character)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            { Debug.LogWarning("로컬 던전 테스트: 현재 Play를 먼저 종료하세요."); return; }
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.isDirty || string.IsNullOrEmpty(scene.path))
                { Debug.LogWarning("로컬 던전 테스트: 열려 있는 씬을 먼저 저장하세요. 현재 작업은 보존했습니다."); return; }
            }
            SessionState.SetString(Key + "Error", "");
            SessionState.SetInt(Key + "Floor", (int)area);
            SessionState.SetInt(Key + "Class", (int)character);
            var saved = new SavedSetup { scenes = EditorSceneManager.GetSceneManagerSetup(),
                background = Application.runInBackground, frameRate = Application.targetFrameRate };
            SessionState.SetString(Key + "Setup", JsonUtility.ToJson(saved));
            foreach (string name in EnvironmentNames)
                SessionState.SetString(Key + name, Environment.GetEnvironmentVariable(name) ?? "");
            SessionState.SetBool(Key, true);
            try
            {
                string directory = Path.GetFullPath("Library/Validation/CaveLocalPlay/Session-" + Guid.NewGuid().ToString("N"));
                SessionState.SetString(Key + "DataDirectory", directory);
                Environment.SetEnvironmentVariable("PWA_DATA_DIR", directory);
                int gamePort = FreePort(), healthPort;
                do { healthPort = FreePort(); } while (healthPort == gamePort);
                Environment.SetEnvironmentVariable("PWA_GAME_PORT", gamePort.ToString());
                Environment.SetEnvironmentVariable("PWA_HEALTH_PORT", healthPort.ToString());
                Environment.SetEnvironmentVariable("PWA_JOIN_CODE", Guid.NewGuid().ToString("N"));
                EditorSceneManager.OpenScene(NetworkGameBuild.ScenePath);
                var prepared = Object.FindFirstObjectByType<NetworkGameWorld>();
                if (prepared == null || prepared.actorPrefab == null) throw new InvalidOperationException("NetworkGame 캐릭터 연결이 없습니다.");
                var paths = new List<string>();
                for (int i = 0; i < prepared.maps.Length; i++)
                {
                    var caveArea = (GameArea)i;
                    Transform map = prepared.maps[i];
                    if (map == null && caveArea == GameArea.CaveFloor3 && area != caveArea) continue;
                    if (map == null) throw new InvalidOperationException(caveArea + " 맵 연결이 없습니다.");
                    paths.AddRange(map.GetComponentsInChildren<Collider2D>(true).Where(c => c.enabled)
                        .Select(c => (int)caveArea + "/" + ColliderPath(map, c)));
                }
                saved.colliders = paths.ToArray();
                SessionState.SetString(Key + "Setup", JsonUtility.ToJson(saved));
                Application.runInBackground = true;
                EditorApplication.EnterPlaymode();
            }
            catch (Exception error) { Fail(error); }
        }

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            try { listener.Start(); return ((IPEndPoint)listener.LocalEndpoint).Port; }
            finally { listener.Stop(); }
        }

        private static string ColliderPath(Transform root, Collider2D collider)
        {
            var indices = new List<int>();
            for (Transform current = collider.transform; current != root; current = current.parent) indices.Add(current.GetSiblingIndex());
            indices.Reverse();
            return string.Join("/", indices) + ":" + Array.IndexOf(collider.GetComponents<Collider2D>(), collider);
        }

        private static void PlayChanged(PlayModeStateChange state)
        {
            if (!Active) return;
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                deadline = EditorApplication.timeSinceStartup + 20;
                EditorApplication.update -= Tick;
                EditorApplication.update += Tick;
            }
            else if (state == PlayModeStateChange.EnteredEditMode) Restore();
        }

        private static void Tick()
        {
            try
            {
                if (!Active || !EditorApplication.isPlaying) return;
                if (!ready)
                {
                    if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("로컬 던전 시작 시간이 초과되었습니다.");
                    if (Time.frameCount < 1) return;
                    Setup();
                }
                else if (actor != null)
                {
                    var context = actor.GetComponent<NetworkActorContext>();
                    world.TickDungeonTravel();
                    int index = (int)context.Area;
                    // Keep started encounters alive: deactivating a map stops boss coroutines.
                    if (world.maps[index] != null && !world.maps[index].gameObject.activeSelf)
                        world.maps[index].gameObject.SetActive(true);
                    // Keep Play running after an exit so its real town/field arrival can be inspected.
                    if (Mathf.Abs(world.gameCamera.transform.position.x - actor.transform.position.x) > 100)
                        world.gameCamera.transform.position = actor.transform.position + Vector3.back * 10;
                    world.gameCamera.backgroundColor = world.mapBackgrounds[index];
                    world.gameCamera.orthographicSize = world.mapCameraSizes[index];
                }
            }
            catch (Exception error) { Fail(error); }
        }

        private static void Setup()
        {
            if (ItemSession.Instance != null) throw new InvalidOperationException("저장 데이터 보호를 위해 기존 ItemSession이 있는 테스트는 중단합니다.");
            world = Object.FindFirstObjectByType<NetworkGameWorld>();
            if (world == null) throw new InvalidOperationException("NetworkGame 연결이 없습니다.");
            world.enabled = false; // No character/quest/save/frame Update for this memory-only actor.
            var sandbox = world.GetComponent<NetworkSandbox>();
            sandbox.enabled = false;
            foreach (var component in world.GetComponents<MonoBehaviour>())
                if (component is NetworkPartyHud || component is QuestWindow || component is InventoryWindow ||
                    component is BlacksmithWindow || component is CombatHud) Object.DestroyImmediate(component);
            var saved = JsonUtility.FromJson<SavedSetup>(SessionState.GetString(Key + "Setup", ""));
            var colliders = new HashSet<string>(saved.colliders);
            for (int i = 0; i < world.maps.Length; i++)
            {
                var area = (GameArea)i;
                Transform map = world.maps[i];
                if (map == null) continue;
                if (area.IsDungeon()) map.gameObject.SetActive(true);
                foreach (var collider in map.GetComponentsInChildren<Collider2D>(true))
                    collider.enabled = colliders.Contains((int)area + "/" + ColliderPath(map, collider));
                // The scene-resident 3F boss body was disabled by the client-side world Awake.
                // Unlike 1F/2F's newly spawned enemies, it needs its physics restored explicitly.
                if (area == GameArea.CaveFloor3)
                    foreach (var body in map.GetComponentsInChildren<Rigidbody2D>(true)) body.simulated = true;
            }
            if (!world.manager.IsServer && !sandbox.StartServer()) throw new InvalidOperationException("로컬 전투 서버를 시작할 수 없습니다.");
            // Normal quest casts require a persisted character. This preview deliberately has none.
            var stopQuests = typeof(NetworkGameWorld).GetMethod("StopQuests", BindingFlags.Instance | BindingFlags.NonPublic);
            if (stopQuests == null) throw new MissingMethodException("NetworkGameWorld.StopQuests");
            stopQuests.Invoke(world, null);
            world.gameCamera.enabled = true;
            Restart((GameArea)SessionState.GetInt(Key + "Floor", (int)GameArea.CaveFloor1),
                (CharacterClass)SessionState.GetInt(Key + "Class", 0));
            if (world.GetComponent<CombatHud>() == null) world.gameObject.AddComponent<CombatHud>();
            if (world.GetComponent<PrototypeHud>() == null) world.gameObject.AddComponent<PrototypeHud>();
            if (!Application.isBatchMode) EditorApplication.ExecuteMenuItem("Window/General/Game");
        }

        public static void Restart(GameArea area, CharacterClass character)
        {
            if (world == null || !EditorApplication.isPlaying) return;
            var first = world.maps[(int)GameArea.CaveFloor1].GetComponentInChildren<CaveDungeonFloor>(true);
            var second = world.maps[(int)GameArea.CaveFloor2].GetComponentInChildren<CaveDungeonSecondFloor>(true);
            var thirdMap = (int)GameArea.CaveFloor3 < world.maps.Length ? world.maps[(int)GameArea.CaveFloor3] : null;
            var third = thirdMap != null ? thirdMap.GetComponentInChildren<CaveDungeonBossRoom>(true) : null;
            if (first == null || !first.Ready || second == null || !second.Ready)
                throw new InvalidOperationException("1·2층 프리팹 또는 구역 연결이 없습니다.");
            if (area == GameArea.CaveFloor3 && (third == null || !third.Ready))
                throw new InvalidOperationException("3층 보스 또는 전투 구역 연결이 없습니다. 3층 생성 후 협동 월드를 준비하세요.");
            if (actor != null)
            {
                world.ReturnToTown(PlayerId);
                world.TickDungeonTravel(); // Clear the previous run's countdown and victory portal, too.
            }
            first.ResetRun(); second.ResetRun();
            if (third != null) third.ResetRun();
            foreach (var drop in Object.FindObjectsByType<DroppedItem>(FindObjectsSortMode.None))
                if (NetworkGameWorld.AreaAt(drop.transform.position).IsDungeon()) Object.DestroyImmediate(drop.gameObject);
            foreach (var projectile in Object.FindObjectsByType<Projectile>(FindObjectsSortMode.None)) Object.DestroyImmediate(projectile.gameObject);
            if (actor != null) { world.Actors.Remove(PlayerId); world.Parties.Remove(PlayerId); Object.DestroyImmediate(actor.gameObject); }
            actor = Object.Instantiate(world.actorPrefab).GetComponent<ArcherController>();
            actor.name = "Local Cave Player (not saved)";
            var context = actor.GetComponent<NetworkActorContext>();
            context.ClientId = PlayerId; context.Area = GameArea.Town; context.StartingClass = character;
            actor.GetComponent<PlayerEquipment>().Bind(PlayerInventoryProfile.CreateNew(ItemSession.ToItemClass(character)));
            actor.Loadout.SelectClass(character);
            actor.Loadout.Equip(0, SkillCatalog.ForClass(character)[0]);
            actor.Loadout.Equip(1, SkillCatalog.ForClass(character)[1]);
            actor.AcceptLocalInput = true; actor.enabled = true;
            actor.GetComponent<Rigidbody2D>().simulated = true;
            world.Actors.Add(PlayerId, actor); world.Parties.Add(PlayerId, "로컬 전투 테스트");
            if (!world.Parties.Create(PlayerId, out string reason)) throw new InvalidOperationException(reason);
            world.Parties.Move(PlayerId, GameArea.Field2);
            if (!world.Parties.EnterDungeon(PlayerId, out _, out reason)) throw new InvalidOperationException(reason);
            ulong party = (ulong)world.Parties.Members[PlayerId].Party;
            first.StartRun(party, 1);
            if (area == GameArea.CaveFloor2 || area == GameArea.CaveFloor3) second.StartRun(party, 1);
            if (area == GameArea.CaveFloor3) third.StartRun(party, 1);
            world.Teleport(PlayerId, area, world.mapSpawns[(int)area]);
            world.gameCamera.orthographicSize = world.mapCameraSizes[(int)area];
            follow = world.gameCamera.GetComponent<CameraFollow>();
            if (follow != null) Object.DestroyImmediate(follow);
            world.gameCamera.transform.position = actor.transform.position + Vector3.back * 10;
            follow = world.gameCamera.gameObject.AddComponent<CameraFollow>();
            follow.SetTarget(actor.transform);
            ready = true;
            if (!Application.isBatchMode) EditorApplication.ExecuteMenuItem("Window/General/Game");
        }

        public static void Stop()
        {
            if (!Active) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.ExitPlaymode();
            else Restore();
        }

        private static void Fail(Exception error)
        {
            SessionState.SetString(Key + "Error", error.Message);
            Debug.LogError("CAVE_LOCAL_PLAY_FAILED: " + error);
            Stop();
        }

        private static void Restore()
        {
            EditorApplication.update -= Tick;
            var saved = JsonUtility.FromJson<SavedSetup>(SessionState.GetString(Key + "Setup", ""));
            foreach (string name in EnvironmentNames)
            {
                string value = SessionState.GetString(Key + name, "");
                Environment.SetEnvironmentVariable(name, string.IsNullOrEmpty(value) ? null : value);
            }
            if (saved != null)
            {
                Application.runInBackground = saved.background; Application.targetFrameRate = saved.frameRate;
                if (saved.scenes != null) EditorSceneManager.RestoreSceneManagerSetup(saved.scenes);
            }
            world = null; actor = null; follow = null; ready = false;
            SessionState.SetBool(Key, false);
        }
    }
}
