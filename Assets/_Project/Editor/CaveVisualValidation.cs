using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PersistentWorld.Combat;
using PersistentWorld.Networking;
using PersistentWorld.Player;
using PersistentWorld.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace PersistentWorld.Editor
{
    [InitializeOnLoad]
    public static class CaveVisualValidation
    {
        private const string Key = "PersistentWorld.CaveVisual";
        private static bool BoundaryOnly => NetworkSandbox.HasArgument("-pwa-cave-boundaries");
        private static string Output => "Library/Validation/CaveVisual/" + (BoundaryOnly ? "WallBoundaries" : "After");
        private const ulong ActorId = 60001;
        private static readonly List<string> Results = new();
        private static readonly List<(string name, Vector2 position)> Samples = new();
        private static NetworkGameWorld world;
        private static ArcherController actor;
        private static SpriteRenderer body;
        private static Tilemap ground;
        private static Transform cave;
        private static Camera camera;
        private static int index, phase, checks;
        private static double deadline, next;
        private static readonly Queue<Vector2> Route = new();
        private static readonly Dictionary<Vector3Int,bool> ClearCells = new();
        private static Vector2 lastProgress, probeDirection, probeApproach;
        private static double progressAt, probeEnds;
        private static float walked;
        private static Vector2 previousPosition;
        private static int visitedCells;
        [Serializable] private sealed class SavedSetup
        {
            public SceneSetup[] scenes;
            public string[] enabledColliders;
        }

        static CaveVisualValidation()
        {
            if (SessionState.GetBool(Key,false)) EditorApplication.playModeStateChanged += Entered;
            if (SessionState.GetBool(Key + "Restore",false)) EditorApplication.playModeStateChanged += RestoreAfterPlay;
        }

        [MenuItem("Tools/Persistent World/Dungeon/Validate Cave Player Visuals (Play)")]
        public static void RunInEditor() => RunBatch();

        public static void RunBatch()
        {
            // Refuse before touching state when an interactive session cannot be restored safely.
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            { Debug.LogError("CAVE_VISUAL_VALIDATION_NOT_STARTED: leave current Play state unchanged; run from Edit Mode."); return; }
            for (int i = 0; !Application.isBatchMode && i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (scene.isDirty || string.IsNullOrEmpty(scene.path))
                { Debug.LogError("CAVE_VISUAL_VALIDATION_NOT_STARTED: save scene changes first; current scenes preserved."); return; }
            }
            try
            {
                Require(!EditorApplication.isPlaying,"start in Edit Mode");
                if (Application.isBatchMode) Require(NetworkSandbox.HasArgument("-pwa-server"),"launch batch with -pwa-server, without -quit");
                SessionState.SetString(Key + "Setup",JsonUtility.ToJson(new SavedSetup { scenes = EditorSceneManager.GetSceneManagerSetup() }));
                SessionState.SetBool(Key + "Restore",!Application.isBatchMode);
                SessionState.SetBool(Key + "BackgroundOriginal",Application.runInBackground);
                SessionState.SetBool(Key + "BackgroundRestore",true);
                Application.runInBackground = true;
                foreach (string name in new[] { "PWA_DATA_DIR", "PWA_GAME_PORT", "PWA_HEALTH_PORT" })
                    SessionState.SetString(Key + name,Environment.GetEnvironmentVariable(name) ?? "");
                SessionState.SetBool(Key + "Environment",true);
                Environment.SetEnvironmentVariable("PWA_DATA_DIR",Path.GetFullPath(Output + "/IsolatedData"));
                Environment.SetEnvironmentVariable("PWA_GAME_PORT","17779");
                Environment.SetEnvironmentVariable("PWA_HEALTH_PORT","18083");
                EditorSceneManager.OpenScene(NetworkGameBuild.ScenePath);
                var prepared = Object.FindFirstObjectByType<NetworkGameWorld>();
                var preparedCave = prepared.maps[(int)GameArea.CaveFloor1];
                var saved = JsonUtility.FromJson<SavedSetup>(SessionState.GetString(Key + "Setup",""));
                saved.enabledColliders = preparedCave.GetComponentsInChildren<Collider2D>(true)
                    .Where(c=>c.enabled).Select(c=>ColliderPath(preparedCave,c)).ToArray();
                SessionState.SetString(Key + "Setup",JsonUtility.ToJson(saved));
                SessionState.SetBool(Key,true);
                EditorApplication.playModeStateChanged -= Entered;
                EditorApplication.playModeStateChanged += Entered;
                EditorApplication.EnterPlaymode();
            }
            catch (Exception error) { Finish(error); }
        }

        private static void Require(bool value,string description)
        {
            if (!value) throw new InvalidOperationException(description);
            checks++;
        }

        private static void Entered(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredPlayMode) return;
            EditorApplication.playModeStateChanged -= Entered;
            try
            {
                Results.Clear(); Samples.Clear(); index = phase = checks = 0;
                world = Object.FindFirstObjectByType<NetworkGameWorld>();
                Require(world != null,"runtime network world");
                // Synthetic actor only; no account reservation, quest ticks or character writes.
                world.enabled = false;
                Application.runInBackground = true;
                cave = world.maps[(int)GameArea.CaveFloor1];
                ground = cave.GetComponentsInChildren<Tilemap>(true).First(m=>m.name == "Cave Ground");
                if (!world.manager.IsServer && !NetworkSandbox.HasArgument("-pwa-server"))
                {
                    // GUI launch has no server argument: undo client-side collider suppression only for the test map.
                    cave.gameObject.SetActive(true);
                    var saved = JsonUtility.FromJson<SavedSetup>(SessionState.GetString(Key + "Setup",""));
                    var enabledPaths = new HashSet<string>(saved.enabledColliders);
                    foreach (var collider in cave.GetComponentsInChildren<Collider2D>(true))
                        collider.enabled = enabledPaths.Contains(ColliderPath(cave,collider));
                    world.gameCamera.enabled = false;
                    Require(world.GetComponent<NetworkSandbox>().StartServer(),"GUI local server starts");
                }
                deadline = EditorApplication.timeSinceStartup + 180;
                next = 0;
                EditorApplication.update += Tick;
            }
            catch (Exception error) { Finish(error); }
        }

        private static string ColliderPath(Transform root,Collider2D collider)
        {
            var indices = new List<int>();
            Transform current = collider.transform;
            while (current != root) { indices.Add(current.GetSiblingIndex()); current = current.parent; }
            indices.Reverse();
            return string.Join("/",indices) + ":" + Array.IndexOf(collider.GetComponents<Collider2D>(),collider);
        }

        private static void RestoreAfterPlay(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredEditMode) return;
            EditorApplication.playModeStateChanged -= RestoreAfterPlay;
            SessionState.SetBool(Key + "Restore",false);
            var saved = JsonUtility.FromJson<SavedSetup>(SessionState.GetString(Key + "Setup",""));
            if (saved != null && saved.scenes != null) EditorSceneManager.RestoreSceneManagerSetup(saved.scenes);
        }

        private static bool Blocked(Vector2 position) => Physics2D.OverlapCircleAll(position,.3f)
            .Any(c=>c.enabled && !c.isTrigger && c.GetComponentInParent<WorldObstacle>() != null);

        private static Vector2 WalkableNear(Vector2 local)
        {
            Vector2 desired = NetworkGameWorld.Origin(GameArea.CaveFloor1) + local;
            Vector2 best = default; float distance = float.PositiveInfinity;
            foreach (Vector3Int cell in ground.cellBounds.allPositionsWithin)
            {
                if (!ground.HasTile(cell)) continue;
                Vector2 point = ground.GetCellCenterWorld(cell);
                float d = (point-desired).sqrMagnitude;
                if (d >= distance || Blocked(point)) continue;
                best = point; distance = d;
            }
            Require(distance < 16,"walkable location within four units of " + local);
            return best;
        }

        private static void Setup()
        {
            actor = Object.Instantiate(world.actorPrefab).GetComponent<ArcherController>();
            actor.name = "Cave Visual Player (CooperativeActor)";
            actor.AcceptLocalInput = false; actor.enabled = true;
            actor.GetComponent<Rigidbody2D>().simulated = true;
            actor.GetComponent<NetworkActorContext>().ClientId = ActorId;
            world.Actors.Add(ActorId,actor); world.Parties.Add(ActorId,"Visual player");
            actor.Health.Invulnerable = true;
            body = actor.GetComponent<SpriteRenderer>();
            Require(body != null && actor.GetComponent<ArcherSpriteAnimator>() != null,"actual player renderer and animator");
            camera = new GameObject("Cave Play Visual Camera").AddComponent<Camera>();
            camera.orthographic = true; camera.orthographicSize = 5.5f;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(.035f,.031f,.035f);
            camera.enabled = false;
            var floor = cave.GetComponentInChildren<CaveDungeonFloor>();
            Require(world.Parties.Create(ActorId,out _),"visual solo party");
            world.Parties.Move(ActorId,GameArea.Field2);
            Require(world.Parties.EnterDungeon(ActorId,out _,out _),"visual cave occupancy");
            // Geometry walk only: do not start combat or change encounter balance to make navigation pass.
            ClearCells.Clear(); Route.Clear(); walked = 0; visitedCells = 0;
            float scale = CaveFloorBuilder.MapScale;
            void Local(string label, Vector2 point) => Samples.Add((label,WalkableNear(point * scale)));
            void Room(int i,string suffix = "") => Samples.Add(("Room_" + "BCDEF"[i] + suffix,
                WalkableNear((Vector2)floor.encounterZones[i].position-NetworkGameWorld.Origin(GameArea.CaveFloor1))));
            Local("Entrance",new(-25,-15)); Room(0);
            Local("Passage",new(-13,1)); Room(1); Room(2); Room(1,"_Return");
            Local("BypassEntry",new(8,3)); Local("BypassMiddle",new(13,3));
            Local("BypassTurn",new(17,-1)); Local("BypassExit",new(17,-7)); Room(3); Room(4);
            Local("UpperWallCorner",new(24,24));
            Local("NextEntrance",new(22,23)); Local("LowerWallCorner",new(-28,-17));
            Local("Exit",new(-27,-16));
            // Probe behind a real depth-sorted decoration rather than fabricate a cover sprite.
            var decor = cave.GetComponentsInChildren<SpriteRenderer>(true)
                .Where(r=>r.GetComponent<WorldDepthSort>() != null && r.GetComponentInParent<ServerWorldEntity>() == null && r.bounds.size.y > .5f)
                .OrderByDescending(r=>r.bounds.size.y).FirstOrDefault();
            Require(decor != null,"existing cave decoration for occlusion probe");
            Vector2 behind = (Vector2)decor.transform.position + Vector2.up * .65f;
            Samples.Add(("BehindDecoration",WalkableNear(behind-NetworkGameWorld.Origin(GameArea.CaveFloor1))));
            Results.Add("Decoration probe=" + decor.name + " world=" + decor.transform.position);
            if (BoundaryOnly) Samples.RemoveAll(s=>s.name != "Entrance" && s.name != "UpperWallCorner" && s.name != "LowerWallCorner");
            else
            {
                InspectWallPixels();Results.Add(InspectDecorationWallOverlap(cave));
                int markers=0;
                foreach(var zone in floor.encounterZones)foreach(Transform marker in zone)
                {
                    Require(ground.HasTile(ground.WorldToCell(marker.position))&&!Blocked(marker.position),"spawn floor/collider clearance "+zone.name+"/"+marker.name);markers++;
                }
                Results.Add("PASS authored spawn floor/collider clearance markers="+markers);
            }
            // Only initial placement is a teleport. Every subsequent sample is reached by real input/physics.
            world.Teleport(ActorId,GameArea.CaveFloor1,Samples[0].position-NetworkGameWorld.Origin(GameArea.CaveFloor1));
            actor.Health.Invulnerable = true;
            previousPosition = actor.transform.position;
            progressAt = EditorApplication.timeSinceStartup;
        }

        private static void Tick()
        {
            try
            {
                if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("visual walk validation exceeded 180 seconds");
                if (phase == 0)
                {
                    if (!world.manager.IsServer) return;
                    Setup(); phase = 1; return;
                }
                Vector2 position = actor.transform.position;
                walked += Vector2.Distance(previousPosition,position); previousPosition = position;
                Require(actor.enabled && actor.GetComponent<Rigidbody2D>().simulated,"controller and physics remain active");
                CheckPenetration();
                if (phase == 1)
                {
                    BuildRoute(Samples[index].position);
                    lastProgress = position; progressAt = EditorApplication.timeSinceStartup;
                    phase = 2;
                }
                if (phase == 2)
                {
                    while (Route.Count > 0 && Vector2.Distance(position,Route.Peek()) < .12f) Route.Dequeue();
                    if (Route.Count > 0)
                    {
                        Vector2 direction = (Route.Peek()-position).normalized;
                        world.Input(ActorId,direction,direction,position,0);
                        if (Vector2.Distance(lastProgress,position) > .15f)
                        { lastProgress = position; progressAt = EditorApplication.timeSinceStartup; }
                        if (EditorApplication.timeSinceStartup-progressAt > 4)
                            throw new InvalidOperationException("walk blocked toward " + Samples[index].name + " at " + position + " target=" + Route.Peek());
                        return;
                    }
                    world.Input(ActorId,Vector2.zero,Vector2.right,position,0);
                    next = EditorApplication.timeSinceStartup + .15; phase = 3; return;
                }
                if (phase == 3)
                {
                    if (EditorApplication.timeSinceStartup < next) return;
                    Capture(Samples[index].name);
                    if (index == 0 || Samples[index].name.Contains("Corner")) { StartBoundaryProbe(); return; }
                    AdvanceSample();
                    return;
                }
                if (phase == 4)
                {
                    while (Route.Count > 0 && Vector2.Distance(position,Route.Peek()) < .12f) Route.Dequeue();
                    if (Route.Count == 0)
                    { world.Input(ActorId,Vector2.zero,probeDirection,position,0); phase = 5; probeEnds = EditorApplication.timeSinceStartup + 1.25; return; }
                    world.Input(ActorId,(Route.Peek()-position).normalized,probeDirection,position,0);
                    return;
                }
                if (phase == 5)
                {
                    world.Input(ActorId,probeDirection,probeDirection,position,0);
                    if (EditorApplication.timeSinceStartup < probeEnds) return;
                    world.Input(ActorId,Vector2.zero,probeDirection,position,0);
                    CheckPenetration();
                    Require(actor.GetComponentsInChildren<Collider2D>().Where(c=>c.enabled && !c.isTrigger).Any(own=>
                        Physics2D.OverlapCircleAll(position,1).Any(obstacle=>obstacle.enabled && !obstacle.isTrigger && obstacle.name == "Rock Collision" &&
                            own.Distance(obstacle).distance <= .06f)),"boundary walk actually reaches a solid collider");
                    Results.Add("PASS physical wall approach without penetration pos=" + position);
                    Capture(Samples[index].name + "_CollisionBoundary"); phase = 6; return;
                }
                if (phase == 6)
                {
                    if (Vector2.Distance(position,probeApproach) > .1f)
                    { world.Input(ActorId,(probeApproach-position).normalized,-probeDirection,position,0); return; }
                    world.Input(ActorId,Vector2.zero,Vector2.right,position,0);
                    AdvanceSample();
                }
            }
            catch (Exception error) { Finish(error); }
        }

        private static void AdvanceSample()
        {
            Results.Add("WALK reached=" + Samples[index].name + " distance=" + walked.ToString("F2"));
            if (++index == Samples.Count) { CaptureOverview(); Finish(null); return; }
            phase = 1;
        }

        private static void CaptureOverview()
        {
            Vector3 previousCameraPosition = camera.transform.position;
            float previousSize = camera.orthographicSize;
            Texture2D image = null;
            try
            {
                Bounds bounds = ground.localBounds;
                Vector3 center = ground.transform.TransformPoint(bounds.center);
                Vector3 size = ground.transform.TransformVector(bounds.size);
                camera.transform.position = new Vector3(center.x,center.y,previousCameraPosition.z);
                camera.orthographicSize = Mathf.Max(Mathf.Abs(size.y)*.5f,Mathf.Abs(size.x)*.5f/(1280f/800f)) + 1f;
                image = Render();
                Directory.CreateDirectory(Output);
                File.WriteAllBytes(Path.Combine(Output,"Overview.png"),image.EncodeToPNG());
                Results.Add("PASS actual Play camera Overview.png groundBounds=" + bounds + " size=" + camera.orthographicSize);
            }
            finally
            {
                camera.transform.position = previousCameraPosition;
                camera.orthographicSize = previousSize;
                if (image != null) Object.DestroyImmediate(image);
            }
        }

        private static bool ClearCell(Vector3Int cell)
        {
            if (!ClearCells.TryGetValue(cell,out bool clear))
            {
                clear = ground.HasTile(cell) && !Blocked(ground.GetCellCenterWorld(cell));
                ClearCells[cell] = clear;
            }
            return clear;
        }

        private static void BuildRoute(Vector2 target)
        {
            Vector3Int start = ground.WorldToCell(actor.transform.position), goal = ground.WorldToCell(target);
            Require(ClearCell(start) && ClearCell(goal),"walk endpoints have collider clearance " + Samples[index].name);
            var pending = new Queue<Vector3Int>(); var previous = new Dictionary<Vector3Int,Vector3Int>();
            pending.Enqueue(start); previous[start] = start;
            Vector3Int[] offsets = { Vector3Int.up,Vector3Int.down,Vector3Int.left,Vector3Int.right };
            while (pending.Count > 0 && !previous.ContainsKey(goal))
            {
                var cell = pending.Dequeue();
                foreach (var offset in offsets)
                {
                    var neighbor = cell + offset;
                    if (previous.ContainsKey(neighbor) || !ClearCell(neighbor)) continue;
                    previous[neighbor] = cell; pending.Enqueue(neighbor);
                }
            }
            Require(previous.ContainsKey(goal),"connected walk route to " + Samples[index].name);
            var path = new List<Vector2>();
            for (var cell = goal; cell != start; cell = previous[cell]) path.Add(ground.GetCellCenterWorld(cell));
            path.Reverse(); Route.Clear(); foreach (var point in path) Route.Enqueue(point);
            visitedCells += path.Count;
            Results.Add("ROUTE " + Samples[index].name + " cells=" + path.Count);
        }

        private static void CheckPenetration()
        {
            foreach (var own in actor.GetComponentsInChildren<Collider2D>())
            {
                if (!own.enabled || own.isTrigger) continue;
                foreach (var obstacle in Physics2D.OverlapBoxAll(own.bounds.center,own.bounds.size,0))
                {
                    if (!obstacle.enabled || obstacle.isTrigger || obstacle.GetComponentInParent<WorldObstacle>() == null) continue;
                    var distance = own.Distance(obstacle);
                    Require(!distance.isOverlapped || distance.distance > -.035f,"physical penetration into " + obstacle.name + " distance=" + distance.distance);
                }
            }
        }

        private static void StartBoundaryProbe()
        {
            Vector2 origin = actor.transform.position;
            Vector2 approach = default; float best = float.PositiveInfinity;
            foreach (var cell in ground.cellBounds.allPositionsWithin)
            {
                if (!ClearCell(cell)) continue;
                Vector2 point = ground.GetCellCenterWorld(cell);
                float d = (point-origin).sqrMagnitude;
                if (d >= best) continue;
                foreach (Vector2 direction in new[] {Vector2.up,Vector2.down,Vector2.left,Vector2.right})
                    if (Physics2D.CircleCastAll(point,.3f,direction,.9f)
                        .Where(h=>h.collider.enabled && !h.collider.isTrigger && h.collider.GetComponentInParent<WorldObstacle>() != null)
                        .OrderBy(h=>h.distance).FirstOrDefault().collider is Collider2D hit && hit.name == "Rock Collision")
                    { approach = point; probeDirection = direction; best = d; break; }
            }
            Require(!float.IsPositiveInfinity(best),"physical boundary probe target exists");
            probeApproach = approach;
            BuildRoute(approach); phase = 4;
        }

        private static void InspectWallPixels()
        {
            int tested = 0, intrusion = 0;
            foreach (var map in cave.GetComponentsInChildren<Tilemap>(true).Where(m=>m.name == "Cave Walls" || m.name == "Cave Wall Faces"))
            foreach (var cell in map.cellBounds.allPositionsWithin)
            {
                Sprite sprite = map.GetSprite(cell); if (sprite == null) continue;
                Require(sprite.texture.isReadable,"wall atlas readable for opaque boundary inspection");
                Rect rect = sprite.rect;
                Vector3 anchor = map.CellToLocalInterpolated((Vector3)cell + map.tileAnchor);
                Matrix4x4 matrix = map.GetTransformMatrix(cell);
                for (int y = 0; y < (int)rect.height; y += 2)
                for (int x = 0; x < (int)rect.width; x += 2)
                {
                    if (sprite.texture.GetPixel((int)rect.x+x,(int)rect.y+y).a < .1f) continue;
                    Vector3 local = new Vector3((x+.5f-sprite.pivot.x)/sprite.pixelsPerUnit,(y+.5f-sprite.pivot.y)/sprite.pixelsPerUnit);
                    Vector3 point = map.transform.TransformPoint(anchor + matrix.MultiplyPoint3x4(local));
                    tested++;
                    if (!ground.HasTile(ground.WorldToCell(point))) continue;
                    intrusion++;
                    if (intrusion < 5) Results.Add("WALL_INTRUSION " + map.name + " tile=" + cell + " world=" + point);
                }
            }
            Results.Add("Opaque wall sample pixels=" + tested + " floorIntrusions=" + intrusion + " sampling=2px");
            Require(tested > 0 && intrusion == 0,"wall art must remain outside floor mask");
        }

        internal static string InspectDecorationWallOverlap(Transform root)
        {
            var wallMaps=root.GetComponentsInChildren<Tilemap>(true)
                .Where(m=>m.name=="Cave Walls"||m.name=="Cave Wall Faces").ToArray();
            var cache=new Dictionary<Texture2D,Color32[]>();
            bool Opaque(Sprite sprite,int x,int y)
            {
                if(x<0||y<0||x>=sprite.rect.width||y>=sprite.rect.height)return false;
                if(!cache.TryGetValue(sprite.texture,out var pixels))cache[sprite.texture]=pixels=sprite.texture.GetPixels32();
                return pixels[((int)sprite.rect.y+y)*sprite.texture.width+(int)sprite.rect.x+x].a>20;
            }
            int props=0,samples=0,overlaps=0;var names=new HashSet<string>();
            foreach(var renderer in root.GetComponentsInChildren<SpriteRenderer>(true))
            {
                Sprite sprite=renderer.sprite;
                if(sprite==null||!AssetDatabase.GetAssetPath(sprite.texture).EndsWith("/decorative.png"))continue;
                props++;
                for(int y=0;y<sprite.rect.height;y++)for(int x=0;x<sprite.rect.width;x++)
                {
                    if(!Opaque(sprite,x,y))continue;samples++;
                    Vector3 point=renderer.transform.TransformPoint(new Vector3((x+.5f-sprite.pivot.x)/sprite.pixelsPerUnit,(y+.5f-sprite.pivot.y)/sprite.pixelsPerUnit,0));
                    bool hit=false;
                    foreach(var map in wallMaps)
                    {
                        Vector3Int cell=map.WorldToCell(point);
                        for(int offset=-1;offset<=2&&!hit;offset++)
                        {
                            Vector3Int candidate=cell+Vector3Int.up*offset;Sprite wall=map.GetSprite(candidate);if(wall==null)continue;
                            Vector3 anchor=map.CellToLocalInterpolated((Vector3)candidate+map.tileAnchor);
                            Vector3 local=map.transform.InverseTransformPoint(point)-anchor;
                            hit=Opaque(wall,Mathf.FloorToInt(local.x*wall.pixelsPerUnit+wall.pivot.x),Mathf.FloorToInt(local.y*wall.pixelsPerUnit+wall.pivot.y));
                        }
                        if(hit)break;
                    }
                    if(hit){overlaps++;names.Add(renderer.name);}
                }
            }
            if(props==0||overlaps>0)throw new InvalidOperationException("Decoration/wall opaque overlap pixels="+overlaps+" props="+string.Join(",",names));
            return "PASS decoration/wall opaque overlap=0 props="+props+" sampledPixels="+samples;
        }

        private static Texture2D Render()
        {
            var target = new RenderTexture(1280,800,24);
            RenderTexture previous = RenderTexture.active;
            try
            {
                camera.targetTexture = target; camera.Render(); RenderTexture.active = target;
                var image = new Texture2D(1280,800,TextureFormat.RGB24,false);
                image.ReadPixels(new Rect(0,0,1280,800),0,0); image.Apply();
                return image;
            }
            finally
            {
                camera.targetTexture = null; RenderTexture.active = previous;
                target.Release(); Object.DestroyImmediate(target);
            }
        }

        private static void Capture(string label)
        {
            Require(body.enabled && body.gameObject.activeInHierarchy && body.sprite != null && body.color.a > .95f,label + " enabled opaque player frame");
            Require(body.sprite.rect.width > 1 && body.sprite.rect.height > 1,label + " nonempty sprite rectangle");
            int groundOrder = ground.GetComponent<TilemapRenderer>().sortingOrder;
            Require(body.sortingOrder > groundOrder,label + " player above ground order " + groundOrder);
            if (!label.EndsWith("_CollisionBoundary",StringComparison.Ordinal)) Require(!Blocked(actor.transform.position),label + " player feet clear of solid obstacles");
            camera.transform.position = new Vector3(body.bounds.center.x,body.bounds.center.y,-10);
            Texture2D shown = null, hidden = null;
            try
            {
                shown = Render();
                Directory.CreateDirectory(Output);
                File.WriteAllBytes(Path.Combine(Output,label + ".png"),shown.EncodeToPNG());
                body.enabled = false; hidden = Render(); body.enabled = true;
                Color32[] a = shown.GetPixels32(), b = hidden.GetPixels32();
                int changed = 0;
                for (int i = 0; i < a.Length; i++)
                    if (Math.Abs(a[i].r-b[i].r)+Math.Abs(a[i].g-b[i].g)+Math.Abs(a[i].b-b[i].b) > 24) changed++;
                Results.Add(label + " pos=" + actor.transform.position + " enabled=" + body.enabled + " alpha=" + body.color.a +
                    " order=" + body.sortingOrder + " ground=" + groundOrder + " frame=" + body.sprite.name +
                    " textureReadable=" + body.sprite.texture.isReadable + " playerPixels=" + changed +
                    " nearbySolid=" + Physics2D.OverlapCircleAll(actor.transform.position,1).Count(c=>c.GetComponentInParent<WorldObstacle>() != null));
                Results.Add("  walls=" + string.Join(";",cave.GetComponentsInChildren<Tilemap>(true)
                    .Where(m=>m.name.Contains("Wall")).Select(m=>m.name + " order=" + m.GetComponent<TilemapRenderer>().sortingOrder +
                        " feetTile=" + m.HasTile(m.WorldToCell(actor.transform.position)) +
                        " headTile=" + m.HasTile(m.WorldToCell(body.bounds.max)))));
                if (label.EndsWith("_CollisionBoundary",StringComparison.Ordinal)) RecordFeetGeometry();
                Require(changed >= 24,label + " player contributes at least 24 visible pixels; actual=" + changed);
            }
            finally
            {
                body.enabled = true;
                if (shown != null) Object.DestroyImmediate(shown);
                if (hidden != null) Object.DestroyImmediate(hidden);
            }
        }

        private static void RecordFeetGeometry()
        {
            Sprite sprite = body.sprite;
            int firstOpaque = -1;
            if (sprite.texture.isReadable)
            {
                Rect rect = sprite.rect;
                for (int y = 0; y < (int)rect.height && firstOpaque < 0; y++)
                for (int x = 0; x < (int)rect.width; x++)
                    if (sprite.texture.GetPixel((int)rect.x+x,(int)rect.y+y).a > .1f)
                    { firstOpaque = y; break; }
            }
            string foot = firstOpaque < 0 ? "unavailable" : body.transform.TransformPoint(new Vector3(0,
                (firstOpaque+.5f-sprite.pivot.y)/sprite.pixelsPerUnit,0)).y.ToString("F3");
            Results.Add("  visualFeet opaqueY=" + foot + " spriteBoundsMinY=" + body.bounds.min.y.ToString("F3") +
                " actorPivotY=" + actor.transform.position.y.ToString("F3") + " firstOpaqueRow=" + firstOpaque);
            foreach (var collider in actor.GetComponentsInChildren<Collider2D>().Where(c=>c.enabled && !c.isTrigger))
            {
                float nearest = float.PositiveInfinity;
                foreach (var obstacle in Physics2D.OverlapCircleAll(actor.transform.position,1))
                    if (obstacle.enabled && !obstacle.isTrigger && obstacle.GetComponentInParent<WorldObstacle>() != null)
                        nearest = Mathf.Min(nearest,collider.Distance(obstacle).distance);
                string radius = collider is CircleCollider2D circle
                    ? (circle.radius*Mathf.Max(Mathf.Abs(circle.transform.lossyScale.x),Mathf.Abs(circle.transform.lossyScale.y))).ToString("F3") : "noncircle";
                Results.Add("  physicsFeet boundsMinY=" + collider.bounds.min.y.ToString("F3") + " worldRadius=" + radius +
                    " closestWallDistance=" + nearest.ToString("F3") + " spriteOverhangY=" + (collider.bounds.min.y-body.bounds.min.y).ToString("F3") +
                    " (visual bounds/opaque-foot offsets are reported separately from physical penetration)");
            }
        }

        private static void Finish(Exception error)
        {
            EditorApplication.update -= Tick; EditorApplication.playModeStateChanged -= Entered;
            SessionState.SetBool(Key,false);
            if (SessionState.GetBool(Key + "BackgroundRestore",false))
            {
                Application.runInBackground = SessionState.GetBool(Key + "BackgroundOriginal",false);
                SessionState.SetBool(Key + "BackgroundRestore",false);
            }
            if (SessionState.GetBool(Key + "Environment",false))
            {
                foreach (string name in new[] { "PWA_DATA_DIR", "PWA_GAME_PORT", "PWA_HEALTH_PORT" })
                {
                    string value = SessionState.GetString(Key + name,"");
                    Environment.SetEnvironmentVariable(name,string.IsNullOrEmpty(value) ? null : value);
                }
                SessionState.SetBool(Key + "Environment",false);
            }
            string report = (error == null ? "CAVE_VISUAL_VALIDATION_OK" : "CAVE_VISUAL_VALIDATION_FAILED") + " checks=" + checks + "\n" +
                string.Join("\n",Results) + "\nWalk distance=" + walked.ToString("F2") + " routeCells=" + visitedCells +
                "\nScope: actual CooperativeActor, live controller/physics, NetworkGameWorld.Input, geometry-only walking without starting combat; one initial placement only." +
                (BoundaryOnly ? " Three physical probes target actual Rock Collision walls." : " Wall opaque pixels sampled every 2px.") +
                " No account reserved/saved. Network client proxy rendering and subjective visual acceptance are not verified." +
                (error == null ? "" : "\n" + error);
            Directory.CreateDirectory(Output); File.WriteAllText(Path.Combine(Output,"결과.txt"),report);
            if (error == null) Debug.Log(report); else Debug.LogError(report);
            if (Application.isBatchMode) EditorApplication.Exit(error == null ? 0 : 1);
            else if (SessionState.GetBool(Key + "Restore",false))
            {
                if (EditorApplication.isPlaying)
                {
                    EditorApplication.playModeStateChanged -= RestoreAfterPlay;
                    EditorApplication.playModeStateChanged += RestoreAfterPlay;
                    EditorApplication.ExitPlaymode();
                }
                else RestoreAfterPlay(PlayModeStateChange.EnteredEditMode);
            }
        }
    }
}
