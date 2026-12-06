using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using PersistentWorld.Networking;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PersistentWorld.Editor
{
    public static class NetworkReworkValidation
    {
        private static int checks;
        private static void Check(bool value, string name)
        { if (!value) throw new InvalidOperationException("NETWORK_REWORK_FAILED " + name); checks++; Debug.Log("PWA_REWORK_CHECK " + name); }
        private static GameFrame Fixture(double time, int count = 120)
        {
            return new GameFrame
            {
                time = time, players = new[] { new PlayerFrame { id = 1, name = "테스트 궁수", hp = 87, maximum = 100, character = 0, position = new Vector2(1, 2), aim = Vector2.right, slots = new[] { 1, 2 }, cooldowns = new[] { 2.5f, 0 }, cooldownDurations = new[] { 5f, 10f }, activeSkills = new[] { false, true } } },
                sprites = Enumerable.Range(1, count).Select(i => new SpriteFrame { id = i, texture = i % 5 + 100, rect = new Rect(0, 0, 128, 128), pivot = new Vector2(.5f, .03f), ppu = 100, position = new Vector3(i, i % 7, 0), scale = Vector3.one, color = Color.white, order = i }).ToArray(),
                lines = new[] { new LineFrame { id = 900, layer = 0, order = 100, color = Color.red, width = .1f, points = new[] { Vector3.zero, Vector3.one } } },
                hits = new[] { new HitFrame { sequence = 1, amount = 7, visual = 1, position = Vector3.up, time = time } },
                effects = new[] { new EffectFrame { sequence = 1, kind = 1, colors = new[] { Color.blue }, time = time } },
                bossHp = 1000, bossMax = 1200, bossNotice = "경고 \"화살\"", bossTitle = "보스",
                wolf = new WolfFrame { clip = "Move", clipStart = 1, scale = 1, alive = true },
                abyss = new AbyssFrame { sheet = "front08", duration = 2, visible = true }, inventory = "secret inventory", quest = new QuestFrame { node = "secret conversation" }
            };
        }
        private static string Canonical(GameFrame frame)
        { frame.sprites = frame.sprites.OrderBy(v => v.id).ToArray(); frame.lines = frame.lines.OrderBy(v => v.id).ToArray(); return JsonUtility.ToJson(frame); }
        private static void Codec()
        {
            var writer = new WorldFrameEncoder(GameArea.Field); var reader = new WorldFrameDecoder();
            GameFrame source = Fixture(10); byte[] full = writer.Encode(source); GameFrame first = reader.Decode(full);
            Check(first.inventory == null && first.quest == null, "private inventory and conversation excluded from shared wire");
            source.inventory = null; source.quest = null;
            Check(Canonical(first) == Canonical(source), "full binary roundtrip preserves all shared fields");
            for (int field = 0; field < 10; field++)
            {
                GameFrame next = Fixture(10.1 + field * .1); next.inventory = null; next.quest = null;
                SpriteFrame v = next.sprites[0];
                switch (field)
                {
                    case 0: v.texture = 99; v.layer = 1; v.drawMode = 1; v.follow = 2; v.followOffset = Vector3.left; v.swordSwing = true; break;
                    case 1: v.rect = new Rect(10, 20, 30, 40); v.pivot = Vector2.one; v.ppu = 45; break;
                    case 2: v.position = new Vector3(9, 8, 7); break;
                    case 3: v.scale = Vector3.one * 2; break;
                    case 4: v.angle = 123; break;
                    case 5: v.color = new Color(.1f, .2f, .3f, .4f); break;
                    case 6: v.order = -3; break;
                    case 7: v.flipX = v.flipY = true; break;
                    case 8: v.size = new Vector2(9, 7); v.aim = Vector2.left; break;
                    case 9: v.animation = new AnimationFrame { kind = 1, clip = 2, start = 7, loop = true }; break;
                }
                next.lines[0].points[1] = Vector3.one * (field + 2);
                GameFrame got = reader.Decode(writer.Encode(next));
                Check(Canonical(got) == Canonical(next), "delta field group " + field);
            }
            Check(first.sprites[0].position == new Vector3(1, 1, 0) && first.sprites[0].animation == null, "previous interpolation snapshots stay immutable");
            GameFrame removed = Fixture(11.2, 0); removed.lines = Array.Empty<LineFrame>();
            var empty = reader.Decode(writer.Encode(removed)); Check(empty.sprites.Length == 0 && empty.lines.Length == 0, "despawn and line removal");
            writer.Encode(Fixture(11.3)); bool missing = false;
            try { reader.Decode(writer.Encode(Fixture(11.4))); } catch (InvalidDataException) { missing = true; }
            Check(missing, "missing delta baseline requests resync");
            Check(reader.Decode(writer.Encode(Fixture(11.5), true)).sprites.Length == 120, "forced keyframe repairs missing baseline");
            var other = new WorldFrameEncoder(GameArea.BossArena);
            Check(reader.Decode(other.Encode(Fixture(12))).sprites.Length == 120 && reader.Area == (int)GameArea.BossArena, "area transfer resets baseline");
            bool truncated = false; try { reader.Decode(full.Take(10).ToArray()); } catch (Exception) { truncated = true; }
            Check(truncated, "truncated payload rejected");
            long legacyBytes = 0, modernBytes = 0; var bench = new WorldFrameEncoder(GameArea.Field);
            for (int tick = 0; tick < 100; tick++)
            {
                GameFrame f = Fixture(20 + tick * .1);
                foreach (SpriteFrame visual in f.sprites) visual.position += Vector3.right * tick * .03f;
                legacyBytes += NetworkGameWorld.Compress(JsonUtility.ToJson(f)).Length * 4;
                modernBytes += bench.Encode(f).Length * 4;
            }
            Check(modernBytes < legacyBytes, "binary deltas reduce representative four-client wire bytes");
            Debug.Log("PWA_REWORK_WIRE_BENCH legacyBytes=" + legacyBytes + " modernBytes=" + modernBytes);
        }
        private static void Registry()
        {
            var root = new GameObject("Registry lifecycle fixture");
            try
            {
                NetworkVisualRegistry.Begin(true);
                var sprite = NetworkVisualRegistry.AddSprite(root); var line = NetworkVisualRegistry.AddLine(root);
                Check(NetworkVisualRegistry.Sprites().Contains(sprite) && NetworkVisualRegistry.Lines().Contains(line), "new dynamic visuals registered");
                // These are Edit Mode fixtures; invoke the lifecycle callbacks that Play Mode sends.
                root.SetActive(false); typeof(NetworkVisualIdentity).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(root.GetComponent<NetworkVisualIdentity>(), null);
                Check(NetworkVisualRegistry.Sprites().Length == 0 && NetworkVisualRegistry.Lines().Length == 0, "inactive visuals removed");
                root.SetActive(true); typeof(NetworkVisualIdentity).GetMethod("OnEnable", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(root.GetComponent<NetworkVisualIdentity>(), null);
                Check(NetworkVisualRegistry.Sprites().Length == 1 && NetworkVisualRegistry.Lines().Length == 1, "pooled visuals re-register");
            }
            finally { Object.DestroyImmediate(root); }
            Check(NetworkVisualRegistry.Sprites().Length == 0 && NetworkVisualRegistry.Lines().Length == 0, "destroyed visuals removed");
            NetworkVisualRegistry.Begin(false);
        }
        private static void PrivateState()
        {
            var root = new GameObject("Private state fixture");
            try
            {
                var world = root.AddComponent<NetworkGameWorld>();
                long now = DateTime.UtcNow.Ticks;
                var state = new PersonalGameFrame { time = 100, utcTicks = now, potionReadyTicks = new[] { now + 10 * TimeSpan.TicksPerSecond, now }, inventory = "my inventory", quest = new QuestFrame { node = "my dialog" }, inviteExpires = 110, messageUntil = 103, message = "hello" };
                typeof(NetworkGameWorld).GetField("personal", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(world, state);
                var apply = typeof(NetworkGameWorld).GetMethod("ApplyPersonal", BindingFlags.Instance | BindingFlags.NonPublic);
                var frame = new GameFrame { time = 102 }; apply.Invoke(world, new object[] { frame });
                Check(Mathf.Abs(frame.potionCooldowns[0] - 8) < .001f && frame.potionCooldowns[1] == 0, "potion countdown advances without repeated private packets");
                Check(frame.inventory == state.inventory && frame.quest.node == state.quest.node && frame.inviteRemaining == 8, "private inventory dialog and invite applied");
                frame.time = 120; apply.Invoke(world, new object[] { frame });
                Check(frame.potionCooldowns[0] == 0 && frame.inviteRemaining == 0 && frame.message == "", "private timers expire locally");
            }
            finally { Object.DestroyImmediate(root); }
        }
        private static void Presentation()
        {
            var root = new GameObject("Local animation fixture");
            var texture = new Texture2D(2, 2); var assets = ScriptableObject.CreateInstance<NetworkGameAssets>();
            assets.textures = new[] { texture }; assets.ids = new[] { 100 };
            try
            {
                var view = new NetworkGameView(assets, root.transform);
                var frame = Fixture(10, 1); frame.players = Array.Empty<PlayerFrame>(); frame.lines = Array.Empty<LineFrame>();
                frame.sprites[0].texture = 100; frame.sprites[0].rect = new Rect(0, 0, 2, 2);
                frame.sprites[0].animation = new AnimationFrame { kind = 7, clip = 0, phase = 0, height = 1, moving = true, facesRight = true };
                view.Apply(frame); view.Animate(1);
                Sprite pose = view.Visual(1).sprite;
                view.Apply(frame);
                Check(ReferenceEquals(pose, view.Visual(1).sprite), "snapshots do not reset locally animated hit-freeze pose");
                var departed = Fixture(10.05, 0); departed.players = Array.Empty<PlayerFrame>(); departed.lines = Array.Empty<LineFrame>();
                view.Apply(departed);
                Check(view.Visual(1) != null && view.Visual(1).enabled, "animation departure waits for render interpolation clock");
                typeof(NetworkGameView).GetField("clockOffset", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(view, 11 - Time.unscaledTimeAsDouble);
                view.Animate(1);
                Check(view.Visual(1) == null, "finished animation retires when render clock reaches departure");
                var shadow = PersistentWorld.World.ActorShadow.Attach(root.transform, .6f, .2f, false);
                shadow.Lift = 2.5f; shadow.CapturePose();
                Check((shadow.transform.position - root.transform.position - shadow.Offset).sqrMagnitude < .000001f, "shadow follow offset includes airborne lift");
                Object.DestroyImmediate(shadow.gameObject);
            }
            finally { Object.DestroyImmediate(root); Object.DestroyImmediate(texture); Object.DestroyImmediate(assets); }
        }
        public static void Run()
        {
            checks = 0; NetworkFrameCodegen.Validate(); Codec(); Registry(); PrivateState(); Presentation(); PartyValidation.Run(); CaveBossIntegrationValidation.Run();
            Debug.Log("PWA_NETWORK_REWORK_VALIDATION_OK checks=" + checks);
        }
    }
}
