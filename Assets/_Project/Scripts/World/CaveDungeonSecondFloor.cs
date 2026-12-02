using System.Collections.Generic;
using System.Linq;
using PersistentWorld.Combat;
using PersistentWorld.Networking;
using UnityEngine;

namespace PersistentWorld.World
{
    public sealed class CaveDungeonSecondFloor : MonoBehaviour
    {
        public Transform[] encounterZones;
        public Vector2[] zoneSizes;
        public GameObject armorPrefab, casterPrefab, hunterPrefab;
        public bool Active { get; private set; }
        public bool Cleared { get; private set; }
        public int PartySize { get; private set; }
        public bool Ready => encounterZones != null && encounterZones.Length == 7 && encounterZones.All(z => z != null) &&
            zoneSizes != null && zoneSizes.Length == 7 && zoneSizes.All(s => s.x > 0 && s.y > 0) &&
            armorPrefab != null && armorPrefab.GetComponent<Health>() != null &&
            casterPrefab != null && casterPrefab.GetComponent<Health>() != null &&
            hunterPrefab != null && hunterPrefab.GetComponent<Health>() != null;
        private ulong partyId;
        private readonly bool[] started = new bool[7], completed = new bool[7];
        private readonly List<Health>[] enemies = { new(), new(), new(), new(), new(), new(), new() };
        private static readonly float[] HealthScale = { 1f, 1.4f, 1.8f, 2.2f };

        public void StartRun(ulong partyId, int partySize)
        {
            ResetRun();
            if (!NetworkGameWorld.IsServerWorld || !Ready) return;
            this.partyId = partyId; PartySize = Mathf.Clamp(partySize, 1, 4);
            Active = true;
            for (int zone = 0; zone < enemies.Length; zone++)
                SpawnRegularZone(zone);
        }

        public void ResetRun()
        {
            Active = Cleared = false; PartySize = 0;
            for (int zone = 0; zone < enemies.Length; zone++)
            {
                foreach (Health enemy in enemies[zone])
                    if (enemy != null) { enemy.gameObject.SetActive(false); Destroy(enemy.gameObject); }
                enemies[zone].Clear(); started[zone] = completed[zone] = false;
            }
        }

        private void Update()
        {
            if (!Active || !NetworkGameWorld.IsServerWorld) return;
            var world = NetworkGameWorld.Instance;
            for (int zone = 0; zone < enemies.Length; zone++)
            {
                if (!started[zone] || completed[zone] || enemies[zone].Any(h => h != null && !h.IsDead)) continue;
                completed[zone] = true;
            }
            if (!Cleared && completed.All(done => done))
            {
                Cleared = true;
                foreach (var member in world.Parties.Group((int)partyId))
                    world.Message(member.Id, "동굴 2층의 몬스터를 정리했습니다.");
            }
        }

        private void SpawnRegularZone(int zone)
        {
            started[zone] = true;
            int armor = (zone == 3 || zone == 4 ? 2 : zone == 0 || zone == 5 ? 3 : zone == 6 ? 6 : 4) + PartySize - 1;
            int caster = zone == 2 ? 4 : zone == 1 ? 3 : 2;
            SpawnGroup(zone, armorPrefab, "Armor", armor, 90, MonsterDropTable.NormalMonster1);
            SpawnGroup(zone, casterPrefab, "Caster", caster, 32, MonsterDropTable.NormalMonster2);
            if (zone == 6) SpawnGroup(zone, hunterPrefab, "Hunter", 2 + PartySize - 1, 55, MonsterDropTable.NormalMonster1);
            else if (zone == 4) SpawnGroup(zone, hunterPrefab, "Hunter", 3, 55, MonsterDropTable.NormalMonster1);
        }

        private void SpawnGroup(int zone, GameObject prefab, string prefix, int count, int hp, DropEntry[] drops)
        {
            for (int i = 0; i < count; i++)
            {
                Transform marker = encounterZones[zone].Find(prefix + i);
                Vector3 position = marker != null ? marker.position : encounterZones[zone].position + Vector3.right * (.65f * i);
                GameObject enemy = Instantiate(prefab, position, Quaternion.identity, encounterZones[zone]);
                enemy.SetActive(true);
                var health = enemy.GetComponent<Health>();
                health.Configure(Faction.Enemy, Mathf.RoundToInt(hp * HealthScale[PartySize - 1]));
                var identity = enemy.GetComponent<MonsterIdentity>() ?? enemy.AddComponent<MonsterIdentity>();
                identity.Configure(MonsterKind.Normal);
                if (enemy.GetComponent<CombatStatus>() == null) enemy.AddComponent<CombatStatus>();
                var feedback = enemy.GetComponent<CombatFeedback>() ?? enemy.AddComponent<CombatFeedback>();
                feedback.enabled = false; feedback.enabled = true;
                var bounds = enemy.GetComponent<CaveEnemyBounds>() ?? enemy.AddComponent<CaveEnemyBounds>();
                bounds.Configure(new Rect((Vector2)encounterZones[zone].position - zoneSizes[zone] * .5f, zoneSizes[zone]));
                var table = enemy.GetComponent<MonsterDropTable>() ?? enemy.AddComponent<MonsterDropTable>(); table.Configure(drops);
                var entity = enemy.GetComponent<ServerWorldEntity>() ?? enemy.AddComponent<ServerWorldEntity>();
                entity.area = GameArea.CaveFloor2;
                entity.serverBehaviours = enemy.GetComponentsInChildren<MonoBehaviour>(true).Where(b => b != entity).ToArray();
                entity.SetSimulation(true); enemies[zone].Add(health);
            }
        }
    }
}
