using System;
using System.Reflection;
using PersistentWorld.Networking;
using PersistentWorld.Player;
using PersistentWorld.World;
using UnityEngine;

namespace PersistentWorld.Editor
{
    public static class SteamCharacterArtValidation
    {
        private static int checks;
        private static void Check(bool value, string label)
        { if (!value) throw new InvalidOperationException("STEAM_ART_FAILED " + label); checks++; }
        public static void BuildReview() { Run(); QuestValidation.BuildReview(); }
        public static void Run()
        {
            checks = 0;
            foreach (CharacterClass type in Enum.GetValues(typeof(CharacterClass)))
            {
                foreach (string suffix in new[] { "Front", "Back", "Side", "Dodge" })
                {
                    Sprite[] frames = SteamCharacterArt.Frames(type + suffix);
                    int expected = suffix == "Dodge" ? 12 : type == CharacterClass.Archer ? 10 : 9;
                    Check(frames != null && frames.Length == expected, type + suffix + " full authored sequence");
                    foreach (Sprite frame in frames)
                    {
                        Check(frame.texture.name == type + suffix && frame.rect.width > 0 && frame.rect.height > 0, "nonempty source frame");
                        Check(Mathf.Abs(frame.bounds.min.y) < .001f && frame.pixelsPerUnit == frames[0].pixelsPerUnit, "ground pivot and constant clip scale");
                    }
                }
                foreach (int direction in new[] { 0, 1, 2, 3 })
                {
                    string sheet = type + (direction == 0 ? "Front" : direction == 2 ? "Back" : "Side");
                    Check(FourDirectionCharacterArt.Frame(type, CharacterMotion.Walk, direction, .2f).texture.name == sheet, "WASD sheet mapping");
                    Check(SteamCharacterArt.Flip(type, CharacterMotion.Walk, direction) == (direction == 1), "left-only mirror");
                    string standing = type + (direction == 0 ? "IdleFront" : direction == 2 ? "IdleBack" : "IdleSide");
                    Check(FourDirectionCharacterArt.Frame(type, CharacterMotion.BasicAttack, direction, .1f).texture.name == standing, "standing attacks use authored idle pose");
                    foreach (CharacterMotion action in new[] { CharacterMotion.Idle, CharacterMotion.SkillOne, CharacterMotion.SkillTwo, CharacterMotion.SkillThree, CharacterMotion.Special })
                        Check(FourDirectionCharacterArt.Frame(type, action, direction, .1f).texture.name == standing, "idle and standing skills preserve authored facing");
                    Check(FourDirectionCharacterArt.Frame(type, CharacterMotion.Dodge, direction, 10).name.EndsWith("_11"), "dodge reaches final frame without wrapping");
                }
                Type poseType = typeof(NetworkGameWorld).Assembly.GetType("PersistentWorld.Networking.NetworkCharacterPose");
                var pose = Activator.CreateInstance(poseType, true);
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var observe = poseType.GetMethod("Observe", flags);
                var sample = poseType.GetMethod("Sprite", flags);
                PlayerFrame before = new PlayerFrame { character = (int)type, hp = 100, position = Vector2.zero };
                PlayerFrame after = new PlayerFrame { character = (int)type, hp = 100, position = Vector2.left * .1f };
                observe.Invoke(pose, new object[] { before, Vector2.left, 0, 1f });
                observe.Invoke(pose, new object[] { after, Vector2.left, 0, 1.1f });
                var online = (Sprite)sample.Invoke(pose, new object[] { 1.1f, null, null });
                Check(online.texture.name == type + "Side" && (bool)poseType.GetProperty("FlipX", flags).GetValue(pose), "online left walk uses same art and mirror");
                PlayerFrame attacking = new PlayerFrame { character = (int)type, hp = 100, position = Vector2.right, attacks = 1 };
                observe.Invoke(pose, new object[] { attacking, Vector2.up, 0, 2f });
                foreach (float now in new[] { 2.01f, 2.09f })
                {
                    var runningAttack = (Sprite)sample.Invoke(pose, new object[] { now, null, null });
                    Check(runningAttack == SteamCharacterArt.Frame(type, CharacterMotion.Walk, 3, now),
                        "moving basic attack keeps advancing run frames and movement facing");
                }
                var predicted = (Sprite)sample.Invoke(pose, new object[] { 2.09f, (Vector2?)Vector2.left, null });
                Check(predicted.texture.name == type + "Side" && (bool)poseType.GetProperty("FlipX", flags).GetValue(pose),
                    "local predicted movement keeps run direction during attack");
                var stoppedAttack = (Sprite)sample.Invoke(pose, new object[] { 2.09f, (Vector2?)Vector2.zero, null });
                Check(stoppedAttack == SteamCharacterArt.Frame(type, CharacterMotion.BasicAttack, 2, .09f),
                    "stationary attack retains attack facing and pose");
                Check(Mathf.Abs(SteamCharacterArt.Frames(type + "Front")[0].bounds.size.y - 1.08f) < .001f,
                    "player height reduced ten percent");
                foreach (string suffix in new[] { "IdleFront", "IdleBack", "IdleSide" })
                {
                    Sprite[] idle = SteamCharacterArt.Frames(type + suffix);
                    Check(idle.Length == 1 && Mathf.Abs(idle[0].bounds.size.y - SteamCharacterArt.PlayerHeight) < .001f &&
                        Mathf.Abs(idle[0].bounds.min.y) < .001f, "single idle pose retains size and ground anchor");
                }
                var stoppedPose = Activator.CreateInstance(poseType, true);
                observe.Invoke(stoppedPose, new object[] { before, Vector2.left, 0, 3f });
                observe.Invoke(stoppedPose, new object[] { after, Vector2.left, 0, 3.1f });
                sample.Invoke(stoppedPose, new object[] { 3.1f, null, null });
                var still = new PlayerFrame { character = (int)type, hp = 100, position = after.position };
                observe.Invoke(stoppedPose, new object[] { still, Vector2.left, 0, 3.2f });
                var idleAfterWalk = (Sprite)sample.Invoke(stoppedPose, new object[] { 3.2f, null, null });
                Check(idleAfterWalk.texture.name == type + "IdleSide" && (bool)poseType.GetProperty("FlipX", flags).GetValue(stoppedPose),
                    "online stopping replaces walk frame with mirrored idle pose");
            }
            Sprite[] guide = SteamCharacterArt.Frames("GuideIdle");
            Check(guide != null && guide.Length == 28, "guide entire 28-frame sequence");
            var npc = new GameObject("Guide art validation");
            try
            {
                npc.AddComponent<SpriteRenderer>(); npc.AddComponent<NpcDialogue>();
                var loop = npc.AddComponent<LoopingSprite>();
                typeof(LoopingSprite).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(loop, null);
                Check(npc.GetComponent<SpriteRenderer>().sprite.texture.name == "GuideIdle", "existing guide NPC selects new art");
                Check(npc.GetComponent<NpcDialogue>().Prompt.Contains("Village Guide"), "NPC interaction remains present");
            }
            finally { UnityEngine.Object.DestroyImmediate(npc); }
            Debug.Log("PWA_STEAM_ART_VALIDATION_OK checks=" + checks);
        }
    }
}
