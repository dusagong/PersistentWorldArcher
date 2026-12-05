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
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace PersistentWorld.Editor
{
    public static class CaveFloorBuilder
    {
        public const float MapScale = .82f;
        public static readonly Vector2 FieldEntrance = new(-16.5f, 9.5f);
        private const string Art = "Assets/_Project/Art/Caves/";
        private const string Tiles = "Assets/_Project/EnvironmentTiles/Caves/";
        private const string ScenePath = "Assets/_Project/Scenes/CaveFloor1.unity";
        private static readonly Vector2[] Centers = { new(-21,-2), new(-4,5), new(-5,16), new(12,-7), new(22,10) };
        private static readonly Vector2[] Sizes = { new(12,10), new(14,12), new(10,8), new(16,12), new(16,14) };
        private static readonly HashSet<Vector2Int> floor = new();

        [MenuItem("Tools/Persistent World/Dungeon/Prepare Cave Floor One")]
        public static void Prepare()
        {
            Directory.CreateDirectory(Tiles);
            Directory.CreateDirectory("Assets/_Project/Prefabs/Caves");
            AssetDatabase.Refresh();
            foreach (string file in Directory.GetFiles(Art, "*.png", SearchOption.AllDirectories)) Import(file, false);
            Import("Assets/_Project/Resources/Monsters/CaveHunterActions.png", true);
            Import("Assets/_Project/Resources/Monsters/CaveCasterActions.png", true);
            GameObject hunter = Monster(false), caster = Monster(true);
            BuildScene(hunter, caster);
            AddEntrance();
            NetworkGameBuild.Prepare();
            AssetDatabase.SaveAssets();
            Capture();
            Debug.Log("CAVE_FLOOR_READY cells=" + floor.Count);
        }

        public static void RefreshAndValidate()
        {
            BuildScene(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Caves/CaveHunter.prefab"),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Caves/CaveCaster.prefab"));
            AddEntrance();
            NetworkGameBuild.Prepare();
            AssetDatabase.SaveAssets();
            CaveDungeonValidation.RunBatch();
        }

        [MenuItem("Tools/Persistent World/Dungeon/Refresh Cave Visuals")]
        public static void RefreshVisuals() => RefreshVisuals(true);

        public static void RefreshVisuals(bool pruneUnused)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Leave Play Mode before refreshing the cave.");
            for (int i=0;!Application.isBatchMode && i<SceneManager.sceneCount;i++)
                if (SceneManager.GetSceneAt(i).isDirty || string.IsNullOrEmpty(SceneManager.GetSceneAt(i).path))
                    throw new InvalidOperationException("Current scene has unsaved changes; preserving it.");
            var setup=EditorSceneManager.GetSceneManagerSetup();
            try
            {
                BuildScene(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Caves/CaveHunter.prefab"),
                    AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Caves/CaveCaster.prefab"));
                Scene destination=EditorSceneManager.OpenScene(NetworkGameBuild.ScenePath);
                var world=Object.FindFirstObjectByType<NetworkGameWorld>();
                var map=world.maps[(int)GameArea.CaveFloor1];
                foreach(Transform child in map.Cast<Transform>().ToArray()) Object.DestroyImmediate(child.gameObject);
                Scene source=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Additive);
                foreach(var root in source.GetRootGameObjects())
                {
                    if(root.GetComponent<Camera>()!=null || root.GetComponent<ArcherController>()!=null) continue;
                    SceneManager.MoveGameObjectToScene(root,destination);
                    root.transform.SetParent(map,false);
                    root.transform.position += (Vector3)NetworkGameWorld.Origin(GameArea.CaveFloor1);
                }
                EditorSceneManager.CloseScene(source,true);
                world.mapSpawns[(int)GameArea.CaveFloor1]=new Vector2(-25,-15)*MapScale;
                EditorSceneManager.MarkSceneDirty(destination);EditorSceneManager.SaveScene(destination);
                AssetDatabase.SaveAssets();
                if(pruneUnused)
                {
                    var used=new HashSet<string>(AssetDatabase.GetDependencies(new[]{ScenePath,NetworkGameBuild.ScenePath},true));
                    foreach(string id in AssetDatabase.FindAssets("",new[]{Tiles.TrimEnd('/')}))
                    {
                        string path=AssetDatabase.GUIDToAssetPath(id);
                        if(path.EndsWith(".asset") && !used.Contains(path)) AssetDatabase.DeleteAsset(path);
                    }
                }
                Debug.Log("CAVE_VISUALS_REFRESHED source and network cave only");
            }
            finally { if(!Application.isBatchMode) EditorSceneManager.RestoreSceneManagerSetup(setup); }
        }

        public static void RefreshVisualsAndValidate()
        {
            RefreshVisuals();
            CaveVisualValidation.RunBatch();
        }

        public static void FinishVisualsAndBuild()
        {
            foreach(string path in new[]{ScenePath,NetworkGameBuild.ScenePath})
            {
                Scene scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Single);
                var dungeon=Object.FindFirstObjectByType<CaveDungeonFloor>();
                var ground=dungeon.GetComponentsInChildren<Tilemap>().First(m=>m.name=="Cave Ground");
                Bedrock(ground);
                EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
            }
            Capture();
            AssetDatabase.SaveAssets();
            Directory.CreateDirectory("Builds/CaveFloor1");
            var report=UnityEditor.BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                scenes=new[]{NetworkGameBuild.ScenePath},target=BuildTarget.StandaloneWindows64,
                subtarget=(int)StandaloneBuildSubtarget.Player,locationPathName="Builds/CaveFloor1/PwaCoop.exe",options=BuildOptions.None });
            if(report.summary.result!=UnityEditor.Build.Reporting.BuildResult.Succeeded)
                throw new InvalidOperationException("Cave Windows build failed: "+report.summary.result);
            Debug.Log("CAVE_WINDOWS_BUILD_OK "+report.summary.totalSize);
        }

        private static void Bedrock(Tilemap ground)
        {
            Transform parent=ground.transform.parent;
            var existing=parent.Find("Solid Cave Bedrock");
            var bedrock=existing!=null?existing.GetComponent<Tilemap>():Map(parent,"Solid Cave Bedrock",-101);
            var texture=AssetDatabase.LoadAssetAtPath<Texture2D>(Art+"MainLev2.0.png");
            var tile=Tile(texture,1216,352,"Bedrock");
            foreach(var p in ground.cellBounds.allPositionsWithin) if(ground.HasTile(p))bedrock.SetTile(p,tile);
        }

        public static void Capture()
        {
            Directory.CreateDirectory("Library/Validation/CaveFloor1");
            var world=Object.FindFirstObjectByType<NetworkGameWorld>();
            if(world==null)return;
            Transform cave=world.maps[(int)GameArea.CaveFloor1];
            var config=cave.GetComponentInChildren<CaveDungeonFloor>();
            var previews=new List<GameObject>();
            for(int z=0;z<config.encounterZones.Length;z++)
            foreach(Transform point in config.encounterZones[z])
            {
                var prefab=point.name.StartsWith("Hunter")?config.hunterPrefab:config.casterPrefab;
                var instance=(GameObject)PrefabUtility.InstantiatePrefab(prefab);
                instance.transform.position=point.position;
                previews.Add(instance);
            }
            var camera=new GameObject("Cave Inspection Camera").AddComponent<Camera>();
            camera.orthographic=true;camera.backgroundColor=new Color(.035f,.031f,.035f);
            camera.clearFlags=CameraClearFlags.SolidColor;
            Vector2 origin=NetworkGameWorld.Origin(GameArea.CaveFloor1);
            void Shot(string name,Vector2 center,float size)
            {
                camera.transform.position=(Vector3)origin+(Vector3)center+Vector3.back*10;camera.orthographicSize=size;
                var target=new RenderTexture(1440,900,24);camera.targetTexture=target;
                camera.Render();RenderTexture previous=RenderTexture.active;RenderTexture.active=target;
                var image=new Texture2D(1440,900,TextureFormat.RGB24,false);
                image.ReadPixels(new Rect(0,0,1440,900),0,0);image.Apply();
                File.WriteAllBytes("Library/Validation/CaveFloor1/"+name+".png",image.EncodeToPNG());
                RenderTexture.active=previous;camera.targetTexture=null;target.Release();Object.DestroyImmediate(target);Object.DestroyImmediate(image);
            }
            Shot("Overview",new Vector2(0,2),30);
            Shot("FirstEncounter",Centers[0],5.625f);Shot("MixedEncounter",Centers[1],5.625f);Shot("FinalEncounter",Centers[4],5.625f);
            var entrance=world.maps[(int)GameArea.Field2].GetComponentsInChildren<ScenePortal>().FirstOrDefault(p=>p.Destination=="CaveFloor1");
            if(entrance!=null)Shot("FieldEntrance",(Vector2)entrance.transform.position-origin,5.625f);
            Object.DestroyImmediate(camera.gameObject);
            foreach(var preview in previews)Object.DestroyImmediate(preview);
        }

        private static void Import(string path, bool animation)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(path.Replace('\\','/'));
            if (importer == null) throw new FileNotFoundException(path);
            importer.textureType = TextureImporterType.Default;
            importer.isReadable = true;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Point;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = 4096;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
        }

        private static GameObject Monster(bool caster)
        {
            string id = caster ? "CaveCaster" : "CaveHunter";
            var root = new GameObject(id);
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_Project/Resources/Monsters/" + id + "Actions.png");
            if (texture == null) throw new InvalidOperationException("Missing " + id + " sheet");
            RectInt bounds = SpriteSheetSlicer.FirstFrameBounds(texture, 6, 2);
            var renderer = root.AddComponent<SpriteRenderer>();
            renderer.sprite = SavedSprite(texture, new Rect(bounds.x, texture.height - texture.height / 2 + bounds.y, bounds.width, bounds.height),
                bounds.height / (caster ? 1.15f : 1.4f), Tiles + id + "Preview.asset");
            renderer.sortingOrder = 1000;
            var body = root.AddComponent<Rigidbody2D>();
            body.gravityScale = 0; body.freezeRotation = true;
            body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
            body.interpolation = RigidbodyInterpolation2D.Interpolate;
            root.AddComponent<CircleCollider2D>().radius = caster ? .35f : .42f;
            root.AddComponent<Health>().Configure(Faction.Enemy, caster ? 32 : 55);
            if (caster)
            {
                var brain = root.AddComponent<RangedEnemyController>();
                Set(brain, "detectionRange", 11f); Set(brain,"preferredRange",6f); Set(brain,"retreatRange",3f);
                Set(brain,"moveSpeed",2.3f); Set(brain,"projectileDamage",10); Set(brain,"projectileSpeed",9f);
                Set(brain,"projectileLifetime",1.5f); Set(brain,"fireInterval",1.6f); Set(brain,"aimTime",.35f);
                Set(brain,"projectileColor",new Color(.65f,.9f,1));
            }
            else
            {
                var brain = root.AddComponent<DashEnemyController>();
                Set(brain,"detectionRange",10f); Set(brain,"moveSpeed",2.6f); Set(brain,"dashTriggerRange",3.4f);
                Set(brain,"windupTime",.5f); Set(brain,"dashSpeed",11f); Set(brain,"dashDuration",.3f);
                Set(brain,"dashDamage",18); Set(brain,"recoverTime",.65f); Set(brain,"dashCooldown",1.55f);
                Set(brain,"hitRadius",.75f);
            }
            var animator = root.AddComponent<MonsterSpriteAnimator>();
            Set(animator,"art",(int)(caster ? MonsterArt.CaveCaster : MonsterArt.CaveHunter));
            Set(animator,"height",caster ? 1.15f : 1.4f);
            root.AddComponent<WorldDepthSort>();
            var result = PrefabUtility.SaveAsPrefabAsset(root,"Assets/_Project/Prefabs/Caves/" + id + ".prefab");
            Object.DestroyImmediate(root);
            return result;
        }

        private static void Set(Object target, string name, object value)
        {
            var serialized = new SerializedObject(target);
            var p = serialized.FindProperty(name);
            if (p == null) throw new InvalidOperationException(target.name + "." + name);
            if (value is float f) p.floatValue = f;
            else if (value is int i) p.intValue = i;
            else if (value is Color c) p.colorValue = c;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void BuildScene(GameObject hunter, GameObject caster)
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camera = new GameObject("Main Camera").AddComponent<Camera>();
            camera.tag = "MainCamera"; camera.orthographic = true; camera.orthographicSize = 5.625f;
            camera.backgroundColor = new Color(.035f,.031f,.035f); camera.clearFlags = CameraClearFlags.SolidColor;
            camera.transform.position = (Vector3)(new Vector2(-25,-15)*MapScale)+Vector3.back*10;
            camera.gameObject.AddComponent<AudioListener>();
            var floorRoot = new GameObject("Cave Dungeon Floor");
            var dungeon = floorRoot.AddComponent<CaveDungeonFloor>();
            dungeon.hunterPrefab = hunter; dungeon.casterPrefab = caster;
            dungeon.encounterZones = new Transform[5]; dungeon.zoneSizes = Sizes.Select(s=>s*MapScale).ToArray();
            for (int i = 0; i < Centers.Length; i++)
            {
                var zone = new GameObject("Cave Zone " + "BCDEF"[i]).transform;
                zone.SetParent(floorRoot.transform); zone.position = Centers[i]*MapScale; dungeon.encounterZones[i] = zone;
                EncounterPoints(zone,i);
            }
            floor.Clear();
            // Hand-authored outlines retain the encounter route, with shelves, recesses and different silhouettes.
            // Trim the empty arrival tail, retaining the entry portal and the first approach.
            Chamber(new(-25,-15),new(-4.8f,0),new(-4.2f,-2.8f),new(-2.2f,-3.3f),new(2.6f,-3.2f),new(5,-2.1f),new(5.6f,.2f),new(3.7f,2.4f),new(1.8f,3.6f),new(-2,4.8f),new(-5.6f,2.8f));
            Chamber(Centers[0],new(-7.2f,2.3f),new(-6.4f,0),new(-6.5f,-4.1f),new(-2,-5.8f),new(2.8f,-5.2f),new(6.6f,-3.1f),new(7.4f,.5f),new(5.5f,2.8f),new(2.7f,5.1f),new(-1.5f,5.6f),new(-4.7f,4.3f));
            Chamber(Centers[1],new(-8,-3.5f),new(-5.2f,-6),new(0,-6.4f),new(3,-5.4f),new(7,-3.8f),new(8.2f,-.5f),new(7.2f,2.3f),new(5.4f,5.8f),new(1,6.6f),new(-3,5.8f),new(-6.4f,6.5f),new(-8,3.4f),new(-7.2f,.5f));
            Chamber(Centers[2],new(-5.8f,-2),new(-3.8f,-4.1f),new(.3f,-4.8f),new(4.4f,-3.2f),new(5.4f,-.8f),new(4.3f,2.8f),new(1,4.3f),new(-1.2f,5),new(-3.3f,3.4f),new(-6,2.2f),new(-5.2f,0));
            Chamber(Centers[3],new(-8.8f,-2.4f),new(-6,-6),new(0,-6.2f),new(3.5f,-4.7f),new(7.8f,-5.4f),new(9.1f,-1),new(8,2),new(5,4.8f),new(1,6.4f),new(-3,5.4f),new(-7,6),new(-8.4f,2.2f));
            Chamber(Centers[4],new(-8,-4.5f),new(-6,-7.1f),new(-1.5f,-7.5f),new(3,-6.2f),new(7.7f,-4.6f),new(9.6f,-.8f),new(8.5f,3.2f),new(4.8f,6.6f),new(1,7.5f),new(-3,7.2f),new(-5,5.8f),new(-8.3f,4.7f),new(-7.6f,.5f));
            Chamber(new(22,22),new(-4.2f,-2.5f),new(-1.2f,-3.8f),new(2.3f,-3.4f),new(4.6f,-1.4f),new(4.1f,1.9f),new(1.8f,4.1f),new(-1.7f,4),new(-4.4f,1.2f));
            Passage(2.4f,new(-25,-15),new(-25,-9),new(-21,-9),new(-21,-2));
            Passage(2.4f,new(-21,-2),new(-13,-2),new(-13,5),new(-4,5));
            // The optional northern grotto keeps its encounter but loses two metres of approach.
            Passage(1.9f,new(-4,5),new(-5,11),Centers[2]);
            Passage(2.4f,new(-4,5),new(8,5),new(8,-7),new(12,-7));
            Passage(2.4f,new(12,-7),new(25,-7),new(25,3),new(22,10));
            Passage(2.6f,new(22,10),new(22,22));
            // A short optional loop reconnects to E without bypassing a required encounter.
            Passage(2f,new(8,3),new(13,3),new(17,-1),new(17,-7));
            SmoothBoundary();
            Terrain(floorRoot.transform);
            Decorate(floorRoot.transform);
            var placedGround=floorRoot.GetComponentsInChildren<Tilemap>().First(m=>m.name=="Cave Ground");
            for(int i=0;i<dungeon.encounterZones.Length;i++)FitEncounterPoints(dungeon.encounterZones[i],dungeon.zoneSizes[i],placedGround);
            Portal(floorRoot.transform,new(-27,-16),"CaveExit","동굴에서 나가기 · F",false);
            Portal(floorRoot.transform,new(22,23),"CaveNext","아래층으로 · F",true);
            var playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Networking/CooperativeActor.prefab");
            if (playerPrefab == null) throw new InvalidOperationException("Missing existing actor prefab");
            var player = (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab);
            player.transform.position = new Vector2(-25,-15)*MapScale;
            camera.gameObject.AddComponent<CameraFollow>().SetTarget(player.transform);
            EditorSceneManager.SaveScene(scene,ScenePath);
        }

        private static void Points(Transform root,string prefix,Vector2[] points)
        {
            for(int i=0;i<points.Length;i++)
            { var child=new GameObject(prefix+i).transform; child.SetParent(root,false); child.localPosition=points[i]*MapScale; }
        }
        private static void EncounterPoints(Transform zone,int i)
        {
            foreach(Transform child in zone.Cast<Transform>().ToArray())Object.DestroyImmediate(child.gameObject);
            Vector2[] hunters=i switch {
                0=>new[]{new Vector2(-3,-2),new(.2f,-2.2f),new(3,-1.7f),new(-2,1),new(1.4f,1.5f)},
                1=>new[]{new Vector2(-4,-2),new(-1,-2),new(2,-2),new(-2,1),new(1,1)},
                2=>new[]{new Vector2(-2,-1.5f),new(1,-1.5f),new(-.8f,1)},
                _=>new[]{new Vector2(-4,-2.5f),new(-1,-2.6f),new(2,-2.4f),new(4.2f,-1.5f),new(-3,.5f),new(.5f,.5f)}
            };
            Vector2[] casters=i switch {
                0=>new[]{new Vector2(3,2.8f),new(-3,3)},
                1=>new[]{new Vector2(-3.5f,3.5f),new(3,3),new(0,4)},
                2=>new[]{new Vector2(-2.5f,1.8f),new(2,1.5f)},
                3=>new[]{new Vector2(-4,3),new(3.5f,3),new(0,3.8f)},
                _=>new[]{new Vector2(-4,3),new(-1.3f,4),new(1.6f,3.8f),new(4.1f,3)}
            };
            Points(zone,"Hunter",hunters);Points(zone,"Caster",casters);
        }
        internal static int FitEncounterPoints(Transform zone,Vector2 size,Tilemap ground)
        {
            Physics2D.SyncTransforms();var used=new List<Vector2>();int moved=0;
            Vector2 half=size*.5f-Vector2.one*.75f;var offsets=new List<Vector2>();
            for(int y=-12;y<=12;y++)for(int x=-12;x<=12;x++)offsets.Add(new Vector2(x,y)*.25f);
            var ordered=offsets.OrderBy(v=>v.sqrMagnitude).ThenBy(v=>v.y).ToArray();
            foreach(Transform marker in zone)
            {
                Vector2 requested=marker.position;bool found=false;
                foreach(Vector2 offset in ordered)
                {
                    Vector2 p=requested+offset,delta=p-(Vector2)zone.position;
                    if(Mathf.Abs(delta.x)>half.x||Mathf.Abs(delta.y)>half.y||!ground.HasTile(ground.WorldToCell(p))||
                        used.Any(q=>Vector2.Distance(q,p)<1.1f)||Physics2D.OverlapCircleAll(p,.48f).Any(c=>c.enabled&&!c.isTrigger&&c.GetComponentInParent<WorldObstacle>()!=null))continue;
                    marker.position=p;used.Add(p);moved+=offset.sqrMagnitude>.001f?1:0;found=true;break;
                }
                if(!found)throw new InvalidOperationException("No clear spawn point: "+zone.name+"/"+marker.name);
            }
            return moved;
        }
        private static void Chamber(Vector2 center,params Vector2[] outline)
        {
            var curve=new List<Vector2>();
            for(int i=0;i<outline.Length;i++) for(int j=0;j<8;j++)
            {
                Vector2 a=outline[(i+outline.Length-1)%outline.Length],b=outline[i],c=outline[(i+1)%outline.Length],d=outline[(i+2)%outline.Length];
                float t=j/8f;
                curve.Add((center+.5f*((2*b)+(-a+c)*t+(2*a-5*b+4*c-d)*t*t+(-a+3*b-3*c+d)*t*t*t))*MapScale);
            }
            for(int y=Mathf.FloorToInt(curve.Min(p=>p.y)*2);y<=curve.Max(p=>p.y)*2;y++)
            for(int x=Mathf.FloorToInt(curve.Min(p=>p.x)*2);x<=curve.Max(p=>p.x)*2;x++)
            {
                Vector2 point=new((x+.5f)*.5f,(y+.5f)*.5f); bool inside=false;
                for(int a=0,b=curve.Count-1;a<curve.Count;b=a++)
                    if((curve[a].y>point.y)!=(curve[b].y>point.y) && point.x<(curve[b].x-curve[a].x)*(point.y-curve[a].y)/(curve[b].y-curve[a].y)+curve[a].x)inside=!inside;
                if(inside)floor.Add(new(x,y));
            }
        }
        private static void SmoothBoundary()
        {
            // Remove single-cell spikes and diagonal pinches; leave authored shelves and alcoves intact.
            for(int pass=0;pass<2;pass++)
            {
                var add=new List<Vector2Int>();var remove=new List<Vector2Int>();
                for(int y=-48;y<=55;y++) for(int x=-66;x<=66;x++)
                {
                    var p=new Vector2Int(x,y);
                    bool n=floor.Contains(p+Vector2Int.up),s=floor.Contains(p+Vector2Int.down),w=floor.Contains(p+Vector2Int.left),e=floor.Contains(p+Vector2Int.right);
                    int count=(n?1:0)+(s?1:0)+(w?1:0)+(e?1:0);
                    if(!floor.Contains(p) && (count>=3 || n&&s || w&&e))add.Add(p);
                    else if(floor.Contains(p) && count<=1)remove.Add(p);
                }
                foreach(var p in add)floor.Add(p); foreach(var p in remove)floor.Remove(p);
            }
        }
        private static void Passage(float radius,params Vector2[] route)
        {
            // Compress travel distances while retaining the previous four-player passage width.
            route=route.Select(p=>p*MapScale).ToArray(); radius*=.9f;
            for(int s=1;s<route.Length;s++)
            {
                int steps=Mathf.CeilToInt(Vector2.Distance(route[s-1],route[s])*3);
                for(int i=0;i<=steps;i++)
                {
                    Vector2 p=Vector2.Lerp(route[s-1],route[s],i/(float)Mathf.Max(1,steps));
                    for(int x=Mathf.FloorToInt((p.x-radius)*2);x<=(p.x+radius)*2;x++)
                    for(int y=Mathf.FloorToInt((p.y-radius)*2);y<=(p.y+radius)*2;y++)
                        if(Vector2.Distance(new Vector2((x+.5f)*.5f,(y+.5f)*.5f),p)<radius) floor.Add(new Vector2Int(x,y));
                }
            }
        }
        private static int Hash(int x,int y) => (int)((uint)(x*73856093 ^ y*19349663) & 0x7fffffff);

        private static void Terrain(Transform parent)
        {
            var grid=new GameObject("Cave Terrain");grid.transform.SetParent(parent,false);
            grid.AddComponent<Grid>().cellSize=new Vector3(.5f,.5f,1);
            var ground=Map(grid.transform,"Cave Ground",-100);
            var underlay=Map(grid.transform,"Solid Cave Bedrock",-101);
            var walls=Map(grid.transform,"Cave Walls",-80);
            var faces=Map(grid.transform,"Cave Wall Faces",-70);
            walls.tileAnchor=faces.tileAnchor=new Vector3(.5f,0,0);
            var texture=AssetDatabase.LoadAssetAtPath<Texture2D>(Art+"MainLev2.0.png");
            // Native opaque stone, not the grass/transparent transition tiles at the bottom of the sheet.
            Tile[] baseTiles=Enumerable.Range(0,16).Select(i=>Tile(texture,1152+(i%4)*32,288+(i/4)*32,"StoneBase"+i)).ToArray();
            Tile Base(int x,int y)=>baseTiles[(x%4+4)%4+((-y%4+4)%4)*4];
            foreach(var p in floor) ground.SetTile(new(p.x,p.y,0),Base(p.x,p.y));
            // Keep the complete native front face and its roof footprint separate,
            // as on floor two. The two projected rows remain inside solid terrain.
            bool Roof(Vector2Int p)=>!floor.Contains(p)&&!floor.Contains(p+Vector2Int.down)&&!floor.Contains(p+Vector2Int.down*2);
            for(int y=-46;y<=54;y++)
            {
                for(int x=-66;x<=66;x++)
                {
                    var p=new Vector2Int(x,y);
                    if(!Roof(p)||!Roof(p+Vector2Int.left)||!Roof(p+Vector2Int.right)||!Roof(p+Vector2Int.up))
                        underlay.SetTile(new(x,y,0),Base(x,y));
                    if(Roof(p))PaintRock(texture,walls,faces,p,Roof);
                }
            }
            RebuildRockCollisions(parent,ground,underlay,walls,faces);
            FloorPatches(grid.transform,texture);
        }

        private static void RebuildRockCollisions(Transform parent,Tilemap ground,Tilemap underlay,Tilemap walls,Tilemap faces)
        {
            foreach(Transform child in parent.Cast<Transform>().Where(t=>t.name=="Rock Collision").ToArray())Object.DestroyImmediate(child.gameObject);
            const float step=.125f;
            var opaque=new HashSet<Vector2Int>();var pixels=new Dictionary<Texture2D,Color32[]>();
            foreach(var map in new[]{walls,faces})foreach(var cell in map.cellBounds.allPositionsWithin)
            {
                Sprite sprite=map.GetSprite(cell);if(sprite==null)continue;
                if(!pixels.TryGetValue(sprite.texture,out var data))pixels[sprite.texture]=data=sprite.texture.GetPixels32();
                Rect rect=sprite.rect;Vector3 anchor=map.CellToLocalInterpolated((Vector3)cell+map.tileAnchor);
                Matrix4x4 matrix=map.GetTransformMatrix(cell);
                for(int y=0;y<(int)rect.height;y++)for(int x=0;x<(int)rect.width;x++)
                {
                    if(data[((int)rect.y+y)*sprite.texture.width+(int)rect.x+x].a<128)continue;
                    Vector3 local=new((x+.5f-sprite.pivot.x)/sprite.pixelsPerUnit,(y+.5f-sprite.pivot.y)/sprite.pixelsPerUnit);
                    Vector3 point=parent.InverseTransformPoint(map.transform.TransformPoint(anchor+matrix.MultiplyPoint3x4(local)));
                    opaque.Add(Vector2Int.FloorToInt((Vector2)point/step));
                }
            }
            // Blank underlay is visible walking ground. Only actual rock pixels or black exterior block it.
            var rectangles=new List<RectInt>();var previous=new Dictionary<(int,int),int>();
            for(int y=-46*4;y<55*4;y++)
            {
                var row=new Dictionary<(int,int),int>();int start=int.MinValue;
                for(int x=-66*4;x<=67*4;x++)
                {
                    Vector3 point=parent.TransformPoint(new Vector3((x+.5f)*step,(y+.5f)*step));
                    var cell=ground.WorldToCell(point);
                    bool blocked=x<67*4&&!ground.HasTile(cell)&&(!underlay.HasTile(underlay.WorldToCell(point))||opaque.Contains(new(x,y)));
                    if(blocked&&start==int.MinValue)start=x;
                    if(blocked||start==int.MinValue)continue;
                    var key=(start,x);
                    if(previous.TryGetValue(key,out int index)&&rectangles[index].yMax==y)
                    {var rect=rectangles[index];rect.height++;rectangles[index]=rect;row[key]=index;}
                    else {row[key]=rectangles.Count;rectangles.Add(new RectInt(start,y,x-start,1));}
                    start=int.MinValue;
                }
                previous=row;
            }
            foreach(var rect in rectangles)
            {
                var wall=new GameObject("Rock Collision");wall.transform.SetParent(parent,false);
                wall.transform.localPosition=new Vector3(rect.center.x*step,rect.center.y*step,0);
                wall.AddComponent<BoxCollider2D>().size=new Vector2(rect.width*step,rect.height*step);
                wall.AddComponent<WorldObstacle>();
            }
        }

        private static void PaintRock(Texture2D texture,Tilemap walls,Tilemap faces,Vector2Int p,Func<Vector2Int,bool> roof)
        {
            bool n=!roof(p+Vector2Int.up),s=!roof(p+Vector2Int.down),w=!roof(p+Vector2Int.left),e=!roof(p+Vector2Int.right);
            int sx=128,sy=480,h=32;float pivot=0;
            var vertical=n?Vector2Int.up:Vector2Int.down;
            var horizontal=w?Vector2Int.left:Vector2Int.right;
            bool LongCornerArm(Vector2Int along,Vector2Int outside)=>Enumerable.Range(1,2).All(i=>roof(p+along*i)&&!roof(p+along*i+outside));
            bool diagonal=(n||s)&&(w||e)&&!(LongCornerArm(-horizontal,vertical)&&LongCornerArm(-vertical,horizontal));
            // Native 45-degree shoulders have a sloping cap and toe. A full rectangular
            // corner on every stair instead creates the repeated hanging pillars.
            if(diagonal){sx=w?320:416;sy=n?448:544;if(s){h=96;pivot=2f/3;}}
            else if(n&&(w||e)){sx=w?64:224;sy=416;}
            else if(s){sx=w?64:e?224:96+(p.x%4+4)%4*32;sy=608;h=96;pivot=2f/3;}
            else if(n){sx=96+(p.x%4+4)%4*32;sy=416;}
            else if(w||e){sx=w?64:224;sy=448+(-p.y%5+5)%5*32;}
            else if(!roof(p+new Vector2Int(1,-1))){sx=0;sy=704;h=96;pivot=2f/3;}
            else if(!roof(p+new Vector2Int(-1,-1))){sx=160;sy=704;h=96;pivot=2f/3;}
            else if(!roof(p+new Vector2Int(1,1))){sx=0;sy=800;}
            else if(!roof(p+new Vector2Int(-1,1))){sx=160;sy=800;}
            var tile=Tile(texture,sx,sy,"NativeRockV9_"+sx+"_"+sy+"_"+h,32,h,pivot);
            (h==96?faces:walls).SetTile(new(p.x,p.y,0),tile);
        }
        private static void FloorPatches(Transform parent,Texture2D texture)
        {
            var vertices=new List<Vector3>();var uv=new List<Vector2>();
            var colors=new List<Color>();var triangles=new List<int>();
            void Patch(Vector2 center,Vector2 radius,int tx,int ty,float opacity)
            {
                center*=MapScale;radius*=MapScale;
                float Alpha(Vector2 p)
                {
                    Vector2 q=p-center;q=new(q.x/radius.x,q.y/radius.y);
                    return opacity*Mathf.SmoothStep(0,1,Mathf.Clamp01((1-q.magnitude)*2));
                }
                for(int y=Mathf.FloorToInt((center.y-radius.y)*2);y<=(center.y+radius.y)*2;y++)
                for(int x=Mathf.FloorToInt((center.x-radius.x)*2);x<=(center.x+radius.x)*2;x++)
                {
                    if(!floor.Contains(new(x,y)))continue;
                    Vector2[] corners={new(x*.5f,y*.5f),new((x+1)*.5f,y*.5f),new((x+1)*.5f,(y+1)*.5f),new(x*.5f,(y+1)*.5f)};
                    if(corners.All(p=>Alpha(p)==0))continue;
                    int first=vertices.Count,sx=tx+(x%3+3)%3*32,sy=ty+(y%3+3)%3*32;
                    foreach(var p in corners)
                    {
                        vertices.Add(p);colors.Add(new(1,1,1,Alpha(p)));
                        uv.Add(new((sx+.25f+(p.x-x*.5f)*63)/texture.width,(texture.height-sy-31.75f+(p.y-y*.5f)*63)/texture.height));
                    }
                    triangles.AddRange(new[]{first,first+1,first+2,first,first+2,first+3});
                }
            }
            // Soft material deposits follow the existing entrance, rockfall and crystal bays.
            Patch(new(-28,-14),new(4,5),832,1088,.65f);
            Patch(new(-25,1),new(5,3),1152,864,.55f);
            Patch(new(-8,7),new(4,3),352,1088,.38f);
            Patch(new(-5,18),new(5,3),352,1088,.4f);
            Patch(new(6,-7),new(4,5),1312,1088,.58f);
            Patch(new(18,-11),new(5,3),1312,1088,.5f);
            Patch(new(19,14),new(4,3),832,1088,.55f);
            Patch(new(27,12),new(3,4),832,1088,.5f);
            Patch(new(21,24),new(3,3),352,1088,.32f);
            string path=Tiles+"NativeFloorAccents.asset";var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if(mesh==null){mesh=new Mesh();AssetDatabase.CreateAsset(mesh,path);}else mesh.Clear();
            mesh.SetVertices(vertices);mesh.SetUVs(0,uv);mesh.SetColors(colors);mesh.SetTriangles(triangles,0);mesh.RecalculateBounds();EditorUtility.SetDirty(mesh);
            string materialPath=Tiles+"NativeFloorSurface.mat";var material=AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if(material==null){material=new Material(Shader.Find("Sprites/Default"));material.mainTexture=texture;AssetDatabase.CreateAsset(material,materialPath);}
            var o=new GameObject("Cave Floor Accents");o.transform.SetParent(parent,false);o.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=o.AddComponent<MeshRenderer>();renderer.sharedMaterial=material;renderer.sortingOrder=-95;
        }
        private static Tilemap Map(Transform parent,string name,int order)
        { var o=new GameObject(name);o.transform.SetParent(parent,false);var map=o.AddComponent<Tilemap>();o.AddComponent<TilemapRenderer>().sortingOrder=order;return map; }
        private static Tile Tile(Texture2D texture,int x,int y,string name,int width=32,int height=32,float pivotY=.5f)
        {
            string path=Tiles+"Native_"+name+".asset";
            var tile=AssetDatabase.LoadAssetAtPath<Tile>(path);
            if(tile!=null)return tile;
            tile=ScriptableObject.CreateInstance<Tile>();tile.name=name;
            tile.sprite=Sprite.Create(texture,new Rect(x,texture.height-y-height,width,height),new Vector2(.5f,pivotY),64,0,name.StartsWith("NativeRockV9_")?SpriteMeshType.Tight:SpriteMeshType.FullRect);
            tile.sprite.name=name+" Sprite";AssetDatabase.CreateAsset(tile,path);AssetDatabase.AddObjectToAsset(tile.sprite,tile);
            return tile;
        }
        private static Sprite SavedSprite(Texture2D texture,Rect rect,float ppu,string path,float pivotY=.5f)
        {
            var existing=AssetDatabase.LoadAssetAtPath<Sprite>(path);if(existing!=null)return existing;
            var sprite=Sprite.Create(texture,rect,new Vector2(.5f,pivotY),ppu,0,SpriteMeshType.FullRect);
            AssetDatabase.CreateAsset(sprite,path);return sprite;
        }
        private static void Decorate(Transform parent)
        {
            var texture=AssetDatabase.LoadAssetAtPath<Texture2D>(Art+"decorative.png");
            Sprite Piece(string name,int x,int y,int w,int h) => SavedSprite(texture,new Rect(x,texture.height-y-h,w,h),64,Tiles+"Native_"+name+".asset",0);
            var tall=Piece("StalagmiteTall",96,50,64,78);
            var small=Piece("StalagmiteSmall",303,80,40,48);
            var group=Piece("StalagmiteGroup",4,37,84,91);
            var crystal=Piece("CrystalCluster",65,610,31,27);
            var shard=Piece("CrystalShard",46,576,14,19);
            var crystalFan=Piece("CrystalFan",32,677,31,27);
            var tinyCrystal=Piece("CrystalSmall",10,618,15,18);
            var rubble=Piece("MossyRubble",41,768,23,18);
            var stone=Piece("LooseStone",15,768,17,14);
            var gravel=Piece("FallenRockPile",131,867,27,23);
            var chip=Piece("FallenRockChip",144,740,12,13);

            // Entry and first chamber: rockfall banks; the centre line remains open for four players.
            foreach(var p in new Vector2[]{new(-29,-14),new(-27,1),new(-25,3),new(1,9),new(16,6),new(29,10)}) Prop(parent,tall,p,"Tall Stalagmite",true);
            foreach(var p in new Vector2[]{new(-28.3f,-13),new(-17,1.5f),new(-10,7),new(-8,20),new(6,-10),new(18,-11),new(16,13),new(28,7),new(25,23)}) Prop(parent,small,p,"Small Stalagmite",true);
            foreach(var p in new Vector2[]{new(-28,-17),new(-9,8),new(1,8),new(-7,20),new(5,-5),new(19,-11),new(16,15),new(28,14)}) Prop(parent,group,p,"Rock Formation",true);

            // The optional grotto is a crystal nursery, with small veins extending into its approach.
            foreach(var p in new Vector2[]{new(-6,12),new(-8,18),new(-8,19),new(-7.6f,20.6f),new(-6,21),new(-4,21.5f),new(-2,20),new(18,15),new(26,14),new(20,24)}) Prop(parent,crystal,p,"Blue Crystal Cluster",false);
            foreach(var p in new Vector2[]{new(-8.7f,18.5f),new(-7,21.3f),new(-5,21.7f),new(-1.5f,19),new(26.8f,13.5f),new(21,24)}) Prop(parent,crystalFan,p,"Crystal Vein",false);
            foreach(var p in new Vector2[]{new(-6.7f,11),new(-7,17.4f),new(-8.8f,20),new(-6,20),new(-3,21.2f),new(-1.7f,18),new(17,14.5f),new(21.8f,23.4f)}) Prop(parent,shard,p,"Blue Crystal Shard",false);
            foreach(var p in new Vector2[]{new(-6.3f,12),new(-5.8f,11.4f),new(-8.3f,17.5f),new(-8.5f,19.4f),new(-6.5f,21.7f),new(-4.5f,20.8f),new(-2.6f,20.2f),new(27.3f,13.2f)}) Prop(parent,tinyCrystal,p,"Small Crystal",false);

            // Middle chamber: asymmetric stone bays. Final chamber: two broad banks framing the entrance.
            foreach(var p in new Vector2[]{new(-28,-16),new(-27.3f,-16.4f),new(-26.5f,1),new(-25.5f,2),new(-24.8f,2.8f),new(-9,7),new(-8,7.6f),new(-7.5f,8),new(.5f,7.5f),new(17,14),new(18,14.3f),new(27,13)}) Prop(parent,rubble,p,"Mossy Cave Rubble",false);
            foreach(var p in new Vector2[]{new(-29,-15),new(-28,-15.7f),new(-27.5f,-16.7f),new(-26.2f,1.3f),new(-25.6f,1),new(4.5f,-4),new(5.8f,-4.6f),new(5.3f,-6),new(6.1f,-7.4f),new(7,-9.3f),new(17.5f,-10.2f),new(18.3f,-10.6f),new(19.7f,-10.8f)}) Prop(parent,gravel,p,"Collapsed Rock Debris",false);
            foreach(var p in new Vector2[]{new(-28.4f,-15.4f),new(-27.2f,-15.8f),new(-26.7f,-16.5f),new(-24.9f,1.6f),new(5.1f,-4.8f),new(6.2f,-5.6f),new(5.6f,-6.6f),new(6.6f,-8),new(7.7f,-9),new(18,-9.8f),new(19,-10.2f),new(20.4f,-10.7f)}) Prop(parent,chip,p,"Rockfall Chips",false);
            foreach(var p in new Vector2[]{new(-27,-15.7f),new(-25.8f,-16.4f),new(-16,3),new(-15.5f,2.5f),new(-8,2),new(-7.4f,1.6f),new(5,-8),new(6,-9),new(18,-10),new(19,-10.6f),new(28,12)}) Prop(parent,stone,p,"Loose Stone",false);
        }
        // Opaque artwork must stay on the open side of the wall, including tall tips.
        // Cache source pixels only during editor placement; no runtime system is added.
        private static readonly Dictionary<Sprite,Vector2[]> PropPixels = new();
        internal static bool FitsOpenGround(Sprite sprite,Vector2 position,Func<Vector2Int,bool> open)
        {
            if(!PropPixels.TryGetValue(sprite,out var points))
            {
                Rect r=sprite.rect;int width=(int)r.width,height=(int)r.height;
                var pixels=sprite.texture.GetPixels((int)r.x,(int)r.y,width,height);
                var offsets=new List<Vector2>();
                for(int y=0;y<height;y++)for(int x=0;x<width;x++)
                    if(pixels[y*width+x].a>.08f)
                        offsets.Add((new Vector2(x+.5f,y+.5f)-sprite.pivot)/sprite.pixelsPerUnit);
                PropPixels[sprite]=points=offsets.ToArray();
            }
            return points.All(offset=>open(Vector2Int.FloorToInt((position+offset)*2)));
        }
        internal static Vector2 PlaceOutsideWall(Transform root,Sprite sprite,Vector2 requested,Func<Vector2Int,bool> open,bool collision)
        {
            var markers=root.GetComponentsInChildren<Transform>(true).Where(t=>t.name.StartsWith("Hunter")||t.name.StartsWith("Armor")||t.name.StartsWith("Caster")).Select(t=>(Vector2)root.InverseTransformPoint(t.position)).ToArray();
            Vector2 size=new(sprite.bounds.size.x*.85f,Mathf.Max(.55f,sprite.bounds.size.y*.8f));
            bool Fits(Vector2 point)
            {
                if(!FitsOpenGround(sprite,point,open))return false;
                var bounds=new Rect(point.x-size.x*.5f,point.y,size.x,size.y);
                return !collision||markers.All(m=>Vector2.Distance(m,Vector2.Min(Vector2.Max(m,bounds.min),bounds.max))>.4f);
            }
            if(Fits(requested))return requested;
            // Move locally to the nearest exposed ground; never discard the authored prop.
            var offsets=new List<Vector2>();
            for(int y=-16;y<=16;y++)for(int x=-16;x<=16;x++)offsets.Add(new Vector2(x,y)*.25f);
            foreach(var offset in offsets.OrderBy(p=>p.sqrMagnitude).ThenBy(p=>p.y))
                if(Fits(requested+offset))return requested+offset;
            throw new InvalidOperationException("No wall-clear ground near decoration at "+requested);
        }
        private static void Prop(Transform parent,Sprite sprite,Vector2 position,string name,bool collision)
        {
            if(position.x<2 && position.y>=14)position.y-=2; // Follow the shortened optional grotto.
            position*=MapScale;
            position=PlaceOutsideWall(parent,sprite,position,floor.Contains,collision);
            var o=new GameObject(name);o.transform.SetParent(parent,false);o.transform.localPosition=position;
            var r=o.AddComponent<SpriteRenderer>();r.sprite=sprite;r.sortingOrder=1000;
            o.AddComponent<WorldDepthSort>();
            if(collision)
            {
                // The old fixed .35 circle let the actor enter a 2-3 unit rock sprite and disappear.
                // Occupy the visible rock body; these formations sit at arena edges, outside combat centres.
                var c=o.AddComponent<BoxCollider2D>();
                c.size=new Vector2(sprite.bounds.size.x*.85f,Mathf.Max(.55f,sprite.bounds.size.y*.8f));
                c.offset=new Vector2(0,c.size.y*.5f);o.AddComponent<WorldObstacle>();
            }
        }
        private static ScenePortal Portal(Transform parent,Vector2 position,string destination,string prompt,bool blue)
        {
            var o=new GameObject(destination+" Portal");o.transform.SetParent(parent,false);o.transform.localPosition=position*MapScale;
            var renderer=o.AddComponent<SpriteRenderer>();renderer.sprite=AssetDatabase.LoadAssetAtPath<Sprite>("Assets/_Project/Art/Town/Portal.png");
            renderer.color=blue?new Color(.6f,.85f,1):new Color(1,.8f,.5f);renderer.sortingOrder=50;
            var col=o.AddComponent<CircleCollider2D>();col.isTrigger=true;col.radius=.8f;
            var portal=o.AddComponent<ScenePortal>();portal.Configure(destination,prompt);return portal;
        }
        private static void AddEntrance()
        {
            Scene field=EditorSceneManager.OpenScene("Assets/_Project/Scenes/Field2.unity",OpenSceneMode.Single);
            var portals=Object.FindObjectsByType<ScenePortal>(FindObjectsSortMode.None);
            var existing=portals.FirstOrDefault(p=>p.Destination=="CaveFloor1");
            var reference=portals.FirstOrDefault(p=>p.Destination=="WolfArena")??portals.FirstOrDefault();
            if(reference==null)throw new InvalidOperationException("Field2 has no portal reference");
            Vector2 position=FieldEntrance;
            Physics2D.SyncTransforms();
            var walls=Object.FindObjectsByType<Collider2D>(FindObjectsSortMode.None)
                .Where(c=>c.name.EndsWith(" Wall",StringComparison.Ordinal)&&c.GetComponentInParent<WorldObstacle>()!=null).ToArray();
            if(walls.Length!=4) throw new InvalidOperationException("Expected the four Field2 movement boundary walls.");
            float left=walls.OrderBy(c=>c.bounds.center.x).First().bounds.max.x;
            float right=walls.OrderByDescending(c=>c.bounds.center.x).First().bounds.min.x;
            float bottom=walls.OrderBy(c=>c.bounds.center.y).First().bounds.max.y;
            float top=walls.OrderByDescending(c=>c.bounds.center.y).First().bounds.min.y;
            if(position.x<left+.4f||position.x>right-.4f||position.y<bottom+.4f||position.y+1>top-.4f)
                throw new InvalidOperationException("The Field2 dungeon entrance and arrival must be inside the movement boundary, not just on floor tiles.");
            if(Physics2D.OverlapCircleAll(position,1.2f).Any(c=>!c.isTrigger&&c.GetComponentInParent<WorldObstacle>()!=null))
                throw new InvalidOperationException("The authored Field2 dungeon entrance overlaps an obstacle.");
            var gateArea=new Bounds((Vector3)position+Vector3.up*.5f,new Vector3(2,3,1));
            if(Object.FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None).Any(r=>r.name.Contains("Tree")&&r.bounds.Intersects(gateArea)))
                throw new InvalidOperationException("The authored Field2 dungeon entrance or arrival is covered by a tree.");
            var portal=existing!=null?existing:Object.Instantiate(reference);portal.name="Cave Floor One Entrance";portal.transform.position=position;
            portal.Configure("CaveFloor1","동굴 던전 1층 입장 · F");
            EditorSceneManager.MarkSceneDirty(field);EditorSceneManager.SaveScene(field);
        }
    }
}
