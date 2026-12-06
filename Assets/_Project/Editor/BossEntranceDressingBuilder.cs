using System;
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
    // 보스방으로 들어가는 두 입구를 꾸민다.
    // 1) 필드 → 골렘 보스방: 이끼로 덮인 석문, 같은 이끼를 입힌 주변 기둥·바위, 문 앞 돌길과 풀
    //    (이끼 그림은 Cainos 석문·기둥·바위 그림 위에 이끼를 그려 Art/BossGate에 둔 것)
    // 2) 동굴 2층 → 3층(보스): 3층과 같은 심연 수정 제단을 포탈 뒤에 세우고, 보라 균열·수정·빛·안개를 깐다
    // 원본 씬(Field, CaveFloor2)과 온라인 맵(NetworkGame)에 같은 내용을 넣는다. 다시 실행해도 결과가 같다.
    // CaveSecondFloorBuilder가 2층을 새로 만들 때도 DressAbyssGate를 불러 장식이 사라지지 않는다.
    public static class BossEntranceDressingBuilder
    {
        public const string GolemRootName = "Golem Gate Dressing";
        public const string AbyssRootName = "Abyss Gate Dressing";
        private const string FieldScene = "Assets/_Project/Scenes/Field.unity";
        private const string Cainos = "Assets/Cainos/Pixel Art Top Down - Basic/";
        private const string AbyssSheet = "Assets/_Project/Resources/Boss/Abyss/Environment.png";
        private const string AbyssTiles = "Assets/_Project/EnvironmentTiles/Caves3/";
        private const string MossArtFolder = "Assets/_Project/Art/BossGate/";
        private static readonly Color ShadowTint = new(.35f, .2f, .1f, .55f);

        [MenuItem("Tools/Persistent World/Field/Build Boss Entrances")]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Leave Play Mode first.");
            for (int i = 0; !Application.isBatchMode && i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty) throw new InvalidOperationException("Save open scenes first.");
            var setup = Application.isBatchMode ? null : EditorSceneManager.GetSceneManagerSetup();
            try
            {
                Scene field = EditorSceneManager.OpenScene(FieldScene, OpenSceneMode.Single);
                DressGolemGate(field, null);
                Save(field);

                Scene cave = EditorSceneManager.OpenScene(CaveSecondFloorBuilder.ScenePath, OpenSceneMode.Single);
                DressAbyssGate(cave.GetRootGameObjects().Single(r => r.name.StartsWith("Cave Two", StringComparison.Ordinal)).transform);
                Save(cave);

                Scene network = EditorSceneManager.OpenScene(NetworkGameBuild.ScenePath, OpenSceneMode.Single);
                var world = Object.FindFirstObjectByType<NetworkGameWorld>() ?? throw new InvalidOperationException("NetworkGame has no world.");
                DressGolemGate(network, world.maps[(int)GameArea.Field]);
                Transform lake = world.maps[(int)GameArea.CaveFloor2].Cast<Transform>().Single(t => t.name.StartsWith("Cave Two", StringComparison.Ordinal));
                DressAbyssGate(lake);
                Save(network);
                AssetDatabase.SaveAssets();
                Debug.Log("BOSS_ENTRANCES_BUILT");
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

        private static void Save(Scene scene)
        {
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Could not save " + scene.path);
        }

        // ───────────────────────── 골렘 보스방 문 ─────────────────────────
        // map: 온라인 맵의 Field World (원본 씬이면 null). 장식은 포탈 위치를 원점으로 놓는다.
        public static void DressGolemGate(Scene scene, Transform map)
        {
            GameObject[] Roots() => map != null ? new[] { map.gameObject } : scene.GetRootGameObjects();
            foreach (GameObject old in Roots().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).Where(t => t.name == GolemRootName).Select(t => t.gameObject).ToArray())
                Object.DestroyImmediate(old);
            GameObject[] roots = Roots();
            ScenePortal gate = roots.SelectMany(r => r.GetComponentsInChildren<ScenePortal>(true)).Single(p => p.Destination == "BossArena");
            Transform environment = roots.SelectMany(r => r.GetComponentsInChildren<Transform>(true)).First(t => t.name == "Cainos Environment");
            Vector2 origin = gate.transform.position;

            var root = new GameObject(GolemRootName).transform;
            if (map != null) root.SetParent(map, false); else SceneManager.MoveGameObjectToScene(root.gameObject, scene);
            root.position = origin;

            Sprite Props(string name) => Find(Cainos + "Texture/TX Props.png", name);
            Sprite Plant(string name) => Find(Cainos + "Texture/TX Plant.png", name);
            Sprite ShadowOrNull(string name) => AssetDatabase.LoadAllAssetsAtPath(Cainos + "Texture/TX Shadow.png").OfType<Sprite>().FirstOrDefault(s => s.name == name);
            var (glow, _, _) = LightArt();

            // 포탈은 원래 색 그대로
            gate.GetComponent<SpriteRenderer>().color = Color.white;

            // 원래 문 앞에 서 있던 돌기둥은 문을 가려서 오른쪽 아래로 비켜 둔다 (다시 실행하면 이미 옮겨져 있어 그대로)
            Vector2 pillarFrom = origin + new Vector2(1f, -1.7f), pillarShift = new Vector2(1.35f, -.4f);
            foreach (SpriteRenderer piece in roots.SelectMany(r => r.GetComponentsInChildren<SpriteRenderer>(true))
                         .Where(r => (r.name == "TX Props Pillar" || r.name == "TX Shadow Pillar") && Vector2.Distance((Vector2)r.transform.position, pillarFrom) < .35f).ToArray())
                piece.transform.position += (Vector3)pillarShift;
            // 문 근처의 맨 돌기둥에도 같은 이끼를 입혀 문과 한 유적처럼 보이게 한다
            Sprite mossyPillar = MossArt("MossyPillar");
            foreach (SpriteRenderer pillar in roots.SelectMany(r => r.GetComponentsInChildren<SpriteRenderer>(true))
                         .Where(r => r.name == "TX Props Pillar" && Vector2.Distance((Vector2)r.transform.position, origin) < 4.5f))
                pillar.sprite = mossyPillar;

            // 문 앞 돌길: 남서쪽에서 오는 돌길을 문 앞 작은 마당까지 잇는다 (문 바로 아래 칸 기준)
            Tilemap ground = environment.GetComponentsInChildren<Tilemap>(true).Single(t => t.name == "Ground tiles");
            Vector3Int gateCell = ground.WorldToCell(origin);
            var paving = new System.Collections.Generic.List<Vector2Int>();
            for (int dx = -1; dx <= 1; dx++) paving.Add(new(dx, 1));                     // 문 안쪽으로 보이는 바닥
            for (int dx = -2; dx <= 2; dx++) { paving.Add(new(dx, 0)); paving.Add(new(dx, -1)); }
            for (int dx = -1; dx <= 2; dx++) paving.Add(new(dx, -2));
            paving.Add(new(0, -3)); paving.Add(new(1, -3)); paving.Add(new(3, -1)); paving.Add(new(-3, 0));
            var pavement = Enumerable.Range(0, 8).Select(i => AssetDatabase.LoadAssetAtPath<TileBase>(Cainos + "Tile Palette/TP Grass/TX Tileset Grass Pavement " + i + ".asset")).ToArray();
            if (pavement.Any(t => t == null)) throw new InvalidOperationException("Missing Cainos pavement tiles.");
            var paved = new System.Collections.Generic.List<Rect>();
            foreach (Vector2Int d in paving)
            {
                var cell = new Vector3Int(gateCell.x + d.x, gateCell.y + d.y, 0);
                ground.SetTile(cell, pavement[Mathf.Abs(cell.x * 73856093 ^ cell.y * 19349663) % pavement.Length]);
                Vector3 min = ground.CellToWorld(cell); paved.Add(new Rect(min.x - .1f, min.y - .1f, 1.2f, 1.2f));
            }
            Transform scenery = environment.Find("Scenery");
            foreach (Transform plant in scenery.Cast<Transform>().Where(t => t.name.StartsWith("TX Plant", StringComparison.Ordinal)).ToArray())
                if (paved.Any(r => r.Contains(plant.position))) Object.DestroyImmediate(plant.gameObject);

            // 이끼 덮인 석문: 석문과 양옆 기둥을 한 장으로 붙이고 필드 나뭇잎 색 이끼를 입힌 그림 (Art/BossGate/MossyStoneGate.png)
            // 기둥이 석문보다 높고, 가운데 32px이 뚫린 문이다. 발밑 기준으로 사람·나무와 앞뒤가 맞는다.
            const float gateScale = 1.2f;
            var stoneGate = new GameObject("Mossy Stone Gate");
            stoneGate.transform.SetParent(root, false); stoneGate.transform.localPosition = new Vector2(0, .12f); stoneGate.transform.localScale = Vector3.one * gateScale;
            stoneGate.AddComponent<SpriteRenderer>().sprite = MossArt("MossyStoneGate");
            stoneGate.AddComponent<WorldDepthSort>();
            foreach (float side in new[] { -1f, 1f })
            {
                var c = stoneGate.AddComponent<BoxCollider2D>();
                c.size = new Vector2(.85f, .4f); c.offset = new Vector2(side * 1f, .2f);   // 기둥 발밑 (그림 단위)
            }
            stoneGate.AddComponent<WorldObstacle>();
            Flat(root, "Gate Shadow", glow, new Vector2(0, .2f), new Vector2(1.05f, .22f), new Color(.1f, .08f, .04f, .45f), -8450, null);

            // 돌길(포탈로 가는 길) 위에는 아무것도 두지 않는다. 기둥 발치 풀만 예외로 기둥에 붙여 둔다.
            bool OnPath(Vector2 local) => ground.GetTile(ground.WorldToCell(origin + local)) is TileBase tile && tile.name.Contains("Pavement");
            Transform Ruin(string name, Sprite sprite, Vector2 at, Sprite shadow, Color tint, bool blocks)
            {
                if (OnPath(at)) throw new InvalidOperationException(name + " would sit on the portal path at " + at);
                return Prop(root, name, sprite, at, shadow, tint, blocks);
            }

            // 무너진 유적 조각은 길 바깥 풀밭에: 왼쪽 위 이끼 기둥 둘레에 모으고, 오른쪽 아래 나무 밑에 돌 하나
            Ruin("Mossy Broken Pillar", MossArt("MossyPillarBroken"), new Vector2(-3.45f, .55f), ShadowOrNull("TX Shadow Pillar Broken"), Color.white, true);
            Transform boulder = Ruin("Mossy Boulder", MossArt("MossyBoulder"), new Vector2(-3.6f, 2.5f), null, Color.white, true);
            boulder.localScale = Vector3.one * .8f;
            Flat(root, "Mossy Boulder Shadow", ShadowOrNull("TX Shadow Stone T7") ?? glow, new Vector2(-3.52f, 2.5f), Vector2.one * .8f, ShadowTint, -8500, null);
            Ruin("Mossy Stone", MossArt("MossyStone"), new Vector2(2.55f, -3.25f), ShadowOrNull("TX Shadow - Stone 05"), Color.white, false);
            Ruin("Fallen Gate Brick", Props("TX Props - Brick 03"), new Vector2(-3.9f, 1.0f), null, new Color(.9f, .87f, .8f), false);
            Ruin("Fallen Gate Brick", Props("TX Props - Brick 01"), new Vector2(-3.15f, 1.35f), null, new Color(.9f, .87f, .8f), false);

            // 덤불·풀·꽃: 기둥 발치 풀을 빼면 길 위에 놓이는 것은 건너뛴다
            Ruin("Gate Bush", Plant("TX Bush T2"), new Vector2(-2.45f, 1.3f), ShadowOrNull("TX Shadow Bush T2"), Color.white, false);
            foreach (var (sprite, at) in new[] { ("TX Plant - Grass 05", new Vector2(-1.75f, .1f)), ("TX Plant - Grass 12", new Vector2(1.7f, .15f)) })
                Flat(root, "Gate Grass", Plant(sprite), at, Vector2.one, Color.white, -8990, null);
            (string sprite, Vector2 at)[] grass =
            {
                ("TX Plant - Grass 07", new(-3.3f, -1.25f)), ("TX Plant - Grass 09", new(-2.95f, .9f)), ("TX Plant - Grass 01", new(-3.9f, 2.1f)), ("TX Plant - Grass 11", new(2.75f, -.85f)),
                ("TX Plant - Grass 04", new(2.15f, -3.0f)), ("TX Plant - Grass 06", new(-4.1f, .5f)), ("TX Plant - Grass 03", new(-3.0f, 2.2f)),
                ("TX Plant - Flower 01", new(-2.15f, -.55f)), ("TX Plant - Flower 01", new(-3.6f, 1.6f)), ("TX Plant - Flower 01", new(2.9f, -2.7f)),
            };
            foreach (var (sprite, at) in grass)
                if (!OnPath(at)) Flat(root, "Gate Grass", Plant(sprite), at, Vector2.one, Color.white, -8990, null);
        }

        // ───────────────────────── 동굴 2층 → 3층 입구 ─────────────────────────
        // lake: "Cave Two - Underground Lake" 루트. 장식은 CaveNext 포탈 위치를 원점으로 놓는다.
        public static void DressAbyssGate(Transform lake)
        {
            Transform portal = lake.Find("CaveNext Portal") ?? throw new InvalidOperationException("Cave two has no CaveNext Portal.");
            Transform old = lake.Find(AbyssRootName);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var root = new GameObject(AbyssRootName).transform;
            root.SetParent(lake, false); root.localPosition = portal.localPosition;
            var (glow, mist, additive) = LightArt();

            // 포탈 색: 아래층 심연과 같은 보라
            portal.GetComponent<SpriteRenderer>().color = new Color(.82f, .62f, 1f);

            // 3층에서 쓰는 심연 그림에서 잘라 낸 조각 (픽셀 기준 왼쪽 위 원점)
            Sprite altar = AbyssPiece("Abyss Gate Altar", 30, 54, 686, 589, new Vector2(375, 440), 114);
            Sprite crack = AbyssPiece("Abyss Gate Crack", 74, 796, 561, 392, new Vector2(355, 990), 114);
            Sprite shards = AbyssPiece("Abyss Gate Shards", 796, 853, 348, 249, new Vector2(970, 1080), 114);

            // 포탈 뒤 수정 제단: 벽 위에 그리고, 사람과 포탈보다 뒤에 둔다
            var altarRenderer = Flat(root, "Abyss Crystal Altar", altar, Vector2.zero, Vector2.one, new Color(.86f, .82f, .92f), -60, null);
            altarRenderer.localPosition = Vector3.zero;
            var block = altarRenderer.gameObject;
            foreach (var (offset, size) in new[] { (new Vector2(-2.15f, .3f), new Vector2(1.3f, 1.1f)), (new Vector2(2.15f, .3f), new Vector2(1.3f, 1.1f)), (new Vector2(0, 1.25f), new Vector2(2.2f, .9f)) })
            {
                var c = block.AddComponent<BoxCollider2D>(); c.offset = offset; c.size = size;
            }
            block.AddComponent<WorldObstacle>();

            // 포탈 아래로 뻗은 보라 균열
            Flat(root, "Abyss Floor Crack", crack, new Vector2(.1f, -1.75f), new Vector2(.62f, .5f), new Color(1f, 1f, 1f, .9f), -88, null);
            Light(root, "Crack Glow", glow, additive, new Vector2(0, -1.6f), 2.2f, new Color(.62f, .3f, 1f, .22f), 3.6f, -87);

            // 길가 수정 무더기 (사람과 앞뒤가 맞게)
            foreach (var (p, flip, scale) in new[] { (new Vector2(-2.75f, -2.2f), false, .55f), (new Vector2(2.35f, -2.75f), true, .48f) })
            {
                var o = new GameObject("Abyss Crystal Shards");
                o.transform.SetParent(root, false); o.transform.localPosition = p; o.transform.localScale = Vector3.one * scale;
                var r = o.AddComponent<SpriteRenderer>(); r.sprite = shards; r.flipX = flip; r.color = new Color(.9f, .86f, .95f);
                o.AddComponent<WorldDepthSort>();
                Light(root, "Shard Glow", glow, additive, p + new Vector2(0, .45f), .9f, new Color(.7f, .4f, 1f, .3f), 2.6f, 9000);
            }

            // 수정 앞에서 포탈이 묻히지 않도록 고리 안쪽을 밝힌다
            Light(root, "Portal Core Glow", glow, additive, Vector2.zero, .75f, new Color(.85f, .65f, 1f, .32f), 2.2f, 60);

            // 수정에서 번지는 보라 빛과 바닥 안개
            Light(root, "Altar Glow", glow, additive, new Vector2(0, 1.9f), 3.2f, new Color(.6f, .32f, 1f, .32f), 4f, 9000);
            Light(root, "Portal Floor Glow", glow, additive, new Vector2(0, -.25f), 2.4f, new Color(.62f, .35f, 1f, .24f), 3.1f, -86);
            foreach (Vector2 p in new Vector2[] { new(-1.6f, -.9f), new(1.5f, -.5f), new(.2f, -2.3f) })
                Mist(root, mist, p, new Color(.72f, .55f, 1f, .12f), 1.2f, 9100);
        }

        // ───────────────────────── 공용 ─────────────────────────
        private static (Sprite glow, Sprite mist, Material additive) LightArt()
        {
            Sprite glow = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/_Project/Art/Field2/LightGlow.png");
            Sprite mist = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/_Project/Art/Field2/MistPuff.png");
            Material additive = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Art/Field2/LightAdditive.mat");
            if (glow == null || mist == null || additive == null) throw new InvalidOperationException("Missing Field2 light art.");
            return (glow, mist, additive);
        }

        // 심연 그림의 한 부분을 스프라이트 에셋으로 만든다. pivot은 그림 전체 기준 픽셀 좌표(왼쪽 위 원점)
        private static Sprite AbyssPiece(string name, int x, int y, int w, int h, Vector2 pivot, float pixelsPerUnit) =>
            SheetPiece(AbyssSheet, AbyssTiles + name + ".asset", x, y, w, h, new Vector2((pivot.x - x) / w, (y + h - pivot.y) / h), pixelsPerUnit);

        // 이끼 그림(Art/BossGate)을 도트 그대로(32px = 1칸, 발밑 기준) 스프라이트로 들여온다
        private static Sprite MossArt(string name)
        {
            string path = MossArtFolder + name + ".png";
            var importer = (TextureImporter)AssetImporter.GetAtPath(path) ?? throw new InvalidOperationException("Missing " + path);
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.textureType = TextureImporterType.Sprite; settings.spriteMode = (int)SpriteImportMode.Single;
            settings.spritePixelsPerUnit = 32; settings.spriteAlignment = (int)SpriteAlignment.BottomCenter; settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.filterMode = FilterMode.Point; settings.mipmapEnabled = false; settings.alphaIsTransparency = true;
            importer.SetTextureSettings(settings);
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Sprite>(path) ?? throw new InvalidOperationException(path + " is not a sprite.");
        }

        // 그림의 한 부분(픽셀 기준 왼쪽 위 원점)을 스프라이트 에셋으로 만든다. 이미 있으면 그대로 쓴다.
        private static Sprite SheetPiece(string sheet, string path, int x, int y, int w, int h, Vector2 pivot, float pixelsPerUnit)
        {
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite != null) return sprite;
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(sheet) ?? throw new InvalidOperationException("Missing art " + sheet);
            sprite = Sprite.Create(texture, new Rect(x, texture.height - y - h, w, h), pivot, pixelsPerUnit, 0, SpriteMeshType.FullRect);
            sprite.name = System.IO.Path.GetFileNameWithoutExtension(path);
            AssetDatabase.CreateAsset(sprite, path);
            return sprite;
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

        private static Transform Child(Transform parent, string name, Sprite sprite, Vector2 local, Color color)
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

        private static void Mist(Transform root, Sprite mist, Vector2 local, Color color, float scale, int order)
        {
            var puff = Flat(root, "Gate Mist", mist, local, Vector2.one * scale, color, order, null);
            var drift = puff.gameObject.AddComponent<MistDrift>();
            var so = new SerializedObject(drift);
            so.FindProperty("drift").floatValue = .35f; so.FindProperty("period").floatValue = 13f;
            so.FindProperty("minAlpha").floatValue = color.a * .5f; so.FindProperty("maxAlpha").floatValue = color.a * 1.3f;
            so.ApplyModifiedPropertiesWithoutUndo();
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
