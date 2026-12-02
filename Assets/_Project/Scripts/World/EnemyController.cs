using PersistentWorld.Combat;
using UnityEngine;

namespace PersistentWorld.World
{
    [RequireComponent(typeof(Rigidbody2D), typeof(Health))]
    public sealed class EnemyController : MonoBehaviour
    {
        [SerializeField] private float detectionRange = 5f;
        [SerializeField] private float attackRange = 1f;
        [SerializeField] private float moveSpeed = 2.5f;
        [SerializeField] private int contactDamage = 8;
        [SerializeField] private float attackInterval = 1.5f;

        private Rigidbody2D body;
        private Health health;
        private Transform player;
        private float attackReadyAt;
        private MonsterHome home;

        private void Awake()
        {
            body = GetComponent<Rigidbody2D>();
            health = GetComponent<Health>();
            home = MonsterHome.Attach(gameObject);
        }

        private void FixedUpdate()
        {
            if (GetComponent<CombatStatus>() is CombatStatus status && status.IsDisplaced) return;
            if (health.IsDead)
            {
                body.linearVelocity = Vector2.zero;
                return;
            }

            if (PersistentWorld.Networking.NetworkGameWorld.Instance != null)
                player = PersistentWorld.Networking.NetworkGameWorld.Instance.NearestLivingPlayer(body.position);
            else if (player == null)
            {
                GameObject playerObject = GameObject.FindGameObjectWithTag("Player");
                player = playerObject == null ? null : playerObject.transform;
            }

            if (player == null || player.GetComponent<Health>() is Health target && target.IsDead)
            {
                home.Return(moveSpeed); return;
            }

            Vector2 delta = player.position - transform.position;
            float distance = delta.magnitude;
            if (distance > detectionRange)
            {
                home.Return(moveSpeed);
            }
            else if (distance > attackRange)
            {
                body.linearVelocity = delta.normalized * moveSpeed;
            }
            else
            {
                body.linearVelocity = Vector2.zero;
                TryAttack();
            }
        }

        private void TryAttack()
        {
            if (Time.time < attackReadyAt || player == null)
            {
                return;
            }

            Health playerHealth = player.GetComponent<Health>();
            if (playerHealth != null)
            {
                playerHealth.TryDamage(contactDamage, Faction.Enemy, gameObject);
                attackReadyAt = Time.time + attackInterval;
            }
        }
    }
}

