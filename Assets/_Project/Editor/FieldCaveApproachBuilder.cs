using System;
using System.Collections.Generic;
using System.Linq;
using PersistentWorld.Combat;
using PersistentWorld.Networking;
using PersistentWorld.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace PersistentWorld.Editor
{
    // 두 번째 필드에서 동굴 던전 입구까지 가는 길을 깐다.
    // 필드 입구 옆 돌길에서 갈라져 북쪽 무덤가 옆 입구까지 돌길을 잇고, 입구는 바위·수정·룬 기둥으로 동굴 입구처럼 꾸민다.
    // Field2 씬과 온라인 맵(NetworkGame의 Field2 World)에 같은 내용을 넣는다. 다시 실행해도 결과가 같다.
    public static class FieldCaveApproachBuilder
    {
        private const string FieldScene = "Assets/_Project/Scenes/Field2.unity";
        private const string RootName = "Cave Approach";
        private const string Cainos = "Assets/Cainos/Pixel Art Top Down - Basic/";
        private const string CaveTiles = "Assets/_Project/EnvironmentTiles/Caves/";
        private static readonly Color PropTint = new(1f, .95f, .84f);
        private static readonly Color RockTint = new(.92f, .9f, .84f);
        private static readonly Color ShadowTint = new(.35f, .2f, .1f, .55f);

        // 돌길 칸 (Field2 기준 타일 좌표). 필드 입구 위 돌길에서 출발해 입구 앞 광장으로 이어진다.
        private static IEnumerable<Vector2Int> PathCells()
        {
            for (int y = -3; y <= 1; y++) { yield return new(-14, y); yield return new(-13, y); }
            yield return new(-15, 1);
            for (int y = 2; y <= 5; y++) { yield return new(-15, y); yield return new(-14, y); }
            yield return new(-16, 5);
            for (int y = 6; y <= 7; y++) { yield return new(-16, y); yield return new(-15, y); }
            // 입구 앞 광장
            for (int x = -18; x <= -15; x++) for (int y = 8; y <= 9; y++) yield return new(x, y);
            yield return new(-17, 7); yield return new(-14, 8);
        }

        // 길 가장자리를 들쭉날쭉하게 만드는 낱장 돌
        private static readonly Vector2Int[] EdgeCells = { new(-12, -2), new(-15, -1), new(-12, 0), new(-13, 3), new(-16, 3), new(-13, 5), new(-17, 6), new(-14, 7), new(-19, 8), new(-19, 9) };

        [MenuItem("Tools/Persistent World/Field/Build Cave Approach")]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Leave Play Mode first.");
            for (int i = 0; !Application.isBatchMode && i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty) throw new InvalidOperationException("Save open scenes first.");
            var setup = Application.isBatchMode ? null : EditorSceneManager.GetSceneManagerSetup();
            try
            {
                Scene field = EditorSceneManager.OpenScene(FieldScene, OpenSceneMode.Single);
                Transform environment = field.GetRootGameObjects().Single(r => r.name == "Cainos Environment").transform;
                Apply(environment, Vector2.zero);
                EditorSceneManager.MarkSceneDirty(field);
                if (!EditorSceneManager.SaveScene(field)) throw new InvalidOperationException("Could not save Field2.");

                Scene network = EditorSceneManager.OpenScene(NetworkGameBuild.ScenePath, OpenSceneMode.Single);
                var world = Object.FindFirstObjectByType<NetworkGameWorld>();
                Transform map = world != null && world.maps != null && world.maps.Length > (int)GameArea.Field2 ? world.maps[(int)GameArea.Field2] : null;
                Transform networkEnvironment = map != null ? map.Cast<Transform>().FirstOrDefault(t => t.name == "Cainos Environment") : null;
                if (networkEnvironment == null) throw new InvalidOperationException("NetworkGame has no Field2 Cainos Environment.");
                Apply(networkEnvironment, NetworkGameWorld.Origin(GameArea.Field2));
                EditorSceneManager.MarkSceneDirty(network);
                if (!EditorSceneManager.SaveScene(network)) throw new InvalidOperationException("Could not save NetworkGame.");
                AssetDatabase.SaveAssets();
                Debug.Log("FIELD_CAVE_APPROACH_BUILT");
            }
            finally
            {
                if (setup != null && setup.Length > 0) EditorSceneManager.RestoreSceneManagerSetup(setup);
            }
        }

        public static void BuildBatch()
        {
            try { Build(); EditorApplication.Exit(0); }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }

        // offset: 맵 원점 (Field2 씬은 0, 온라인 맵은 Field2 구역 위치)
        private static void Apply(Transform environment, Vector2 offset)
        {
            Tilemap ground = environment.GetComponentsInChildren<Tilemap>(true).Single(t => t.name == "Ground tiles");
            var cells = new HashSet<Vector2Int>(PathCells());
            var clearArea = new List<Rect>();
            foreach (Vector2Int c in cells) clearArea.Add(new Rect(c.x - .15f + offset.x, c.y - .15f + offset.y, 1.3f, 1.3f));

            ClearWay(environment, offset, clearArea);
            Pave(ground, cells);

            Transform old = environment.Find(RootName);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var root = new GameObject(RootName).transform;
            root.SetParent(environment, false);
            root.position = offset;
            Decorate(root);
        }

        // 길을 막는 나무 한 그루와 광장 덤불, 돌길 위 풀을 치운다
        private static void ClearWay(Transform environment, Vector2 offset, List<Rect> area)
        {
            var removed = new List<(string name, Vector2 at)> { ("Tree 3", new(-14.52f, 2.72f)), ("TX Bush T3", new(-15.26f, 8.36f)), ("TX Bush T2", new(-18.07f, 7.9f)) };
            Transform scenery = environment.Find("Scenery"), shadows = environment.Find("Shadows");
            foreach (var (name, at) in removed)
            {
                Vector2 p = at + offset;
                Transform target = scenery.Cast<Transform>().FirstOrDefault(t => t.name == name && Vector2.Distance(t.position, p) < .2f);
                if (target == null) continue;
                string shadowPrefix = name.StartsWith("Tree") ? "TX Shadow Tree" : "TX Shadow Bush";
                Transform shadow = shadows.Cast<Transform>().Where(t => t.name.StartsWith(shadowPrefix) && Vector2.Distance(t.position, p) < .35f)
                    .OrderBy(t => Vector2.Distance(t.position, p)).FirstOrDefault();
                Object.DestroyImmediate(target.gameObject);
                if (shadow != null) Object.DestroyImmediate(shadow.gameObject);
            }
            foreach (Transform plant in scenery.Cast<Transform>().Where(t => t.name.StartsWith("TX Plant")).ToArray())
                if (area.Any(r => r.Contains(plant.position))) Object.DestroyImmediate(plant.gameObject);
        }

        private static void Pave(Tilemap ground, HashSet<Vector2Int> cells)
        {
            var tiles = Enumerable.Range(0, 8).Select(i => AssetDatabase.LoadAssetAtPath<TileBase>(Cainos + "Tile Palette/TP Grass/TX Tileset Grass Pavement " + i + ".asset")).ToArray();
            if (tiles.Any(t => t == null)) throw new InvalidOperationException("Missing Cainos pavement tiles.");
            foreach (Vector2Int c in cells.Concat(EdgeCells))
                ground.SetTile(new Vector3Int(c.x, c.y, 0), tiles[Hash(c) % tiles.Length]);
        }

        private static int Hash(Vector2Int c) => Mathf.Abs(c.x * 73856093 ^ c.y * 19349663);

        private static void Decorate(Transform root)
        {
            Sprite Props(string name) => Find(Cainos + "Texture/TX Props.png", name);
            Sprite Shadow(string name) => Find(Cainos + "Texture/TX Shadow.png", name);
            Sprite Cave(string name) => AssetDatabase.LoadAssetAtPath<Sprite>(CaveTiles + "Native_" + name + ".asset") ?? throw new InvalidOperationException("Missing cave sprite " + name);
            Sprite glow = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/_Project/Art/Field2/LightGlow.png");
            Sprite mist = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/_Project/Art/Field2/MistPuff.png");
            Material additive = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Art/Field2/LightAdditive.mat");
            if (glow == null || mist == null || additive == null) throw new InvalidOperationException("Missing Field2 light art.");

            // 입구 뒤 어두운 굴: 빛 그림을 검게 칠해 바위 사이가 깊어 보이게 한다
            Flat(root, "Cave Mouth Shade", glow, new(-16.5f, 10.5f), new(3f, 2f), new Color(.04f, .03f, .06f, .95f), -8400, null);
            Flat(root, "Cave Mouth Depth", glow, new(-16.5f, 10.7f), new(1.5f, 1f), new Color(.02f, .02f, .04f, .95f), -8399, null);

            // 굴을 감싸는 바위 (입구 폭 2칸 이상은 비운다)
            Sprite boulder = Props("TX Props Stone T7"), group = Cave("StalagmiteGroup"), tall = Cave("StalagmiteTall"), small = Cave("StalagmiteSmall");
            Prop(root, "Cave Boulder", boulder, new(-18.7f, 9.75f), Shadow("TX Shadow - Stone 07"), RockTint, true);
            Prop(root, "Cave Boulder", boulder, new(-14.3f, 9.75f), Shadow("TX Shadow - Stone 07"), RockTint, true);
            Prop(root, "Cave Rock Formation", group, new(-18.1f, 10.75f), null, RockTint, true);
            Prop(root, "Cave Rock Formation", group, new(-14.9f, 10.75f), null, RockTint, true);
            Prop(root, "Cave Stalagmite", tall, new(-17.3f, 11.35f), null, RockTint, true);
            Prop(root, "Cave Stalagmite", tall, new(-15.7f, 11.35f), null, RockTint, true);
            Prop(root, "Cave Stalagmite", small, new(-16.5f, 11.65f), null, RockTint, false);
            Prop(root, "Cave Stalagmite", small, new(-19.3f, 10.5f), null, RockTint, true);
            Prop(root, "Cave Stalagmite", small, new(-13.6f, 10.6f), null, RockTint, true);

            // 바위 틈 푸른 수정 (동굴 안과 같은 수정)
            Sprite crystal = Cave("CrystalCluster"), fan = Cave("CrystalFan"), shard = Cave("CrystalShard"), tiny = Cave("CrystalSmall");
            foreach (var (s, p) in new[] { (crystal, new Vector2(-17.75f, 9.85f)), (fan, new Vector2(-15.2f, 9.9f)), (shard, new Vector2(-19.2f, 9.6f)), (tiny, new Vector2(-13.75f, 9.55f)),
                                           (tiny, new Vector2(-17.9f, 11.0f)), (shard, new Vector2(-15.0f, 11.1f)), (crystal, new Vector2(-13.2f, 10.2f)), (tiny, new Vector2(-19.6f, 10.0f)) })
                Prop(root, "Blue Crystal", s, p, null, Color.white, false);

            // 광장 양옆 룬 기둥과 길을 따라 놓인 석등
            foreach (Vector2 p in new Vector2[] { new(-18.6f, 7.8f), new(-14.4f, 7.8f) })
            {
                Transform pillar = Prop(root, "Cave Rune Pillar", Props("TX Props Rune Pillar X2"), p, Shadow("TX Shadow Rune Pillar X2"), PropTint, true);
                var rune = Child(pillar, "Glow", Props("TX Props Rune Pillar X2 Glow"), new Vector3(.02f, .19f, -.5f), new Color(0f, .875f, 1f));
                Pulse(rune.gameObject, .35f, 1f, 2.6f);
                Light(root, "Rune Light", glow, additive, p + new Vector2(0, .9f), .9f, new Color(.25f, .75f, 1f, .3f), 3.1f);
            }
            foreach (Vector2 p in new Vector2[] { new(-11.85f, -.2f), new(-15.55f, .6f), new(-12.8f, 4.45f), new(-16.6f, 6.3f) })
            {
                Prop(root, "Path Stone Lantern", Props("TX Props Stone Lantern"), p, Shadow("TX Shadow Stone Lantern"), PropTint, true);
                Light(root, "Lantern Light", glow, additive, p + new Vector2(0, .75f), .75f, new Color(1f, .78f, .42f, .28f), 2.2f);
            }
            // 갈림길 표지판: 필드 입구 돌길에서 동굴 쪽(북서)을 가리킨다
            Prop(root, "Cave Road Sign", Props("TX Props Road Sign W"), new(-11.9f, -1.85f), Shadow("TX Shadow Road Sign W"), PropTint, true);

            // 길가 자갈
            string[] pebbles = { "TX Props - Stone 01", "TX Props - Stone 02", "TX Props - Stone 04", "TX Props - Stone 05" };
            Vector2[] spots = { new(-12.2f, .95f), new(-15.3f, -1.4f), new(-12.6f, 1.9f), new(-16.2f, 2.0f), new(-13.2f, 6.1f), new(-17.4f, 6.6f), new(-14.1f, 7.25f), new(-19.4f, 8.6f) };
            for (int i = 0; i < spots.Length; i++)
                Prop(root, "Path Pebble", Props(pebbles[i % pebbles.Length]), spots[i], Shadow(pebbles[i % pebbles.Length].Replace("TX Props", "TX Shadow")), PropTint, false);

            // 굴에서 새어 나오는 푸른 빛과 서늘한 안개
            Light(root, "Cave Glow", glow, additive, new(-16.5f, 10.2f), 1.3f, new Color(.35f, .65f, 1f, .24f), 3.4f);
            Light(root, "Cave Floor Glow", glow, additive, new(-16.5f, 8.7f), 1.5f, new Color(.3f, .6f, 1f, .16f), 4.2f, -80);
            foreach (Vector2 p in new Vector2[] { new(-17.6f, 10.9f), new(-15.3f, 10.6f), new(-16.4f, 9.1f) })
            {
                var puff = Flat(root, "Cave Mist", mist, p, Vector2.one * 1.1f, new Color(.7f, .82f, 1f, .12f), 2140, null);
                var drift = puff.gameObject.AddComponent<MistDrift>();
                var so = new SerializedObject(drift);
                so.FindProperty("drift").floatValue = .35f; so.FindProperty("period").floatValue = 14f;
                so.FindProperty("minAlpha").floatValue = .06f; so.FindProperty("maxAlpha").floatValue = .16f;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static Sprite Find(string texture, string name) =>
            AssetDatabase.LoadAllAssetsAtPath(texture).OfType<Sprite>().FirstOrDefault(s => s.name == name) ?? throw new InvalidOperationException("Missing sprite " + name);

        // 발밑 기준으로 앞뒤가 정해지는 소품. 막는 소품은 몸통 아래쪽에만 판정을 둔다.
        private static Transform Prop(Transform root, string name, Sprite sprite, Vector2 local, Sprite shadow, Color tint, bool blocks)
        {
            var o = new GameObject(name);
            o.transform.SetParent(root, false); o.transform.localPosition = local;
            var r = o.AddComponent<SpriteRenderer>(); r.sprite = sprite; r.color = tint;
            o.AddComponent<WorldDepthSort>();
            if (blocks)
            {
                var c = o.AddComponent<BoxCollider2D>();
                c.size = new Vector2(sprite.bounds.size.x * .8f, Mathf.Clamp(sprite.bounds.size.y * .35f, .35f, .6f));
                c.offset = new Vector2(0, c.size.y * .5f + sprite.bounds.min.y);
                o.AddComponent<WorldObstacle>();
            }
            if (shadow != null)
                Flat(root, name + " Shadow", shadow, local + new Vector2(.1f, 0), Vector2.one, ShadowTint, -8500, null);
            return o.transform;
        }

        private static Transform Child(Transform parent, string name, Sprite sprite, Vector3 local, Color color)
        {
            var o = new GameObject(name);
            o.transform.SetParent(parent, false); o.transform.localPosition = local;
            var r = o.AddComponent<SpriteRenderer>(); r.sprite = sprite; r.color = color;
            return o.transform;
        }

        private static Transform Flat(Transform root, string name, Sprite sprite, Vector2 local, Vector2 scale, Color color, int order, Material material)
        {
            var o = new GameObject(name);
            o.transform.SetParent(root, false); o.transform.localPosition = new Vector3(local.x, local.y, .1f);
            o.transform.localScale = new Vector3(scale.x, scale.y, 1);
            var r = o.AddComponent<SpriteRenderer>(); r.sprite = sprite; r.color = color; r.sortingOrder = order;
            if (material != null) r.sharedMaterial = material;
            return o.transform;
        }

        private static void Light(Transform root, string name, Sprite glow, Material additive, Vector2 local, float scale, Color color, float period, int order = 2200)
        {
            var light = Flat(root, name, glow, local, Vector2.one * scale, color, order, additive);
            Pulse(light.gameObject, color.a * .55f, color.a, period);
        }

        private static void Pulse(GameObject target, float min, float max, float period)
        {
            var pulse = target.AddComponent<GlowPulse>();
            var so = new SerializedObject(pulse);
            so.FindProperty("minAlpha").floatValue = min; so.FindProperty("maxAlpha").floatValue = max; so.FindProperty("period").floatValue = period;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
