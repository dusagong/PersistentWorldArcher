using System;
using System.Collections;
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
    public static class CaveSecondFloorValidation
    {
        private const string Key = "PersistentWorld.CaveSecondFloorValidation";
        private const string Output = "Library/Validation/CaveFloor2";
        private static IEnumerator routine;
        private static double deadline, next;
        private static int checks;
        private static readonly List<string> Results = new();
        private static readonly string[] EnvironmentNames = { "PWA_DATA_DIR", "PWA_GAME_PORT", "PWA_HEALTH_PORT" };
        [Serializable] private sealed class SavedSetup
        {
            public SceneSetup[] scenes;
            public string[] colliders;
        }
        static CaveSecondFloorValidation()
        {
            if (SessionState.GetBool(Key,false)) EditorApplication.playModeStateChanged += Entered;
            if (SessionState.GetBool(Key + "Restore",false)) EditorApplication.playModeStateChanged += RestoreAfterPlay;
        }

        public static void ValidatePartyRules()
        {
            var state = new PartyState();
            for (ulong id = 1; id <= 3; id++) state.Add(id,"validation " + id);
            Check(state.Create(1,out _) && state.Invite(1,2,0,out _) && state.Respond(2,true,1,out _),"two-member party");
            state.Move(1,GameArea.Field2); state.Move(2,GameArea.Field2);
            Check(state.EnterDungeon(1,out _,out _),"canonical entry");
            int party = state.Members[1].Party;
            state.Move(2,GameArea.CaveFloor2);
            Check(state.RoomParty(GameArea.CaveFloor1) == party && state.RoomParty(GameArea.CaveFloor2) == party,"split floors share occupancy");
            Check(!state.CanChangeDungeonFloor(1,GameArea.CaveFloor1,out _,out _),"split party cannot group-transfer");
            state.Create(3,out _); state.Move(3,GameArea.Field2);
            Check(!state.EnterDungeon(3,out _,out _),"second party rejected while original party spans floors");
            state.Move(1,GameArea.CaveFloor2);
            Check(state.RoomParty(GameArea.CaveFloor1) == party,"last first-floor departure retains dungeon");
            Check(!state.CanChangeDungeonFloor(2,GameArea.CaveFloor2,out _,out _),"nonleader transfer rejected");
            state.Members[2].Alive = false;
            Check(!state.CanChangeDungeonFloor(1,GameArea.CaveFloor2,out _,out _),"dead remaining member blocks transfer");
            state.Members[2].Alive = true; state.Remove(1);
            Check(state.Leader(party) == 2 && state.CanChangeDungeonFloor(2,GameArea.CaveFloor2,out var moving,out _) && moving.Length == 1,"successor can transfer survivors");
            state.Remove(2);
            Check(state.RoomParty(GameArea.CaveFloor1) == 0 && state.RoomParty(GameArea.CaveFloor2) == 0,"final departure releases both aliases");
        }

        public static void RunBatch() => Start(false);

        [MenuItem("Tools/Persistent World/Dungeon/Validate Cave Second Floor (Play)")]
        public static void RunInEditor() => Start(true);

        private static void Start(bool interactive)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            { Debug.LogError("CAVE_SECOND_FLOOR_VALIDATION_NOT_STARTED: current Play state preserved."); return; }
            if (interactive)
                for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
                {
                    var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                    if (scene.isDirty || string.IsNullOrEmpty(scene.path))
                    { Debug.LogError("CAVE_SECOND_FLOOR_VALIDATION_NOT_STARTED: save current scenes first; scene state preserved."); return; }
                }
            try
            {
                Check(interactive ? !Application.isBatchMode : Application.isBatchMode &&
                    (NetworkSandbox.HasArgument("-pwa-server") || NetworkSandbox.HasArgument("-pwa-cave-client-startup")),
                    "RunBatch requires -pwa-server or -pwa-cave-client-startup without -quit; GUI uses RunInEditor");
                checks = 0; Results.Clear();
                var saved = new SavedSetup { scenes = EditorSceneManager.GetSceneManagerSetup() };
                SessionState.SetString(Key + "Setup",JsonUtility.ToJson(saved));
                SessionState.SetBool(Key + "Restore",interactive);
                SessionState.SetBool(Key + "BackgroundOriginal",Application.runInBackground);
                SessionState.SetBool(Key + "BackgroundRestore",true);
                Application.runInBackground = true;
                ValidatePartyRules();
                SessionState.SetInt(Key + "Checks",checks);
                foreach (string name in EnvironmentNames)
                    SessionState.SetString(Key + name,Environment.GetEnvironmentVariable(name) ?? "");
                SessionState.SetBool(Key + "DataSet",true);
                Environment.SetEnvironmentVariable("PWA_DATA_DIR",Path.GetFullPath(Output + "/IsolatedData"));
                Environment.SetEnvironmentVariable("PWA_GAME_PORT","17780");
                Environment.SetEnvironmentVariable("PWA_HEALTH_PORT","18084");
                EditorSceneManager.OpenScene(NetworkGameBuild.ScenePath);
                var prepared = Object.FindFirstObjectByType<NetworkGameWorld>();
                Check(prepared != null && prepared.maps.Length > (int)GameArea.CaveFloor2,"prepared two-floor map bindings");
                var paths = new List<string>();
                foreach (GameArea area in new[] { GameArea.CaveFloor1,GameArea.CaveFloor2 })
                {
                    Transform map = prepared.maps[(int)area];
                    Check(map != null,"map exists " + area);
                    paths.AddRange(map.GetComponentsInChildren<Collider2D>(true).Where(c=>c.enabled).Select(c=>((int)area) + "/" + ColliderPath(map,c)));
                }
                saved.colliders = paths.ToArray();
                SessionState.SetString(Key + "Setup",JsonUtility.ToJson(saved));
                SessionState.SetBool(Key,true);
                EditorApplication.playModeStateChanged -= Entered;
                EditorApplication.playModeStateChanged += Entered;
                EditorApplication.EnterPlaymode();
            }
            catch (Exception error) { Finish(error); }
        }

        private static string ColliderPath(Transform root,Collider2D collider)
        {
            var indices = new List<int>(); Transform current = collider.transform;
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

        private static void Entered(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredPlayMode) return;
            EditorApplication.playModeStateChanged -= Entered;
            checks = SessionState.GetInt(Key + "Checks",0);
            deadline = EditorApplication.timeSinceStartup + 120; next = 0;
            routine = RuntimeChecks(); EditorApplication.update += Tick;
        }
        private static void Tick()
        {
            try
            {
                if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("second-floor checks timed out");
                if (EditorApplication.timeSinceStartup < next) return;
                next = EditorApplication.timeSinceStartup + .05;
                if (!routine.MoveNext()) Finish(null);
            }
            catch (Exception error) { Finish(error); }
        }
        private static void Check(bool condition,string message)
        { if (!condition) throw new InvalidOperationException(message); checks++; }
        private static ServerWorldEntity[] Living(CaveDungeonSecondFloor floor) => floor.GetComponentsInChildren<ServerWorldEntity>()
            .Where(e=>e.area == GameArea.CaveFloor2 && e.GetComponent<Health>() != null && !e.GetComponent<Health>().IsDead).ToArray();
        private static void Defeat(IEnumerable<ServerWorldEntity> enemies)
        { foreach (var enemy in enemies) enemy.GetComponent<Health>().TryDamage(100000,Faction.Player); }
        private static void Move(NetworkGameWorld world,ulong id,Vector2 position,GameArea area)
        {
            world.Teleport(id,area,position-NetworkGameWorld.Origin(area));
            world.Actors[id].Health.Invulnerable = true;
        }
        private static void Portal(NetworkGameWorld world,ulong id,GameArea area,string destination)
        {
            // GUI Play starts as a client and hides field maps before the local server starts.
            // Search the bound source map, including inactive portals, just as the server scene does.
            var portal = world.maps[(int)area].GetComponentsInChildren<ScenePortal>(true)
                .FirstOrDefault(p=>p.Destination == destination);
            Check(portal != null,"source portal exists: " + area + "/" + destination);
            Move(world,id,portal.transform.position,area); world.UsePortal(id,portal);
        }

        private static ServerWorldEntity[] LivingZone(Transform zone) => zone.GetComponentsInChildren<ServerWorldEntity>()
            .Where(e=>e.GetComponent<Health>()!=null&&!e.GetComponent<Health>().IsDead).ToArray();
        private static bool VisualsReady(Transform root) => root.GetComponentsInChildren<MonsterSpriteAnimator>()
            .Where(a=>a.GetComponent<Health>() is Health health&&!health.IsDead).All(a=>a.Ready);

        private static IEnumerator RuntimeChecks()
        {
            var world=Object.FindFirstObjectByType<NetworkGameWorld>();
            Check(world!=null,"prepared world");world.enabled=false;Application.runInBackground=true;
            if(!world.manager.IsServer&&!NetworkSandbox.HasArgument("-pwa-server"))
            {
                var saved=JsonUtility.FromJson<SavedSetup>(SessionState.GetString(Key+"Setup",""));
                var enabledPaths=new HashSet<string>(saved.colliders);
                foreach(GameArea area in new[]{GameArea.CaveFloor1,GameArea.CaveFloor2})
                {
                    var map=world.maps[(int)area];map.gameObject.SetActive(true);
                    foreach(var collider in map.GetComponentsInChildren<Collider2D>(true))
                        collider.enabled=enabledPaths.Contains(((int)area)+"/"+ColliderPath(map,collider));
                }
                world.gameCamera.enabled=false;
                Check(world.GetComponent<NetworkSandbox>().StartServer(),"GUI local server starts");
            }
            while(!world.manager.IsServer)yield return null;
            var first=world.maps[(int)GameArea.CaveFloor1].GetComponentInChildren<CaveDungeonFloor>();
            var second=world.maps[(int)GameArea.CaveFloor2].GetComponentInChildren<CaveDungeonSecondFloor>();
            Check(first!=null&&first.Ready&&second!=null&&second.Ready,"two-floor scene bindings");
            foreach(var entry in new[]{(root:first.transform,zones:first.encounterZones),(root:second.transform,zones:second.encounterZones)})
            {
                var ground=entry.root.GetComponentsInChildren<Tilemap>().First(m=>m.name=="Cave Ground");int points=0;
                Physics2D.SyncTransforms();
                foreach(var zone in entry.zones)foreach(Transform point in zone)
                {
                    Check(ground.HasTile(ground.WorldToCell(point.position)),"spawn on ground: "+zone.name+"/"+point.name);
                    Check(!Physics2D.OverlapCircleAll(point.position,.46f).Any(c=>!c.isTrigger&&c.GetComponentInParent<WorldObstacle>()!=null),"spawn clearance: "+zone.name+"/"+point.name);points++;
                }
                Results.Add("PASS spawn clearance "+entry.root.name+" points="+points);
            }
            int[,] hunters={{4,4,5,5},{4,4,5,5},{2,2,3,3},{5,5,6,6},{5,6,6,6}};
            int[,] casters={{1,1,1,2},{2,2,2,3},{2,2,2,2},{2,2,3,3},{3,3,3,4}};
            for(int run=0;run<4;run++)
            {
                int size=run+1;ulong leader=62001,scout=size==1?leader:leader+1;
                for(int i=0;i<size;i++)
                {
                    ulong id=leader+(ulong)i;var actor=Object.Instantiate(world.actorPrefab).GetComponent<ArcherController>();
                    actor.enabled=false;actor.GetComponent<Rigidbody2D>().simulated=false;actor.GetComponent<NetworkActorContext>().ClientId=id;
                    world.Actors[id]=actor;world.Parties.Add(id,"cave validation");
                    Check(i==0?world.Parties.Create(id,out _):world.Parties.Invite(leader,id,0,out _)&&world.Parties.Respond(id,true,1,out _),"memory party member");
                }
                foreach(var member in world.Parties.Group(world.Parties.Members[leader].Party))
                    Move(world,member.Id,NetworkGameWorld.Origin(GameArea.Field2)+world.mapSpawns[(int)GameArea.Field2],GameArea.Field2);
                Portal(world,leader,GameArea.Field2,"CaveFloor1");yield return null;
                Check(first.Active&&first.PartySize==size,"first floor starts with party size");
                double readyUntil=EditorApplication.timeSinceStartup+2;
                while(!VisualsReady(first.transform)&&EditorApplication.timeSinceStartup<readyUntil)yield return null;
                if(run==0){var probe=FormerEmptyFloorProbe(world,leader);while(probe.MoveNext())yield return null;}
                for(int z=0;z<5;z++)
                {
                    var group=LivingZone(first.encounterZones[z]);
                    Check(group.Length==hunters[z,run]+casters[z,run],"first floor pre-spawn count zone="+z);
                    CheckMonsterSetup(group,1,size);
                }
                int firstTotal=first.encounterZones.Sum(z=>LivingZone(z).Length);
                Check(firstTotal==new[]{30,31,36,39}[run],"first-floor total increases over previous 16/18/22/25");
                if(run==0)
                {
                    var probe=AwarenessProbe(world,leader,first.encounterZones[0],GameArea.CaveFloor1);
                    while(probe.MoveNext())yield return null;
                }
                Check(!first.Cleared,"first floor remains uncleared before portal use");
                Portal(world,leader,GameArea.CaveFloor1,"CaveNext");yield return null;
                Check(second.Active&&second.PartySize==size,"second floor starts");
                readyUntil=EditorApplication.timeSinceStartup+2;
                while(!VisualsReady(second.transform)&&EditorApplication.timeSinceStartup<readyUntil)yield return null;
                int ordinary=Living(second).Length;
                Check(ordinary==46+8*(size-1),"all second-floor monsters exist immediately, former total preserved");
                for(int z=0;z<7;z++)
                {
                    var group=LivingZone(second.encounterZones[z]);
                    int armor=(z==3||z==4?2:z==0||z==5?3:z==6?6:4)+size-1;
                    int hunter=z==6?2+size-1:z==4?3:0;
                    Check(group.Length==armor+hunter+(z==2?4:z==1?3:2),"second floor pre-spawn composition zone="+z);
                    CheckMonsterSetup(group,2,size);
                    Move(world,scout,second.encounterZones[z].position,GameArea.CaveFloor2);yield return null;
                    Check(Living(second).Length==ordinary,"approach does not instantiate or duplicate enemies");
                    if(run==0)CaptureCombat(second.encounterZones[z].position,"Floor2_Zone"+z);
                }
                Check(!second.Cleared&&LivingZone(second.encounterZones[4]).Length==7+size-1,"final room occupied without prerequisite");
                if(run==0)
                {
                    var probe=AwarenessProbe(world,leader,second.encounterZones[0],GameArea.CaveFloor2);
                    while(probe.MoveNext())yield return null;
                    var attack=ArmorAttack(world,leader,second);while(attack.MoveNext())yield return null;
                }
                if(size>2)
                {
                    ulong leaving=leader+(ulong)size-1;var departing=world.Actors[leaving];
                    world.Actors.Remove(leaving);world.Parties.Remove(leaving);Object.Destroy(departing.gameObject);
                    Check(first.PartySize==size&&second.PartySize==size,"departure preserves initial scaling");
                }
                int[] originalCounts=second.encounterZones.Select(z=>LivingZone(z).Length).ToArray();
                for(int pass=0;pass<2;pass++)
                {
                    foreach(int z in new[]{1,2,6,4}){Move(world,scout,second.encounterZones[z].position,GameArea.CaveFloor2);yield return null;}
                    Check(Living(second).Length==ordinary,"passing encounters does not trigger replacement waves");
                }
                Check(!first.Cleared&&!second.Cleared,"zero required kills for progression");
                Portal(world,leader,GameArea.CaveFloor2,"CaveNext");yield return null;
                Check(world.Parties.Members[leader].Area==GameArea.CaveFloor2&&world.LastMessage(leader)=="3층 준비 중입니다.","third floor placeholder has no kill gate");
                Portal(world,leader,GameArea.CaveFloor2,"CavePrevious");yield return null;
                Portal(world,leader,GameArea.CaveFloor1,"CaveNext");yield return null;
                Check(!first.Cleared&&!second.Cleared&&Living(second).Length==ordinary&&second.encounterZones.Select(z=>LivingZone(z).Length).SequenceEqual(originalCounts),"return without kills preserves every monster and initial scaling");
                Portal(world,leader,GameArea.CaveFloor2,"CavePrevious");yield return null;
                Portal(world,leader,GameArea.CaveFloor1,"CaveExit");yield return null;
                Check(!first.Active&&!second.Active&&Living(second).Length==0&&world.Parties.RoomParty(GameArea.CaveFloor1)==0,"exit cleans occupied floors");
                foreach(var returned in world.Actors)
                    Check(world.Parties.Members[returned.Key].Area==GameArea.Field2&&
                        Vector2.Distance(returned.Value.transform.position,(Vector2)world.maps[(int)GameArea.Field2]
                            .GetComponentsInChildren<ScenePortal>(true).Single(p=>p.Destination=="CaveFloor1").transform.position+Vector2.up)<.01f,
                        "normal exit returns every living member above the original field gate");
                foreach(ulong id in world.Actors.Keys.ToArray())
                {var actor=world.Actors[id];world.Actors.Remove(id);world.Parties.Remove(id);Object.Destroy(actor.gameObject);}
                Results.Add("PASS size="+size+" pre-spawn totals 1F="+firstTotal+" 2F ordinary="+ordinary+"; same-type HP/fixed damage, no kill gates or waves, occupied rear routes, return/cleanup");
                yield return null;
            }
        }

        private static IEnumerator FormerEmptyFloorProbe(NetworkGameWorld world,ulong id)
        {
            var actor=world.Actors[id];var body=actor.GetComponent<Rigidbody2D>();
            actor.enabled=true;actor.AcceptLocalInput=false;body.simulated=true;
            Vector2 start=NetworkGameWorld.Origin(GameArea.CaveFloor1)+new Vector2(10.25f,1.25f);
            Vector2 target=start+Vector2.down*2.5f;
            Move(world,id,start,GameArea.CaveFloor1);CaptureCombat(start,"FormerEmptyFloor_Start");
            double until=EditorApplication.timeSinceStartup+4;
            while(Vector2.Distance(actor.transform.position,target)>.12f&&EditorApplication.timeSinceStartup<until)
            {
                Vector2 direction=(target-(Vector2)actor.transform.position).normalized;
                world.Input(id,direction,direction,target,0);yield return null;
            }
            world.Input(id,Vector2.zero,Vector2.down,target,0);
            Check(Vector2.Distance(actor.transform.position,target)<.2f,"actual downward walk across former empty-floor collision");
            CaptureCombat(target,"FormerEmptyFloor_After");
            actor.enabled=false;actor.AcceptLocalInput=true;body.simulated=false;
            Results.Add("PASS real controller walks downward 2.5 units through previous hidden collision at local (10.25, +/-0.25)");
        }

        private static void CheckMonsterSetup(IEnumerable<ServerWorldEntity> enemies,int floor,int size)
        {
            float scale=new[]{1f,1.4f,1.8f,2.2f}[size-1];
            foreach(var enemy in enemies)
            {
                var dash=enemy.GetComponent<DashEnemyController>();
                var armor=enemy.GetComponent<CaveArmorEnemyController>();
                int baseHp=armor!=null?90:dash!=null?55:32;
                Check(enemy.GetComponent<Health>().Maximum==Mathf.RoundToInt(baseHp*scale),"spawn HP: "+enemy.name);
                Object brain=armor!=null?(Object)armor:dash!=null?(Object)dash:enemy.GetComponent<RangedEnemyController>();
                Check(brain!=null,"monster AI connected: "+enemy.name);
                var damage=new SerializedObject(brain).FindProperty(armor!=null?"attackDamage":dash!=null?"dashDamage":"projectileDamage");
                Check(damage.intValue==(armor!=null?24:dash!=null?18:10),"fixed attack damage: "+enemy.name);
                Check(enemy.GetComponent<MonsterSpriteAnimator>() is MonsterSpriteAnimator animation&&animation.Ready,
                    "runtime animation ready: "+enemy.name);
                Check(enemy.GetComponent<SpriteRenderer>().sprite!=null&&enemy.GetComponent<CaveEnemyBounds>()!=null&&
                    enemy.GetComponent<CombatFeedback>()!=null,"visual, bounds and feedback connected: "+enemy.name);
            }
        }

        private static IEnumerator AwarenessProbe(NetworkGameWorld world,ulong id,Transform zone,GameArea area)
        {
            var group=LivingZone(zone);
            var enemy=group.First(e=>e.GetComponent<DashEnemyController>()!=null||e.GetComponent<CaveArmorEnemyController>()!=null);
            var leash=enemy.GetComponent<CaveEnemyBounds>();var rect=leash.Bounds;
            var ground=zone.parent.GetComponentsInChildren<Tilemap>().First(m=>m.name=="Cave Ground");
            Vector2 start=default,target=default;bool found=false;
            foreach(var axis in new[]{Vector2.right,Vector2.left,Vector2.up,Vector2.down})
            {
                float extent=Mathf.Abs(axis.x)>.5f?rect.width*.5f:rect.height*.5f;
                Vector2 tangent=new(-axis.y,axis.x);
                foreach(float offset in new[]{0f,-1.5f,1.5f})
                {
                    target=rect.center+axis*(extent+.8f)+tangent*offset;
                    start=target-axis*6f;
                    if(!rect.Contains(start)||rect.Contains(target)||!leash.CanDetect(target)||
                        !ground.HasTile(ground.WorldToCell(start))||!ground.HasTile(ground.WorldToCell(target))||CaveEnemyBounds.Blocked(start,target))continue;
                    if(new[]{start,target}.Any(p=>Physics2D.OverlapCircleAll(p,.45f).Any(c=>!c.isTrigger&&c.GetComponentInParent<WorldObstacle>()!=null)))continue;
                    found=true;break;
                }
                if(found)break;
            }
            Check(found,"clear approach lane outside movement bounds: "+area);
            var paused=new List<Behaviour>();
            foreach(var other in group.Where(e=>e!=enemy))
            {
                Behaviour ai=other.GetComponent<DashEnemyController>();if(ai==null)ai=other.GetComponent<CaveArmorEnemyController>();if(ai==null)ai=other.GetComponent<RangedEnemyController>();
                if(ai!=null&&ai.enabled){ai.enabled=false;paused.Add(ai);}other.GetComponent<Rigidbody2D>().linearVelocity=Vector2.zero;
            }
            var body=enemy.GetComponent<Rigidbody2D>();body.position=start;body.linearVelocity=Vector2.zero;
            Move(world,id,target,area);Physics2D.SyncTransforms();
            Check(!leash.Contains(target)&&leash.NearestPlayer(start)==world.Actors[id].transform,"notices player outside chamber");
            double until=EditorApplication.timeSinceStartup+2.5;float moved=0;bool outside=false;
            while(EditorApplication.timeSinceStartup<until)
            {
                moved=Mathf.Max(moved,Vector2.Distance(start,body.position));
                outside|=body.position.x<rect.xMin-.12f||body.position.x>rect.xMax+.12f||body.position.y<rect.yMin-.12f||body.position.y>rect.yMax+.12f;
                yield return null;
            }
            Check(moved>.5f&&!outside,"real approach responds at six units while respecting leash: "+area+" moved="+moved);
            Check(!leash.CanDetect(rect.center+Vector2.right*(rect.width+20)),"rejects distant other encounter");
            CaptureCombat((start+target)*.5f,"Approach_"+area);
            foreach(var ai in paused)if(ai!=null)ai.enabled=true;
            Results.Add("PASS "+area+" reacts to player 6U away outside chamber; actual movement, wall clearance and leash retained");
        }

        private static IEnumerator FirstFloorAttack(NetworkGameWorld world,ulong id,ServerWorldEntity enemy,ServerWorldEntity[] group)
        {
            var dash=enemy.GetComponent<DashEnemyController>();
            var ranged=enemy.GetComponent<RangedEnemyController>();
            string label=dash!=null?"Hunter":"Caster";
            var paused=new List<Behaviour>();
            foreach(var other in group.Where(e=>e!=enemy))
            {
                Behaviour ai=other.GetComponent<DashEnemyController>();
                if(ai==null)ai=other.GetComponent<RangedEnemyController>();
                if(ai!=null&&ai.enabled){ai.enabled=false;paused.Add(ai);}
                other.GetComponent<Rigidbody2D>().linearVelocity=Vector2.zero;
            }
            Rect bounds=enemy.GetComponent<CaveEnemyBounds>().Bounds;
            Vector2 center=bounds.center;bool lane=false;
            foreach(Vector2 axis in new[]{Vector2.right,Vector2.up})
            {
                Vector2 a=center-axis*1.4f,b=center+axis*1.4f;
                if(!bounds.Contains(a)||!bounds.Contains(b)||CaveEnemyBounds.Blocked(a,b))continue;
                if(new[]{a,b}.Any(p=>Physics2D.OverlapCircleAll(p,.44f).Any(c=>!c.isTrigger&&c.GetComponentInParent<WorldObstacle>()!=null)))continue;
                enemy.GetComponent<Rigidbody2D>().position=a;
                Move(world,id,b,GameArea.CaveFloor1);lane=true;break;
            }
            Check(lane,"clear attack test lane: "+label);
            var actor=world.Actors[id];var body=actor.GetComponent<Rigidbody2D>();
            bool wasSimulated=body.simulated;RigidbodyType2D oldType=body.bodyType;
            body.bodyType=RigidbodyType2D.Kinematic;body.simulated=true;
            actor.Health.Configure(Faction.Player,100,false);actor.Health.Invulnerable=false;
            Physics2D.SyncTransforms();
            bool windup=false,attack=false;var frames=new HashSet<Sprite>();
            double until=EditorApplication.timeSinceStartup+7;
            try
            {
                while(EditorApplication.timeSinceStartup<until)
                {
                    frames.Add(enemy.GetComponent<SpriteRenderer>().sprite);
                    bool preparing=dash!=null?dash.IsWindingUp:ranged.IsAiming;
                    bool attacking=dash!=null?dash.IsDashing:ranged.Phase==MonsterAnimPhase.Attack;
                    if(preparing&&!windup){windup=true;CaptureCombat(center,"Floor1_"+label+"_Windup");}
                    if(attacking&&!attack){attack=true;CaptureCombat(center,"Floor1_"+label+"_Attack");}
                    if(actor.Health.Current<100)break;
                    yield return null;
                }
                int damage=dash!=null?18:10;
                Check(windup&&actor.Health.Current==100-damage,"live "+label+" windup and actual damage="+damage);
                Check(frames.Count>1,"live "+label+" changes animation frames");
                CaptureCombat(center,"Floor1_"+label+"_Hit");
                Results.Add("PASS live first-floor "+label+" windup, hit damage="+damage+", observed animation sprites="+frames.Count);
            }
            finally
            {
                actor.Health.Invulnerable=true;actor.Health.Heal(actor.Health.Maximum);
                body.simulated=wasSimulated;body.bodyType=oldType;
                foreach(var ai in paused)if(ai!=null)ai.enabled=true;
            }
        }

        private static IEnumerator ArmorAttack(NetworkGameWorld world,ulong id,CaveDungeonSecondFloor second)
        {
            var group=LivingZone(second.encounterZones[0]);
            var enemy=group.First(e=>e.GetComponent<CaveArmorEnemyController>()!=null);
            var brain=enemy.GetComponent<CaveArmorEnemyController>();var paused=new List<Behaviour>();
            foreach(var other in group.Where(e=>e!=enemy))
            {
                Behaviour ai=other.GetComponent<CaveArmorEnemyController>();if(ai==null)ai=other.GetComponent<RangedEnemyController>();
                if(ai!=null&&ai.enabled){ai.enabled=false;paused.Add(ai);}other.GetComponent<Rigidbody2D>().linearVelocity=Vector2.zero;
            }
            brain.enabled=false;brain.enabled=true;
            Vector2 center=second.encounterZones[0].position;
            enemy.GetComponent<Rigidbody2D>().position=center+Vector2.left;
            Move(world,id,center+Vector2.right,GameArea.CaveFloor2);
            var actor=world.Actors[id];var target=actor.Health;var body=actor.GetComponent<Rigidbody2D>();
            bool oldSim=body.simulated;var oldType=body.bodyType;body.bodyType=RigidbodyType2D.Kinematic;body.simulated=true;
            target.Configure(Faction.Player,100,false);target.Invulnerable=false;Physics2D.SyncTransforms();
            bool windup=false,strike=false,raised=false,earlySwing=false;var slamFrames=new HashSet<Sprite>();double until=EditorApplication.timeSinceStartup+7;
            while(EditorApplication.timeSinceStartup<until)
            {
                if(brain.IsWindingUp&&!windup){windup=true;CaptureCombat(center,"Combat_Windup");}
                if(brain.IsWindingUp&&brain.PhaseProgress>.7f&&!raised){raised=true;CaptureCombat(center,"Combat_RaisedSword");}
                if(brain.IsStriking&&!strike){strike=true;CaptureCombat(center,"Combat_Strike");}
                if(brain.IsWindingUp||brain.IsStriking)slamFrames.Add(enemy.GetComponent<SpriteRenderer>().sprite);
                if(brain.IsStriking&&brain.PhaseProgress<.25f){Check(target.Current==100,"no damage before blade contact");earlySwing=true;}
                if(target.Current<100)break;yield return null;
            }
            Check(windup&&target.Current==76,"armor telegraphed sector hits front once for fixed 24 damage");
            Check(enemy.GetComponent<MonsterSpriteAnimator>().Ready&&enemy.GetComponent<SpriteRenderer>().sprite.texture.name=="CaveArmorSlam","armor dedicated slam sheet connected");
            Check(raised&&earlySwing&&slamFrames.Count>=4,"distinct anticipation/swing poses and delayed contact");
            Check(Object.FindObjectsByType<HitSpark>(FindObjectsSortMode.None).Length>0,"visible impact at blade contact");
            CaptureCombat(center,"Combat_Hit");target.Heal(100);
            bool dodged=false,secondStrike=false;until=EditorApplication.timeSinceStartup+7;
            while(EditorApplication.timeSinceStartup<until)
            {
                if(brain.IsWindingUp&&!dodged)
                {
                    Move(world,id,enemy.transform.position+Vector3.left*1.3f,GameArea.CaveFloor2);
                    target.Invulnerable=false;dodged=true;CaptureCombat(center,"Combat_AvoidBehind");
                }
                if(dodged&&brain.IsStriking)secondStrike=true;
                if(secondStrike&&brain.Phase==MonsterAnimPhase.Recover)break;
                yield return null;
            }
            Check(dodged&&secondStrike&&target.Current==100,"fixed telegraph direction permits moving behind without damage");
            Check(brain.Phase==MonsterAnimPhase.Recover,"slam leaves a punishable recovery window");
            target.Invulnerable=true;body.simulated=oldSim;body.bodyType=oldType;
            foreach(var ai in paused)if(ai!=null)ai.enabled=true;
            Results.Add("PASS live armor: raised-sword slam sheet, delayed front hit=24, moving behind avoids, recovery");
        }
        private static void CaptureCombat(Vector2 center,string name)
        {
            var camera=new GameObject("Combat validation camera").AddComponent<Camera>();camera.orthographic=true;camera.orthographicSize=5.5f;camera.transform.position=(Vector3)center+Vector3.back*10;
            var rt=new RenderTexture(1280,800,24);var previous=RenderTexture.active;var image=new Texture2D(1280,800,TextureFormat.RGB24,false);
            try{camera.targetTexture=rt;camera.Render();RenderTexture.active=rt;image.ReadPixels(new(0,0,1280,800),0,0);image.Apply();Directory.CreateDirectory(Output);File.WriteAllBytes(Path.Combine(Output,name+".png"),image.EncodeToPNG());}
            finally{camera.targetTexture=null;RenderTexture.active=previous;rt.Release();Object.DestroyImmediate(rt);Object.DestroyImmediate(image);Object.DestroyImmediate(camera.gameObject);}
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
            if (SessionState.GetBool(Key + "DataSet",false))
            {
                foreach (string name in EnvironmentNames)
                {
                    string value = SessionState.GetString(Key + name,"");
                    Environment.SetEnvironmentVariable(name,string.IsNullOrEmpty(value) ? null : value);
                }
                SessionState.SetBool(Key + "DataSet",false);
            }
            string report = (error == null ? "CAVE_SECOND_FLOOR_VALIDATION_OK" : "CAVE_SECOND_FLOOR_VALIDATION_FAILED") +
                " checks=" + checks + "\n" + string.Join("\n",Results) +
                "\nNo accounts reserved/saved. Movement tested at the former hidden-floor blockage and two approach/leash probes. Full map traversal, multiplayer transport, wipe/revive/reconnect and class-by-class balance not tested here." +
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
