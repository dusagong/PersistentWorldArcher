using System.Collections.Generic;
using System.Linq;
using PersistentWorld.Combat;
using PersistentWorld.World;
using UnityEngine;

namespace PersistentWorld.Networking
{
    public sealed partial class NetworkGameWorld
    {
        private readonly Dictionary<GameArea, float> defeatEnds = new Dictionary<GameArea, float>();
        private readonly Dictionary<GameArea, ScenePortal> victoryPortals = new Dictionary<GameArea, ScenePortal>();
        private Vector2 ClearLanding(Vector2 preferred)
        {
            for (int ring = 0; ring <= 4; ring++) for (int y = ring; y >= -ring; y--) for (int x = -ring; x <= ring; x++)
            {
                if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)) != ring) continue;
                Vector2 point = preferred + new Vector2(x, y) * .5f;
                if (!Physics2D.OverlapCircleAll(point, .3f).Any(c => !c.isTrigger && c.GetComponentInParent<WorldObstacle>() != null)) return point;
            }
            return preferred;
        }
        internal Vector2 GateArrival(GameArea source, GameArea destination)
        {
            var gate = maps[(int)destination].GetComponentsInChildren<ScenePortal>(true)
                .Where(p => p.Destination == source.ToString())
                .OrderBy(p => p.transform.position.x).ThenBy(p => p.transform.position.y).FirstOrDefault();
            return gate != null ? ClearLanding((Vector2)gate.transform.position + Vector2.up) : Origin(destination) + mapSpawns[(int)destination];
        }
        internal Vector2 FountainArrival()
        {
            Transform fountain = maps[(int)GameArea.Town].GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(t => t.name.StartsWith("Fountain", System.StringComparison.OrdinalIgnoreCase));
            return ClearLanding(fountain != null ? (Vector2)fountain.position + Vector2.down * 2 : Origin(GameArea.Town) + mapSpawns[(int)GameArea.Town]);
        }
        private void TravelTo(ulong id, GameArea source, GameArea destination)
        {
            if (source != destination && !manager.GetComponent<NetworkSandbox>().Capacity.CanEnter(destination, Population(destination), out string reason))
            { Message(id, reason); return; }
            Vector2 point = GateArrival(source, destination);
            if (destination == GameArea.Town) ReturnToTownAt(id, point);
            else Teleport(id, destination, point - Origin(destination));
        }
        public int Population(GameArea area) => Parties.Members.Values.Count(member => member.Area == area);
        private void ReturnToTownAt(ulong id, Vector2 worldPoint)
        {
            if (!Actors.TryGetValue(id, out var actor)) return;
            QuestClose(id);
            Teleport(id, GameArea.Town, worldPoint - Origin(GameArea.Town));
            if (actor.Health.IsDead) actor.Health.Revive(1, 3); else actor.Health.Heal(actor.Health.Maximum);
            actor.Mana.RestoreAtTown();
        }
        private void CreateVictoryPortal(GameArea room)
        {
            defeatEnds.Remove(room);
            if (victoryPortals.TryGetValue(room, out var existing) && existing != null) return;
            ScenePortal template = maps[(int)GameArea.Town].GetComponentInChildren<ScenePortal>(true);
            if (template == null) return;
            ScenePortal portal = Instantiate(template, maps[(int)room], true);
            portal.name = "Victory Return Portal";
            portal.transform.position = ClearLanding(Origin(room));
            portal.Configure("Town", "토벌 성공 · 마을 분수대로 귀환");
            victoryPortals[room] = portal;
        }
        private void ClearBattleTravel(GameArea room)
        {
            defeatEnds.Remove(room);
            if (victoryPortals.Remove(room, out var portal) && portal != null) Destroy(portal.gameObject);
        }

        private System.Collections.IEnumerator CreateCaveVictoryPortalAfterDeath()
        {
            yield return new WaitForSeconds(AbyssBossController.DeathDuration);
            if (CaveBossRoom != null && CaveBossRoom.Active && CaveBossRoom.Cleared &&
                Parties.RoomParty(GameArea.CaveFloor3) != 0)
                CreateVictoryPortal(GameArea.CaveFloor3);
        }

        private void TickCaveTravel(int party)
        {
            var members = Parties.Group(party).Where(p => p.Area.IsDungeon() && Actors.ContainsKey(p.Id)).ToArray();
            if (members.Length == 0) { EndCaveRun(); return; }
            if (members.Any(p => p.Alive)) { defeatEnds.Remove(GameArea.CaveFloor3); return; }
            // A simultaneous boss kill is a victory, including during its death animation.
            if (CaveBossRoom != null && CaveBossRoom.Cleared)
            {
                defeatEnds.Remove(GameArea.CaveFloor3);
                foreach (var member in members) Actors[member.Id].Health.Revive(.3f, 3);
                return;
            }
            if (!members.Any(p => p.Area == GameArea.CaveFloor3)) { EndCaveRun(); return; }
            if (!defeatEnds.TryGetValue(GameArea.CaveFloor3, out float until))
            {
                defeatEnds[GameArea.CaveFloor3] = Time.unscaledTime + 10;
                return;
            }
            if (Time.unscaledTime >= until) EndCaveRun();
        }
        private void TickBattleTravel()
        {
            foreach (GameArea room in GameAreas.BossRooms)
            {
                int party = Parties.RoomParty(room);
                if (party == 0) { defeatEnds.Remove(room); continue; }
                var fighting = Parties.Group(party).Where(p => p.Area == room && Actors.ContainsKey(p.Id)).ToArray();
                if (victoryPortals.TryGetValue(room, out var exit) && exit != null)
                {
                    // Simultaneous kill: victory takes precedence and the party can still use its exit.
                    if (fighting.Length > 0 && fighting.All(p => !p.Alive))
                        foreach (var member in fighting) Actors[member.Id].Health.Revive(.3f, 3);
                    continue;
                }
                if (!defeatEnds.TryGetValue(room, out float until))
                {
                    if (fighting.Length == 0 || fighting.Any(p => p.Alive)) continue;
                    defeatEnds[room] = Time.unscaledTime + 5;
                    (room == GameArea.WolfArena ? wolf : boss)?.SetSimulation(false);
                    continue;
                }
                if (Time.unscaledTime < until) continue;
                foreach (var member in fighting) ReturnToTown(member.Id);
                defeatEnds.Remove(room);
            }
        }
        internal float DefeatRemaining(GameArea room) => defeatEnds.TryGetValue(room.IsDungeon() ? GameArea.CaveFloor3 : room, out float end)
            ? Mathf.Max(0, end - Time.unscaledTime) : 0;
    }
}
