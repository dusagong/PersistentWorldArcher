using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using PersistentWorld.Combat;
using PersistentWorld.Networking;
using PersistentWorld.Player;
using UnityEngine;

namespace PersistentWorld.World
{
    [RequireComponent(typeof(Health), typeof(AbyssBossAnimator))]
    public sealed class AbyssBossController : MonoBehaviour
    {
        public const int BaseHealth = 3200;
        public const float DeathDuration = 2.2f;
        public string DisplayName => "심연의 감시자";
        public string DisplayTitle => "깊은 동굴의 수문장";
        public string Portrait => "Abyss";
        public Health Health { get; private set; }
        public bool Active { get; private set; }
        public bool Cleared { get; private set; }
        public int CurrentPattern { get; private set; } = -1;
        public string Stage { get; private set; } = "Idle";
        public event Action<Health> Defeated;
        private AbyssBossAnimator art;
        private AbyssBossEffects fx;
        private Rigidbody2D body;
        private Rect arena;
        private Vector2 home;
        private ulong party;
        private float began, ended, echoAt;
        private float warningEnds;
        private CaveDungeonBossRoom room;
        private bool LocalPresentation => NetworkGameWorld.Instance == null || !NetworkGameWorld.Instance.enabled;
        public string Notice => CurrentPattern == 5 && (Stage == "Wind" || Stage == "Wind2")
            ? $"잔영 교대 {Mathf.Max(0, Mathf.CeilToInt(warningEnds - Time.time))}초\n푸른 잔영 안으로 이동하세요" : null;
        private bool preview;
        private ArcherController previewTarget;
        private readonly float[] readyAt = new float[5];
        private readonly List<ArcherController> targets = new();
        private readonly Dictionary<ArcherController, Tally> tallies = new();
        private readonly HashSet<Health> struck = new();
        private sealed class Tally { public int dealt, taken, deaths; }
        private static readonly float[] Scales = { 1, 1.4f, 1.8f, 2.2f };

