using System;
using System.Collections.Generic;
using System.Linq;
using PersistentWorld.Combat;
using PersistentWorld.Items;
using PersistentWorld.Player;
using PersistentWorld.World;
using UnityEngine;

namespace PersistentWorld.Networking
{
    public sealed partial class NetworkGameWorld
    {
        private sealed class QuestConversation
        {
            public string node = "", notice = "";
            public int sequence;
            public bool craft;
        }
        private readonly Dictionary<ulong, QuestConversation> questConversations = new Dictionary<ulong, QuestConversation>();
        private readonly Dictionary<ulong, GameObject> questDummies = new Dictionary<ulong, GameObject>();
        private readonly Dictionary<ulong, int> questStations = new Dictionary<ulong, int>();
        private bool questHooks;
        public Sprite QuestNpcPortrait => onlineBlacksmith != null ? onlineBlacksmith.GetComponentInChildren<SpriteRenderer>()?.sprite : null;
        private QuestConversation Conversation(ulong id)
        {
            if (!questConversations.TryGetValue(id, out var result)) questConversations[id] = result = new QuestConversation();
            return result;
        }
        private TutorialQuestState Quest(ulong id) => characters[id].Quests ??= new TutorialQuestState();
        private int QuestMaterials(ulong id) => characters[id].For(Actors[id].Loadout.Class).Inventory.GetCount(ItemCatalog.MaterialOne);
        private static string QuestEquipment => ItemCatalog.All.First(i => i.Slot == EquipmentSlot.Hands).Id;
        private Vector2? questMovePoint;
        private Vector2 QuestMoveTarget => questMovePoint ??= ClearQuestPoint(BlacksmithPosition + new Vector2(-2, -1.4f));
        private Vector2 QuestDummyTarget => BlacksmithPosition + new Vector2(0, -2.4f);
        private Vector2 ClearQuestPoint(Vector2 preferred)
        {
            for (int ring = 0; ring <= 4; ring++)
                for (int y = -ring; y <= ring; y++)
                    for (int x = -ring; x <= ring; x++)
                    {
                        if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)) != ring) continue;
                        Vector2 point = preferred + new Vector2(x, y) * 1.4f;
                        if (Physics2D.OverlapCircleAll(point, .7f).Any(c => !c.isTrigger &&
                            (c.GetComponentInParent<WorldObstacle>() != null || c.GetComponentInParent<Health>() != null))) continue;
                        return point;
                    }
            return preferred;
        }
        private bool AtQuestNpc(ulong id) => Parties.Members[id].Area == GameArea.Town && Vector2.Distance(Actors[id].transform.position, BlacksmithPosition) <= 1.8f;
        private void StartQuests()
        {
            if (questHooks) return;
            questHooks = true;
            PlayerSkills.BasicAttackHit += QuestBasicHit;
            PlayerSkills.SkillCastSucceeded += QuestCast;
            Health.DamageDealt += QuestDamage;
            if (Application.isBatchMode && NetworkSandbox.HasArgument("-pwa-quest-validation")) StartCoroutine(ValidateQuestRuntime());
        }
        private void StopQuests()
        {
            PlayerSkills.BasicAttackHit -= QuestBasicHit;
            PlayerSkills.SkillCastSucceeded -= QuestCast;
            Health.DamageDealt -= QuestDamage;
            questHooks = false;
        }
        private bool QuestOwner(GameObject source, out ulong id)
        {
            id = 0;
            var context = source != null ? source.GetComponentInParent<NetworkActorContext>() : null;
            if (context == null || !Actors.ContainsKey(context.ClientId)) return false;
            id = context.ClientId; return true;
        }
        private void QuestBasicHit(GameObject source, Health target)
        {
            if (!manager.IsServer || !QuestOwner(source, out ulong id) || !questDummies.TryGetValue(id, out var dummy) || dummy == null || target.gameObject != dummy) return;
            if (Quest(id).HitBasic()) { characters[id].Dirty = true; QuestShow(id, "Q01_008"); }
        }
        private void QuestCast(GameObject source, SkillId skill)
        {
            if (!manager.IsServer || !QuestOwner(source, out ulong id)) return;
            if (Quest(id).Cast((int)skill)) { characters[id].Dirty = true; Message(id, TutorialQuestCatalog.Get("Q02_008").text.Replace("{NPC명}", "대장장이")); }
        }
        private void QuestDamage(Health target, int amount, GameObject source)
        {
            if (!manager.IsServer || !target.IsDead || !QuestOwner(source, out ulong id) || Parties.Members[id].Area != GameArea.Field ||
                target.Faction != Faction.Enemy || target.GetComponent<TrainingDummy>() != null || target.GetComponent<BossController>() != null ||
                target.GetComponent<WolfBossController>() != null || MonsterIdentity.Resolve(target.gameObject) == MonsterKind.Rare ||
                target.GetComponent<RangedEnemyController>() != null) return;
            if (Quest(id).Kill()) characters[id].Dirty = true;
        }
        private void QuestTick()
        {
            foreach (ulong id in Actors.Keys)
            {
                var q = Quest(id);
                if (Actors[id].Health.IsDead) { QuestClose(id); continue; }
                if (q.accepted && q.quest == 0)
                {
                    CreateQuestDummy(id);
                    if (q.step == 0 && Parties.Members[id].Area == GameArea.Town && Vector2.Distance(Actors[id].transform.position, QuestMoveTarget) < .65f && q.ReachMove())
                    { characters[id].Dirty = true; QuestShow(id, "Q01_006"); }
                }
            }
        }
        private void CreateQuestDummy(ulong id)
        {
            if (questDummies.TryGetValue(id, out var existing) && existing != null) return;
            var template = maps[(int)GameArea.Tutorial].GetComponentInChildren<TrainingDummy>(true);
            if (template == null) return;
            var root = new GameObject("Quest Practice Target " + id);
            int station = 0; while (questStations.ContainsValue(station)) station++;
            questStations[id] = station;
            root.transform.SetParent(maps[(int)GameArea.Town], true); root.transform.position = ClearQuestPoint(QuestDummyTarget + Vector2.right * ((station - 1.5f) * 1.5f));
            var sprite = root.AddComponent<SpriteRenderer>(); sprite.sprite = template.GetComponent<SpriteRenderer>().sprite; sprite.sortingOrder = 1000 - Mathf.RoundToInt(root.transform.position.y * 100);
            float width = sprite.sprite != null ? sprite.sprite.bounds.size.x : 1;
            root.transform.localScale = Vector3.one * (1.1f / Mathf.Max(.01f, width));
            root.AddComponent<CircleCollider2D>().radius = .4f / root.transform.localScale.x;
            var health = root.AddComponent<Health>(); health.Configure(Faction.Enemy, 10000, false);
            health.Died += _ => health.Configure(Faction.Enemy, 10000, false);
            root.AddComponent<CombatStatus>(); root.AddComponent<TrainingDummy>();
            questDummies[id] = root;
        }
        private void ClearQuestClient(ulong id)
        {
            questConversations.Remove(id);
            questStations.Remove(id);
            if (questDummies.Remove(id, out var dummy) && dummy != null) Destroy(dummy);
        }
        private void QuestClose(ulong id)
        {
            if (questConversations.TryGetValue(id, out var c) && (!string.IsNullOrEmpty(c.node) || c.craft)) { c.node = ""; c.craft = false; c.sequence++; }
            if (Actors.TryGetValue(id, out var actor)) actor.SetMenuOpen(false);
        }
        private void QuestShow(ulong id, string node)
        {
            var c = Conversation(id); c.node = node; c.sequence++;
            Actors[id].SetMenuOpen(true);
            if (node == "Q01_004" || node == "Q02_003" || node == "Q03_004" || node == "Q04_003")
            {
                var q = Quest(id); q.Accept(Actors[id].Loadout.Slots.Select(s => (int)s).ToArray());
                if (q.quest == 0) CreateQuestDummy(id);
                if (q.quest == 1) { Actors[id].ResetPractice(); Actors[id].Mana.Restore(100); }
                characters[id].Dirty = true;
            }
        }
        // All choices use the last server-issued sequence; clients cannot submit arbitrary node IDs or quest completion.
        internal void QuestAction(ulong id, int action, int sequence)
        {
            if (!manager.IsServer || !Actors.TryGetValue(id, out var actor) || actor.Health.IsDead) return;
            var q = Quest(id); var c = Conversation(id);
            if (action == 4) { if (q.OpenSkills()) characters[id].Dirty = true; return; }
            if (sequence != c.sequence) return;
            if (action == 9) { QuestClose(id); return; }
            if (c.node == "NPC_ROOT")
            {
                if (!AtQuestNpc(id)) { QuestClose(id); return; }
                if (action == 1)
                {
                    QuestClose(id); smithRequests.TryGetValue(id, out int request); smithRequests[id] = request + 1; return;
                }
                if (action != 0) return;
                string[] starts = { "Q01_001", "Q02_001", "Q03_001", "Q04_001" };
                string node = q.quest >= 4 ? "Q04_012" : !q.accepted ? starts[q.quest] : q.quest == 0 ? (q.Ready(QuestMaterials(id)) ? "Q01_013" : "Q01_011") :
                    q.quest == 1 ? (q.Ready(QuestMaterials(id)) ? "Q02_012" : "Q02_009") :
                    q.quest == 2 ? (q.Ready(QuestMaterials(id)) ? "Q03_012" : QuestMaterials(id) < 5 ? "Q03_009" : "Q03_010") : q.crafted ? "Q04_010" : "Q04_009";
                QuestShow(id, node); return;
            }
            if (action == 6 && c.craft && AtQuestNpc(id) && q.quest == 3 && q.accepted && !q.crafted)
            {
                var inventory = characters[id].For(actor.Loadout.Class).Inventory;
                if (inventory.TryExchange(new[] { new ItemAmount(ItemCatalog.MaterialOne, 5) }, new[] { new ItemAmount(QuestEquipment, 1) }, out string reason))
                { q.crafted = true; characters[id].Dirty = true; c.notice = "Q04_006"; }
                else c.notice = reason;
                return;
            }
            if (action == 7 && c.craft)
            {
                c.craft = false;
                if (q.crafted) QuestShow(id, "Q04_010"); else QuestClose(id);
                return;
            }
            var current = TutorialQuestCatalog.Get(c.node);
            if (current == null) return;
            string next;
            if (current.choices != null && current.choices.Length > 0)
            { if ((uint)action >= current.choices.Length) return; next = current.choices[action].next; }
            else { if (action != 0) return; next = current.next; }
            if (c.node == "Q01_005" || c.node == "Q01_007" || c.node == "Q01_009" || c.node == "Q02_004" || c.node == "Q02_005" || c.node == "Q02_007") next = "END";
            if (c.node == "Q04_005" || c.node == "Q04_009") { c.node = ""; c.craft = true; c.notice = ""; c.sequence++; return; }
            if (c.node == "Q01_014" || c.node == "Q02_013" || c.node == "Q03_013" || c.node == "Q04_012")
            {
                if (q.quest < 4 && q.Finish(QuestMaterials(id))) { characters[id].Dirty = true; ClearQuestClient(id); }
            }
            if (next == "END" || next.Contains("/")) QuestClose(id); else QuestShow(id, next);
        }
        private void QuestLoadoutChanged(ulong id, ArcherController actor)
        {
            var q = Quest(id);
            if (characters[id].Skills != null && characters[id].Skills.selected != actor.Loadout.Class)
            { q.ChangeClass(actor.Loadout.Slots.Select(s => (int)s).ToArray()); return; }
            if (!q.accepted || q.quest != 1 || q.step != 1) return;
            for (int slot = 0; slot < 2; slot++)
                if (q.Replace(slot, (int)actor.Loadout.Slots[slot])) { characters[id].Dirty = true; QuestShow(id, "Q02_006"); break; }
        }
        private QuestFrame CaptureQuest(ulong id)
        {
            var q = Quest(id); var c = Conversation(id);
            ItemCatalog.TryGet(ItemCatalog.MaterialOne, out var material); ItemCatalog.TryGet(QuestEquipment, out var equipment);
            int slot = Array.IndexOf(Actors[id].Loadout.Slots, (SkillId)q.replacement);
            return new QuestFrame { quest = q.quest, step = q.step, accepted = q.accepted, kills = q.kills, materials = QuestMaterials(id), crafted = q.crafted,
                node = c.node, sequence = c.sequence, craftOpen = c.craft, notice = c.notice, speaker = TutorialQuestCatalog.Get(c.node)?.speaker.Replace("{NPC명}", "대장장이") ?? "대장장이", materialName = material?.Name ?? "재료 1", equipmentName = equipment?.Name ?? "장갑",
                replacementName = SkillCatalog.Name(q.replacement == 0 ? SkillCatalog.ForClass(Actors[id].Loadout.Class).First(s => !Actors[id].Loadout.Slots.Contains(s)) : (SkillId)q.replacement), replacementSlot = slot,
                moveTarget = QuestMoveTarget, dummyTarget = questDummies.TryGetValue(id, out var dummy) && dummy != null ? (Vector2)dummy.transform.position : QuestDummyTarget };
        }
        private void QuestDashSucceeded(ulong id)
        { if (Quest(id).Dash()) { characters[id].Dirty = true; Message(id, TutorialQuestCatalog.Get("Q01_010").text); } }
    }
}
