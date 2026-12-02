using UnityEngine;

namespace PersistentWorld.World
{
    // Remember the spawn before combat moves the monster. Returning never heals or creates loot.
    public sealed class MonsterHome : MonoBehaviour
    {
        private Rigidbody2D body;
        private Vector2 lastPosition;
        private float stalled;
        public Vector2 Position { get; private set; }
        private void Awake() { body = GetComponent<Rigidbody2D>(); Position = lastPosition = body.position; }
        public static MonsterHome Attach(GameObject owner) => owner.GetComponent<MonsterHome>() ?? owner.AddComponent<MonsterHome>();
        public void Return(float speed)
        {
            var world = PersistentWorld.Networking.NetworkGameWorld.Instance;
            Vector2 delta = Position - body.position;
            if ((body.position - lastPosition).sqrMagnitude < .00001f) stalled += Time.fixedDeltaTime; else stalled = 0;
            lastPosition = body.position;
            // Empty maps can reset immediately. On an occupied map, walk back; recover if scenery blocks the route.
            if ((world != null && world.NearestLivingPlayer(body.position) == null) || delta.magnitude <= speed * Time.fixedDeltaTime || stalled > 2)
            { body.position = Position; transform.position = Position; body.linearVelocity = Vector2.zero; stalled = 0; }
            else body.linearVelocity = delta.normalized * speed;
        }
    }
}