        private void Awake()
        {
            Health = GetComponent<Health>(); art = GetComponent<AbyssBossAnimator>();
            body = GetComponent<Rigidbody2D>(); home = transform.position;
            room = GetComponentInParent<CaveDungeonBossRoom>();
            var identity = GetComponent<MonsterIdentity>() ?? gameObject.AddComponent<MonsterIdentity>();
            identity.Configure(MonsterKind.Boss);
            var status = GetComponent<CombatStatus>() ?? gameObject.AddComponent<CombatStatus>(); status.Immovable = true;
            fx = GetComponent<AbyssBossEffects>() ?? gameObject.AddComponent<AbyssBossEffects>();
            Health.KeepOnDeath(); Health.Invulnerable = true;
        }
        private void OnEnable()
        {
            if (Health == null) return;
            Health.Died += OnDeath; PersistentWorld.Combat.Health.DamageDealt += Count;
        }
        private void OnDisable()
        {
            if (Health != null) Health.Died -= OnDeath;
            PersistentWorld.Combat.Health.DamageDealt -= Count;
            StopAllCoroutines(); if (fx != null) fx.Clear();
        }
        public void BeginEncounter(ulong partyId, int partySize, Rect bounds)
        {
            if (Health == null) Awake();
            StopAllCoroutines(); fx.Clear();
            party = partyId; arena = bounds; home = bounds.center + Vector2.up;
            SetPosition(home); Active = true; Cleared = false; preview = false;
            Health.Configure(Faction.Enemy, Mathf.RoundToInt(BaseHealth * Scales[Mathf.Clamp(partySize, 1, 4) - 1]), false);
            Health.Invulnerable = true; tallies.Clear(); Array.Clear(readyAt, 0, readyAt.Length);
            foreach (Collider2D c in GetComponents<Collider2D>()) c.enabled = true;
            began = Time.time; ended = 0; echoAt = Time.time + 25;
            CurrentPattern = -1; Stage = "Intro";
            art.Play("tp_02", 18, 35, BossIntro.Duration);
            fx.Charge((Vector2)transform.position + Vector2.up * .7f, BossIntro.Duration);
            if (LocalPresentation) { BossIntro.Show(DisplayName, DisplayTitle, Portrait); WolfBossBar.Show(this); }
            StartCoroutine(Brain());
        }
        public void ResetEncounter()
        {
            StopAllCoroutines(); Active = Cleared = preview = false;
            if (fx != null) fx.Clear();
            if (Health != null) { Health.Configure(Faction.Enemy, BaseHealth, false); Health.Invulnerable = true; }
            if (art != null) { art.Visibility = true; art.Idle(); }
            if (body != null) body.linearVelocity = Vector2.zero;
            if (home != Vector2.zero) SetPosition(home);
            Stage = "Idle"; CurrentPattern = -1;
        }
        // Local visual validation only; there is no UI or network command exposing this method.
        public void PreviewPattern(int pattern, ArcherController target)
        {
            StopAllCoroutines(); fx.Clear(); preview = true; previewTarget = target;
            if (arena.width <= 0) arena = new Rect((Vector2)transform.position - new Vector2(9, 6), new Vector2(18, 12));
            Active = true; Cleared = false; Health.Invulnerable = false;
            StartCoroutine(Preview(Mathf.Clamp(pattern, 0, 5)));
        }
        private IEnumerator Preview(int pattern) { yield return Execute(pattern); art.Idle(); Stage = "Idle"; }
        private IEnumerator Brain()
        {
            yield return new WaitForSeconds(BossIntro.Duration);
            while (LocalPresentation && BossIntro.Active) yield return null;
            Health.Invulnerable = false; began = Time.time;
            while (Active && !Health.IsDead)
            {
                RefreshTargets();
                if (targets.Count == 0) { art.Idle(); yield return new WaitForSeconds(.2f); continue; }
                if (Time.time >= echoAt) { yield return Execute(5); echoAt = Time.time + 35; }
                else
                {
                    ArcherController target = Target();
                    float distance = Vector2.Distance(transform.position, target.transform.position);
                    int next = Choose(distance);
                    if (next < 0)
                    {
                        yield return Approach(.35f); continue;
                    }
                    yield return Execute(next);
                    // Deliberate readable links, never concurrent damage zones.
                    RefreshTargets(); target = Target();
                    if (target != null && next == 1 && Vector2.Distance(transform.position, target.transform.position) > 5 && Time.time >= readyAt[2])
                    { yield return new WaitForSeconds(.18f); yield return Execute(2); }
                    else if (target != null && next == 2 && Vector2.Distance(transform.position, target.transform.position) < 2.7f && Time.time >= readyAt[0])
                    { yield return new WaitForSeconds(.2f); yield return Execute(0); }
                }
                yield return Approach(.35f);
            }
        }
        private int Choose(float distance)
        {
            int chosen = -1; float total = 0;
            for (int i = 0; i < 5; i++)
            {
                if (i == CurrentPattern || Time.time < readyAt[i] || i == 0 && distance > 4.1f || i == 1 && distance > 6) continue;
                float weight = i == 3 ? (distance > 6 ? 4f : .45f) : i == 2 ? (distance > 4 ? 2.5f : .7f) : i == 4 ? 1.1f : 1.5f;
                total += weight; if (UnityEngine.Random.value * total < weight) chosen = i;
            }
            return chosen;
        }
        private IEnumerator Execute(int pattern)
        {
            RefreshTargets(); CurrentPattern = pattern; struck.Clear();
            if (pattern == 0) yield return Slash();
            else if (pattern == 1) yield return Bloom();
            else if (pattern == 2) yield return Pierce();
            else if (pattern == 3) yield return TeleportSlash();
            else if (pattern == 4) yield return Orb();
            else yield return Echo();
            if (pattern < 5) readyAt[pattern] = Time.time + new[] { 2f, 5f, 3.5f, 7f, 8f }[pattern];
            Stage = "Idle"; art.Idle();
        }
        private IEnumerator Approach(float seconds)
        {
            float until = Time.time + seconds;
            while (Time.time < until)
            {
                ArcherController target = Target();
                if (target != null)
                {
                    Vector2 delta = (Vector2)target.transform.position - (Vector2)transform.position;
                    if (delta.magnitude > 2.6f) { art.Walk(delta); SetPosition(Clamp((Vector2)transform.position + delta.normalized * (2.8f * Time.deltaTime))); }
                    else art.Idle();
                }
                yield return null;
            }
        }
        private Vector2 Aim() { var p = Target(); return p != null ? ((Vector2)p.transform.position - (Vector2)transform.position).normalized : Vector2.down; }
        private IEnumerator Slash()
        {
            Vector2 origin = transform.position, aim = Aim(); Stage = "Wind";
            art.Directional(false, aim, 0, .75f);
            var warning = fx.Cone(origin, aim, 3.3f, 140, .75f);
            // Only the first .30 seconds may follow the target. Hold both pose direction and telegraph afterwards.
            float end = Time.time + .3f;
            while (Time.time < end) { aim = Aim(); fx.Aim(warning, aim); yield return null; }
            art.Directional(false, aim, 0, .45f); yield return new WaitForSeconds(.45f);
            fx.Release(warning); Stage = "Hit"; art.Directional(false, aim, 1, .25f);
            fx.Slash(origin, aim, 3.3f, .3f); Sound(false);
            yield return new WaitForSeconds(.14f);
            Impact(.07f);
            DamageWhere(36, p => InCone((Vector2)p.transform.position - origin, aim, 3.3f, 70));
            yield return new WaitForSeconds(.11f);
            Stage = "Recover"; art.Directional(false, aim, 2, .55f); yield return new WaitForSeconds(.55f);
        }
        private IEnumerator Bloom()
        {
            Vector2 center = transform.position; Stage = "Wind";
            art.Play("at02_01", 0, 11, .85f);
            var ring = fx.Ring(center, 1.8f, 4.6f, .85f);
            yield return new WaitForSeconds(.85f); fx.Release(ring);
            Stage = "Hit"; art.Play("at02_01", 12, 25, .3f); Sound(true);
            for (int i = 0; i < 14; i++)
            {
                float angle = i * Mathf.PI * 2 / 14;
                fx.Eruption(center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * 3.15f, 3.3f, .75f);
            }
            yield return new WaitForSeconds(.12f);
            Impact(.12f, .04f);
            DamageWhere(40, p => { float d = Vector2.Distance(p.transform.position, center); return d >= 1.8f && d <= 4.6f; });
            yield return new WaitForSeconds(.18f);
            Stage = "Recover"; art.Play("at02_01", 25, 0, .65f); yield return new WaitForSeconds(.65f);
        }
        private IEnumerator Pierce()
        {
            Vector2 origin = transform.position, aim = Aim(); Stage = "Wind";
            art.Directional(true, aim, 0, .8f);
            var warning = fx.Lane(origin, aim, 9, 1.5f, .8f);
            float end = Time.time + .35f;
            while (Time.time < end) { aim = Aim(); fx.Aim(warning, aim); yield return null; }
            art.Directional(true, aim, 0, .45f); yield return new WaitForSeconds(.45f);
            fx.Release(warning); float length = RayLength(origin, aim, 9);
            Stage = "Hit"; art.Directional(true, aim, 1, .3f); Sound(false);
            fx.Thrust(origin, aim, length, .48f);
            Impact(.08f);
            float beganHit = Time.time;
            while (Time.time - beganHit < .22f)
            {
                float reach = length * Mathf.Clamp01((Time.time - beganHit) / .18f);
                DamageWhere(42, p => InLane((Vector2)p.transform.position - origin, aim, reach, .75f));
                yield return null;
            }
            Stage = "Recover"; art.Directional(true, aim, 2, .65f); yield return new WaitForSeconds(.65f);
        }
        private IEnumerator TeleportSlash()
        {
            Stage = "Wind"; Vector2 before = transform.position;
            art.Play("tp_02", 0, 12, .4f); fx.Burst(before + Vector2.up, 2.5f, .6f);
            yield return new WaitForSeconds(.4f);
            Health.Invulnerable = true; art.Play("tp_02", 13, 18, .35f);
            Vector2 destination = TeleportDestination();
            var marker = fx.Ring(destination, .2f, 1.1f, .75f);
            fx.Ghost(destination, .75f, .45f);
            yield return new WaitForSeconds(.35f);
            SetPosition(destination); art.Play("tp_02", 19, 35, .45f); fx.Release(marker);
            yield return new WaitForSeconds(.45f); Health.Invulnerable = false;
            yield return Slash();
        }
        private Vector2 TeleportDestination()
        {
            var p = Target(); if (p == null) return Clamp(arena.center);
            Vector2 target = p.transform.position;
            Vector2 away = ((Vector2)transform.position - target).normalized;
            for (int i = 0; i < 8; i++)
            {
                Vector2 direction = Quaternion.Euler(0, 0, i * 45) * away;
                Vector2 position = Clamp(target + direction * 3.1f);
                if (Vector2.Distance(position, target) >= 2.6f && !Physics2D.OverlapCircleAll(position, .75f).Any(c => !c.isTrigger && c.GetComponentInParent<Health>() == null)) return position;
            }
            return Clamp(transform.position);
        }
        private IEnumerator Orb()
        {
            Stage = "Wind"; art.Play("debuff_03", 0, 35, .95f);
            fx.Charge((Vector2)transform.position + Vector2.up * 1.3f, .95f);
            yield return new WaitForSeconds(.95f);
            Stage = "Hit"; Vector2 aim = Aim(); art.Play("at02_01", 9, 18, .25f);
            AbyssOrb orb = AbyssOrb.Create(this, fx, (Vector2)transform.position + aim * 1.1f, aim, arena);
            Sound(true); yield return new WaitForSeconds(.25f);
            art.Play("debuff_03", 35, 0, .65f); Stage = "Recover";
            while (orb != null && orb.Alive) yield return null;
            yield return new WaitForSeconds(.55f);
        }
        private IEnumerator Echo()
        {
            fx.Clear(); Stage = "Wind"; SetPosition(Clamp(arena.center + Vector2.up));
            Vector2 a = arena.center + Vector2.left * 3.2f, b = arena.center + Vector2.right * 3.2f;
            if (Target() != null && Target().transform.position.x > arena.center.x) { Vector2 t = a; a = b; b = t; }
            art.Play("debuff_03", 0, 35, 3.2f);
            fx.Ghost(a, 3.2f, .7f); fx.Ghost(b, 5.2f, .25f);
            fx.Protection(a, 2.4f, 3.2f); fx.DangerFloor(arena, a, 2.4f, 3.2f);
            warningEnds = Time.time + 3.2f;
            yield return new WaitForSeconds(3.2f);
            Stage = "Hit"; Sound(true); fx.FloorImpact(arena, a, 2.4f);
            Impact(.18f, .06f);
            DamageWhere(48, p => Vector2.Distance(p.transform.position, a) > 2.4f);
            Stage = "Wind2"; art.Play("debuff_03", 24, 35, 2f, true);
            fx.Protection(b, 2.4f, 2f); fx.Ghost(b, 2f, .8f); fx.DangerFloor(arena, b, 2.4f, 2f);
            warningEnds = Time.time + 2f;
            yield return new WaitForSeconds(2f);
            struck.Clear(); Stage = "Hit2"; Sound(true); fx.FloorImpact(arena, b, 2.4f);
            Impact(.18f, .06f);
            DamageWhere(48, p => Vector2.Distance(p.transform.position, b) > 2.4f);
            Stage = "Recover"; art.Play("debuff_03", 35, 0, 1f); yield return new WaitForSeconds(1f);
        }
        public void OrbImpact(Vector2 center)
        {
            Impact(.14f, .04f);
            struck.Clear(); DamageWhere(52, p => Vector2.Distance(p.transform.position, center) <= 1.8f);
        }
        private void DamageWhere(int damage, Func<ArcherController, bool> inside)
        {
            RefreshTargets();
            foreach (var p in targets)
            {
                if (p.Health.IsDead || p.IsDashing || struck.Contains(p.Health) || !inside(p) || !ClearLine(transform.position, p.transform.position)) continue;
                struck.Add(p.Health); p.Health.TryDamage(damage, Faction.Enemy, gameObject);
                fx.Burst((Vector2)p.transform.position + Vector2.up * .4f, .9f, .3f);
            }
        }
        private void RefreshTargets()
        {
            targets.Clear();
            if (preview && previewTarget != null) { if (!previewTarget.Health.IsDead) targets.Add(previewTarget); return; }
            var world = NetworkGameWorld.Instance;
            if (world != null)
            {
                foreach (var pair in world.Actors)
                    if (world.Parties.Members.TryGetValue(pair.Key, out PartyMember member) && member.Party == (int)party && member.Area == GameArea.CaveFloor3 && pair.Value != null && !pair.Value.Health.IsDead)
                        targets.Add(pair.Value);
            }
            else foreach (var p in FindObjectsByType<ArcherController>(FindObjectsSortMode.None))
                if (!p.Health.IsDead && arena.Contains(p.transform.position)) targets.Add(p);
        }
        private ArcherController Target()
        {
            ArcherController best = null; float nearest = float.MaxValue;
            foreach (var p in targets) { if (p == null || p.Health.IsDead) continue; float d = ((Vector2)p.transform.position - (Vector2)transform.position).sqrMagnitude; if (d < nearest) { best = p; nearest = d; } }
            return best;
        }
        private Vector2 Clamp(Vector2 p)
        {
            p = new(Mathf.Clamp(p.x, arena.xMin + 1.3f, arena.xMax - 1.3f), Mathf.Clamp(p.y, arena.yMin + 1.3f, arena.yMax - 1.3f));
            if (room != null && room.walkableFloor != null && !room.walkableFloor.OverlapPoint(p))
            {
                Vector2 edge = room.walkableFloor.ClosestPoint(p);
                p = edge + (arena.center - edge).normalized * 1.1f;
            }
            return p;
        }
        private void SetPosition(Vector2 p) { transform.position = p; if (body != null) { body.position = p; body.linearVelocity = Vector2.zero; } }
        private float RayLength(Vector2 origin, Vector2 direction, float length)
        {
            foreach (RaycastHit2D hit in Physics2D.RaycastAll(origin, direction, length))
                if (!hit.collider.isTrigger && hit.collider.GetComponentInParent<Health>() == null) length = Mathf.Min(length, hit.distance);
            return length;
        }
        private bool ClearLine(Vector2 a, Vector2 b) => RayLength(a, (b - a).normalized, Vector2.Distance(a, b)) >= Vector2.Distance(a, b) - .05f;
        public static bool InCone(Vector2 offset, Vector2 aim, float radius, float halfAngle) => offset.magnitude <= radius && (offset.sqrMagnitude < .01f || Vector2.Angle(offset, aim) <= halfAngle);
        public static bool InLane(Vector2 offset, Vector2 aim, float length, float halfWidth) => Vector2.Dot(offset, aim) >= 0 && Vector2.Dot(offset, aim) <= length && Mathf.Abs(offset.x * aim.y - offset.y * aim.x) <= halfWidth;
        private void Sound(bool magic) { if (!Application.isBatchMode) { if (magic) GameAudio.Action(true); else GameAudio.Attack(CharacterClass.Warrior); } }
        private void Impact(float magnitude, float flash = 0)
        {
            Vector2 p = transform.position;
            if (LocalPresentation) { CameraFollow.Shake(magnitude, .2f); if (flash > 0) ScreenFlash.Show(flash); return; }
            if (!WolfFxNet.Send(WolfFxNet.Shake, p, Vector2.zero, magnitude, .2f)) CameraFollow.Shake(magnitude, .2f);
            if (flash > 0 && !WolfFxNet.Send(WolfFxNet.Flash, p, Vector2.zero, flash)) ScreenFlash.Show(flash);
        }
        private void OnDeath(Health dead)
        {
            if (!Active || Cleared) return;
            ended = Time.time; Cleared = true; Active = false; StopAllCoroutines(); fx.Clear();
            Health.Invulnerable = true; Stage = "Death"; art.Play("at02_01", 25, 0, .7f);
            fx.Charge((Vector2)transform.position + Vector2.up, .9f); Impact(.1f);
            Defeated?.Invoke(dead); StartCoroutine(FinishDeath());
        }
        private IEnumerator FinishDeath()
        {
            yield return new WaitForSeconds(.7f);
            art.Play("tp_02", 0, 18, 1.1f);
            fx.Burst((Vector2)transform.position + Vector2.up, 4.5f, .9f); Impact(.2f, .1f); Sound(true);
            yield return new WaitForSeconds(1.1f); art.Visibility = false;
            foreach (Collider2D c in GetComponents<Collider2D>()) c.enabled = false;
            yield return new WaitForSeconds(.4f);
            if (LocalPresentation && !Application.isBatchMode)
                BossResultView.ShowOffline(BuildResult(p => (0UL, "플레이어")));
        }
        private void Count(Health target, int amount, GameObject source)
        {
            if (!Active || amount <= 0) return;
            if (target == Health)
            {
                art.Flash();
                var p = source != null ? source.GetComponentInParent<ArcherController>() : null;
                if (p != null) TallyOf(p).dealt += amount;
            }
            else if (target.Faction == Faction.Player && arena.Contains(target.transform.position))
            {
                var p = target.GetComponent<ArcherController>(); if (p == null) return;
                var tally = TallyOf(p); tally.taken += amount; if (target.IsDead) tally.deaths++;
            }
        }
        private Tally TallyOf(ArcherController p) { if (!tallies.TryGetValue(p, out var t)) tallies[p] = t = new Tally(); return t; }
        public BossResultFrame BuildResult(Func<ArcherController, (ulong id, string name)> identify, IEnumerable<ArcherController> participants = null)
        {
            if (participants != null) foreach (var p in participants) if (p != null) TallyOf(p);
            var rows = new List<BossResultRow>();
            foreach (var pair in tallies)
            {
                if (pair.Key == null) continue; var who = identify(pair.Key);
                rows.Add(new BossResultRow { id = who.id, name = who.name, character = (int)pair.Key.Loadout.Class, damage = pair.Value.dealt, taken = pair.Value.taken, deaths = pair.Value.deaths });
            }
            return new BossResultFrame { boss = DisplayName, seconds = (ended > 0 ? ended : Time.time) - began, rows = rows.OrderByDescending(r => r.damage).ToArray() };
        }
    }
}
