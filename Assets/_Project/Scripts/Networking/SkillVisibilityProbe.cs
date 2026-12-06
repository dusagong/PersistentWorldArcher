using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using PersistentWorld.Combat;
using PersistentWorld.Player;
using UnityEngine;

namespace PersistentWorld.Networking
{
    // Local validation startup flag only. Never enabled by a client RPC.
    public sealed class SkillVisibilityProbe : MonoBehaviour
    {
        private NetworkGameWorld world;
        private ArcherController actor;
        private ulong id;
        private bool started;
        private int checks, failures;
        private float deadline;
        private NetworkGameView view;
        private WorldFrameEncoder encoder;
        private readonly WorldFrameDecoder decoder = new();
        private Rect lastRect;
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private void Start() { world = GetComponent<NetworkGameWorld>(); deadline = Time.realtimeSinceStartup + 80; }
        private void Update()
        {
            if (Time.realtimeSinceStartup > deadline) { Debug.LogError("PWA_SKILL_VISIBILITY_TIMEOUT"); Application.Quit(1); }
            if (started || world.Actors.Count == 0) return;
            started = true; id = world.Actors.Keys.First(); actor = world.Actors[id]; StartCoroutine(Run());
        }
        private void Check(bool value, string label)
        {
            checks++;
            if (!value) { failures++; Debug.LogError("PWA_SKILL_VISIBILITY_FAILED " + label); }
            else Debug.Log("PWA_SKILL_CHECK " + label);
        }
        private void Reset(CharacterClass type)
        {
            actor.SetMenuOpen(false); actor.ResetPractice(); actor.Mana.RestoreAtTown();
            world.Teleport(id, GameArea.Town, new Vector2(-50, -50));
            world.ChangeOnlineClass(id, actor, type); actor.SetAim(Vector2.right);
            foreach (var p in FindObjectsByType<Projectile>(FindObjectsSortMode.None)) Destroy(p.gameObject);
            foreach (var e in FindObjectsByType<ClassSheetEffect>(FindObjectsSortMode.None)) Destroy(e.gameObject);
            foreach (var e in FindObjectsByType<HealingZone>(FindObjectsSortMode.None)) Destroy(e.gameObject);
        }
        private void Visible(string textureName, string label)
        {
            var source = (GameFrame)typeof(NetworkGameWorld).GetMethod("Capture", Hidden).Invoke(world,
                new object[] { GameArea.Town, NetworkVisualRegistry.Sprites(), NetworkVisualRegistry.Lines() });
            var frame = decoder.Decode(encoder.Encode(source));
            var matches = frame.sprites.Where(s => world.assets.TryGet(s.texture, out var t) && t.name == textureName).ToArray();
            Check(matches.Length > 0, label + " captured " + textureName);
            if (matches.Length > 0 && matches[0].animation != null)
                Debug.Log("PWA_SKILL_TIMING " + label + " scaled=" + Time.timeAsDouble + " snapshot=" + frame.time + " clip=" + matches[0].animation.start);
            view.Apply(frame); view.Animate(1);
            Check(matches.Any(s => view.Visual(s.id) is SpriteRenderer r && r.enabled && r.sprite != null &&
                r.sprite.texture.name == textureName && r.color.a > .05f && r.bounds.size.sqrMagnitude > .001f), label + " client visible");
            if (matches.Length > 0 && view.Visual(matches[0].id)?.sprite != null) lastRect = view.Visual(matches[0].id).sprite.rect;
        }
        private IEnumerator Run()
        {
            yield return new WaitForSeconds(.2f);
            view = new NetworkGameView(world.assets, new GameObject("Skill Render Validation").transform);
            encoder = new WorldFrameEncoder(GameArea.Town);
            foreach (CharacterClass type in Enum.GetValues(typeof(CharacterClass)))
            {
                Reset(type); yield return new WaitForSeconds(.1f);
                Check(actor.TryBasicAttack(), type + " basic accepted");
                yield return new WaitForSeconds(type == CharacterClass.Archer ? .23f : .05f);
                Visible(type == CharacterClass.Archer ? "BasicAttackArrow" : type == CharacterClass.Healer ? "HealerBolt" : "06_warrior", type + " basic");
                foreach (SkillId skill in SkillCatalog.ForClass(type))
                {
                    Reset(type); actor.Loadout.Equip(0, SkillId.None); actor.Loadout.Equip(1, SkillId.None);
                    Check(actor.Loadout.Equip(0, skill), skill + " equipped");
                    yield return new WaitForSeconds(.1f);
                    Check(actor.Skills.BeginSkill(0, (Vector2)actor.transform.position + Vector2.right * 2), skill + " accepted");
                    yield return new WaitForSeconds(.1f);
                    if (skill == SkillId.ArrowRain || skill == SkillId.Snipe || skill == SkillId.Excalibur)
                    { Check(actor.Skills.ReleaseSkill(0), skill + " release"); yield return new WaitForSeconds(.05f); }
                    if (skill == SkillId.Whirlwind) yield return new WaitForSeconds(.48f);
                    string texture = skill switch
                    {
                        SkillId.Repulse => "SkillOneVolley", SkillId.ArrowRain => "SkillTwoArrowRain", SkillId.Snipe => "SkillThreeCast",
                        SkillId.Whirlwind => "WarriorWhirlwind", SkillId.ComboSlash => "WarriorCombo", SkillId.Excalibur => "WarriorRelease",
                        SkillId.HealingZone => "HealerHealingZone", SkillId.Cleanse => "HealerCleanse", _ => "HealerJudgment"
                    };
                    Visible(texture, skill.ToString());
                    Rect firstRect = lastRect;
                    yield return new WaitForSeconds(.12f);
                    Visible(texture, skill + " replay");
                    Check(lastRect != firstRect, skill + " animation frames advance");
                    if (skill == SkillId.Snipe)
                    { yield return new WaitForSeconds(.58f); Visible("SkillThreeFlight", "Snipe flight"); }
                    if (skill == SkillId.ComboSlash || skill == SkillId.Cleanse || skill == SkillId.Whirlwind || skill == SkillId.Excalibur)
                    {
                        Check(actor.TryBackstep(), skill + " dodge during effect");
                        yield return new WaitForSeconds(.06f); Visible(texture, skill + " after dodge");
                    }
                    if (skill == SkillId.Judgment) actor.Skills.ReleaseSkill(0);
                }
                Reset(type); yield return new WaitForSeconds(.1f);
                GameObject ally = null;
                if (type == CharacterClass.Healer)
                {
                    ally = new GameObject("Revive validation ally"); ally.transform.position = actor.transform.position + Vector3.right;
                    var h = ally.AddComponent<Health>(); h.Configure(Faction.Player, 100, false); h.TryDamage(1000, Faction.Enemy);
                }
                Check(actor.Skills.TrySpecial(), type + " special accepted");
                if (type == CharacterClass.Healer) Check(Mathf.Abs(actor.Skills.SpecialRemaining - 45) < .1f, "revive cooldown is 45 seconds");
                yield return new WaitForSeconds(.08f);
                Visible(type == CharacterClass.Archer ? "ArcherSpecial" : type == CharacterClass.Warrior ? "WarriorParry" : "HealerRevive", type + " special");
                if (ally != null) Destroy(ally);
            }
            // Same conversation payload used by the real quest UI; screenshots come from the normal client.
            Reset(CharacterClass.Archer); yield return new WaitForSeconds(.2f);
            world.Teleport(id, GameArea.Town, world.BlacksmithPosition + Vector2.left);
            world.Input(id, Vector2.zero, Vector2.right, actor.transform.position, 512);
            yield return new WaitForSeconds(2);
            var quest = (QuestFrame)typeof(NetworkGameWorld).GetMethod("CaptureQuest", Hidden).Invoke(world, new object[] { id });
            Check(quest.node == "NPC_ROOT", "first F opens NPC conversation");
            world.QuestAction(id, 0, quest.sequence);
            yield return new WaitForSeconds(2);
            Check(!string.IsNullOrWhiteSpace(TutorialQuestCatalog.Get("Q01_001")?.text), "quest dialogue catalog contains text");
            Debug.Log("PWA_SKILL_VISIBILITY_RESULT checks=" + checks + " failures=" + failures);
            Application.Quit(failures == 0 ? 0 : 1);
        }
    }
}
