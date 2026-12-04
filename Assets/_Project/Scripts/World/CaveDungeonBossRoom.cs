using System;
using PersistentWorld.Combat;
using PersistentWorld.Networking;
using UnityEngine;

namespace PersistentWorld.World
{
    // One encounter inside the shared three-floor run. Retreat never resets earlier floors.
    public sealed class CaveDungeonBossRoom : MonoBehaviour
    {
        public AbyssBossController boss;
        public Vector2 arenaSize = new Vector2(22, 14);
        public PolygonCollider2D walkableFloor;
        public Transform arenaCenter;
        public bool Active { get; private set; }
        public bool Cleared { get; private set; }
        public int PartySize { get; private set; }
        public bool Ready => boss != null && boss.GetComponent<Health>() != null &&
            arenaSize.x > 0 && arenaSize.y > 0;
        public event Action<Health> Defeated;

        private void Awake() => RefreshFloorBoundary();

        // Trace the inner, ground-level wall edge, not the top or outside silhouette.
        // Coordinates are native pixels of Chamber.png (1448 x 1086, origin top-left).
        // The central veins/paving are flat floor; only this closed perimeter blocks movement.
        public static Vector2[] CreateFloorBoundary()
        {
            Vector2[] pixels = {
                new(190,355), new(260,326), new(337,307), new(380,304),
                new(431,320), new(480,324), new(527,308), new(578,313),
                new(618,314), new(651,324), new(698,313), new(742,319),
                new(775,335), new(816,329), new(849,346), new(885,329),
                new(942,326), new(987,313), new(1028,300), new(1072,313),
                new(1121,330), new(1163,345), new(1204,369), new(1248,390),
                new(1262,421), new(1247,462), new(1215,480), new(1200,516),
                new(1188,545), new(1174,588), new(1185,605), new(1221,617),
                new(1234,644), new(1271,660), new(1280,706), new(1272,728),
                new(1288,749), new(1281,800), new(1266,831), new(1237,860),
                new(1210,880), new(1177,899), new(1142,906), new(1121,922),
                new(1082,931), new(1065,949), new(1035,966), new(997,968),
                new(950,953), new(908,943), new(875,931), new(837,934),
                new(820,911), new(795,910), new(801,948), new(817,967),
                new(816,1000), new(784,1024), new(746,1040), new(697,1042),
                new(652,1027), new(634,1009), new(631,983), new(648,962),
                new(656,934), new(652,917), new(626,909), new(614,928),
                new(584,932), new(552,951), new(524,938), new(492,943),
                new(457,949), new(428,958), new(402,948), new(372,932),
                new(343,934), new(315,909), new(287,910), new(244,890),
                new(220,853), new(192,808), new(168,797), new(140,753),
                new(125,716), new(120,700), new(124,675), new(118,663),
                new(128,637), new(142,620), new(143,593), new(169,579),
                new(193,571), new(193,548), new(181,537), new(190,512),
                new(193,492), new(179,480), new(182,456), new(195,451),
                new(198,426), new(177,400), new(174,379)
            };
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = new Vector2((pixels[i].x / 1448f - .5f) * (1440f / 54f),
                    (660f / 1080f - pixels[i].y / 1086f) * 20f);
            return pixels;
        }

        public void RefreshFloorBoundary()
        {
            if (walkableFloor == null) return;
            Vector2[] points = CreateFloorBoundary();
            walkableFloor.pathCount = 1;
            walkableFloor.SetPath(0, points);
            var wall = transform.Find("Authored Floor Boundary")?.GetComponent<EdgeCollider2D>();
            if (wall == null) return;
            var closed = new Vector2[points.Length + 1];
            Array.Copy(points, closed, points.Length);
            closed[points.Length] = points[0];
            wall.points = closed;
            wall.adjacentStartPoint = points[points.Length - 1];
            wall.adjacentEndPoint = points[1];
            wall.useAdjacentStartPoint = wall.useAdjacentEndPoint = true;
            // Preserve enabled states: the network world controls server/client physics.
        }

        public void StartRun(ulong partyId, int partySize)
        {
            if (!NetworkGameWorld.IsServerWorld || !Ready || Active) return;
            ResetRun();
            RefreshFloorBoundary();
            PartySize = Mathf.Clamp(partySize, 1, PartyState.Capacity);
            boss.Defeated += OnDefeated;
            Active = true;
            boss.GetComponent<ServerWorldEntity>()?.SetSimulation(true);
            Vector2 center = arenaCenter != null ? (Vector2)arenaCenter.position : (Vector2)transform.position;
            boss.BeginEncounter(partyId, PartySize, new Rect(center - arenaSize * .5f, arenaSize));
        }

        public void ResetRun()
        {
            Active = Cleared = false; PartySize = 0;
            if (boss == null) return;
            boss.Defeated -= OnDefeated;
            boss.ResetEncounter();
            boss.GetComponent<ServerWorldEntity>()?.SetSimulation(false);
        }

        private void OnDefeated(Health health)
        {
            if (!NetworkGameWorld.IsServerWorld || !Active || Cleared) return;
            Cleared = true; // Latch before notifying: result and personal reward are issued once.
            Defeated?.Invoke(health);
        }

        private void OnDestroy()
        {
            if (boss != null) boss.Defeated -= OnDefeated;
        }
    }
}
