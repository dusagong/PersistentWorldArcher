using PersistentWorld.Combat;
using PersistentWorld.Player;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PersistentWorld.World
{
    // A destructible hostile object, not a normal monster and not a reflecting player projectile.
    public sealed class AbyssOrb : MonoBehaviour
    {
        private AbyssBossController owner;
        private AbyssBossEffects effects;
        private Vector2 direction;
        private Rect arena;
        private float spawned;
        private SpriteRenderer visual;
        public bool Alive { get; private set; }
        public static AbyssOrb Create(AbyssBossController owner, AbyssBossEffects effects, Vector2 at, Vector2 direction, Rect bounds)
        {
            var obj = new GameObject("심연의 구체"); SceneManager.MoveGameObjectToScene(obj, owner.gameObject.scene); obj.transform.position = at;
            var health = obj.AddComponent<Health>(); health.Configure(Faction.Enemy, 30, false);
            obj.AddComponent<MonsterIdentity>().Configure(MonsterKind.None);
            var circle = obj.AddComponent<CircleCollider2D>(); circle.radius = .55f; circle.isTrigger = true;
            var body = obj.AddComponent<Rigidbody2D>(); body.bodyType = RigidbodyType2D.Kinematic; body.gravityScale = 0;
            var orb = obj.AddComponent<AbyssOrb>(); orb.owner = owner; orb.effects = effects; orb.direction = direction; orb.arena = bounds;
            orb.spawned = Time.time; orb.Alive = true; orb.visual = effects.Orb(at); health.Died += orb.DestroyedByPlayer; effects.Track(orb);
            return orb;
        }
        private void Update()
        {
            if (!Alive) return;
            if (owner == null || !owner.Active || owner.Cleared) { Cancel(); return; }
            Vector2 p = transform.position, next = p + direction * (4.5f * Time.deltaTime);
            foreach (RaycastHit2D hit in Physics2D.CircleCastAll(p, .55f, direction, Vector2.Distance(p, next)))
            {
                if (hit.collider.gameObject == gameObject || hit.collider.GetComponentInParent<AbyssBossController>() == owner) continue;
                var player = hit.collider.GetComponentInParent<ArcherController>();
                if (player != null && !player.Health.IsDead && !player.IsDashing) { Explode(hit.centroid); return; }
                if (!hit.collider.isTrigger && hit.collider.GetComponentInParent<Health>() == null) { Explode(p); return; }
            }
            transform.position = next; if (visual != null) visual.transform.position = next;
            if (!arena.Contains(next) || Time.time - spawned >= 2.4f) Explode(next);
        }
        private void DestroyedByPlayer(Health h) { if (!Alive) return; effects.Burst(transform.position, 1.3f, .35f); Cancel(); }
        private void Explode(Vector2 p)
        {
            if (!Alive) return;
            effects.Burst(p, 3.6f, .65f); owner.OrbImpact(p); Cancel();
        }
        public void Cancel() { Alive = false; if (effects != null) effects.Release(visual); gameObject.SetActive(false); Destroy(gameObject); }
    }
}
