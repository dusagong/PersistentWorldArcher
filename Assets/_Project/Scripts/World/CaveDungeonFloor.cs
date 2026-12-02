using System.Collections.Generic;
using System.Linq;
using PersistentWorld.Combat;
using PersistentWorld.Networking;
using UnityEngine;

namespace PersistentWorld.World
{
    public sealed class CaveDungeonFloor : MonoBehaviour
    {
        public Transform[] encounterZones;
        public GameObject hunterPrefab, casterPrefab;
        public Vector2[] zoneSizes;
        public bool Cleared { get; private set; }
        public bool Active { get; private set; }
        public int PartySize => partySize;
        private ulong partyId;
        private int partySize;
        private readonly bool[] started = new bool[5];
        private readonly bool[] completed = new bool[5];
        private readonly List<Health>[] enemies = { new(), new(), new(), new(), new() };
        private static readonly int[,] Hunters = { {4,4,5,5}, {4,4,5,5}, {2,2,3,3}, {5,5,6,6}, {5,6,6,6} };
        private static readonly int[,] Casters = { {1,1,1,2}, {2,2,2,3}, {2,2,2,2}, {2,2,3,3}, {3,3,3,4} };
        private static readonly float[] HealthScale = { 1f, 1.4f, 1.8f, 2.2f };

        public bool Ready => encounterZones != null && encounterZones.Length == 5 &&
            encounterZones.All(z => z != null) && zoneSizes != null && zoneSizes.Length == 5 &&
            hunterPrefab != null && casterPrefab != null && hunterPrefab.GetComponent<Health>() != null &&
            casterPrefab.GetComponent<Health>() != null;

        public void StartRun(ulong partyId, int partySize)
        {
            ResetRun();
            if (!NetworkGameWorld.IsServerWorld || !Ready) return;
            this.partyId = partyId;
            this.partySize = Mathf.Clamp(partySize, 1, 4);
            Active = true;
            // Occupy the chambers before the player can see them; approaching only wakes their AI.
            for (int zone = 0; zone < enemies.Length; zone++) SpawnZone(zone);
        }

        public void ResetRun()
        {
            Active = false; Cleared = false;
            for (int i = 0; i < 5; i++)
            {
                foreach (Health enemy in enemies[i])
                    if (enemy != null) { enemy.gameObject.SetActive(false); Destroy(enemy.gameObject); }
                enemies[i].Clear(); started[i] = completed[i] = false;
            }
        }

        private void Update()
        {
            if (!Active || !NetworkGameWorld.IsServerWorld) return;
            NetworkGameWorld world = NetworkGameWorld.Instance;
            for (int i = 0; i < 5; i++)
            {
                if (started[i] && !completed[i] && enemies[i].All(h => h == null || h.IsDead)) completed[i] = true;
            }
            if (!Cleared && completed[0] && completed[1] && completed[3] && completed[4])
            {
                Cleared = true;
                foreach (var member in world.Parties.Group((int)partyId))
                    world.Message(member.Id, "동굴 1층의 주요 몬스터를 정리했습니다.");
            }
        }

        private void SpawnZone(int zone)
        {
            started[zone] = true;
            SpawnGroup(zone, hunterPrefab, "Hunter", Hunters[zone, partySize - 1], 55, MonsterDropTable.NormalMonster1);
            SpawnGroup(zone, casterPrefab, "Caster", Casters[zone, partySize - 1], 32, MonsterDropTable.NormalMonster2);
        }

        private void SpawnGroup(int zone, GameObject prefab, string prefix, int count, int hp, DropEntry[] drops)
        {
            for (int i = 0; i < count; i++)
            {
                Transform point = encounterZones[zone].Find(prefix + i);
                Vector3 position = point != null ? point.position : encounterZones[zone].position + Vector3.right * i;
                GameObject enemy = Instantiate(prefab, position, Quaternion.identity, encounterZones[zone]);
                enemy.SetActive(true);
                Health health = enemy.GetComponent<Health>();
                health.Configure(Faction.Enemy, Mathf.RoundToInt(hp * HealthScale[partySize - 1]));
                MonsterIdentity identity = enemy.GetComponent<MonsterIdentity>() ?? enemy.AddComponent<MonsterIdentity>();
                identity.Configure(MonsterKind.Normal);
                if (enemy.GetComponent<CombatStatus>() == null) enemy.AddComponent<CombatStatus>();
                CombatFeedback feedback = enemy.GetComponent<CombatFeedback>() ?? enemy.AddComponent<CombatFeedback>();
                // Rebind after HP scaling so its cached current HP matches the run's maximum.
                feedback.enabled = false;
                feedback.enabled = true;
                CaveEnemyBounds bounds = enemy.GetComponent<CaveEnemyBounds>() ?? enemy.AddComponent<CaveEnemyBounds>();
                bounds.Configure(new Rect((Vector2)encounterZones[zone].position - zoneSizes[zone] * .5f, zoneSizes[zone]));
                MonsterDropTable table = enemy.GetComponent<MonsterDropTable>() ?? enemy.AddComponent<MonsterDropTable>();
                table.Configure(drops);
                ServerWorldEntity entity = enemy.GetComponent<ServerWorldEntity>() ?? enemy.AddComponent<ServerWorldEntity>();
                entity.area = GameArea.CaveFloor1;
                entity.serverBehaviours = enemy.GetComponentsInChildren<MonoBehaviour>(true).Where(b => b != entity).ToArray();
                entity.SetSimulation(true);
                enemies[zone].Add(health);
            }
        }
    }
}
