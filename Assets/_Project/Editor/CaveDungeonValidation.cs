using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PersistentWorld.Combat;
using PersistentWorld.Items;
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
    public static class CaveDungeonValidation
    {
        private const string Key = "PersistentWorld.CaveValidation";
        private const string Output = "Library/Validation/CaveFloor1";
        private static readonly int[,] G = { {4,4,5,5}, {4,4,5,5}, {2,2,3,3}, {5,5,6,6}, {5,6,6,6} };
        private static readonly int[,] S = { {1,1,1,2}, {2,2,2,3}, {2,2,2,2}, {2,2,3,3}, {3,3,3,4} };
        private static readonly float[] Scale = { 1, 1.4f, 1.8f, 2.2f };
        private static readonly int[] Required = { 0, 1, 3, 4 };
        private static readonly List<string> Results = new();
        private static NetworkGameWorld world;
        private static CaveDungeonFloor floor;
        private static ArcherController actor;
        private static int size, room, phase, checks;
        private static double deadline, next;
        private const ulong ActorId = 50001;

        static CaveDungeonValidation()
        {
            if (SessionState.GetBool(Key, false)) EditorApplication.playModeStateChanged += Entered;
        }

        public static void RunBatch()
        {
            try
            {
                Check(!EditorApplication.isPlaying, "RunBatch starts in Edit Mode");
                Check(NetworkSandbox.HasArgument("-pwa-server"), "Launch with -pwa-server and omit -quit");
                foreach (string name in new[] { "PWA_DATA_DIR", "PWA_GAME_PORT", "PWA_HEALTH_PORT" })
                    SessionState.SetString(Key + name, Environment.GetEnvironmentVariable(name) ?? "");
                SessionState.SetBool(Key + "Environment", true);
                Environment.SetEnvironmentVariable("PWA_DATA_DIR", Path.GetFullPath(Output + "/IsolatedData"));
                Environment.SetEnvironmentVariable("PWA_GAME_PORT", "17778");
                Environment.SetEnvironmentVariable("PWA_HEALTH_PORT", "18082");
                ModelChecks();
                EditorSceneManager.OpenScene(NetworkGameBuild.ScenePath);
                var prepared = Object.FindFirstObjectByType<NetworkGameWorld>();
                Check(prepared != null && prepared.maps.Length > (int)GameArea.CaveFloor1, "prepared CaveFloor1 map binding");
                var map = prepared.maps[(int)GameArea.CaveFloor1];
                var configured = map.GetComponentInChildren<CaveDungeonFloor>(true);
                Check(configured != null && configured.Ready, "five zones and both prefabs ready");
                PrefabChecks(configured);
                SessionState.SetInt(Key + "Checks", checks);
                SessionState.SetString(Key + "Results", string.Join("\n", Results));
                SessionState.SetBool(Key, true);
                EditorApplication.playModeStateChanged -= Entered;
                EditorApplication.playModeStateChanged += Entered;
                EditorApplication.EnterPlaymode();
            }
            catch (Exception exception) { Finish(exception); }
        }

        private static void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
            checks++;
        }

        private static void ModelChecks()
        {
            for (int count = 1; count <= 4; count++)
            {
                var state = new PartyState();
                for (ulong id = 1; id <= (ulong)count; id++) state.Add(id, "validation " + id);
                Check(state.Create(1, out _), "create solo party");
                for (ulong id = 2; id <= (ulong)count; id++)
                    Check(state.Invite(1, id, 0, out _) && state.Respond(id, true, 1, out _), "explicit member acceptance");
                state.Add(99, "outsider"); state.Create(99, out _); state.Move(99, GameArea.Field2);
                foreach (var member in state.Group(state.Members[1].Party)) state.Move(member.Id, GameArea.Field2);
                if (count > 1)
                {
                    Check(!state.EnterDungeon(2, out _, out _), "nonleader entry rejected");
                    state.Move(2,GameArea.Town);
                    Check(!state.EnterDungeon(1,out _,out _), "different field member rejected");
                    state.Move(2,GameArea.Field2);
                    state.Members[2].Alive = false;
                    Check(!state.EnterDungeon(1,out _,out _), "dead member rejected");
                    state.Members[2].Alive = true;
                }
                if (count == 4)
                {
                    state.Add(100,"fifth player"); state.Move(100,GameArea.Field2);
                    Check(!state.Invite(1,100,2,out _),"fifth member rejected");
                }
                state.Members[1].Alive = false;
                Check(!state.EnterDungeon(1, out _, out _), "dead requester rejected");
                state.Members[1].Alive = true;
                Check(state.EnterDungeon(1, out var ids, out _) && ids.Length == count, "entry count " + count);
                int party = state.Members[1].Party;
                Check(!state.EnterDungeon(99, out _, out _), "occupied cave rejects second party");
                if (count > 1)
                {
                    state.Remove(1);
                    Check(state.Leader(party) == 2 && state.RoomParty(GameArea.CaveFloor1) == party, "leader succession preserves remaining occupancy");
                }
                foreach (var member in state.Group(party).ToArray()) state.Remove(member.Id);
                Check(state.RoomParty(GameArea.CaveFloor1) == 0, "last departure releases cave");
            }
            Results.Add("PASS PartyState 1..4 entry, leader/dead/occupied rejection, succession, final release");
        }

        private static void Number(Object target, string name, float expected)
        {
            Check(target != null, "missing component for " + name);
            var property = new SerializedObject(target).FindProperty(name);
            Check(property != null, "serialized property " + name);
            float actual = property.propertyType == SerializedPropertyType.Integer ? property.intValue : property.floatValue;
            Check(Mathf.Abs(actual - expected) < .001f, target.name + "." + name + " expected " + expected + " actual " + actual);
        }

        private static void PrefabChecks(CaveDungeonFloor configured)
        {
            Number(configured.hunterPrefab.GetComponent<Health>(), "maxHealth", 55);
            var hunter = configured.hunterPrefab.GetComponent<DashEnemyController>();
            Number(hunter,"dashDamage",18); Number(hunter,"moveSpeed",2.6f); Number(hunter,"windupTime",.5f);
            Number(hunter,"dashSpeed",11); Number(hunter,"dashDuration",.3f); Number(hunter,"recoverTime",.65f); Number(hunter,"dashCooldown",1.55f);
            Number(configured.casterPrefab.GetComponent<Health>(), "maxHealth",32);
            var caster = configured.casterPrefab.GetComponent<RangedEnemyController>();
            Number(caster,"projectileDamage",10); Number(caster,"moveSpeed",2.3f); Number(caster,"aimTime",.35f);
            Number(caster,"fireInterval",1.6f); Number(caster,"preferredRange",6f); Number(caster,"retreatRange",3f); Number(caster,"projectileSpeed",9);
            for (int zone = 0; zone < 5; zone++)
            {
                for (int i = 0; i < G[zone,3]; i++) Check(configured.encounterZones[zone].Find("Hunter" + i) != null, "hunter point " + zone + "/" + i);
                for (int i = 0; i < S[zone,3]; i++) Check(configured.encounterZones[zone].Find("Caster" + i) != null, "caster point " + zone + "/" + i);
            }
            Results.Add("PASS actual prepared prefab HP, fixed damage, timings, spawn points");
        }

        private static void Entered(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredPlayMode) return;
            EditorApplication.playModeStateChanged -= Entered;
            try
            {
                checks = SessionState.GetInt(Key + "Checks",0);
                Results.Clear(); Results.Add(SessionState.GetString(Key + "Results",""));
                world = Object.FindFirstObjectByType<NetworkGameWorld>();
                Check(world != null, "runtime world exists");
                // No accounts are reserved: skip quest/save/frame ticks for synthetic actors.
                world.enabled = false;
                floor = world.maps[(int)GameArea.CaveFloor1].GetComponentInChildren<CaveDungeonFloor>(true);
                var ground = floor.GetComponentsInChildren<Tilemap>().First(m=>m.name == "Cave Ground");
                Physics2D.SyncTransforms();
                int spawnPoints = 0;
                foreach (var zone in floor.encounterZones)
                foreach (Transform point in zone)
                {
                    Check(ground.HasTile(ground.WorldToCell(point.position)),"spawn point on cave floor: " + zone.name + "/" + point.name);
                    Check(!Physics2D.OverlapCircleAll(point.position,.3f).Any(c=>c.enabled && !c.isTrigger &&
                        c.GetComponentInParent<WorldObstacle>() != null),"spawn point clears walls/rocks: " + zone.name + "/" + point.name);
                    spawnPoints++;
                }
                Results.Add("PASS shrunken cave spawn clearance points=" + spawnPoints);
                size = 1; room = 0; phase = 0;
                deadline = EditorApplication.timeSinceStartup + 90;
                EditorApplication.update += Tick;
            }
            catch (Exception exception) { Finish(exception); }
        }

        private static ServerWorldEntity[] Enemies() => floor.GetComponentsInChildren<ServerWorldEntity>()
            .Where(e => e.area.IsDungeon() && e.GetComponent<Health>() != null && !e.GetComponent<Health>().IsDead).ToArray();

        private static void Tick()
        {
            try
            {
                if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("Cave validation exceeded 90 seconds");
                if (EditorApplication.timeSinceStartup < next) return;
                next = EditorApplication.timeSinceStartup + .2;
                if (phase == 0)
                {
                    if (!world.manager.IsServer) return;
                    actor = Object.Instantiate(world.actorPrefab).GetComponent<ArcherController>();
                    actor.enabled = false;
                    actor.GetComponent<NetworkActorContext>().ClientId = ActorId;
                    actor.Health.Invulnerable = true;
                    world.Actors.Add(ActorId, actor); world.Parties.Add(ActorId, "Cave validation");
                    Check(world.Parties.Create(ActorId,out _), "runtime solo owner");
                    world.Parties.Move(ActorId,GameArea.Field2);
                    Check(world.Parties.EnterDungeon(ActorId,out _,out _), "runtime reserve cave");
                    floor.StartRun((ulong)world.Parties.Members[ActorId].Party,size);
                    Check(floor.Active,"runtime run active");
                    phase = 1; return;
                }
                if (phase == 1)
                {
                    world.Teleport(ActorId,GameArea.CaveFloor1,(Vector2)floor.encounterZones[Required[room]].position - NetworkGameWorld.Origin(GameArea.CaveFloor1));
                    actor.Health.Invulnerable = true;
                    phase = 2; return;
                }
                if (phase == 2)
                {
                    int zone = Required[room];
                    var enemies = floor.encounterZones[zone].GetComponentsInChildren<ServerWorldEntity>()
                        .Where(e=>e.GetComponent<Health>()!=null&&!e.GetComponent<Health>().IsDead).ToArray();
                    Check(enemies.Length == G[zone,size-1] + S[zone,size-1], "spawn count party " + size + " zone " + zone);
                    Check(enemies.Count(e=>e.GetComponent<DashEnemyController>() != null) == G[zone,size-1],"hunter count");
                    foreach (var enemy in enemies)
                    {
                        bool hunter = enemy.GetComponent<DashEnemyController>() != null;
                        Check(enemy.GetComponent<Health>().Maximum == Mathf.RoundToInt((hunter ? 55 : 32) * Scale[size-1]),"scaled HP");
                        Number(hunter ? (Object)enemy.GetComponent<DashEnemyController>() : enemy.GetComponent<RangedEnemyController>(), hunter ? "dashDamage" : "projectileDamage",hunter ? 18 : 10);
                        Check(enemy.GetComponent<CaveEnemyBounds>() != null && enemy.GetComponent<CombatFeedback>() != null && enemy.GetComponent<MonsterDropTable>() != null,"bounds feedback drops connected");
                        enemy.GetComponent<Health>().TryDamage(100000,Faction.Player);
                    }
                    phase = 3; return;
                }
                if (phase == 3)
                {
                    room++;
                    if (room < Required.Length) { Check(!floor.Cleared,"partial run remains locked"); phase = 1; return; }
                    Check(floor.Cleared,"required zones cleared without optional D");
                    Check(!Required.SelectMany(z=>floor.encounterZones[z].GetComponentsInChildren<Health>()).Any(h=>!h.IsDead),"no living required enemies");
                    world.Teleport(ActorId,GameArea.CaveFloor1,(Vector2)floor.encounterZones[2].position - NetworkGameWorld.Origin(GameArea.CaveFloor1));
                    actor.Health.Invulnerable = true;
                    phase = 5; return;
                }
                if (phase == 5)
                {
                    var optional = floor.encounterZones[2].GetComponentsInChildren<ServerWorldEntity>()
                        .Where(e=>e.GetComponent<Health>()!=null&&!e.GetComponent<Health>().IsDead).ToArray();
                    Check(optional.Length == G[2,size-1] + S[2,size-1],"optional D count party " + size);
                    Check(optional.Count(e=>e.GetComponent<DashEnemyController>() != null) == G[2,size-1],"optional D hunter count");
                    Check(floor.Cleared,"optional encounter preserves required clear state");
                    foreach (var enemy in optional) enemy.GetComponent<Health>().TryDamage(100000,Faction.Player);
                    phase = 6; return;
                }
                if (phase == 6)
                {
                    Vector2 drop = NetworkGameWorld.Origin(GameArea.CaveFloor1) + new Vector2(80,80);
                    DroppedItem.Spawn(drop,ItemCatalog.MaterialOne,1,drop);
                    var exit = Object.FindObjectsByType<ScenePortal>(FindObjectsSortMode.None)
                        .First(p=>p.Destination == "CaveExit" && NetworkGameWorld.AreaAt(p.transform.position).IsDungeon());
                    world.Teleport(ActorId,GameArea.CaveFloor1,(Vector2)exit.transform.position - NetworkGameWorld.Origin(GameArea.CaveFloor1));
                    world.UsePortal(ActorId,exit);
                    phase = 4; return;
                }
                if (phase == 4)
                {
                    Check(!floor.Active && !floor.Cleared && Enemies().Length == 0,"exit resets floor");
                    Check(world.Parties.RoomParty(GameArea.CaveFloor1) == 0 && world.Parties.Members[ActorId].Area == GameArea.Field2,"exit releases occupancy and returns actor to the entrance field");
                    Check(!Object.FindObjectsByType<DroppedItem>(FindObjectsSortMode.None).Any(d=>NetworkGameWorld.AreaAt(d.transform.position).IsDungeon()),"exit removes floor drops");
                    world.Actors.Remove(ActorId); world.Parties.Remove(ActorId); Object.Destroy(actor.gameObject);
                    Results.Add("PASS runtime StartRun size=" + size + " B/C/E/F counts, HP, fixed damage, clear before D, optional D counts, exit enemy/drop cleanup");
                    if (++size <= 4) { room = 0; phase = 0; return; }
                    Finish(null);
                }
            }
            catch (Exception exception) { Finish(exception); }
        }

        private static void Finish(Exception error)
        {
            EditorApplication.update -= Tick;
            EditorApplication.playModeStateChanged -= Entered;
            SessionState.SetBool(Key,false);
            if (SessionState.GetBool(Key + "Environment",false))
            {
                foreach (string name in new[] { "PWA_DATA_DIR", "PWA_GAME_PORT", "PWA_HEALTH_PORT" })
                {
                    string value = SessionState.GetString(Key + name, "");
                    Environment.SetEnvironmentVariable(name,string.IsNullOrEmpty(value) ? null : value);
                }
                SessionState.SetBool(Key + "Environment",false);
            }
            string marker = error == null ? "CAVE_VALIDATION_OK" : "CAVE_VALIDATION_FAILED";
            string report = marker + " checks=" + checks + "\n" + string.Join("\n",Results) +
                "\nNOT VERIFIED: full world wipe/revive/reconnect and multiplayer transport; no accounts reserved or saved." +
                (error == null ? "" : "\n" + error);
            Directory.CreateDirectory(Output);
            File.WriteAllText(Path.Combine(Output,"결과.txt"),report);
            if (error == null) Debug.Log(report); else Debug.LogError(report);
            EditorApplication.Exit(error == null ? 0 : 1);
        }
    }
}
