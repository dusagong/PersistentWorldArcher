using System;
using System.IO;
using System.Linq;
using PersistentWorld.Combat;
using PersistentWorld.Networking;
using PersistentWorld.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PersistentWorld.Editor
{
    // This builder only writes the 3F scene and its own native sprite/tile assets.
    public static class CaveBossFloorBuilder
    {
        public const string ScenePath = "Assets/_Project/Scenes/CaveFloor3.unity";
        private const string Tiles = "Assets/_Project/EnvironmentTiles/Caves3/";
        public static readonly Vector2 Entrance = new(0, -5.5f);
        public static readonly Vector2 ArenaSize = new(22, 14);
        public static readonly Rect Arena = new(-11, -7, 22, 14);

        [MenuItem("Tools/Persistent World/Dungeon/Build Cave Three Only")]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play Mode before building 3F.");
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty || (!Application.isBatchMode && string.IsNullOrEmpty(SceneManager.GetSceneAt(i).path)))
                    throw new InvalidOperationException("Save open scenes before building 3F; current scene setup is preserved.");
            var setup = EditorSceneManager.GetSceneManagerSetup();
            var originalActive = SceneManager.GetActiveScene();
            Scene scene = default;
            try
            {
                Directory.CreateDirectory(Tiles);
                AssetDatabase.Refresh();
                bool replaceOpenScene = setup.Any(s => s.path == ScenePath);
                bool emptyBatchScene = Application.isBatchMode && (setup.Length == 0 || setup.Any(s => string.IsNullOrEmpty(s.path)));
                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, emptyBatchScene || replaceOpenScene ? NewSceneMode.Single : NewSceneMode.Additive);
                SceneManager.SetActiveScene(scene);
                var root = new GameObject("Cave Three - Abyss Sanctuary");
                var footprint = CreateChamber(root.transform);
                var center = new GameObject("Arena Center").transform;
                center.SetParent(root.transform, false);
                var boss = CreateBoss(root.transform);
                var room = root.AddComponent<CaveDungeonBossRoom>();
                room.boss = boss; room.arenaCenter = center; room.arenaSize = ArenaSize; room.walkableFloor = footprint;
                room.RefreshFloorBoundary();
                var portal = new GameObject("CavePrevious Portal");
                portal.transform.SetParent(root.transform, false);
                portal.transform.localPosition = new(0, -6.3f, 0);
                var renderer = portal.AddComponent<SpriteRenderer>();
                renderer.sprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/_Project/Art/Town/Portal.png");
                renderer.color = new(.55f, .8f, 1); renderer.sortingOrder = 50;
                var trigger = portal.AddComponent<CircleCollider2D>(); trigger.isTrigger = true; trigger.radius = .8f;
                portal.AddComponent<ScenePortal>().Configure("CavePrevious", "2층으로 돌아가기 · F");
                var camera = new GameObject("Main Camera").AddComponent<Camera>();
                camera.tag = "MainCamera"; camera.orthographic = true; camera.orthographicSize = 5.5f;
                camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new(.024f, .022f, .035f);
                camera.transform.position = (Vector3)Entrance + Vector3.back * 10;
                if (!EditorSceneManager.SaveScene(scene, ScenePath)) throw new InvalidOperationException("3F scene could not be saved.");
                AssetDatabase.SaveAssets();
                var scenes = EditorBuildSettings.scenes.ToList();
                if (!scenes.Any(s => s.path == ScenePath))
                { scenes.Add(new EditorBuildSettingsScene(ScenePath, true)); EditorBuildSettings.scenes = scenes.ToArray(); }
                Debug.Log("CAVE_THREE_SCENE_READY scene=" + ScenePath + " authored chamber 22x14");
            }
            finally
            {
                if (scene.IsValid() && scene.isLoaded && SceneManager.sceneCount > 1) EditorSceneManager.CloseScene(scene, true);
                if (setup.Length > 0 && setup.Any(s => s.isLoaded && s.isActive) && setup.All(s => !string.IsNullOrEmpty(s.path))) EditorSceneManager.RestoreSceneManagerSetup(setup);
                else if (originalActive.IsValid() && originalActive.isLoaded) SceneManager.SetActiveScene(originalActive);
            }
        }

        public static void RunBatch() => Build();

        private static AbyssBossController CreateBoss(Transform root)
        {
            var o = new GameObject("Abyss Warden"); o.transform.SetParent(root, false); o.transform.localPosition = new(0, 1, 0);
            o.AddComponent<SpriteRenderer>(); o.AddComponent<WorldDepthSort>();
            o.AddComponent<Health>().Configure(Faction.Enemy, 3200, false);
            o.AddComponent<MonsterIdentity>().Configure(MonsterKind.Boss);
            o.AddComponent<CombatStatus>().Immovable = true;
            var body = o.AddComponent<Rigidbody2D>(); body.bodyType = RigidbodyType2D.Kinematic;
            body.gravityScale = 0; body.constraints = RigidbodyConstraints2D.FreezeRotation;
            ApplyHitbox(o);
            o.AddComponent<AbyssBossAnimator>();
            var controller = o.AddComponent<AbyssBossController>();
            var gate = o.AddComponent<ServerWorldEntity>(); gate.area = GameArea.CaveFloor3;
            gate.serverBehaviours = o.GetComponents<MonoBehaviour>().Where(b => b != gate).ToArray();
            return controller;
        }

        // 몸 막기와 맞는 판정을 나눈다.
        // - 발밑 원(단단함): 플레이어가 보스 발을 뚫고 지나가지 못하게만 막는다. 상체 뒤로는 걸어 지나갈 수 있다.
        // - 몸통 캡슐(트리거): 그림의 상체까지 덮어 화살·스킬이 머리와 몸통에도 맞는다 (판정 검사는 트리거도 맞힌다).
        // 여러 번 불러도 원 하나·캡슐 하나만 남는다.
        public static void ApplyHitbox(GameObject boss)
        {
            CircleCollider2D[] circles = boss.GetComponents<CircleCollider2D>();
            for (int i = 1; i < circles.Length; i++) Object.DestroyImmediate(circles[i], true);
            CircleCollider2D feet = circles.Length > 0 ? circles[0] : boss.AddComponent<CircleCollider2D>();
            feet.isTrigger = false; feet.offset = Vector2.zero; feet.radius = .7f;

            CapsuleCollider2D[] capsules = boss.GetComponents<CapsuleCollider2D>();
            for (int i = 1; i < capsules.Length; i++) Object.DestroyImmediate(capsules[i], true);
            CapsuleCollider2D hurtbox = capsules.Length > 0 ? capsules[0] : boss.AddComponent<CapsuleCollider2D>();
            hurtbox.isTrigger = true; hurtbox.direction = CapsuleDirection2D.Vertical;
            hurtbox.offset = new Vector2(-.019f, 1.3957f); hurtbox.size = new Vector2(1.2586f, 2.9418f);
        }

        private static PolygonCollider2D CreateChamber(Transform parent)
        {
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_Project/Resources/Boss/Abyss/Chamber.png");
            if (texture == null) throw new InvalidOperationException("Missing approved chamber artwork.");
            const string asset = Tiles + "AuthoredChamber.asset";
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(asset);
            if (sprite == null)
            {
                sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                    new Vector2(.5f, 1 - 660f / 1080), texture.width / (1440f / 54), 0, SpriteMeshType.FullRect);
                sprite.name = "Abyss Authored Chamber"; AssetDatabase.CreateAsset(sprite, asset);
            }
            var art = new GameObject("Authored Crystal Sanctuary"); art.transform.SetParent(parent, false);
            var renderer = art.AddComponent<SpriteRenderer>(); renderer.sprite = sprite; renderer.sortingOrder = -9000;
            Vector2[] points = CaveDungeonBossRoom.CreateFloorBoundary();
            var boundary = new GameObject("Authored Floor Boundary"); boundary.transform.SetParent(parent, false);
            var wall = boundary.AddComponent<EdgeCollider2D>(); wall.points = points.Concat(new[] { points[0] }).ToArray();
            wall.edgeRadius = .02f; boundary.AddComponent<WorldObstacle>();
            var footprint = new GameObject("Walkable Floor Footprint"); footprint.transform.SetParent(parent, false);
            var floorCollider = footprint.AddComponent<PolygonCollider2D>(); floorCollider.isTrigger = true;
            floorCollider.points = points;
            return floorCollider;
        }
    }
}
