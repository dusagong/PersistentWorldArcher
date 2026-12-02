using PersistentWorld.Combat;
using UnityEngine;

namespace PersistentWorld.World
{
    // Restrict cave encounters to open chambers without changing field navigation.
    public sealed class CaveEnemyBounds : MonoBehaviour
    {
        public Rect Bounds { get; private set; }
        private bool configured;
        public void Configure(Rect worldBounds)
        {
            Bounds = new Rect(worldBounds.xMin + .65f, worldBounds.yMin + .65f,
                Mathf.Max(1, worldBounds.width - 1.3f), Mathf.Max(1, worldBounds.height - 1.3f));
            configured = true;
        }
        public bool Contains(Vector2 position) => !configured || Bounds.Contains(position);
        // Notice approaching players before they cross the movement leash. The monster itself stays inside Bounds.
        public bool CanDetect(Vector2 position) => !configured ||
            position.x >= Bounds.xMin - 5f && position.x <= Bounds.xMax + 5f &&
            position.y >= Bounds.yMin - 5f && position.y <= Bounds.yMax + 5f;
        public Transform NearestPlayer(Vector2 position)
        {
            var world = PersistentWorld.Networking.NetworkGameWorld.Instance;
            Transform nearest = null;
            float best = float.PositiveInfinity;
            if (world == null) return null;
            foreach (var actor in world.Actors.Values)
            {
                if (actor == null || actor.Health.IsDead || !CanDetect(actor.transform.position)) continue;
                float distance = ((Vector2)actor.transform.position - position).sqrMagnitude;
                if (distance >= best) continue;
                best = distance; nearest = actor.transform;
            }
            return nearest;
        }
        public Vector2 Limit(Vector2 position, Vector2 velocity)
        {
            if (!configured) return velocity;
            Vector2 next = position + velocity * Time.fixedDeltaTime;
            if (next.x < Bounds.xMin || next.x > Bounds.xMax) velocity.x = 0;
            if (next.y < Bounds.yMin || next.y > Bounds.yMax) velocity.y = 0;
            return Blocked(position, position + velocity.normalized * .6f) ? Vector2.zero : velocity;
        }
        public static bool Blocked(Vector2 from, Vector2 to)
        {
            foreach (RaycastHit2D hit in Physics2D.LinecastAll(from, to))
                if (hit.collider != null && hit.collider.GetComponentInParent<WorldObstacle>() != null) return true;
            return false;
        }
    }
}
