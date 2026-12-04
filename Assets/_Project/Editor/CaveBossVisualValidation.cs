using System;
using System.Collections;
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
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PersistentWorld.Editor
{
    // An Editor-only, genuine Play-mode driver. Nothing is saved to the source scene or an account.
    public sealed class CaveBossVisualValidation
    {
        private const string Key = "PersistentWorld.CaveBossVisualValidation";
        public const string Output = "Library/Validation/CaveBoss";
        private static readonly string[] Patterns = { "Slash", "Bloom", "Pierce", "Teleport", "Orb", "Echo" };
        [Serializable] private sealed class SavedSetup { public SceneSetup[] scenes; public string[] buildPaths; public bool[] buildEnabled; }
        private ArcherController actor;
        private AbyssBossController boss;
        private Camera camera;
        private Rigidbody2D body;
        private readonly List<string> results = new();
        private static double deadline;

        [InitializeOnLoadMethod]
        private static void Register()
        {
            EditorApplication.playModeStateChanged -= Changed;
            EditorApplication.playModeStateChanged += Changed;
            if (SessionState.GetBool(Key, false))
            {
                deadline = EditorApplication.timeSinceStartup + 180;
                EditorApplication.update -= Watchdog; EditorApplication.update += Watchdog;
            }
        }

        [MenuItem("Tools/Persistent World/Dungeon/Validate Cave Three Visuals (Play)")]
        public static void RunBatch()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Start CaveBoss visual validation from Edit Mode.");
            for (int i = 0; !Application.isBatchMode && i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty || string.IsNullOrEmpty(SceneManager.GetSceneAt(i).path))
                    throw new InvalidOperationException("Save open scenes first; validation preserves the original setup.");
            SessionState.SetBool(Key + "Finished", false); SessionState.SetInt(Key + "Exit", 1);
            try
            {
                CaveBossIntegrationValidation.Run();
                if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                    throw new InvalidOperationException("Visual validation requires graphics; omit -nographics.");
                Directory.CreateDirectory(Output);
                var buildScenes = EditorBuildSettings.scenes;
                SessionState.SetString(Key + "Setup", JsonUtility.ToJson(new SavedSetup {
                    scenes = EditorSceneManager.GetSceneManagerSetup(),
                    buildPaths = buildScenes.Select(s => s.path).ToArray(), buildEnabled = buildScenes.Select(s => s.enabled).ToArray()
                }));
                SessionState.SetBool(Key + "Background", Application.runInBackground);
                SessionState.SetBool(Key + "Finished", false); SessionState.SetInt(Key + "Exit", 1);
                SessionState.SetBool(Key, true);
                Application.runInBackground = true;
                // Direct scene only: no NetworkGame world, NetworkSandbox, server, accounts or save session.
                // A byte-for-byte temporary scene copy uses the existing Network* inventory boot exclusion.
                string probeScene = "Assets/_Project/Networking/NetworkCaveBossProbe_" + Guid.NewGuid().ToString("N") + ".unity";
                if (!AssetDatabase.CopyAsset(CaveBossFloorBuilder.ScenePath, probeScene))
                    throw new InvalidOperationException("Could not create isolated 3F scene copy.");
                SessionState.SetString(Key + "ProbeScene", probeScene);
                EditorSceneManager.OpenScene(probeScene);
                deadline = EditorApplication.timeSinceStartup + 180;
                EditorApplication.update -= Watchdog; EditorApplication.update += Watchdog;
                EditorApplication.EnterPlaymode();
            }
            catch (Exception error) { Finish(error); }
        }

        private static void Changed(PlayModeStateChange state)
        {
            if (!SessionState.GetBool(Key, false)) return;
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                try
                {
                    Application.logMessageReceived -= RuntimeLog;
                    Application.logMessageReceived += RuntimeLog;
                    var o = new GameObject("Cave Boss Visual Validation (memory only)");
                    var validation = new CaveBossVisualValidation();
                    o.AddComponent<AbyssPlayProbe>().Run(validation.Guarded(validation.Sequence()));
                }
                catch (Exception error) { Finish(error); }
            }
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                if (!SessionState.GetBool(Key + "Finished", false))
                { File.WriteAllText(Output + "/Result.txt", "CAVE_BOSS_VISUAL_VALIDATION_FAILED: Play Mode stopped before completion."); SessionState.SetInt(Key + "Exit", 1); }
                Restore();
            }
        }

        private static void Watchdog()
        {
            if (!SessionState.GetBool(Key, false)) { EditorApplication.update -= Watchdog; return; }
            if (!SessionState.GetBool(Key + "Finished", false) && EditorApplication.timeSinceStartup > deadline)
                Finish(new TimeoutException("CaveBoss visual validation exceeded 180 seconds."));
        }

        private static void RuntimeLog(string condition, string stack, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
                Finish(new InvalidOperationException(condition + "\n" + stack));
        }

        // Flatten nested iterators so movement/capture failures produce a result and a batch exit code.
        private IEnumerator Guarded(IEnumerator sequence)
        {
            var stack = new Stack<IEnumerator>(); stack.Push(sequence);
            while (stack.Count > 0)
            {
                object current = null; bool moved = false; Exception failure = null;
                try { moved = stack.Peek().MoveNext(); if (moved) current = stack.Peek().Current; }
                catch (Exception error) { failure = error; }
                if (failure != null) { Finish(failure, results); yield break; }
                if (!moved) { (stack.Pop() as IDisposable)?.Dispose(); continue; }
                if (current is IEnumerator nested) stack.Push(nested);
                else yield return current;
            }
            Finish(null, results);
        }

        private IEnumerator Sequence()
        {
            yield return null;
            Require(Application.isPlaying, "genuine Play Mode");
            Require(NetworkGameWorld.Instance == null && Object.FindFirstObjectByType<NetworkSandbox>() == null && ItemSession.Instance == null,
                $"isolated cave scene has no world/server/account: world={NetworkGameWorld.Instance != null}, sandbox={Object.FindFirstObjectByType<NetworkSandbox>() != null}, inventory={ItemSession.Instance != null}");
            boss = Object.FindFirstObjectByType<AbyssBossController>();
            Require(boss != null, "scene-resident AbyssBossController");
            var room = Object.FindFirstObjectByType<CaveDungeonBossRoom>();
            Require(room != null && room.Ready && room.boss == boss, "boss room references");
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Networking/CooperativeActor.prefab");
            Require(prefab != null, "actual CooperativeActor prefab");
            var o = Object.Instantiate(prefab); o.name = "Visual Validation Player (not saved)";
            actor = o.GetComponent<ArcherController>();
            Require(actor != null, "actual ArcherController");
            // The controller's public external movement requires this context, without starting a network world.
            var context = o.GetComponent<NetworkActorContext>() ?? o.AddComponent<NetworkActorContext>();
            context.ClientId = 65003; context.Area = GameArea.CaveFloor3;
            actor.AcceptLocalInput = false;
            o.GetComponent<PlayerEquipment>()?.Bind(PlayerInventoryProfile.CreateNew(ItemSession.ToItemClass(CharacterClass.Archer)));
            actor.Loadout.SelectClass(CharacterClass.Archer);
            body = o.GetComponent<Rigidbody2D>(); body.simulated = true;
            Require(body.bodyType == RigidbodyType2D.Dynamic, "actor uses real dynamic Rigidbody2D");
            SetPosition(CaveBossFloorBuilder.Entrance);
            camera = Camera.main; Require(camera != null && camera.orthographic, "actual scene camera");
            var follow = camera.GetComponent<CameraFollow>() ?? camera.gameObject.AddComponent<CameraFollow>();
            follow.SetTarget(actor.transform);
            boss.GetComponent<ServerWorldEntity>()?.SetSimulation(true);
            boss.ResetEncounter();
            // Keep the target alive for visual sampling; health, damage and gear are separate validation.
            actor.Health.Invulnerable = true;
            yield return new WaitForFixedUpdate(); yield return null;
            yield return ProbeWalls();
            SetPosition(new(0, -1.5f));
            boss.GetComponent<ServerWorldEntity>()?.SetSimulation(true);
            boss.BeginEncounter(0, 1, CaveBossFloorBuilder.Arena);
            Require(boss.GetComponent<AbyssBossAnimator>().Ready, "runtime boss sprite sheets loaded");
            yield return new WaitForSeconds(.15f);
            Overview();
            Capture("AppliedRoom_PlayerCamera");
            for (int pattern = 0; pattern < Patterns.Length; pattern++)
            {
                SetPosition(new(0, -1.5f));
                // PreviewPattern owns cancellation of the previous coroutine and all previous FX.
                boss.PreviewPattern(pattern, actor);
                boss.Health.Invulnerable = false;
                yield return CapturePattern(pattern);
            }
            boss.ResetEncounter();
            yield return ProbeCombat();
            boss.BeginEncounter(0, 1, CaveBossFloorBuilder.Arena);
            boss.PreviewPattern(0, actor);
            int defeated = 0;
            boss.Defeated += _ => defeated++;
            boss.Health.Invulnerable = false;
            Require(boss.Health.TryDamage(boss.Health.Current, Faction.Player, actor.gameObject), "actual lethal player hit");
            Require(defeated == 1 && boss.Cleared && !boss.Active, "death latch and single defeat event");
            yield return new WaitForSeconds(.4f); Capture("Death_Recoil");
            yield return new WaitForSeconds(.65f); Capture("Death_Dissolve");
            yield return new WaitForSeconds(AbyssBossController.DeathDuration);
            Require(!boss.GetComponent<SpriteRenderer>().enabled, "death animation ends in hidden body");
            Require(boss.GetComponents<Collider2D>().All(c => !c.enabled), "dead boss collider disabled");
            Require(!boss.Health.TryDamage(1, Faction.Player, actor.gameObject) && defeated == 1, "dead boss cannot duplicate defeat");
            boss.BeginEncounter(0, 1, CaveBossFloorBuilder.Arena);
            Require(boss.GetComponents<Collider2D>().All(c => c.enabled), "restart reenables boss colliders");
            boss.ResetEncounter();
            results.Add("DEATH recoil/dissolve, single event, collider cleanup, restart PASS");
            Require(ItemSession.Instance == null && NetworkGameWorld.Instance == null, "no account or server introduced during Play");
            results.Add("Visual captures are evidence for manual inspection; image appearance and damage are not automatically certified.");
        }

        private IEnumerator ProbeCombat()
        {
            int[] hp = { 3200, 4480, 5760, 7040 };
            for (int count = 1; count <= 4; count++)
            {
                boss.BeginEncounter(0, count, CaveBossFloorBuilder.Arena);
                Require(boss.Health.Maximum == hp[count - 1], "actual party HP " + count);
                boss.ResetEncounter();
            }
            actor.GetComponent<PlayerEquipment>().Bind(new PlayerInventoryProfile(PlayerClass.Archer));
            actor.Health.Invulnerable = false;
            // Execute real coroutines and Health damage, without a server or saving an account.
            foreach (int pattern in new[] { 0, 1, 2 })
            {
                boss.BeginEncounter(0, 1, CaveBossFloorBuilder.Arena);
                actor.Health.Configure(Faction.Player, 1000, false);
                SetPosition(new(0, -2));
                boss.PreviewPattern(pattern, actor);
                yield return WaitStage(pattern, "Recover");
                int expected = pattern == 0 ? 36 : pattern == 1 ? 40 : 42;
                Require(1000 - actor.Health.Current == expected, $"real pattern {pattern} damage={1000 - actor.Health.Current}, expected={expected}");
                results.Add($"PATTERN_DAMAGE pattern={pattern} damage={expected}");
                boss.ResetEncounter();
            }
            // A locked slash can be sidestepped; the ring's inner area remains safe.
            boss.BeginEncounter(0, 1, CaveBossFloorBuilder.Arena); actor.Health.Configure(Faction.Player, 1000, false);
            SetPosition(new(0, -2)); boss.PreviewPattern(0, actor);
            yield return new WaitForSeconds(.55f); SetPosition(new(4, 0));
            yield return WaitStage(0, "Recover"); Require(actor.Health.Current == 1000, "locked slash sidestep avoids damage");
            boss.BeginEncounter(0, 1, CaveBossFloorBuilder.Arena); SetPosition(new(0, -.3f));
            boss.PreviewPattern(1, actor); yield return WaitStage(1, "Recover");
            Require(actor.Health.Current == 1000, "bloom inner safe zone avoids damage");
            boss.BeginEncounter(0, 1, CaveBossFloorBuilder.Arena); SetPosition(new(-3.2f, 0));
            boss.PreviewPattern(5, actor); yield return WaitStage(5, "Wind2");
            Require(actor.Health.Current == 1000, "first echo safe zone");
            SetPosition(new(3.2f, 0)); yield return WaitStage(5, "Recover");
            Require(actor.Health.Current == 1000, "second echo safe zone");
            results.Add("EVASION slash sidestep / bloom center / both echo safe zones PASS");
            boss.BeginEncounter(0, 1, CaveBossFloorBuilder.Arena); SetPosition(new(0, -4));
            boss.PreviewPattern(4, actor); yield return WaitStage(4, "Hit");
            var orb = Object.FindFirstObjectByType<AbyssOrb>(); Require(orb != null && orb.Alive, "real destructible orb spawned");
            Require(orb.GetComponent<Health>().TryDamage(30, Faction.Player, actor.gameObject), "player damage destroys orb");
            yield return null; Require(orb == null || !orb.Alive, "destroyed orb cancelled");
            Require(actor.Health.Current == 1000, "destroyed orb causes no hostile explosion");
            boss.PreviewPattern(4, actor); yield return WaitStage(4, "Hit"); boss.ResetEncounter();
            yield return null; Require(Object.FindObjectsByType<AbyssOrb>(FindObjectsSortMode.None).Length == 0, "retreat cancels live orb");
            results.Add("ORB destruction and reset cleanup PASS; PARTY_HP 3200/4480/5760/7040 PASS");
            actor.Health.Invulnerable = true;
            // Capture up and lateral poses as well as the downward sequence.
            foreach (var point in new[] { new Vector2(0, 4), new Vector2(4, 1) })
            {
                boss.BeginEncounter(0, 1, CaveBossFloorBuilder.Arena); SetPosition(point);
                boss.PreviewPattern(2, actor); yield return WaitStage(2, "Hit");
                yield return new WaitForSeconds(.1f); Capture(point.x == 0 ? "Pierce_Up" : "Pierce_Side");
            }
            boss.ResetEncounter();
        }

        private IEnumerator WaitStage(int pattern, string stage, float timeout = 8)
        {
            float until = Time.time + timeout;
            while (boss.CurrentPattern != pattern || boss.Stage != stage)
            {
                Require(Time.time < until, $"pattern {pattern} reaches stage {stage}; observed {boss.CurrentPattern}/{boss.Stage}");
                yield return null;
            }
        }

        private IEnumerator CapturePattern(int pattern)
        {
            float began = Time.time;
            void Sample(string phase)
            {
                // Camera.Render works in graphics-enabled batch Play; no WaitForEndOfFrame dependency.
                Capture(pattern + "_" + Patterns[pattern] + "_" + phase);
                results.Add($"CAPTURE pattern={pattern} phase={phase} stage={boss.Stage} elapsed={Time.time - began:0.000}");
            }
            yield return WaitStage(pattern, "Wind");
            yield return new WaitForSeconds(pattern == 5 ? 1.3f : .3f);
            Sample("Windup");
            if (pattern == 3)
            {
                // Teleport has 1.2s disappearance/arrival, followed by the real .75s slash windup.
                while (Time.time - began < 1.5f) yield return null;
                Require(boss.Stage == "Wind", "teleport arrival is followed by slash windup");
                Sample("ArrivalWindup");
            }
            if (pattern == 5)
            {
                // Echo's Hit and Hit2 change stage in the same frame: observe their following stages.
                yield return WaitStage(pattern, "Wind2");
                Sample("Impact");
                yield return new WaitForSeconds(.55f); Sample("SecondWindup");
                yield return WaitStage(pattern, "Recover");
                Sample("SecondImpact");
                yield return new WaitForSeconds(.35f); Sample("Recovery");
            }
            else
            {
                yield return WaitStage(pattern, "Hit");
                yield return new WaitForSeconds(pattern == 0 || pattern == 3 ? .16f : .08f);
                Sample(pattern == 4 ? "Release" : "Impact");
                if (pattern == 4)
                {
                    // The orb's damage moment follows its release. Sample its flight and detonation
                    // at short intervals rather than labelling the charge/release as impact.
                    float until = Time.time + 4;
                    int frame = 0; bool capturedRecovery = false;
                    while (boss.Stage != "Idle")
                    {
                        Require(Time.time < until, "orb completes flight and recovery");
                        if (boss.Stage == "Recover" && !capturedRecovery)
                        { Sample("Recovery"); capturedRecovery = true; }
                        Sample("FlightImpact_" + (frame++).ToString("D2"));
                        yield return new WaitForSeconds(.15f);
                    }
                    Require(capturedRecovery, "orb entered actual recovery stage"); Sample("Settled");
                }
                else
                {
                    yield return WaitStage(pattern, "Recover");
                    yield return new WaitForSeconds(.25f); Sample("Recovery");
                }
            }
        }

        private IEnumerator ProbeWalls()
        {
            var obstacles = Object.FindObjectsByType<WorldObstacle>(FindObjectsSortMode.None)
                .SelectMany(o => o.GetComponents<Collider2D>()).Where(c => c.enabled && !c.isTrigger).ToArray();
            var colliders = actor.GetComponentsInChildren<Collider2D>().Where(c => c.enabled && !c.isTrigger).ToArray();
            Require(obstacles.Length > 0 && colliders.Length > 0, "real player and boundary colliders");
            Vector2[] starts = { new(-7, 0), new(7, 0), new(3, -4), new(3, 4), new(-7, -4), new(7, -4), new(-7, 4), new(7, 4) };
            Vector2[] directions = { Vector2.left, Vector2.right, Vector2.down, Vector2.up, new(-1, -1), new(1, -1), new(-1, 1), new(1, 1) };
            for (int probe = 0; probe < starts.Length; probe++)
            {
                SetPosition(starts[probe]); yield return new WaitForFixedUpdate();
                var direction = directions[probe].normalized;
                for (int tick = 0; tick < 75; tick++)
                {
                    actor.SetExternalMovement(direction, Vector2.up);
                    yield return new WaitForFixedUpdate();
                    var p = body.position;
                    Require(p.x >= -11.12f && p.x <= 11.12f && p.y >= -7.12f && p.y <= 7.12f, "feet remain inside arena bounds");
                    foreach (var collider in colliders)
                        foreach (var obstacle in obstacles)
                        {
                            var distance = collider.Distance(obstacle);
                            Require(!distance.isValid || distance.distance >= -.04f, "no physical boundary penetration");
                        }
                }
                actor.SetExternalMovement(Vector2.zero, Vector2.up); body.linearVelocity = Vector2.zero;
                float walked = Vector2.Distance(starts[probe], body.position);
                Require(walked > .25f && walked < 4.5f, "actual movement advances then boundary stops the player");
                Vector2 stopped = body.position;
                for (int tick = 0; tick < 12; tick++)
                {
                    actor.SetExternalMovement(direction, Vector2.up); yield return new WaitForFixedUpdate();
                    foreach (var collider in colliders) foreach (var obstacle in obstacles)
                        Require(collider.Distance(obstacle).distance >= -.04f, "continued movement cannot cross wall");
                }
                // Diagonal input may slide along an authored curved edge; it must not cross it.
                Require(Vector2.Distance(stopped, body.position) < (probe < 4 ? .08f : 1f), "continued movement remains constrained by wall");
                Capture("WallProbe_" + probe);
                results.Add($"WALK_COLLISION probe={probe} distance={walked:0.000} stopped={body.position}");
            }
            actor.SetExternalMovement(Vector2.zero, Vector2.up); body.linearVelocity = Vector2.zero;
        }

        private void SetPosition(Vector2 p)
        {
            actor.SetExternalMovement(Vector2.zero, Vector2.up);
            body.position = p; body.linearVelocity = Vector2.zero; actor.transform.position = p;
            Physics2D.SyncTransforms();
        }

        private void Overview()
        {
            Vector3 position = camera.transform.position; float size = camera.orthographicSize;
            try { camera.transform.position = new(0, 3, -10); camera.orthographicSize = 12; Capture("Overview"); }
            finally { camera.transform.position = position; camera.orthographicSize = size; }
        }

        private void Capture(string name)
        {
            var target = RenderTexture.GetTemporary(1280, 720, 24, RenderTextureFormat.ARGB32);
            var previousTarget = camera.targetTexture; var previousActive = RenderTexture.active;
            Texture2D image = null;
            try
            {
                camera.targetTexture = target; camera.Render(); RenderTexture.active = target;
                image = new Texture2D(1280, 720, TextureFormat.RGBA32, false);
                image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); image.Apply();
                File.WriteAllBytes(Output + "/" + name + ".png", image.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = previousTarget; RenderTexture.active = previousActive;
                RenderTexture.ReleaseTemporary(target); if (image != null) Object.Destroy(image);
            }
        }

        private static void Require(bool condition, string description)
        { if (!condition) throw new InvalidOperationException(description); }

        private static void Finish(Exception error, List<string> results = null)
        {
            if (SessionState.GetBool(Key + "Finished", false)) return;
            SessionState.SetBool(Key + "Finished", true); SessionState.SetInt(Key + "Exit", error == null ? 0 : 1);
            Directory.CreateDirectory(Output);
            string marker = error == null ? "CAVE_BOSS_VISUAL_VALIDATION_OK" : "CAVE_BOSS_VISUAL_VALIDATION_FAILED";
            File.WriteAllText(Output + "/Result.txt", marker + "\n" + string.Join("\n", results ?? new List<string>()) + (error == null ? "" : "\n" + error));
            if (error == null) Debug.Log(marker); else Debug.LogError(marker + ": " + error);
            if (EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.ExitPlaymode();
            else Restore();
        }

        private static void Restore()
        {
            EditorApplication.update -= Watchdog;
            Application.logMessageReceived -= RuntimeLog;
            bool hadSetup = SessionState.GetBool(Key, false);
            SessionState.SetBool(Key, false);
            if (hadSetup)
            {
                Application.runInBackground = SessionState.GetBool(Key + "Background", false);
                var saved = JsonUtility.FromJson<SavedSetup>(SessionState.GetString(Key + "Setup", ""));
                if (saved?.buildPaths != null)
                    EditorBuildSettings.scenes = saved.buildPaths.Select((path, index) => new EditorBuildSettingsScene(path, saved.buildEnabled[index])).ToArray();
                if (saved?.scenes != null && saved.scenes.Length > 0 && saved.scenes.Any(s => s.isLoaded && s.isActive) && saved.scenes.All(s => !string.IsNullOrEmpty(s.path)))
                    EditorSceneManager.RestoreSceneManagerSetup(saved.scenes);
                else EditorSceneManager.OpenScene(CaveBossFloorBuilder.ScenePath);
                string probeScene = SessionState.GetString(Key + "ProbeScene", "");
                if (probeScene.StartsWith("Assets/_Project/Networking/NetworkCaveBossProbe_", StringComparison.Ordinal))
                    AssetDatabase.DeleteAsset(probeScene);
                SessionState.EraseString(Key + "ProbeScene");
            }
            if (Application.isBatchMode) EditorApplication.Exit(SessionState.GetInt(Key + "Exit", 1));
        }
    }
}
