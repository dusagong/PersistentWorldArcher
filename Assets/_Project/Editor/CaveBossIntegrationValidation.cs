using System;
using System.Linq;
using System.Reflection;
using PersistentWorld.Combat;
using PersistentWorld.Items;
using PersistentWorld.Networking;
using PersistentWorld.Player;
using PersistentWorld.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PersistentWorld.Editor
{
    // Explicitly invoked source/scene and isolated damage probes; never starts Unity Play Mode.
    public static class CaveBossIntegrationValidation
    {
        private static int checks;
        private static void Check(bool value, string label)
        {
            if (!value) throw new InvalidOperationException("CAVE_BOSS_INTEGRATION_FAILED: " + label);
            checks++; Debug.Log("CAVE_BOSS_CHECK " + label);
        }

        public static void ValidatePartyRules()
        {
            var state = new PartyState();
            for (ulong id = 1; id <= 4; id++) state.Add(id, "boss probe " + id);
            Check(state.Create(1, out _), "create party");
            for (ulong id = 2; id <= 3; id++)
                Check(state.Invite(1, id, 0, out _) && state.Respond(id, true, 1, out _), "join " + id);
            for (ulong id = 1; id <= 3; id++) state.Move(id, GameArea.Field2);
            Check(state.EnterDungeon(1, out var entered, out _) && entered.Length == 3, "first-entry three players");
            int party = state.Members[1].Party;
            state.Move(2, GameArea.CaveFloor2); state.Move(3, GameArea.CaveFloor3);
            Check(new[] { GameArea.CaveFloor1, GameArea.CaveFloor2, GameArea.CaveFloor3 }.All(a => state.RoomParty(a) == party), "canonical occupancy across all floors");
            Check(!state.CanChangeDungeonFloor(1, GameArea.CaveFloor1, out _, out _), "split-floor transfer rejected");
            state.Create(4, out _); state.Move(4, GameArea.Field2);
            Check(!state.EnterDungeon(4, out _, out _), "other party cannot enter occupied run");
            state.Move(1, GameArea.CaveFloor3); state.Move(2, GameArea.CaveFloor3);
            Check(!state.CanChangeDungeonFloor(2, GameArea.CaveFloor3, out _, out _), "leader transfer only");
            state.Members[2].Alive = false;
            Check(!state.CanChangeDungeonFloor(1, GameArea.CaveFloor3, out _, out _), "dead member blocks retreat");
            state.Members[2].Alive = true;
            state.Remove(1);
            Check(state.Leader(party) == 2 && state.RoomParty(GameArea.CaveFloor3) == party && state.Members[3].Area == GameArea.CaveFloor3, "leader disconnect preserves survivors");
            Check(state.CanChangeDungeonFloor(2, GameArea.CaveFloor3, out var moving, out _) && moving.Length == 2, "successor can retreat");
            state.Leave(2, out _);
            Check(state.RoomParty(GameArea.CaveFloor3) == party && state.Members[3].Area == GameArea.CaveFloor3, "individual leave preserves survivor");
            state.Remove(3);
            Check(new[] { GameArea.CaveFloor1, GameArea.CaveFloor2, GameArea.CaveFloor3 }.All(a => state.RoomParty(a) == 0), "last departure releases all aliases");
            Check((int)GameArea.CaveFloor3 == 8 && NetworkGameWorld.AreaAt(NetworkGameWorld.Origin(GameArea.CaveFloor3)) == GameArea.CaveFloor3, "area eight coordinate mapping");
        }

        [MenuItem("Tools/Persistent World/Dungeon/Validate Cave Boss Integration (Edit)")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || NetworkGameWorld.Instance != null)
                throw new InvalidOperationException("Run isolated probes outside Play Mode and without an active network world.");
            checks = 0;
            ValidatePartyRules();
            ValidateRewardPersistence();
            Scene preview = default;
            try
            {
                preview = EditorSceneManager.OpenPreviewScene(CaveBossFloorBuilder.ScenePath);
                var room = preview.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<CaveDungeonBossRoom>(true)).Single();
                Check(room.Ready && room.boss != null, "actual scene room ready");
                Check(MonsterIdentity.Resolve(room.boss.gameObject) == MonsterKind.Boss, "actual boss identity");
                var portals = preview.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<ScenePortal>(true)).ToArray();
                Check(portals.Length == 1 && portals[0].Destination == "CavePrevious", "actual scene single previous portal");
                Check(room.boss.GetComponent<Health>() != null && room.boss.GetComponent<ServerWorldEntity>().area == GameArea.CaveFloor3, "actual scene health and server area");
                ValidateEquipment(preview, room.boss.gameObject);
                Check(ItemCatalog.TryGet(ItemCatalog.MaterialThree, out var material) && material.IconPath == "Items/Materials/material3", "material three catalog");
                Debug.Log("CAVE_BOSS_INTEGRATION_VALIDATION_OK checks=" + checks + " (isolated Edit Mode; multiplayer flow untested)");
            }
            finally
            {
                if (preview.IsValid()) EditorSceneManager.ClosePreviewScene(preview);
            }
        }

        public static void ValidateRewardPersistence()
        {
            Type characterType = typeof(NetworkGameWorld).GetNestedType("Character", BindingFlags.NonPublic);
            Type saveType = typeof(NetworkGameWorld).GetNestedType("CharacterSave", BindingFlags.NonPublic);
            var deliver = typeof(NetworkGameWorld).GetMethod("DeliverBossMaterials", BindingFlags.Static | BindingFlags.NonPublic);
            object character = Activator.CreateInstance(characterType, true);
            var profile = (PlayerInventoryProfile)characterType.GetMethod("For").Invoke(character, new object[] { CharacterClass.Archer });
            Check(profile.Inventory.AddItem(ItemCatalog.MaterialOne, Inventory.DefaultCapacity * Inventory.DefaultStackLimit), "fill reward inventory");
            var pending = (long[])characterType.GetField("PendingBossMaterials").GetValue(character);
            pending[0] = 1;
            deliver.Invoke(null, new[] { character });
            Check(pending[0] == 1 && profile.Inventory.GetCount(ItemCatalog.MaterialThree) == 0, "full inventory retains pending reward");
            object save = Activator.CreateInstance(saveType, true);
            saveType.GetField("pendingBossMaterials").SetValue(save, pending);
            var encode = typeof(InventorySaveStore).GetMethod("Encode", BindingFlags.Static | BindingFlags.NonPublic);
            var decode = typeof(InventorySaveStore).GetMethod("Decode", BindingFlags.Static | BindingFlags.NonPublic);
            saveType.GetField("inventories").SetValue(save, new[] { (string)encode.Invoke(null, new object[] { profile }), null, null });
            object restoredSave = JsonUtility.FromJson(JsonUtility.ToJson(save), saveType);
            var restoredPending = (long[])saveType.GetField("pendingBossMaterials").GetValue(restoredSave);
            var restoredInventories = (string[])saveType.GetField("inventories").GetValue(restoredSave);
            object restored = Activator.CreateInstance(characterType, true);
            var restoredProfile = (PlayerInventoryProfile)decode.Invoke(null, new object[] { restoredInventories[0] });
            characterType.GetMethod("SetProfile").Invoke(restored, new object[] { 0, restoredProfile });
            var restoredRewards = (long[])characterType.GetField("PendingBossMaterials").GetValue(restored);
            restoredRewards[0] = restoredPending[0];
            Check(restoredRewards[0] == 1, "actual CharacterSave JSON preserves pending reward");
            Check(restoredProfile.Inventory.RemoveItem(ItemCatalog.MaterialOne, Inventory.DefaultStackLimit), "free reward slot");
            deliver.Invoke(null, new[] { restored });
            Check(restoredRewards[0] == 0 && restoredProfile.Inventory.GetCount(ItemCatalog.MaterialThree) == 1, "pending reward delivered after restore and free space");
            deliver.Invoke(null, new[] { restored });
            Check(restoredProfile.Inventory.GetCount(ItemCatalog.MaterialThree) == 1, "retry cannot duplicate delivered reward");
        }

        private static void ValidateEquipment(Scene preview, GameObject actualBoss)
        {
            var player = new GameObject("isolated damage player"); player.SetActive(false);
            SceneManager.MoveGameObjectToScene(player, preview);
            player.AddComponent<NetworkActorContext>();
            var health = player.AddComponent<Health>();
            var equipment = player.AddComponent<PlayerEquipment>();
            var loadout = player.AddComponent<SkillLoadout>();
            var controller = player.AddComponent<ArcherController>();
            var skills = player.AddComponent<PlayerSkills>();
            typeof(PlayerSkills).GetField("controller", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(skills, controller);
            typeof(PlayerSkills).GetField("loadout", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(skills, loadout);
            var damage = typeof(PlayerSkills).GetMethod("Damage", BindingFlags.Instance | BindingFlags.NonPublic);
            var target = new GameObject("isolated boss health"); target.SetActive(false);
            SceneManager.MoveGameObjectToScene(target, preview);
            target.AddComponent<MonsterIdentity>().Configure(MonsterIdentity.Resolve(actualBoss));
            var bossHealth = target.AddComponent<Health>();
            // GetComponentInParent follows active hierarchy in the real combat path.
            player.SetActive(true); target.SetActive(true);
            var naked = new PlayerInventoryProfile(PlayerClass.Archer);
            var equipped = new PlayerInventoryProfile(PlayerClass.Archer);
            foreach (string item in new[] { "bow", "archer_hat", "chest", "legs", "gloves", "boots" })
                Check(equipped.Inventory.AddItem(item, 1) && equipped.TryEquip(item, out _), "equip " + item);
            int Hit(PlayerInventoryProfile profile)
            {
                equipment.Bind(profile);
                int outgoing = (int)damage.Invoke(skills, new object[] { 10f });
                bossHealth.Configure(Faction.Enemy, 1000, false);
                Check(bossHealth.TryDamage(outgoing, Faction.Player, player), "actual outgoing health damage");
                return 1000 - bossHealth.Current;
            }
            int bareHit = Hit(naked), gearHit = Hit(equipped);
            Check(bareHit == 10 && gearHit == 21, $"existing PlayerSkills+Health outgoing naked={bareHit} equipped={gearHit} (expected 10/21)");
            int[] attacks = { 36, 40, 42, 48, 52 }, expected = { 26, 30, 31, 36, 39 };
            for (int i = 0; i < attacks.Length; i++)
            {
                equipment.Bind(naked); health.Configure(Faction.Player, 1000, false);
                Check(health.TryDamage(attacks[i], Faction.Enemy, actualBoss) && 1000 - health.Current == attacks[i], "actual naked incoming=" + attacks[i]);
                equipment.Bind(equipped); health.Configure(Faction.Player, 1000, false);
                Check(health.TryDamage(attacks[i], Faction.Enemy, actualBoss) && 1000 - health.Current == expected[i], "actual equipped incoming=" + expected[i]);
            }
            Object.DestroyImmediate(player); Object.DestroyImmediate(target);
        }
    }
}
