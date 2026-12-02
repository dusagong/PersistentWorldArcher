using System.Collections.Generic;
using PersistentWorld.Combat;
using UnityEngine;

namespace PersistentWorld.World
{
    [RequireComponent(typeof(Rigidbody2D), typeof(Health))]
    public sealed class CaveArmorEnemyController : MonoBehaviour, IMonsterAnimationSource
    {
        private enum State { Chase, Windup, Strike, Recover }
        [SerializeField] private float detectionRange = 10.5f;
        [SerializeField] private float moveSpeed = 2.4f;
        [SerializeField] private float attackRange = 3.1f;
        [SerializeField] private float attackAngle = 100f;
        [SerializeField] private int attackDamage = 24;
        [SerializeField] private float windupTime = .65f;
        [SerializeField] private float recoverTime = .75f;
        [SerializeField] private float attackCooldown = 1.55f;
        private const float StrikeTime = .3f;
        // Slam sheet attack frame 4 contacts the ground 0.14 seconds into the swing.
        private const float ContactTime = .14f;
        private Rigidbody2D body;
        private Health health;
        private SpriteRenderer visual;
        private CaveEnemyBounds bounds;
        private SkillIndicator warning;
        private State state;
        private float endsAt, readyAt, contactAt;
        private bool contacted;
        private Vector2 aim = Vector2.down;
        private MonsterHome home;

        public bool IsWindingUp => state == State.Windup;
        public bool IsStriking => state == State.Strike;
        public MonsterAnimPhase Phase => state == State.Windup ? MonsterAnimPhase.Windup :
            state == State.Strike ? MonsterAnimPhase.Attack : state == State.Recover ? MonsterAnimPhase.Recover : MonsterAnimPhase.Move;
        public float PhaseProgress => 1f - (endsAt - Time.time) /
            Mathf.Max(.01f, state == State.Windup ? windupTime : state == State.Strike ? StrikeTime : recoverTime);
        public Vector2 Facing => state == State.Chase ? body.linearVelocity : aim;

        private void Awake()
        { body = GetComponent<Rigidbody2D>(); health = GetComponent<Health>(); visual = GetComponent<SpriteRenderer>(); home = MonsterHome.Attach(gameObject); }

        private void FixedUpdate()
        {
            if (bounds == null) bounds = GetComponent<CaveEnemyBounds>();
            if (health.IsDead || GetComponent<CombatStatus>() is CombatStatus status && status.IsDisplaced)
            {
                if (state == State.Windup || state == State.Strike) Recover();
                if (health.IsDead) { ClearWarning(); body.linearVelocity = Vector2.zero; }
                return;
            }
            Transform player = bounds != null ? bounds.NearestPlayer(body.position) :
                PersistentWorld.Networking.NetworkGameWorld.Instance?.NearestLivingPlayer(body.position);
            if (player == null || Vector2.Distance(body.position, player.position) > detectionRange ||
                CaveEnemyBounds.Blocked(body.position, player.position))
            { ClearWarning(); state = State.Chase; contacted = false; home.Return(moveSpeed); return; }
            if (state != State.Chase)
            {
                body.linearVelocity = Vector2.zero;
                if (state == State.Strike && !contacted && Time.time >= contactAt) Contact();
                if (Time.time < endsAt) return;
                if (state == State.Windup) Strike();
                else if (state == State.Strike) Recover();
                else state = State.Chase;
                return;
            }
            Vector2 delta = (Vector2)player.position - body.position;
            if (delta.magnitude <= attackRange && Time.time >= readyAt)
            {
                aim = delta.sqrMagnitude > .01f ? delta.normalized : aim;
                state = State.Windup; endsAt = Time.time + windupTime; body.linearVelocity = Vector2.zero;
                warning = SkillIndicator.Create(new Color(1f, .3f, .15f, .95f));
                warning.transform.SetParent(transform, false);
                warning.Sector(body.position, aim, attackRange, attackAngle);
                var line = warning.GetComponent<LineRenderer>();
                line.startWidth = line.endWidth = .045f;
                line.sortingOrder = visual != null ? visual.sortingOrder - 1 : 9000;
                return;
            }
            Vector2 velocity = delta.magnitude > 1.1f ? delta.normalized * moveSpeed : Vector2.zero;
            body.linearVelocity = bounds != null ? bounds.Limit(body.position, velocity) : velocity;
        }

        private void Strike()
        {
            ClearWarning(); state = State.Strike; endsAt = Time.time + StrikeTime; readyAt = Time.time + attackCooldown;
            contacted = false; contactAt = Time.time + ContactTime;
        }

        private void Contact()
        {
            contacted = true;
            HitSpark.Spawn(body.position + aim * (attackRange * .72f), 1.8f,
                visual != null ? visual.sortingLayerID : 0, visual != null ? visual.sortingOrder + 2 : 10002);
            var hit = new HashSet<Health>();
            foreach (Collider2D collider in Physics2D.OverlapCircleAll(body.position, attackRange))
            {
                var target = collider.GetComponentInParent<Health>();
                if (target == null || target.Faction != Faction.Player || target.IsDead || !hit.Add(target)) continue;
                Vector2 point = collider.ClosestPoint(body.position), delta = point - body.position;
                if (Vector2.Angle(aim, delta) > attackAngle * .5f || CaveEnemyBounds.Blocked(body.position, point)) continue;
                target.TryDamage(attackDamage, Faction.Enemy, gameObject);
            }
        }

        private void Recover() { ClearWarning(); state = State.Recover; endsAt = Time.time + recoverTime; body.linearVelocity = Vector2.zero; }
        private void ClearWarning() { if (warning != null) Destroy(warning.gameObject); warning = null; }
        private void OnDisable() { ClearWarning(); if (body != null) body.linearVelocity = Vector2.zero; state = State.Chase; contacted = false; }
    }
}
