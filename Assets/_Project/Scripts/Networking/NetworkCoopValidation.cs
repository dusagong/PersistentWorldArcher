using System;
using System.Collections;
using System.Linq;
using System.IO;
using PersistentWorld.Combat;
using PersistentWorld.Items;
using PersistentWorld.Player;
using PersistentWorld.World;
using UnityEngine;

namespace PersistentWorld.Networking
{
    // Explicit local test mode only. Production has no teleport/damage QA command endpoint.
    public sealed class NetworkCoopValidation : MonoBehaviour
    {
        private NetworkGameWorld world;
        private bool started, pauseAi;
        private int lastStage;
        private float deadline;
        private int checks;
        private bool captured, capturedInvite, capturedHp, capturedDeath;
        private bool reconnecting;
        private static string TestArmor => EquipmentCrafting.All.First(recipe =>
            ItemCatalog.TryGet(recipe.ResultId, out ItemDefinition item) && item.CanEquip(PlayerClass.Archer)).ResultId;
        private void Start() { world = GetComponent<NetworkGameWorld>(); deadline = Time.realtimeSinceStartup + 90; }
        private void Update()
        {
            if (!Application.isBatchMode && !NetworkSandbox.HasArgument("-pwa-party-probe")) return;
            if (NetworkSandbox.HasArgument("-pwa-party-validation"))
            {
                if (world.manager.IsServer && !started && world.Actors.Count == 4)
                { started = true; pauseAi = true; deadline = Time.realtimeSinceStartup + 90; StartCoroutine(ServerSteps()); }
                if (pauseAi) foreach (ServerWorldEntity entity in WorldEntities()) entity.SetSimulation(false);
                if (started && Time.realtimeSinceStartup > deadline) Fail("server validation timeout");
            }
            if (!NetworkSandbox.HasArgument("-pwa-party-probe")) return;
            if (Time.realtimeSinceStartup > deadline) { Fail("client validation timeout"); return; }
            if (reconnecting && !world.manager.IsListening && !world.manager.ShutdownInProgress)
            {
                reconnecting = false;
                GetComponent<NetworkSandbox>().Connect(NetworkSandbox.Argument("-pwa-connect"), NetworkSandbox.Argument("-pwa-code"));
                return;
            }
            GameFrame frame = world.Frame;
            if (frame == null || world.Local == null || frame.validationStage == lastStage) return;
            if (frame.players.Length < 4) return;
            lastStage = frame.validationStage;
            string role = NetworkSandbox.Argument("-pwa-name");
            ulong member = frame.players.First(p => p.name == "Member").id;
            ulong outsider = frame.players.First(p => p.name == "Outsider").id;
            ulong healer = frame.players.First(p => p.name == "Healer").id;
            void Send(PartyCommand cmd, ulong target = 0, int first = 0, int second = 0) => NetworkSandboxPlayer.LocalPlayer.CommandRpc((byte)cmd, target, first, second);
            switch (lastStage)
            {
                case 27: if (role == "Member") NetworkSandboxPlayer.LocalPlayer.ItemRpc((byte)ItemCommand.Craft, TestArmor, 0); break;
                case 28: if (role == "Member") NetworkSandboxPlayer.LocalPlayer.ItemRpc((byte)ItemCommand.Equip, TestArmor, 0); break;
                case 30: if (role == "Member") NetworkSandboxPlayer.LocalPlayer.ItemRpc((byte)ItemCommand.Upgrade, "", 0); break;
                case 29:
                    if (role == "Member") { reconnecting = true; world.manager.Shutdown(); }
                    break;
                case 1: if (role == "Leader") Send(PartyCommand.Invite, member); break;
                case 2: if (role == "Member") Send(PartyCommand.Decline); break;
                case 3: if (role == "Leader") Send(PartyCommand.Invite, member); break;
                case 4: if (role == "Member") Send(PartyCommand.Accept); break;
                case 5: if (role == "Leader") Send(PartyCommand.Invite, outsider); break;
                case 6: if (role == "Outsider") Send(PartyCommand.Accept); break;
                case 7: if (role == "Leader") Send(PartyCommand.Invite, healer); break;
                case 8: if (role == "Healer") Send(PartyCommand.Accept); break;
                case 9: if (role == "Outsider") Send(PartyCommand.Leave); break;
                case 10: if (role == "Healer") Send(PartyCommand.Leave); break;
                case 11: if (role == "Outsider") Send(PartyCommand.Create); break;
                case 12:
                    if (role == "Member") Send(PartyCommand.Equip, first: 0, second: (int)SkillId.Snipe);
                    if (role == "Healer") Send(PartyCommand.ChangeClass, first: (int)CharacterClass.Healer);
                    if (role == "Leader") Send(PartyCommand.ChangeClass, first: (int)CharacterClass.Warrior);
                    break;
                case 13: if (role == "Healer") Send(PartyCommand.Interact); break;
                case 14: if (role == "Member") Send(PartyCommand.Equip, first: 0, second: (int)SkillId.Repulse); break;
                case 15: if (role == "Member") Send(PartyCommand.Interact); break;
                case 16: if (role == "Leader") Send(PartyCommand.Interact); break;
                case 17: if (role == "Outsider") Send(PartyCommand.Interact); break;
                case 18: if (role == "Leader") Send(PartyCommand.Invite, healer); break;
                case 19:
                    if (frame.players.First(p => p.name == "Member").hp != 90) Fail("party HP replication");
                    else Debug.Log("PWA_PARTY_HP_REPLICATION_OK");
                    break;
                case 20: if (role == "Member") Send(PartyCommand.Leave); break;
                case 21: if (role == "Leader") Send(PartyCommand.Leave); break;
                case 22: if (role == "Outsider") Send(PartyCommand.Interact); break;
                case 23: if (role == "Outsider") Send(PartyCommand.Leave); break;
                case 26:
                    if (frame.players.First(p => p.name == "Member").hp != 0) Fail("dead party HP replication");
                    if (world.Local.area == (int)GameArea.BossArena)
                        foreach (string texture in new[] { "DeathGhost", "DeathGravestone" })
                            if (!frame.sprites.Any(s => s.texture >= 0 && world.assets.TryGet(s.texture, out Texture2D image) && image.name == texture)) Fail("death sprite replication " + texture);
                    Debug.Log("PWA_PARTY_DEATH_REPLICATION_OK");
                    break;
                case 25:
                    if (role == "Member")
                    {
                        PlayerInventoryProfile inventory = world.ClientInventory;
                        if (inventory == null || inventory.WeaponUpgradeLevel != 1 || !inventory.OwnsEquipment(TestArmor))
                        { Fail("restored inventory reaches the client"); return; }
                    }
                    Debug.Log("PWA_PARTY_CLIENT_OK " + role); Application.Quit(0); break;
                case 31:
                    if (role == "Leader")
                    {
                        if (frame.practice == null || frame.practice.Length != 3 || frame.practice.Any(t => !t.complete))
                            Fail("healer practice target replication");
                        else Debug.Log("PWA_HEALER_PRACTICE_CLIENT_OK");
                    }
                    break;
            }
        }
        private void LateUpdate()
        {
            string path = NetworkSandbox.Argument("-pwa-capture");
            if (string.IsNullOrEmpty(path) || world.Frame == null || world.Local == null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string Variant(string suffix) => Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + suffix + ".png");
            if (!captured && world.Local.party != 0 && world.Frame.players.Count(p => p.party == world.Local.party) == 4)
            { CaptureWorld(path); captured = true; }
            if (!capturedInvite && world.Frame.inviteRemaining > 0)
            { CaptureWorld(Variant("-invite")); capturedInvite = true; }
            if (!capturedHp && world.Frame.validationStage == 19)
            { CaptureWorld(Variant("-hp")); capturedHp = true; }
            if (!capturedDeath && world.Frame.validationStage == 26)
            { CaptureWorld(Variant("-death")); capturedDeath = true; }
        }
        private void CaptureWorld(string path)
        {
            // Hidden windows may have no presented backbuffer. Render the real camera offscreen.
            Camera camera = world.gameCamera;
            RenderTexture target = RenderTexture.GetTemporary(1280, 720, 24);
            RenderTexture previous = RenderTexture.active, previousTarget = camera.targetTexture;
            Texture2D pixels = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = target; camera.Render(); RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); pixels.Apply();
                File.WriteAllBytes(path, pixels.EncodeToPNG());
            }
            finally { camera.targetTexture = previousTarget; RenderTexture.active = previous; RenderTexture.ReleaseTemporary(target); Destroy(pixels); }
        }
        private System.Collections.Generic.IEnumerable<ServerWorldEntity> WorldEntities() => world.maps.SelectMany(map => map.GetComponentsInChildren<ServerWorldEntity>(true));
        private ulong Id(string name) => world.Parties.Members.Values.First(p => p.Name == name).Id;
        private IEnumerator Step(int stage, Func<bool> condition)
        {
            world.ValidationStage = stage;
            float until = Time.realtimeSinceStartup + 8;
            while (!condition()) { if (Time.realtimeSinceStartup > until) { Fail("stage " + stage); yield break; } yield return null; }
            checks++; Debug.Log("PWA_PARTY_STAGE_OK " + stage); yield return new WaitForSeconds(.25f);
        }
        private IEnumerator ServerSteps()
        {
            ulong leader = Id("Leader"), member = Id("Member"), outsider = Id("Outsider"), healer = Id("Healer");
            var actors = world.Actors;
            Require(actors[leader].Skills.BeginSkill(0, Vector2.right) && actors[member].Skills.BeginSkill(0, Vector2.right), "same-class cooldown independence");
            yield return Step(1, () => world.Parties.Invitations.ContainsKey(member));
            yield return Step(2, () => !world.Parties.Invitations.ContainsKey(member) && world.Parties.Members[member].Party == 0);
            yield return Step(3, () => world.Parties.Invitations.ContainsKey(member));
            yield return Step(4, () => world.Parties.Members[member].Party == world.Parties.Members[leader].Party);
            yield return Step(5, () => world.Parties.Invitations.ContainsKey(outsider));
            yield return Step(6, () => world.Parties.Members[outsider].Party == world.Parties.Members[leader].Party);
            yield return Step(7, () => world.Parties.Invitations.ContainsKey(healer));
            yield return Step(8, () => world.Parties.Group(world.Parties.Members[leader].Party).Length == 4);
            yield return Step(9, () => world.Parties.Members[outsider].Party == 0);
            yield return Step(10, () => world.Parties.Members[healer].Party == 0);
            yield return Step(11, () => world.Parties.Members[outsider].Party != 0);
            yield return Step(12, () => actors[member].Loadout.Slots[0] == SkillId.Snipe && actors[healer].Loadout.Class == CharacterClass.Healer && actors[leader].Loadout.Class == CharacterClass.Warrior);
            // The field now sleeps until someone enters; exercise the real wake-up path before loot.
            world.Teleport(outsider, GameArea.Field, world.mapSpawns[(int)GameArea.Field]);
            ServerWorldEntity lootEnemy = WorldEntities().First(e =>
                e.area == GameArea.Field && e.GetComponent<RangedEnemyController>() != null);
            int RangedEnemyCount() => WorldEntities().Count(e =>
                e.area == GameArea.Field && e.GetComponent<RangedEnemyController>() != null && !e.GetComponent<Health>().IsDead);
            int rangedBeforeKill = RangedEnemyCount();
            MonsterDropTable lootTable = lootEnemy.GetComponent<MonsterDropTable>();
            lootTable.Configure(new[] { new DropEntry(ItemCatalog.MaterialTwo, 5, 1),
                new DropEntry(MonsterDropTable.HealthPotion, 1, 1) });
            lootTable.enabled = true;
            Vector2 lootPosition = lootEnemy.transform.position;
            Require(lootEnemy.GetComponent<Health>().TryDamage(100000, Faction.Player), "field enemy killed");
            Require(FindObjectsByType<DroppedItem>(FindObjectsSortMode.None).Any(item =>
                item.ItemId == ItemCatalog.MaterialTwo && item.Quantity == 15 && Vector2.Distance(item.transform.position, lootPosition) < 1),
                "field death triples material quantity");
            Require(FindObjectsByType<DroppedItem>(FindObjectsSortMode.None).Any(item =>
                item.ItemId == MonsterDropTable.HealthPotion && item.Quantity == 1 && Vector2.Distance(item.transform.position, lootPosition) < 1),
                "field death leaves potion quantity unchanged");
            ScenePortal entrance = FindObjectsByType<ScenePortal>(FindObjectsInactive.Include, FindObjectsSortMode.None).First(p => p.Destination == "BossArena" && NetworkGameWorld.AreaAt(p.transform.position) == GameArea.Field);
            foreach (ulong id in actors.Keys.ToArray()) world.Teleport(id, GameArea.Field, (Vector2)entrance.transform.position - NetworkGameWorld.Origin(GameArea.Field) + Vector2.left * .3f);
            yield return Step(13, () => world.Parties.Members[healer].Area == GameArea.Field && world.Parties.Members[healer].Party == 0 && MessageContains(healer, "파티"));
            yield return Step(14, () => actors[member].Loadout.Slots[0] == SkillId.Snipe && MessageContains(member, "마을"));
            yield return Step(15, () => MessageContains(member, "파티장"));
            yield return Step(16, () => world.Parties.Members[leader].Area == GameArea.BossArena && world.Parties.Members[member].Area == GameArea.BossArena);
            Require(world.Parties.Members[outsider].Area == GameArea.Field && world.Parties.Members[healer].Area == GameArea.Field, "non-party players stay outside");
            yield return Step(17, () => MessageContains(outsider, "사용 중"));
            yield return Step(18, () => !world.Parties.Invitations.ContainsKey(healer) && MessageContains(leader, "보스 룸"));
            actors[member].Health.TryDamage(10, Faction.Enemy); world.ValidationStage = 19;
            yield return new WaitForSeconds(.4f); Require(actors[member].Health.Current == 90, "party health source damage");
            actors[member].Health.TryDamage(1000, Faction.Enemy);
            world.ValidationStage = 26;
            yield return new WaitForSeconds(10.4f);
            Require(actors[member].Health.IsDead && world.Parties.Members[member].Area == GameArea.BossArena, "boss corpse waits past normal ten-second return");
            Require(actors[member].GetComponent<PlayerDeathVisual>() != null && !actors[member].GetComponent<SpriteRenderer>().enabled, "death marker replaces living sprite");
            Require(actors[member].Health.Revive(.7f, 3), "revival succeeds during boss fight");
            yield return new WaitForSeconds(.4f);
            Require(actors[member].GetComponent<SpriteRenderer>().enabled && actors[member].GetComponent<Rigidbody2D>().simulated && actors[member].Health.Current == 70, "revival restores sprite physics and seventy percent HP");
            yield return Step(20, () => world.Parties.Members[member].Area == GameArea.Town && world.Parties.Members[member].Party == 0);
            Require(world.Parties.BossParty != 0, "one remaining member holds room");
            yield return Step(21, () => world.Parties.BossParty == 0 && world.Parties.Members[leader].Area == GameArea.Town);
            yield return Step(22, () => world.Parties.Members[outsider].Area == GameArea.BossArena);
            yield return Step(23, () => world.Parties.BossParty == 0 && world.Parties.Members[outsider].Area == GameArea.Town);
            world.ReturnToTown(healer); world.ReturnToTown(member);
            ArcherController warrior = actors[leader]; warrior.SetAim(Vector2.right);
            Require(warrior.Health.Maximum == 200 && warrior.Health.Current == 200, "warrior maximum health is 200");
            Projectile shot = Projectile.Spawn((Vector2)warrior.transform.position + Vector2.right * .3f, Vector2.left, 20, Faction.Enemy, null, Color.red, 5, 2);
            Require(warrior.Skills.TrySpecial() && warrior.Skills.TryParry(shot) && shot.Damage == 100, "500 percent reflection");
            GameObject target = new GameObject("Parry target"); target.transform.position = warrior.transform.position + Vector3.right * 1.5f;
            target.AddComponent<CircleCollider2D>().radius = .2f; Health health = target.AddComponent<Health>(); health.Configure(Faction.Enemy, 300, false);
            Physics2D.SyncTransforms(); yield return new WaitForSeconds(.5f);
            Require(health.Current == 200, "reflected projectile deals actual fivefold damage"); Destroy(target);
            yield return new WaitForSeconds(.35f);
            Projectile lateShot = Projectile.Spawn((Vector2)warrior.transform.position + Vector2.right * .3f, Vector2.left, 20, Faction.Enemy, null, Color.red);
            Require(warrior.Skills.TryParry(lateShot), "parry still works after the previous .7 second window");
            Destroy(lateShot.gameObject);
            warrior.SetAim(Vector2.up);
            Projectile sideShot = Projectile.Spawn((Vector2)warrior.transform.position + Vector2.right * .3f, Vector2.left, 20, Faction.Enemy, null, Color.red);
            Projectile turnedShot = Projectile.Spawn((Vector2)warrior.transform.position + Vector2.up * .3f, Vector2.down, 20, Faction.Enemy, null, Color.red);
            Require(!warrior.Skills.TryParry(sideShot) && warrior.Skills.TryParry(turnedShot) && turnedShot.Damage == 100,
                "turning during parry keeps reflection direction aligned with the live effect aim");
            Destroy(sideShot.gameObject); Destroy(turnedShot.gameObject);
            var meleeTarget = new GameObject("Warrior damage target");
            meleeTarget.transform.position = warrior.transform.position + Vector3.right;
            meleeTarget.AddComponent<CircleCollider2D>().radius = .2f;
            Health meleeHealth = meleeTarget.AddComponent<Health>();
            meleeHealth.Configure(Faction.Enemy, 100, false);
            Physics2D.SyncTransforms();
            warrior.SetAim(Vector2.right);
            Require(warrior.Skills.TryBasicAttack() &&
                meleeHealth.Current == 100 - Mathf.RoundToInt((12 + warrior.EquipmentBonuses.Attack) * 1.5f), "warrior attack deals 150 percent damage");
            Destroy(meleeTarget);
            yield return new WaitForSeconds(Mathf.Max(0, actors[member].Health.InvulnerableUntil - Time.time) + .1f);
            world.Teleport(member, GameArea.Field, Vector2.left * 5);
            Require(actors[member].Health.TryDamage(1000, Faction.Enemy) && actors[member].Health.IsDead, "field death occurs after revival immunity expires");
            yield return new WaitForSeconds(10.5f);
            Require(world.Parties.Members[member].Area == GameArea.Town && !actors[member].Health.IsDead, "field death returns and revives in town after ten seconds");
            Require(actors[member].GetComponent<SpriteRenderer>().enabled && actors[member].GetComponent<Rigidbody2D>().simulated, "town return restores living presentation and physics");
            ServerWorldEntity monster = WorldEntities().First(e => e.area == GameArea.Field && e.GetComponent<SlimeJumpEnemyController>() != null);
            Vector2 before = monster.transform.position;
            foreach (var actor in actors.Values) actor.Health.Invulnerable = true;
            world.Teleport(leader, GameArea.Field, before - NetworkGameWorld.Origin(GameArea.Field) + Vector2.left * 3);
            pauseAi = false;
            foreach (ServerWorldEntity entity in WorldEntities()) if (entity.area == GameArea.Field) entity.SetSimulation(true);
            yield return new WaitForSeconds(1.5f);
            Require(Vector2.Distance(before, monster.transform.position) > .05f, "actual field AI follows network player");
            world.ReturnToTown(leader); world.Parties.Create(leader, out _);
            world.Teleport(leader, GameArea.Field, (Vector2)entrance.transform.position - NetworkGameWorld.Origin(GameArea.Field) + Vector2.left * .3f);
            world.UsePortal(leader, entrance);
            float patternDeadline = Time.realtimeSinceStartup + 8;
            while (world.CurrentBoss != null && string.IsNullOrEmpty(world.CurrentBoss.CurrentPattern) && Time.realtimeSinceStartup < patternDeadline) yield return null;
            Require(world.Parties.Members[leader].Area == GameArea.BossArena && world.CurrentBoss != null && !string.IsNullOrEmpty(world.CurrentBoss.CurrentPattern), "actual boss AI runs for admitted party");
            Health bossHealth = world.CurrentBoss.GetComponent<Health>();
            Require(bossHealth.TryDamage(100000, Faction.Player) && bossHealth.IsDead && warrior.Loadout.BossSkillBooks == 1, "boss reward granted to admitted player");
            ScenePortal exit = FindObjectsByType<ScenePortal>(FindObjectsInactive.Include, FindObjectsSortMode.None).First(p =>
                p.Destination == "Field" && NetworkGameWorld.AreaAt(p.transform.position) == GameArea.BossArena);
            world.Teleport(leader, GameArea.BossArena, (Vector2)exit.transform.position - NetworkGameWorld.Origin(GameArea.BossArena));
            world.UsePortal(leader, exit);
            Require(world.Parties.BossParty == 0 && world.Parties.Members[leader].Area == GameArea.Field, "boss exit follows the main scene portal to Field");
            yield return null;
            world.Teleport(leader, GameArea.Field, (Vector2)entrance.transform.position - NetworkGameWorld.Origin(GameArea.Field));
            world.UsePortal(leader, entrance);
            actors[leader].Health.Invulnerable = false;
            actors[leader].Health.TryDamage(10000, Faction.Enemy);
            yield return new WaitForSeconds(.5f);
            Require(world.Parties.Members[leader].Area == GameArea.BossArena && actors[leader].Health.IsDead && world.DefeatRemaining(GameArea.BossArena) > 4, "wipe waits with five-second defeat countdown");
            yield return new WaitForSeconds(5.2f);
            Require(world.Parties.BossParty == 0 && world.Parties.Members[leader].Area == GameArea.Town && !actors[leader].Health.IsDead, "solo party wipe releases boss room and returns to town");
            // A respawn can already have chased a player during the AI checks above.
            // Require replacement of the killed instance and restoration of the live population.
            bool LootEnemyRespawned() => lootEnemy == null && RangedEnemyCount() >= rangedBeforeKill;
            float respawnDeadline = Time.realtimeSinceStartup + 10;
            while (!LootEnemyRespawned() && Time.realtimeSinceStartup < respawnDeadline) yield return null;
            Require(LootEnemyRespawned(), "field enemy is replaced after death and restores live population");
            world.Teleport(member, GameArea.Field, Vector2.left * 5);
            Vector2 drop = actors[member].transform.position;
            PlayerInventoryProfile profile = actors[member].GetComponent<PlayerEquipment>().Profile;
            DroppedItem.Spawn(drop, ItemCatalog.MaterialOne, 10, drop);
            DroppedItem.Spawn(drop, ItemCatalog.MaterialTwo, 5, drop);
            yield return new WaitForSeconds(.85f);
            Require(profile.Inventory.GetCount(ItemCatalog.MaterialOne) == 10 && profile.Inventory.GetCount(ItemCatalog.MaterialTwo) == 5, "field drops collected exactly once into owning inventory");
            profile.Inventory.AddItem(MonsterDropTable.HealthPotion, 2);
            profile.Inventory.AddItem(MonsterDropTable.ManaPotion, 2);
            world.ItemAction(member, ItemCommand.AssignPotion, MonsterDropTable.HealthPotion, 0);
            world.ItemAction(member, ItemCommand.AssignPotion, MonsterDropTable.ManaPotion, 1);
            world.ItemAction(member, ItemCommand.AssignPotion, MonsterDropTable.HealthPotion, 0);
            world.ItemAction(member, ItemCommand.AssignPotion, MonsterDropTable.ManaPotion, 1);
            ArcherController potionUser = actors[member];
            potionUser.Health.Invulnerable = false;
            Require(potionUser.Health.TryDamage(60, Faction.Enemy) && potionUser.Mana.TrySpend(60), "prepare depleted potion stats");
            int expectedHealth = potionUser.Health.Current + 30;
            float expectedMana = potionUser.Mana.Current + 30;
            int healthStock = profile.Inventory.GetCount(MonsterDropTable.HealthPotion);
            int manaStock = profile.Inventory.GetCount(MonsterDropTable.ManaPotion);
            world.Input(member, Vector2.zero, Vector2.right, potionUser.transform.position, 1024);
            Require(potionUser.Health.Current == expectedHealth && profile.Inventory.GetCount(MonsterDropTable.HealthPotion) == healthStock - 1, "slot one consumes and restores health");
            world.Input(member, Vector2.zero, Vector2.right, potionUser.transform.position, 1024 | 2048);
            Require(potionUser.Health.Current == expectedHealth && profile.Inventory.GetCount(MonsterDropTable.HealthPotion) == healthStock - 1 &&
                Mathf.Approximately(potionUser.Mana.Current, expectedMana) && profile.Inventory.GetCount(MonsterDropTable.ManaPotion) == manaStock - 1,
                "slot one cooldown blocks reuse while slot two restores mana independently");
            world.Teleport(member, GameArea.Town, world.BlacksmithPosition - NetworkGameWorld.Origin(GameArea.Town));
            yield return Step(27, () => profile.Inventory.HasItem(TestArmor, 1));
            ItemCatalog.TryGet(TestArmor, out ItemDefinition crafted);
            yield return Step(28, () => profile.GetEquipped(crafted.Slot) == TestArmor);
            yield return Step(30, () => profile.WeaponUpgradeLevel == 1);
            yield return Step(29, () => world.Parties.Members.Values.Any(p => p.Id != member && p.Name == "Member"));
            ArcherController returned = actors[Id("Member")];
            PlayerInventoryProfile restored = returned.GetComponent<PlayerEquipment>().Profile;
            Require(restored.GetEquipped(crafted.Slot) == TestArmor && restored.WeaponUpgradeLevel == 1 &&
                restored.Inventory.GetCount(ItemCatalog.MaterialOne) == 0 && restored.Inventory.GetCount(ItemCatalog.MaterialTwo) == 0 &&
                returned.Loadout.Slots[0] == SkillId.Snipe, "reconnect restores crafted gear, upgrade, spent materials and skill");
            world.ReturnToTown(leader);
            world.ChangeOnlineClass(leader, actors[leader], CharacterClass.Healer);
            Require(actors[leader].Loadout.Class == CharacterClass.Healer, "healer is selected in town before entering practice");
            ScenePortal forest = FindObjectsByType<ScenePortal>(FindObjectsInactive.Include, FindObjectsSortMode.None).First(p => p.Destination == "Field2");
            world.Teleport(leader, GameArea.Field, (Vector2)forest.transform.position - NetworkGameWorld.Origin(GameArea.Field));
            world.UsePortal(leader, forest);
            Require(world.Parties.Members[leader].Area == GameArea.Field2 &&
                NetworkGameWorld.AreaAt(actors[leader].transform.position) == GameArea.Field2, "second field portal moves server actor and party area");
            Require(!actors[leader].Loadout.Equip(0, SkillId.Whirlwind), "skill switching is blocked in second field");
            world.Command(leader, PartyCommand.Tutorial, 0, 0, 0);
            Require(world.Parties.Members[leader].Area == GameArea.Tutorial &&
                !actors[leader].Health.TryDamage(999, Faction.Enemy), "tutorial is playable and safe from damage");
            ulong rejoined = Id("Member");
            world.Command(rejoined, PartyCommand.Tutorial, 0, 0, 0);
            Require(Vector2.Distance(actors[leader].transform.position, actors[rejoined].transform.position) >= 10,
                "reconnected clients receive distinct practice lanes");
            world.ReturnToTown(rejoined);
            world.Command(leader, PartyCommand.ResetPractice, 0, 0, 0);
            yield return null;
            TrainingCompanion[] practice = FindObjectsByType<TrainingCompanion>(FindObjectsSortMode.None).Where(c => c.Owner == leader).ToArray();
            Require(practice.Length == 3, "healer has separate healing cleanse and revive targets");
            TrainingCompanion healing = practice.First(c => c.Purpose == TrainingPurpose.Healing);
            TrainingCompanion cleansing = practice.First(c => c.Purpose == TrainingPurpose.Cleanse);
            TrainingCompanion reviving = practice.First(c => c.Purpose == TrainingPurpose.Revive);
            Require(healing.GetComponent<Health>().Current == 30 && cleansing.GetComponent<CombatStatus>().Vulnerable && reviving.GetComponent<Health>().IsDead,
                "practice starts with actual wounded debuffed and dead allies");
            Require(actors[leader].Skills.BeginSkill(0, healing.transform.position), "cast actual healing zone at practice ally");
            yield return new WaitForSeconds(1.15f);
            Require(healing.Completed && healing.GetComponent<Health>().Current >= 50, "healing practice completes only on real recovery");
            Require(actors[leader].Skills.BeginSkill(1, cleansing.transform.position), "cast actual cleanse in practice");
            yield return new WaitForSeconds(.1f);
            Require(cleansing.Completed && !cleansing.GetComponent<CombatStatus>().Vulnerable && cleansing.GetComponent<CombatStatus>().MovementMultiplier == 1,
                "cleanse removes actual slow and vulnerability");
            bool reviveCast = actors[leader].Skills.TrySpecial();
            float reviveRemaining = actors[leader].Skills.SpecialRemaining;
            Require(reviveCast && reviving.Completed && !reviving.GetComponent<Health>().IsDead &&
                reviveRemaining > 44 && reviveRemaining <= 45.01f,
                "actual healer revival completes practice and starts forty-five second cooldown" +
                $" cast={reviveCast} completed={reviving.Completed} hp={reviving.GetComponent<Health>().Current} remaining={reviveRemaining:R}");
            world.ValidationStage = 31; yield return new WaitForSeconds(.6f);
            actors[leader].Mana.Restore(100);
            Require(actors[leader].TryBackstep() && actors[leader].BackstepRemaining > 0,
                "practice starts a real dodge and its cooldown before reset");
            world.Command(leader, PartyCommand.ResetPractice, 0, 0, 0);
            Require(actors[leader].Skills.SpecialRemaining == 0 && actors[leader].BackstepRemaining == 0 &&
                !actors[leader].IsDashing && actors[leader].Mana.Current == 100, "practice reset restores skill and dodge cooldowns, cancels dashing and restores mana");
            world.Input(leader, Vector2.right, Vector2.right, actors[leader].transform.position + Vector3.up * 2, 1);
            world.Command(leader, PartyCommand.Tutorial, 0, 0, 0);
            Require(world.Parties.Members[leader].Area == GameArea.Town && !actors[leader].Health.Invulnerable, "tutorial exits to town and restores normal damage rules");
            yield return null;
            Require(!FindObjectsByType<TrainingCompanion>(FindObjectsSortMode.None).Any(c => c.Owner == leader), "practice targets are removed on exit");
            world.ValidationStage = 25;
            float until = Time.realtimeSinceStartup + 8;
            while (actors.Count != 0 && Time.realtimeSinceStartup < until) yield return null;
            Require(actors.Count == 0 && world.Parties.BossParty == 0, "disconnect cleanup");
            Debug.Log("PWA_PARTY_INTEGRATION_OK checks=" + checks); Application.Quit(0);
        }
        // Read the exact authoritative message used by client snapshots, without a QA command endpoint.
        private bool MessageContains(ulong id, string part) => world.LastMessage(id).Contains(part);
        private void Require(bool condition, string message) { if (!condition) { Fail(message); return; } checks++; }
        private static void Fail(string message) { Debug.LogError("PWA_PARTY_VALIDATION_FAILED " + message); Application.Quit(1); }
    }
}
