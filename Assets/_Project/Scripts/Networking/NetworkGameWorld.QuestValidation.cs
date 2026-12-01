using System.Collections;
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
        // Runs only in an explicitly launched local QA server. No network QA endpoint is exposed.
        private IEnumerator ValidateQuestRuntime()
        {
            while (Actors.Count == 0) yield return null;
            ulong id = Actors.Keys.First(); var actor = Actors[id];
            bool Check(bool value, string label)
            {
                if (!value) { Debug.LogError("PWA_QUEST_RUNTIME_FAILED " + label); Application.Quit(1); }
                else Debug.Log("PWA_QUEST_RUNTIME_CHECK_OK " + label);
                return value;
            }
            void Send(int action = 0) => QuestAction(id, action, Conversation(id).sequence);
            void NextUntilClosed()
            {
                for (int i = 0; i < 16 && !string.IsNullOrEmpty(Conversation(id).node); i++) Send();
            }
            void Npc()
            { Teleport(id, GameArea.Town, BlacksmithPosition - Origin(GameArea.Town) + Vector2.left); Interact(id); }
            var starting = characters[id].For(actor.Loadout.Class).Inventory;
            if (!Check(starting.GetCount(MonsterDropTable.HealthPotion) == 10 && starting.GetCount(MonsterDropTable.ManaPotion) == 10 &&
                characters[id].PotionSlots[0] == MonsterDropTable.HealthPotion && characters[id].PotionSlots[1] == MonsterDropTable.ManaPotion, "ten starter potions in each slot")) yield break;
            Teleport(id, GameArea.Town, BlacksmithPosition - Origin(GameArea.Town) + Vector2.left);
            yield return new WaitForSeconds(1);
            Npc(); yield return new WaitForSeconds(2);
            Send(); yield return new WaitForSeconds(2); NextUntilClosed();
            if (!Check(Quest(id).accepted && Quest(id).step == 0, "accept movement quest")) yield break;
            if (!Check(!Physics2D.OverlapCircleAll(QuestMoveTarget, .65f).Any(c => !c.isTrigger && c.GetComponentInParent<WorldObstacle>() != null), "movement point clear of map obstacles")) yield break;
            actor.transform.position = QuestMoveTarget; actor.GetComponent<Rigidbody2D>().position = QuestMoveTarget; Physics2D.SyncTransforms();
            yield return new WaitForSeconds(.5f); NextUntilClosed();
            if (!Check(Quest(id).step == 1, "reach real world point")) yield break;
            var dummy = questDummies[id];
            if (!Check(!Physics2D.OverlapCircleAll(dummy.transform.position, .65f).Any(c => !c.isTrigger && c.GetComponentInParent<WorldObstacle>() != null), "dummy clear of map obstacles")) yield break;
            actor.transform.position = dummy.transform.position + Vector3.left * 1.1f;
            actor.GetComponent<Rigidbody2D>().position = actor.transform.position; Physics2D.SyncTransforms();
            actor.SetExternalMovement(Vector2.zero, Vector2.right);
            if (!Check(actor.TryBasicAttack(), "basic attack starts")) yield break;
            yield return new WaitForSeconds(1);
            if (!Check(Quest(id).step == 2, "real arrow hit own dummy")) yield break;
            NextUntilClosed(); Input(id, Vector2.zero, Vector2.right, actor.transform.position, 4);
            if (!Check(Quest(id).step == 3 && actor.IsDashing, "successful dash not cancelled")) yield break;
            yield return new WaitForSeconds(.7f); Npc(); NextUntilClosed();
            if (!Check(Quest(id).quest == 1, "first report")) yield break;
            Npc(); NextUntilClosed(); Send(4);
            Command(id, PartyCommand.Equip, 0, 0, (int)SkillId.Snipe);
            if (!Check(Quest(id).step == 2, "actual equipped replacement")) yield break;
            NextUntilClosed(); Input(id, Vector2.zero, Vector2.right, (Vector2)actor.transform.position + Vector2.right * 4, 8);
            yield return new WaitForSeconds(.2f); Input(id, Vector2.zero, Vector2.right, actor.transform.position, 64);
            if (!Check(Quest(id).step == 3, "actual charged skill release")) yield break;
            yield return new WaitForSeconds(.5f); Npc(); NextUntilClosed();
            if (!Check(Quest(id).quest == 2, "second report")) yield break;
            Npc(); NextUntilClosed();
            var inventory = characters[id].For(actor.Loadout.Class).Inventory;
            inventory.AddItem(ItemCatalog.MaterialOne, 5);
            if (!Check(!Quest(id).Ready(QuestMaterials(id)), "existing material still requires kill")) yield break;
            Teleport(id, GameArea.Field, mapSpawns[(int)GameArea.Field]);
            var enemy = FindObjectsByType<ServerWorldEntity>(FindObjectsSortMode.None).First(e => e.area == GameArea.Field && e.GetComponent<RangedEnemyController>() == null && e.GetComponent<Health>() != null && e.GetComponent<Health>().Faction == Faction.Enemy && MonsterIdentity.Resolve(e.gameObject) != MonsterKind.Rare);
            enemy.GetComponent<Health>().TryDamage(100000, Faction.Player, actor.gameObject);
            if (!Check(Quest(id).kills == 1, "real normal monster kill")) yield break;
            Npc(); NextUntilClosed();
            if (!Check(Quest(id).quest == 3 && QuestMaterials(id) >= 5, "third report preserves materials")) yield break;
            Npc(); NextUntilClosed(); yield return new WaitForSeconds(2);
            int before = inventory.GetCount(QuestEquipment), materials = QuestMaterials(id);
            Send(6);
            if (!Check(!Quest(id).crafted && inventory.GetCount(QuestEquipment) == before, "removed tutorial craft endpoint cannot grant gear")) yield break;
            ItemAction(id, ItemCommand.Craft, QuestEquipment, 0); ItemAction(id, ItemCommand.Craft, QuestEquipment, 0);
            if (!Check(Quest(id).crafted && inventory.GetCount(QuestEquipment) == before + 1 && QuestMaterials(id) == materials - 5, "craft once and consume exactly five")) yield break;
            yield return new WaitForSeconds(2); Send(7); yield return new WaitForSeconds(2); NextUntilClosed();
            if (!Check(Quest(id).quest == 4 && !actor.MenuOpen, "all four quests finish and unlock controls")) yield break;
            SaveCharacter(characters[id]);
            if (!characters[id].Demo)
            {
                var saved = JsonUtility.FromJson<CharacterSave>(System.IO.File.ReadAllText(characters[id].Path));
                if (!Check(saved.quests.quest == 4 && saved.inventories[(int)actor.Loadout.Class] != null, "full player record persists quests and inventory")) yield break;
            }
            var restored = JsonUtility.FromJson<TutorialQuestState>(JsonUtility.ToJson(Quest(id)));
            if (!Check(restored.quest == 4 && !restored.accepted, "save round trip")) yield break;
            foreach (var route in new[] { (GameArea.Town, GameArea.Field), (GameArea.Field, GameArea.Town), (GameArea.Field, GameArea.Field2), (GameArea.Field2, GameArea.Field) })
            {
                var gate = maps[(int)route.Item1].GetComponentsInChildren<ScenePortal>(true).First(p => p.Destination == route.Item2.ToString());
                Teleport(id, route.Item1, (Vector2)gate.transform.position - Origin(route.Item1));
                Vector2 expected = GateArrival(route.Item1, route.Item2); UsePortal(id, gate);
                if (!Check(Parties.Members[id].Area == route.Item2 && Vector2.Distance(actor.transform.position, expected) < .1f, "paired gate arrival " + route)) yield break;
            }
            Parties.Create(id, out _);
            foreach (var room in GameAreas.BossRooms)
            {
                GameArea field = room == GameArea.WolfArena ? GameArea.Field2 : GameArea.Field;
                var entrance = maps[(int)field].GetComponentsInChildren<ScenePortal>(true).First(p => p.Destination == room.ToString());
                Teleport(id, field, (Vector2)entrance.transform.position - Origin(field)); UsePortal(id, entrance);
                (room == GameArea.WolfArena ? wolf : boss).SetSimulation(false);
                yield return new WaitForSeconds(Mathf.Max(0, actor.Health.InvulnerableUntil - Time.time) + .05f);
                actor.Health.Invulnerable = false; actor.Health.TryDamage(100000, Faction.Enemy);
                yield return new WaitForSeconds(.5f);
                if (!Check(Parties.Members[id].Area == room && DefeatRemaining(room) > 4, "wipe countdown starts " + room)) yield break;
                yield return new WaitForSeconds(3.7f);
                if (!Check(Parties.Members[id].Area == room && actor.Health.IsDead, "wipe does not return early " + room)) yield break;
                yield return new WaitForSeconds(1.2f);
                if (!Check(Parties.Members[id].Area == GameArea.Town && !actor.Health.IsDead, "wipe returns after five seconds " + room)) yield break;
                Teleport(id, field, (Vector2)entrance.transform.position - Origin(field)); UsePortal(id, entrance);
                var enemyBoss = room == GameArea.WolfArena ? wolf : boss; enemyBoss.SetSimulation(false);
                var health = enemyBoss.GetComponent<Health>(); health.Invulnerable = false;
                health.TryDamage(1000000, Faction.Player, actor.gameObject);
                if (!Check(victoryPortals.TryGetValue(room, out var victory) && victory != null && Vector2.Distance(victory.transform.position, Origin(room)) < 2, "central victory portal " + room)) yield break;
                yield return new WaitForSeconds(1.3f);
                var visuals = victory.GetComponentsInChildren<SpriteRenderer>();
                var snapshot = Capture(room, FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None), FindObjectsByType<LineRenderer>(FindObjectsSortMode.None));
                if (!Check(visuals.Any(r => snapshot.sprites.Any(s => s.id == r.GetInstanceID())), "victory portal sent in visual snapshots " + room)) yield break;
                Vector2 fountain = FountainArrival();
                Teleport(id, room, (Vector2)victory.transform.position - Origin(room)); UsePortal(id, victory);
                if (!Check(Parties.Members[id].Area == GameArea.Town && Vector2.Distance(actor.transform.position, fountain) < 1, "victory returns to fountain " + room)) yield break;
                Teleport(id, field, (Vector2)entrance.transform.position - Origin(field)); UsePortal(id, entrance);
                var fresh = room == GameArea.WolfArena ? wolf : boss;
                if (!Check(!fresh.GetComponent<Health>().IsDead && !victoryPortals.ContainsKey(room), "immediate re-entry resets boss and exit " + room)) yield break;
                ReturnToTown(id);
                yield return new WaitForSeconds(.2f);
            }
            Debug.Log("PWA_QUEST_RUNTIME_OK");
            yield return new WaitForSeconds(2); Application.Quit(0);
        }
    }
}
