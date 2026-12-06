using System.Collections;
using System.Collections.Generic;
using PersistentWorld.Combat;
using PersistentWorld.Core;
using UnityEngine;

namespace PersistentWorld.World
{
    // 보스 (기획서 기준)
    // - 일반 패턴 6종(돌진, 탄막, 유도탄, 지진, 전염탄, 지진 파동)을 patternInterval(3초)마다 랜덤으로 재생한다.
    //   돌진이 벽에 부딪히면 천장에서 바위가 떨어진다.
    //   패턴마다 점수(weight*)를 주고 점수에 비례해 뽑는다. 돌진은 chargeMinDistance보다 먼 사람이 있을 때만(점수 ×farChargeBonus),
    //   지진은 quakeTriggerDistance 안에 사람이 있을 때만(점수 ×nearEarthquakeBonus). 직전 패턴은 빼고, 그 전 패턴은 점수를 줄인다.
    // - 패턴 사이에는 가까운 플레이어와 거리를 두며 천천히 움직인다.
    // - HP가 phaseTwoHealthRatio 이하가 되면 페이즈 전환 패턴(20초, 조각상 4개, 십자가 안전지대, 즉사기) 후 2페이즈로 들어간다.
    // - 피해가 들어가는 범위는 BossTelegraph로 먼저 빨갛게 보여 준다.
    // - BossSpriteAnimator가 붙어 있으면 패턴 타이밍에 맞춰 그림 동작을 지시하고 탄 그림을 바꾼다. 판정·타이밍은 그림과 무관하다.
    [RequireComponent(typeof(Health))]
    public sealed class BossController : MonoBehaviour
    {
        private enum Pattern { Charge, Barrage, Homing, Earthquake, Debuff, QuakeRings }
        private static readonly int PatternCount = System.Enum.GetValues(typeof(Pattern)).Length;
        public enum TestStartPhase { Phase1, PhaseTransition, Phase2 }

        private const float PlayerRadius = .3f;
        // 돌진 자국: 2유닛마다 작은 돌·흙 튐, 돌조각은 1.5초 남았다가 사라진다 (온라인 전송 개수 한도를 고려해 적게 둔다)
        private const float ChargeRubbleSpacing = 2f, ChargeRubbleLinger = 1.5f;

        [Header("등장")]
        [SerializeField, Tooltip("보스 등장 연출에 뜨는 이름")] private string displayName = "이끼 석상 골렘";
        [SerializeField, Tooltip("이름 위에 작게 뜨는 칭호")] private string displayTitle = "잊힌 유적의 수호자";
        [SerializeField, Tooltip("등장 연출 얼굴 그림 (Resources/Boss/Portraits/ 안의 파일 이름)")] private string portrait = "Golem";
        public string DisplayName => displayName;
        public string Portrait => portrait;
        public string DisplayTitle => displayTitle;

        // ---------- 딜량표 ----------
        // 플레이어별로 보스에게 준 피해, 전투 중 받은 피해, 쓰러진 횟수를 모은다. 보스가 쓰러지면 결과창에 쓴다.
        private sealed class Tally { public int Dealt, Taken, Deaths; }
        private readonly Dictionary<PersistentWorld.Player.ArcherController, Tally> tallies = new Dictionary<PersistentWorld.Player.ArcherController, Tally>();
        private float engagedAt = -1f;
        public float FightSeconds => engagedAt < 0 ? 0f : Time.time - engagedAt;

        private void Count(Health target, int amount, GameObject source)
        {
            if (health == null || amount <= 0) return;
            if (target == health)
            {
                var attacker = source != null ? source.GetComponentInParent<PersistentWorld.Player.ArcherController>() : null;
                if (attacker != null) TallyOf(attacker).Dealt += amount;
                return;
            }
            if (engagedAt < 0 || health.IsDead || target.Faction != Faction.Player) return;
            var player = target.GetComponent<PersistentWorld.Player.ArcherController>();
            if (player == null || !PersistentWorld.Networking.NetworkGameWorld.SameArea(player.transform.position, transform.position)) return;
            Tally tally = TallyOf(player);
            tally.Taken += amount;
            if (target.IsDead) tally.Deaths++;
        }

        private Tally TallyOf(PersistentWorld.Player.ArcherController player)
        {
            if (!tallies.TryGetValue(player, out Tally tally)) tallies[player] = tally = new Tally();
            return tally;
        }

        // 결과표를 만든다. identify가 각 플레이어의 번호·이름을 정한다. participants는 피해를 못 줬어도 표에 넣을 사람들.
        public PersistentWorld.Networking.BossResultFrame BuildResult(System.Func<PersistentWorld.Player.ArcherController, (ulong id, string name)> identify,
            IEnumerable<PersistentWorld.Player.ArcherController> participants = null)
        {
            if (participants != null) foreach (var player in participants) if (player != null) TallyOf(player);
            var rows = new List<PersistentWorld.Networking.BossResultRow>();
            foreach (var pair in tallies)
            {
                if (pair.Key == null) continue;
                (ulong id, string name) = identify(pair.Key);
                rows.Add(new PersistentWorld.Networking.BossResultRow
                {
                    id = id, name = name, character = (int)pair.Key.Loadout.Class,
                    damage = pair.Value.Dealt, taken = pair.Value.Taken, deaths = pair.Value.Deaths
                });
            }
            rows.Sort((a, b) => b.damage.CompareTo(a.damage));
            return new PersistentWorld.Networking.BossResultFrame { boss = displayName, seconds = FightSeconds, rows = rows.ToArray() };
        }

        [Header("테스트")]
        [SerializeField, Tooltip("테스트용. 실제 씬에서는 Phase1로 둘 것. PhaseTransition = 바로 페이즈 전환 시작, Phase2 = 전환 없이 2페이즈부터")]
        private TestStartPhase testStartPhase = TestStartPhase.Phase1;

        [Header("아레나 (보스 이동 가능 범위)")]
        [SerializeField] private Vector2 arenaCenter = Vector2.zero;
        [SerializeField] private Vector2 arenaHalfSize = new Vector2(8.6f, 4.6f);

        [Header("진행")]
        [SerializeField] private float patternInterval = 3f;
        [SerializeField] private float moveSpeed = 2.2f;
        [SerializeField] private float preferredDistance = 4.5f;
        [SerializeField, Range(.1f, .9f)] private float phaseTwoHealthRatio = .5f;
        [SerializeField] private Color phaseTwoColor = new Color(.95f, .1f, .4f);

        [Header("2페이즈 난이도 (돌진 경로 경고 시간은 1·2페이즈 동일)")]
        [SerializeField, Tooltip("2페이즈 패턴 간격(초)")] private float phaseTwoPatternInterval = 2.2f;
        [SerializeField, Tooltip("2페이즈 이동·돌진·탄 속도 배율")] private float phaseTwoSpeedMultiplier = 1.4f;
        [SerializeField, Tooltip("2페이즈 경고 시간 배율 (돌진 경로 제외)")] private float phaseTwoWarnMultiplier = .7f;

        [Header("패턴 고르기 (점수에 비례해 뽑는다)")]
        [SerializeField, Tooltip("탄막(+마지막 큰 한 방) 기본 점수")] private float weightBarrage = 1.2f;
        [SerializeField, Tooltip("전염탄 기본 점수")] private float weightInfection = 1.2f;
        [SerializeField, Tooltip("유도탄 기본 점수")] private float weightHoming = 1f;
        [SerializeField, Tooltip("3단 내려찍기 기본 점수 (전염 지대가 깔려 있으면 안 나온다)")] private float weightQuakeRings = 1f;
        [SerializeField, Tooltip("지진(점프 내려찍기) 기본 점수 (가까운 사람이 quakeTriggerDistance 안에 있을 때만)")] private float weightEarthquake = 1f;
        [SerializeField, Tooltip("돌진 기본 점수 (chargeMinDistance보다 먼 사람이 있을 때만)")] private float weightCharge = 1f;
        [SerializeField, Tooltip("가까운 사람이 있을 때 지진 점수 배율")] private float nearEarthquakeBonus = 2f;
        [SerializeField, Tooltip("멀리 떨어진 사람이 있을 때 돌진 점수 배율")] private float farChargeBonus = 1.8f;
        [SerializeField, Tooltip("전염 지대가 이미 깔려 있을 때 전염탄 점수 배율")] private float infectionActiveScale = .3f;
        [SerializeField, Tooltip("그 전전 패턴(직전 바로 앞) 점수 배율. 직전 패턴은 0")] private float previousPatternScale = .5f;

        [Header("돌진")]
        [SerializeField, Tooltip("이 거리보다 멀리 있는 플레이어가 있을 때만 돌진하고, 그중 한 명을 노린다")]
        private float chargeMinDistance = 5.5f;
        [SerializeField] private float chargeWarnTime = .5f;
        [SerializeField, Range(0f, 1f)] private float chargePathAlpha = .4f;
        [SerializeField] private float chargeSpeed = 28f;
        [SerializeField] private float chargeWidth = 1.8f;
        [SerializeField] private int chargeDamage = 22;
        [SerializeField] private int phaseTwoChargeCount = 3;
        [SerializeField, Tooltip("벽에 튕겨 나갈 때 벽면과 이루는 최소 각도. 벽을 타고 미끄러지지 않게 한다.")]
        private float minBounceAngle = 25f;
        [SerializeField, Tooltip("튕길 때 반사 각도에서 이 범위 안의 방향 중 이전 경로와 덜 겹치고 플레이어를 지나가는 쪽을 고른다")]
        private float bounceSearchAngle = 70f;

        [Header("탄막")]
        [SerializeField] private int barrageDamage = 10;
        [SerializeField] private float barrageSpeed = 7.5f;
        [SerializeField] private float barrageWarnTime = .4f;
        [SerializeField] private float barrageVolleyInterval = .45f;
        [SerializeField] private int phaseOneVolleys = 3;
        [SerializeField] private float phaseOneSpread = 20f;
        [SerializeField] private int phaseTwoVolleys = 4;
        [SerializeField] private float phaseTwoSpread = 30f;

        [Header("유도탄")]
        [SerializeField] private int homingDamage = 15;
        [SerializeField, Tooltip("일반 플레이어 이동 속도와 동일 (ArcherController moveSpeed = 4)")]
        private float homingSpeed = 4f;
        [SerializeField] private float homingLifetime = 5f;
        [SerializeField] private float homingExplosionRadius = 1f;

        [Header("지진")]
        [SerializeField] private float quakeRadius = 4.5f;
        [SerializeField, Tooltip("플레이어가 이 거리 안에 있을 때만 지진을 쓴다. 평소 유지 거리(preferredDistance)보다 크게 둘 것. 작으면 보스가 물러나서 거의 나오지 않는다")]
        private float quakeTriggerDistance = 5f;
        [SerializeField, Tooltip("지진 때 슬라임처럼 뛰어오르는 높이")] private float quakeJumpHeight = 1.6f;
        [SerializeField] private float quakeWarnTime = 1.5f;
        [SerializeField] private int quakeDamage = 18;
        [SerializeField, Tooltip("내려찍을 때 흙과 함께 튀는 돌 조각 그림 (비우면 흙덩이만)")] private Sprite[] quakeDebrisSprites;
        // 온라인 클라이언트가 서버 신호로 돌 조각을 직접 그릴 때 같은 그림을 쓴다
        public Sprite[] QuakeDebris => quakeDebrisSprites;
        [SerializeField, Tooltip("내려찍을 때 화면 흔들림 세기 (0이면 끔)")] private float quakeShake = .45f;

        [Header("탄막 마지막 한 방 (정조준 대포알)")]
        [SerializeField, Tooltip("조준선이 멈춘 뒤 발사까지(초). 이때 피한다. 2페이즈는 70%. 조준선은 작은 탄을 쏘는 동안 따라온다")] private float bigShotLockTime = .35f;
        [SerializeField, Tooltip("대포알 반지름 (조준선 굵기 = 지름)")] private float bigShotRadius = .55f;
        [SerializeField, Tooltip("대포알 속도. 2페이즈는 1.2배")] private float bigShotSpeed = 14f;
        [SerializeField, Tooltip("맞거나 벽에 닿아 터지는 폭발 반지름")] private float bigShotBlastRadius = 1.5f;
        [SerializeField, Tooltip("폭발 피해")] private int bigShotDamage = 24;

        [Header("전염탄 (한 명을 노려 전염 지대를 만든다)")]
        [SerializeField, Tooltip("원이 노린 사람을 따라다니는 시간(초). 2페이즈는 경고 배율이 붙는다")] private float infectionLockTime = 2.2f;
        [SerializeField, Tooltip("대포에서 쏜 포탄이 포물선을 그려 떨어지기까지(초)")] private float infectionFlightTime = 1.1f;
        [SerializeField, Tooltip("전염 지대 반지름 (착탄 폭발 범위도 같다)")] private float infectionRadius = 3.5f;
        [SerializeField, Tooltip("착탄 폭발 피해")] private int infectionBlastDamage = 20;
        [SerializeField, Tooltip("전염 지대가 남아 있는 시간(초)")] private float infectionDuration = 8f;
        [SerializeField, Tooltip("전염 지대 위에 있을 때 틱 피해 (디버프 상태라 실제로는 2배)")] private int infectionTickDamage = 3;
        [SerializeField, Tooltip("틱 간격(초)")] private float infectionTickInterval = .5f;
        [SerializeField, Tooltip("맞거나 밟으면 걸리는 디버프(받는 피해 2배) 시간(초). 밟고 있으면 계속 새로 걸린다")] private float infectionDebuffSeconds = 6f;

        [Header("낙석 (돌진이 벽에 부딪히면 떨어지는 바위)")]
        [SerializeField] private float rockfallRadius = 1.3f;
        [SerializeField] private int rockfallDamage = 14;

        [Header("지진 파동 (고리 모양 충격파가 차례로 터진다)")]
        [SerializeField, Tooltip("고리 경계 반지름 (안쪽부터). 0~첫 값이 첫 고리, 첫 값~둘째 값이 둘째 고리...")] private float[] ringEdges = { 2.8f, 5.6f, 9f };
        [SerializeField, Tooltip("첫 고리가 터지기까지(초)")] private float ringFirstWarn = 1.5f;
        [SerializeField, Tooltip("다음 고리가 터지기까지 간격(초)")] private float ringGap = .8f;
        [SerializeField] private int ringDamage = 16;

        [Header("돌진 연계")]
        [SerializeField, Tooltip("돌진이 벽에 부딪히면 주변에 떨어지는 바위 수 (1페이즈)")] private int crashRocks = 4;
        [SerializeField, Tooltip("2페이즈 마지막 충돌 때 떨어지는 바위 수")] private int phaseTwoCrashRocks = 6;
        [SerializeField, Tooltip("2페이즈 연속 돌진 중간 충돌(튕겨 나가는 벽)마다 떨어지는 바위 수")] private int phaseTwoBounceRocks = 3;
        [SerializeField, Tooltip("충돌 지점에서 바위가 퍼지는 반지름")] private float crashRockSpread = 4.5f;
        [SerializeField, Tooltip("충돌 낙석 경고 시간(초)")] private float crashRockWarn = .9f;

        [Header("페이즈 전환")]
        [SerializeField] private float transitionDuration = 20f;
        [SerializeField] private int statueHealth = 60;
        [SerializeField] private Vector2[] statueOffsets =
        {
            new Vector2(-5.5f, 3.2f), new Vector2(5.5f, 3.2f), new Vector2(-5.5f, -3.2f), new Vector2(5.5f, -3.2f)
        };
        [SerializeField, Tooltip("십자가 중심에서 팔 끝까지 길이")] private float safeZoneArmLength = 1.6f;
        [SerializeField] private float safeZoneArmWidth = 1f;
        [SerializeField] private int instantDeathDamage = 9999999;
        [SerializeField, Tooltip("기둥 그림 (비우면 네모 도형). 발 위치가 피벗인 스프라이트")] private Sprite statueSprite;
        [SerializeField, Tooltip("부서진 기둥 그림 (비우면 부서질 때 사라진다)")] private Sprite statueBrokenSprite;
        [SerializeField, Tooltip("기둥 룬 빛 그림 (선택)")] private Sprite statueGlowSprite;
        [SerializeField] private Vector2 statueGlowOffset = new Vector2(.02f, .19f);
        [SerializeField] private Color statueGlowColor = new Color(0f, .875f, 1f);
        [SerializeField, Tooltip("기둥이 땅에서 솟아오르는 시간")] private float statueRiseTime = .7f;
        [SerializeField, Tooltip("페이즈 전환 동안 불러내는 잡몹 프리팹 (비우면 소환 안 함). 전환이 끝나면 사라진다")] private GameObject[] minionPrefabs;
        [SerializeField] private float minionFirstDelay = 2f;
        [SerializeField] private float minionInterval = 5f;
        [SerializeField] private int minionsPerWave = 2;
        [SerializeField, Tooltip("동시에 살아 있을 수 있는 잡몹 수")] private int maxMinions = 5;
        [SerializeField, Tooltip("잡몹이 나타나기 전 바닥 경고 시간")] private float minionWarnTime = .8f;

        [Header("표시")]
        [SerializeField] private Color telegraphColor = new Color(1f, .12f, .1f);
        [SerializeField] private Color projectileColor = new Color(1f, .25f, .2f);
        [SerializeField] private Color debuffColor = new Color(.65f, .2f, 1f);
        [SerializeField] private Color statueColor = new Color(.55f, .6f, .7f);
        [SerializeField] private Color safeZoneColor = new Color(.3f, .95f, 1f);

        private readonly List<BossTelegraph> telegraphs = new List<BossTelegraph>();
        private readonly List<GameObject> transitionObjects = new List<GameObject>();
        // 패턴이 남긴 고리 경고 (보스가 쓰러지거나 초기화되면 함께 치운다)
        private readonly List<GameObject> patternObjects = new List<GameObject>();
        private bool hasForcedPattern;
        private Pattern forcedPattern;
        private Health health;
        private Collider2D bodyCollider;
        private BossSpriteAnimator art;
        private bool phaseTwo;
        private bool performing;
        private bool inTransition;
        private bool hasLastPattern, hasPreviousPattern;
        private Pattern lastPattern, previousPattern;
        private bool inQuakeJump;
        private int summoning;
        private Vector3 quakeBaseScale;
        private bool ringSquash; // 3단 내려찍기로 몸을 눌렀다 펴는 중 (중간에 끊기면 Cleanup이 원래 크기로)
        private Vector2 quakeGround;

        // 다른 담당자가 패턴/페이즈 전환 동안 true로 유지할 수 있다. 이 동안 넉백이 막힌다.
        public bool PatternLocked { get; set; }
        public bool IsPerformingPattern => PatternLocked || performing;
        public bool IsPhaseTwo => phaseTwo;
        public bool IsInPhaseTransition => inTransition;
        public string CurrentPattern { get; private set; } = string.Empty;

        private Vector2 Position => transform.position;
        private float SpeedScale => phaseTwo ? phaseTwoSpeedMultiplier : 1f;
        private float Warn(float seconds) => phaseTwo ? seconds * phaseTwoWarnMultiplier : seconds;
        private bool Animated => art != null && art.Ready;

        private void Awake()
        {
            BossEncounter.Begin();
            health = GetComponent<Health>();
            bodyCollider = GetComponent<Collider2D>();
            art = GetComponent<BossSpriteAnimator>();
            soloHealth = health != null ? health.Maximum : 1;
            soloStatueHealth = statueHealth;
        }

        // 보스방 입장 인원에 맞춰 체력과 2페이즈 조각상 체력을 늘린다. 씬에 적힌 값이 1인 기준이다.
        private int soloHealth, soloStatueHealth;
        public void ScaleForParty(int partySize)
        {
            if (health == null) return;
            health.SetMaximum(BossPartyScaling.Scale(soloHealth, partySize));
            statueHealth = BossPartyScaling.Scale(soloStatueHealth, partySize);
        }

        private void Animate(BossClip clip, float duration, Vector2 facing = default)
        {
            if (Animated) art.Play(clip, duration, facing);
        }

        // 그림 위에서는 원래 2페이즈 색을 그대로 곱하면 너무 어두워져 옅게 섞는다
        private void TintPhaseTwo()
        {
            if (GetComponent<SpriteRenderer>() is SpriteRenderer sprite)
                sprite.color = Animated ? Color.Lerp(Color.white, phaseTwoColor, .35f) : phaseTwoColor;
        }

        private void OnEnable()
        {
            health.Died += OnDied;
            Health.DamageDealt += Count;
            StartCoroutine(Brain());
        }

        private void OnDisable()
        {
            health.Died -= OnDied;
            Health.DamageDealt -= Count;
            StopAllCoroutines();
            Cleanup();
        }

        private void OnDestroy() => Cleanup();

        private void OnDied(Health _)
        {
            StopAllCoroutines();
            Cleanup();
            // 혼자 하기: 바로 결과창. 온라인은 서버가 결과를 모아 클라이언트에 보낸다.
            if (PersistentWorld.Networking.NetworkGameWorld.Instance == null)
                BossResultView.ShowOffline(BuildResult(_ => (0UL, "나"), FindObjectsByType<PersistentWorld.Player.ArcherController>(FindObjectsSortMode.None)));
        }

        private void Cleanup()
        {
            ClearTelegraphs();
            if (inQuakeJump)
            {
                transform.localScale = quakeBaseScale;
                transform.position = quakeGround;
                inQuakeJump = false;
            }
            if (ringSquash) { transform.localScale = quakeBaseScale; ringSquash = false; }
            bigShotBusy = false;
            foreach (GameObject obj in transitionObjects)
                if (obj != null) Destroy(obj);
            transitionObjects.Clear();
            foreach (GameObject obj in patternObjects)
                if (obj != null) Destroy(obj);
            patternObjects.Clear();
            summoning = 0;
            performing = false;
            inTransition = false;
            if (health != null) health.Invulnerable = false;
            CurrentPattern = string.Empty;
            if (bodyCollider != null) bodyCollider.isTrigger = false;
        }

        // ---------- 진행 ----------

        private IEnumerator Brain()
        {
            // 등장 연출 동안은 공격하지 않는다. 온라인은 각 클라이언트가 보스방에 들어갈 때 같은 연출을 보여 준다.
            if (PersistentWorld.Networking.NetworkGameWorld.Instance == null) BossIntro.Show(displayName, displayTitle, portrait);
            yield return new WaitForSeconds(BossIntro.Duration);
            while (BossIntro.Active) yield return null; // 로딩으로 연출이 늦어졌으면 끝까지 기다린다
            engagedAt = Time.time;
            if (testStartPhase == TestStartPhase.Phase2)
            {
                phaseTwo = true;
                TintPhaseTwo();
            }
            else if (testStartPhase == TestStartPhase.PhaseTransition)
            {
                yield return PhaseTransition();
            }
            float nextPatternAt = Time.time;
            while (!health.IsDead)
            {
                if (!phaseTwo && health.Current <= health.Maximum * phaseTwoHealthRatio)
                {
                    yield return PhaseTransition();
                    nextPatternAt = Time.time + 1f;
                    continue;
                }

                // 패턴 뒤 원래 자세로 돌아오는 동작이 끝날 때까지는 제자리에 서 있고 다음 패턴도 미룬다
                bool returning = Animated && art.IsReturning;
                if (returning || Time.time < nextPatternAt || AlivePlayers().Count == 0)
                {
                    if (!returning) Drift();
                    yield return null;
                    continue;
                }

                Pattern next = ChoosePattern();
                if (hasLastPattern) { previousPattern = lastPattern; hasPreviousPattern = true; }
                lastPattern = next;
                hasLastPattern = true;
                nextPatternAt = Time.time + (phaseTwo ? phaseTwoPatternInterval : patternInterval);
                CurrentPattern = next.ToString();
                performing = true;
                yield return Run(next);
                performing = false;
                CurrentPattern = string.Empty;
                nextPatternAt = Mathf.Max(nextPatternAt, Time.time + .4f);
            }
        }

        // 점수에 비례해 패턴을 뽑는다 (거리 조건으로 못 쓰는 패턴·직전 패턴은 빠진다)
        private Pattern ChoosePattern()
        {
            if (hasForcedPattern) { hasForcedPattern = false; return forcedPattern; }
            var options = new List<(Pattern pattern, float weight)>();
            float total = 0f;
            for (int i = 0; i < PatternCount; i++)
            {
                var pattern = (Pattern)i;
                float w = CanUse(pattern) ? Weight(pattern) : 0f;
                if (hasLastPattern && pattern == lastPattern) w = 0f; // 같은 패턴 연속 금지
                if (hasPreviousPattern && pattern == previousPattern) w *= previousPatternScale;
                if (w <= 0f) continue;
                options.Add((pattern, w));
                total += w;
            }
            if (options.Count == 0) return hasLastPattern && CanUse(lastPattern) ? lastPattern : Pattern.Barrage;
            float roll = Random.value * total;
            foreach (var option in options)
            {
                roll -= option.weight;
                if (roll <= 0f) return option.pattern;
            }
            return options[options.Count - 1].pattern;
        }

        // 패턴 점수: 기본 점수 × 거리·상황 배율 (CanUse로 못 쓰는 패턴은 미리 빠진다)
        private float Weight(Pattern pattern)
        {
            switch (pattern)
            {
                case Pattern.Barrage: return weightBarrage;
                case Pattern.Homing: return weightHoming;
                case Pattern.QuakeRings: return weightQuakeRings;
                case Pattern.Earthquake: return weightEarthquake * nearEarthquakeBonus;
                case Pattern.Charge: return weightCharge * farChargeBonus;
                case Pattern.Debuff: return weightInfection * (InfectionActive() ? infectionActiveScale : 1f);
                default: return 1f;
            }
        }

        private bool CanUse(Pattern pattern)
        {
            switch (pattern)
            {
                case Pattern.Charge: return PlayersFartherThan(chargeMinDistance).Count > 0;
                case Pattern.Earthquake:
                    Transform nearest = NearestPlayer();
                    return nearest != null && Vector2.Distance(nearest.position, Position) <= quakeTriggerDistance;
                // 전염 지대가 깔려 있을 때 지진 파동까지 겹치면 피할 곳이 없다
                case Pattern.QuakeRings: return !InfectionActive();
                default: return true;
            }
        }

        private IEnumerator Run(Pattern pattern)
        {
            switch (pattern)
            {
                case Pattern.Charge: return Charge();
                case Pattern.Barrage: return Barrage();
                case Pattern.Homing: return Homing();
                case Pattern.Earthquake: return Earthquake();
                case Pattern.QuakeRings: return QuakeRings();
                default: return InfectionShell();
            }
        }

        // 패턴 사이: 가까운 플레이어와 거리를 두고 옆으로 천천히 돈다
        private void Drift()
        {
            Transform nearest = NearestPlayer();
            if (nearest == null) return;
            if (GetComponent<CombatStatus>() is CombatStatus status && status.IsDisplaced) return;
            Vector2 away = Position - (Vector2)nearest.position;
            if (away.sqrMagnitude < .01f) away = Vector2.up;
            away.Normalize();
            Vector2 goal = (Vector2)nearest.position + away * preferredDistance + Vector2.Perpendicular(away) * Mathf.Sin(Time.time * .8f) * 1.5f;
            transform.position = Vector2.MoveTowards(Position, ClampToArena(goal), moveSpeed * SpeedScale * Time.deltaTime);
        }

        // ---------- 패턴 ----------

        // 돌진: 멀리 있는 플레이어 중 한 명에게 1페이즈 1회 / 2페이즈 3회(벽에 튕겨 나감).
        // 돌진 전(chargeWarnTime)에 모든 경로를 투명도 40% 빨간색으로 보여 준다.
        private IEnumerator Charge()
        {
            List<Transform> far = PlayersFartherThan(chargeMinDistance);
            if (far.Count == 0) yield break;
            Transform target = far[Random.Range(0, far.Count)];
            int count = phaseTwo ? phaseTwoChargeCount : 1;
            var points = new List<Vector2> { Position };
            Vector2 dir = (Vector2)target.position - Position;
            dir = dir.sqrMagnitude > .01f ? dir.normalized : Vector2.right;
            for (int i = 0; i < count; i++)
            {
                Vector2 end = CastToWall(points[points.Count - 1], dir, out Vector2 normal);
                points.Add(end);
                if (i < count - 1) dir = ChooseBounce(end, dir, normal, points);
            }

            var paths = new List<BossTelegraph>();
            for (int i = 0; i < count; i++)
            {
                paths.Add(Rect(points[i], points[i + 1], chargeWidth, chargeWarnTime).Steady(chargePathAlpha));
                ChargeWarning.Spawn(points[i], points[i + 1], chargeWidth, chargeWarnTime);
            }
            Animate(BossClip.ChargeWindup, chargeWarnTime, points[1] - points[0]);
            yield return new WaitForSeconds(chargeWarnTime);

            if (bodyCollider != null) bodyCollider.isTrigger = true;
            for (int i = 0; i < count && !health.IsDead; i++)
            {
                Fire(paths[i]);
                var hit = new HashSet<Health>();
                Vector2 end = points[i + 1];
                Animate(BossClip.ChargeRun, .5f, end - points[i]);
                // 지나간 자리에 흙먼지와 돌조각이 튀고, 돌조각은 잠시 바닥에 남는다
                Vector2 last = Position;
                float sinceRubble = 0f;
                while (Vector2.Distance(Position, end) > .05f && !health.IsDead)
                {
                    transform.position = Vector2.MoveTowards(Position, end, chargeSpeed * SpeedScale * Time.deltaTime);
                    Vector2 now = Position;
                    sinceRubble += Vector2.Distance(last, now);
                    last = now;
                    if (sinceRubble >= ChargeRubbleSpacing)
                    {
                        sinceRubble = 0f;
                        GroundBurst.Rubble(now, .8f, quakeDebrisSprites, 5, 2, ChargeRubbleLinger);
                    }
                    HitPlayers(p => Vector2.Distance(p, now) <= chargeWidth * .5f + PlayerRadius, chargeDamage, hit);
                    yield return null;
                }
                // 벽에 들이받는 순간 내려찍기처럼 돌이 크게 튄다
                if (!health.IsDead) GroundBurst.Rubble(end, 1.6f, quakeDebrisSprites, 24, 8, ChargeRubbleLinger, 1f);
                // 벽에 부딪힐 때마다 천장이 흔들려 주변에 바위가 떨어진다 (2페이즈 중간 충돌은 조금, 마지막 충돌은 많이)
                if (!health.IsDead) CrashRockfall(end, i == count - 1 ? (phaseTwo ? phaseTwoCrashRocks : crashRocks) : phaseTwoBounceRocks);
                yield return new WaitForSeconds(.12f);
            }
            if (bodyCollider != null) bodyCollider.isTrigger = false;
            Animate(BossClip.ChargeEnd, .6f);
        }

        // 탄막: 랜덤 플레이어 1명에게 3발(가운데, 양옆 ±각도)씩 연속 발사. 1페이즈 3회 ±20도 / 2페이즈 4회 ±30도
        private IEnumerator Barrage()
        {
            Transform target = RandomPlayer();
            int volleys = phaseTwo ? phaseTwoVolleys : phaseOneVolleys;
            float spread = phaseTwo ? phaseTwoSpread : phaseOneSpread;
            for (int v = 0; v < volleys && !health.IsDead; v++)
            {
                if (target == null || target.GetComponent<Health>().IsDead) target = RandomPlayer();
                if (target == null) yield break;
                Vector2 aim = (Vector2)target.position - Position;
                float baseAngle = Mathf.Atan2(aim.y, aim.x) * Mathf.Rad2Deg;
                float warn = Warn(v == 0 ? barrageWarnTime : barrageWarnTime * .6f);
                var lines = new List<BossTelegraph>();
                var dirs = new List<Vector2>();
                foreach (float offset in new[] { -spread, 0f, spread })
                {
                    Vector2 d = Direction(baseAngle + offset);
                    dirs.Add(d);
                    lines.Add(Rect(Position, Position + d * 7f, .22f, warn));
                }
                // 첫 발 전에는 대포로 변신하고, 다음 발부터는 대포 상태로 조준한다
                Animate(v == 0 ? BossClip.CannonForm : BossClip.CannonHold, v == 0 ? warn : .32f, aim);
                yield return new WaitForSeconds(warn);
                foreach (BossTelegraph line in lines) Fire(line);
                foreach (Vector2 d in dirs) UseArt(Shoot(d, barrageSpeed * SpeedScale, 2.5f, barrageDamage, projectileColor), Animated ? art.BarrageBall : null);
                float interval = barrageVolleyInterval / SpeedScale;
                Animate(BossClip.CannonFire, interval, aim);
                // 첫 발 직후: 작은 탄으로 시선을 끄는 사이 큰 한 방 조준선이 따라오기 시작한다 (남은 연사가 끝날 즈음 고정)
                if (v == 0)
                {
                    float rest = (volleys - 1) * (Warn(barrageWarnTime * .6f) + interval);
                    StartCoroutine(BigShot(target, Mathf.Max(.5f, rest - interval * .6f)));
                }
                yield return new WaitForSeconds(interval);
            }
            while (bigShotBusy && !health.IsDead) yield return null;
            Animate(BossClip.CannonReturn, .9f);
        }

        // 탄막 마지막 한 방: 굵은 조준선이 한 명을 천천히 따라오다 잠깐 멈추면(고정), 큰 대포알이 빠르게 날아간다.
        // 대포알은 사람에 맞거나 벽에 닿으면 폭발해 주변까지 피해. 고정되는 순간 옆으로 빠지거나 구르면 피한다.
        // 2페이즈: 고정 시간이 짧고 더 빠르다.
        private bool bigShotBusy;

        private IEnumerator BigShot(Transform target, float track)
        {
            bigShotBusy = true;
            try
            {
                yield return BigShotSteps(target, track);
            }
            finally { bigShotBusy = false; }
        }

        private IEnumerator BigShotSteps(Transform target, float track)
        {
            if (target == null || target.GetComponent<Health>().IsDead) target = RandomPlayer();
            if (target == null) yield break;
            float lockTime = phaseTwo ? bigShotLockTime * .7f : bigShotLockTime;
            float width = bigShotRadius * 2f;

            // ① 조준: 대포를 든 채로 굵은 줄이 대상을 따라온다
            Vector2 dir = Aim(target);
            Vector2 end = CastToWall(Position, dir, out _);
            BossTelegraph path = Track(BossTelegraph.Rect(Position, end, width, track, telegraphColor).Steady(.35f));
            float until = Time.time + track;
            while (Time.time < until)
            {
                if (health.IsDead) yield break;
                if (target != null && !target.GetComponent<Health>().IsDead) dir = Aim(target);
                end = CastToWall(Position, dir, out _);
                if (path != null) path.Reshape(Position, end, width);
                yield return null;
            }

            // ② 고정: 줄이 멈추고 밝게 번쩍이며 빠르게 깜빡인다 (이때 피해야 한다)
            if (path != null) { telegraphs.Remove(path); path.Cancel(); }
            BossTelegraph locked = Track(BossTelegraph.Rect(Position, end, width, lockTime, new Color(1f, .35f, .2f)));
            yield return new WaitForSeconds(lockTime);
            if (health.IsDead) yield break;
            Fire(locked);

            // ③ 발사: 큰 대포알이 줄을 따라 날아간다
            Animate(BossClip.CannonFire, .5f, dir);
            if (quakeShake > 0f) CameraFollow.Shake(quakeShake * .6f, .25f);
            Vector2 start = Position + dir * .9f;
            GroundBurst.Rubble(start, .7f, quakeDebrisSprites, 6, 3, 0f, .7f);
            var ball = new GameObject("Golem Big Shot");
            patternObjects.Add(ball);
            SpriteRenderer sprite = PersistentWorld.Networking.NetworkVisualRegistry.AddSprite(ball);
            sprite.sortingOrder = 1500;
            Sprite ballArt = Animated ? (art.HomingBall != null ? art.HomingBall : art.BarrageBall) : null;
            if (ballArt != null)
            {
                sprite.sprite = ballArt;
                ball.transform.localScale = Vector3.one * (width * 1.3f) / Mathf.Max(.01f, Mathf.Max(ballArt.bounds.size.x, ballArt.bounds.size.y));
            }
            else
            {
                sprite.sprite = CombatFeedback.Square;
                sprite.color = projectileColor;
                ball.transform.localScale = Vector3.one * width;
            }
            float speed = (phaseTwo ? bigShotSpeed * 1.2f : bigShotSpeed) * SpeedScale;
            Vector2 at = start;
            float spin = 0f;
            Vector2 blastAt = end;
            while (true)
            {
                if (health.IsDead || ball == null) { if (ball != null) Destroy(ball); yield break; }
                at = Vector2.MoveTowards(at, end, speed * Time.deltaTime);
                spin += 720f * Time.deltaTime;
                ball.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, 0f, spin));
                bool hitSomeone = false;
                foreach (Transform player in AlivePlayers())
                    if (Vector2.Distance(player.position, at) <= bigShotRadius + PlayerRadius) { hitSomeone = true; break; }
                if (hitSomeone || Vector2.Distance(at, end) < .05f) { blastAt = at; break; }
                yield return null;
            }
            Destroy(ball);

            // ④ 폭발: 맞은 자리(또는 벽)에서 터져 주변까지
            Vector2 blast = blastAt;
            HitPlayers(p => Vector2.Distance(p, blast) <= bigShotBlastRadius + PlayerRadius, bigShotDamage);
            BossTelegraph.Shockwave(blast, bigShotBlastRadius, telegraphColor);
            GroundBurst.Rubble(blast, bigShotBlastRadius * .8f, quakeDebrisSprites, 14, 6, 0f, 1f);
            if (quakeShake > 0f) CameraFollow.Shake(quakeShake, .35f);
            yield return new WaitForSeconds(.25f);
        }

        // 대상 쪽 방향 (같은 자리면 오른쪽)
        private Vector2 Aim(Transform target)
        {
            Vector2 d = (Vector2)target.position - Position;
            return d.sqrMagnitude > .01f ? d.normalized : Vector2.right;
        }


        // 탄 판정은 그대로 두고 막대 도형 대신 그림을 똑바로 세워 보여 준다
        private static void UseArt(Projectile projectile, Sprite sprite)
        {
            if (sprite == null) return;
            projectile.transform.localScale = Vector3.one;
            projectile.transform.rotation = Quaternion.identity;
            SpriteRenderer renderer = projectile.GetComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            renderer.color = Color.white;
            renderer.sortingOrder = 1500;
        }

        // 유도탄: 1페이즈 랜덤 1명에게 1개 / 2페이즈 모든 플레이어에게 1개씩. 부딪히거나 5초 뒤 폭발
        private IEnumerator Homing()
        {
            var targets = phaseTwo ? AlivePlayers() : new List<Transform> { RandomPlayer() };
            float warn = Warn(.5f);
            BossTelegraph cast = Circle(Position, 1f, warn);
            Transform first = targets.Count > 0 ? targets[0] : null;
            Vector2 aim = first != null ? (Vector2)first.position - Position : Vector2.zero;
            Animate(BossClip.CannonForm, warn, aim);
            yield return new WaitForSeconds(warn);
            Fire(cast);
            Animate(BossClip.CannonFire, .5f, aim);
            foreach (Transform target in targets)
                if (target != null)
                {
                    BossHomingMissile missile = BossHomingMissile.Spawn(Position, target, gameObject, homingDamage, homingSpeed, homingLifetime,
                        homingExplosionRadius, projectileColor, telegraphColor);
                    if (Animated && art.HomingBall != null)
                    {
                        SpriteRenderer renderer = missile.GetComponent<SpriteRenderer>();
                        renderer.sprite = art.HomingBall;
                        renderer.color = Color.white;
                    }
                }
            yield return new WaitForSeconds(.5f);
            Animate(BossClip.CannonReturn, .9f);
        }

        // 지진: 보스 주변 일정 범위 안의 캐릭터에게 피해 (1·2페이즈 동일). 플레이어가 quakeTriggerDistance 안으로 붙었을 때만 고른다.
        // 경고 앞부분은 납작하게 움츠리고, 뒷부분은 슬라임처럼 뛰어올라 경고가 끝나는 순간 내려찍는다.
        private IEnumerator Earthquake()
        {
            float warn = Warn(quakeWarnTime);
            Vector2 center = Position;
            BossTelegraph area = Circle(center, quakeRadius, warn);
            if (Animated)
            {
                yield return QuakeSlam(warn, center, area);
                yield break;
            }
            quakeBaseScale = transform.localScale;
            quakeGround = center;
            inQuakeJump = true;

            float crouch = warn * .45f;
            float start = Time.time;
            while (Time.time < start + crouch && !health.IsDead)
            {
                SetSquash(1f + .3f * (Time.time - start) / crouch);
                yield return null;
            }

            float air = warn - crouch;
            start = Time.time;
            while (Time.time < start + air && !health.IsDead)
            {
                float k = (Time.time - start) / air;
                transform.position = center + Vector2.up * (4f * quakeJumpHeight * k * (1f - k));
                SetSquash(k < .5f ? .78f : .9f); // 올라갈 땐 길쭉하게
                yield return null;
            }

            transform.position = center;
            Fire(area);
            BossTelegraph.Shockwave(center, quakeRadius, telegraphColor);
            HitPlayers(p => Vector2.Distance(p, center) <= quakeRadius + PlayerRadius, quakeDamage);
            SlamImpact(center);

            start = Time.time;
            while (Time.time < start + .25f)
            {
                SetSquash(Mathf.Lerp(1.45f, 1f, (Time.time - start) / .25f)); // 착지 충격으로 납작했다가 복구
                yield return null;
            }
            transform.localScale = quakeBaseScale;
            inQuakeJump = false;
            yield return new WaitForSeconds(.1f);
        }

        // 그림이 있을 때의 지진: 뛰어오르는 대신 경고 동안 두 주먹을 들어 올리고, 경고가 끝나는 순간 내려찍는다.
        private IEnumerator QuakeSlam(float warn, Vector2 center, BossTelegraph area)
        {
            art.Play(BossClip.QuakeWindup, warn);
            float start = Time.time;
            while (Time.time < start + warn && !health.IsDead) yield return null;
            if (health.IsDead) yield break;
            Fire(area);
            BossTelegraph.Shockwave(center, quakeRadius, telegraphColor);
            HitPlayers(p => Vector2.Distance(p, center) <= quakeRadius + PlayerRadius, quakeDamage);
            SlamImpact(center);
            art.Play(BossClip.QuakeSlam, .35f);
            yield return new WaitForSeconds(.35f);
            art.Play(BossClip.QuakeRecover, .6f);
        }

        // 내려찍은 자리: 흙·돌 조각이 튀고 흙먼지가 퍼지며 화면이 흔들린다 (연출 전용)
        private void SlamImpact(Vector2 center)
        {
            GroundBurst.Spawn(center, quakeRadius, quakeDebrisSprites);
            if (quakeShake > 0f) CameraFollow.Shake(quakeShake, .4f);
        }

        // amount > 1: 납작하게(가로로 넓게), < 1: 길쭉하게
        private void SetSquash(float amount) =>
            transform.localScale = new Vector3(quakeBaseScale.x * amount, quakeBaseScale.y / amount, quakeBaseScale.z);

        // ---------- 낙석 ----------

        // 돌진이 벽에 부딪힌 자리 주변으로 바위가 떨어진다 (보스는 다음 동작을 이어 간다)
        private void CrashRockfall(Vector2 crash, int count)
        {
            if (count <= 0) return;
            if (quakeShake > 0f) CameraFollow.Shake(quakeShake * .7f, .3f);
            var used = new List<Vector2> { crash };
            for (int i = 0; i < count; i++)
            {
                Vector2 spot = OpenSpot(() => ClampToArena(crash + Random.insideUnitCircle * crashRockSpread), used, rockfallRadius * 1.4f);
                used.Add(spot);
                StartCoroutine(DropRock(spot, crashRockWarn + i * .12f, rockfallRadius, rockfallDamage));
            }
        }

        // 바닥 경고 → 하늘에서 바위가 떨어져 닿는 순간 범위 피해
        private IEnumerator DropRock(Vector2 spot, float warn, float radius, int damage)
        {
            BossTelegraph mark = Circle(spot, radius, warn);
            float fall = Mathf.Min(.45f, warn * .6f);
            yield return new WaitForSeconds(warn - fall);
            if (health.IsDead) yield break;
            GolemFallingRock.Spawn(spot, fall, RockSprite, radius * 1.3f);
            yield return new WaitForSeconds(fall);
            if (health.IsDead) yield break;
            Fire(mark);
            HitPlayers(p => Vector2.Distance(p, spot) <= radius + PlayerRadius, damage);
            GroundBurst.Rubble(spot, radius, quakeDebrisSprites, 12, 5, 1f, .7f);
        }

        // roll로 뽑은 자리 중 이미 쓴 자리들과 gap 이상 떨어진 곳 (12번 안에 못 찾으면 마지막 자리)
        private static Vector2 OpenSpot(System.Func<Vector2> roll, List<Vector2> used, float gap)
        {
            Vector2 spot = roll();
            for (int i = 0; i < 12 && used.Exists(u => Vector2.Distance(u, spot) < gap); i++) spot = roll();
            return spot;
        }

        // 떨어지는 바위 그림: 지진 돌조각 중 가장 큰 것 (없으면 네모 도형)
        private Sprite RockSprite
        {
            get
            {
                Sprite best = null;
                if (quakeDebrisSprites != null)
                    foreach (Sprite sprite in quakeDebrisSprites)
                        if (sprite != null && (best == null || sprite.bounds.size.sqrMagnitude > best.bounds.size.sqrMagnitude)) best = sprite;
                return best;
            }
        }

        // ---------- 지진 파동 ----------

        // 지진 파동: 내려찍으면 보스를 중심으로 고리 모양 충격파가 하나씩 차례로 터진다.
        // 1페이즈는 안쪽에서 바깥으로, 2페이즈는 방향이 무작위. 방금 터진 고리 안으로 들어가야 다음 고리를 피한다.
        // 거리와 상관없이 쓰므로 멀리 있는 플레이어도 위치를 바꿔야 한다.
        private IEnumerator QuakeRings()
        {
            if (ringEdges == null || ringEdges.Length == 0) yield break;
            patternObjects.RemoveAll(o => o == null);
            Vector2 center = Position;
            int count = ringEdges.Length;
            bool outward = !phaseTwo || Random.value < .5f;
            float first = Warn(ringFirstWarn), gap = Warn(ringGap);
            var rings = new GolemRingWarning[count];
            var fireAt = new float[count];
            for (int step = 0; step < count; step++)
            {
                int band = outward ? step : count - 1 - step;
                float inner = band == 0 ? 0f : ringEdges[band - 1];
                fireAt[band] = Time.time + first + step * gap;
                rings[band] = GolemRingWarning.Spawn(center, inner, ringEdges[band], fireAt[band], SlamColor(step, count));
                // 순서 미리보기: 터질 차례대로 한 번씩 빠르게 번쩍인다 (2페이즈 랜덤 방향도 미리 읽을 수 있게)
                rings[band].Preview(Time.time + .15f + step * .18f);
                patternObjects.Add(rings[band].gameObject);
            }

            quakeBaseScale = transform.localScale;
            ringSquash = true;
            for (int step = 0; step < count && !health.IsDead; step++)
            {
                int band = outward ? step : count - 1 - step;
                // 단계가 올라갈수록 세진다 (0 = 첫 타, 1 = 마지막 타)
                float k = count > 1 ? step / (float)(count - 1) : 1f;
                bool last = step == count - 1;
                // 다음 고리가 터질 때까지 주먹을 들어 올린다
                float wait = fireAt[band] - Time.time;
                if (Animated) art.Play(BossClip.QuakeWindup, Mathf.Max(.05f, wait));
                if (wait > 0f) yield return new WaitForSeconds(wait);
                if (health.IsDead) break;
                float inner = band == 0 ? 0f : ringEdges[band - 1], outer = ringEdges[band];
                if (rings[band] != null) rings[band].Fire();
                HitPlayers(p =>
                {
                    float d = Vector2.Distance(p, center);
                    return d >= inner - PlayerRadius && d <= outer + PlayerRadius;
                }, ringDamage);

                Color color = SlamColor(step, count);
                BossTelegraph.Shockwave(center, outer, color);
                // 고리를 따라 흙이 튄다 (온라인 신호 수를 생각해 몇 군데만, 뒤로 갈수록 많이)
                int bursts = band == 0 ? 1 : 4;
                float mid = band == 0 ? 0f : (inner + outer) * .5f;
                float turn = Random.Range(0f, 360f);
                for (int i = 0; i < bursts; i++)
                    GroundBurst.Rubble(center + Direction(turn + i * 360f / bursts) * mid, Mathf.Min(1.4f, (outer - inner) * .5f), quakeDebrisSprites,
                        Mathf.RoundToInt(Mathf.Lerp(8f, 14f, k)), Mathf.RoundToInt(Mathf.Lerp(3f, 5f, k)), 0f, Mathf.Lerp(.7f, 1f, k));
                // 고리를 따라 바위 송곳이 솟는다 (가운데 원은 반지름 60% 자리에)
                float spikeRadius = band == 0 ? outer * .6f : mid;
                int spikes = band == 0 ? 5 : 7;
                float spikeTurn = Random.Range(0f, 360f);
                for (int i = 0; i < spikes; i++)
                {
                    Vector2 at = center + Direction(spikeTurn + (i + Random.Range(-.25f, .25f)) * 360f / spikes) * spikeRadius;
                    GolemRockSpike.Spawn(at, RockSprite, Mathf.Lerp(.8f, 1.35f, k) * Random.Range(.85f, 1.1f), Random.Range(0f, .06f));
                }
                // 마지막 한 방: 땅이 쩍 갈라진다
                if (last) GolemCracks.Spawn(center, Mathf.Max(4f, ringEdges[count - 1] * .75f), 7);
                if (quakeShake > 0f) CameraFollow.Shake(quakeShake * Mathf.Lerp(.4f, 1.1f, k), Mathf.Lerp(.2f, .45f, k));
                if (Animated) art.Play(BossClip.QuakeSlam, .3f);
                StartCoroutine(SlamSquash(Mathf.Lerp(1.07f, 1.22f, k)));
                yield return new WaitForSeconds(Mathf.Min(.3f, gap * .4f));
            }
            if (Animated && !health.IsDead) art.Play(BossClip.QuakeRecover, .6f);
            yield return new WaitForSeconds(.3f);
            if (ringSquash) { transform.localScale = quakeBaseScale; ringSquash = false; }
        }

        // 3단 내려찍기 색: 붉은 계열로 통일하고 뒤로 갈수록 진하게 (옅은 빨강 → 빨강 → 짙은 진홍)
        private Color SlamColor(int step, int count)
        {
            float k = count > 1 ? step / (float)(count - 1) : 1f;
            Color light = new Color(1f, .45f, .38f), red = telegraphColor, deep = new Color(.78f, .04f, .1f);
            return k < .5f ? Color.Lerp(light, red, k * 2f) : Color.Lerp(red, deep, (k - .5f) * 2f);
        }

        // 내려찍는 순간 몸이 납작하게 눌렸다가 돌아온다 (뒤로 갈수록 세게)
        private IEnumerator SlamSquash(float amount)
        {
            const float back = .18f;
            for (float t = 0f; t < back && ringSquash; t += Time.deltaTime)
            {
                SetSquash(Mathf.Lerp(amount, 1f, t / back));
                yield return null;
            }
            if (ringSquash) SetSquash(1f);
        }

        // ---------- 테스트 (플레이 중 인스펙터 ⋮ 메뉴에서 다음 패턴을 고른다) ----------
        [ContextMenu("테스트: 다음 패턴 = 탄막 (+ 마지막 한 방)")] private void TestBarrage() => ForceNext(Pattern.Barrage);
        [ContextMenu("테스트: 다음 패턴 = 전염탄")] private void TestInfection() => ForceNext(Pattern.Debuff);
        [ContextMenu("테스트: 다음 패턴 = 지진 파동")] private void TestQuakeRings() => ForceNext(Pattern.QuakeRings);
        [ContextMenu("테스트: 다음 패턴 = 돌진 (멀리 있어야 함)")] private void TestCharge() => ForceNext(Pattern.Charge);
        [ContextMenu("테스트: 지금 2페이즈로 (전환 없이)")] private void TestPhaseTwo() { phaseTwo = true; TintPhaseTwo(); }
        private void ForceNext(Pattern pattern) { forcedPattern = pattern; hasForcedPattern = true; }

        // 디버프 구체: 탄막보다 5배 크고 1.5배 느림. 맞으면 피해 + 10초간 받는 피해 2배, 주는 피해 1.5배
        // 전염탄: 한 명을 노려(어그로) 큰 원이 그 사람을 따라다니다가 멈추고, 하늘로 쏜 전염탄이 떨어져 폭발한다.
        // 떨어진 자리에는 전염 지대가 남아 위에 있으면 계속 피해 + 디버프(받는 피해 2배). 노려진 사람은 팀원에게서 멀리 가야 한다.
        // 2페이즈에 플레이어가 2명 이상이면 두 명을 동시에 노린다.
        private IEnumerator InfectionShell()
        {
            List<Transform> players = AlivePlayers();
            if (players.Count == 0) yield break;
            int count = phaseTwo ? Mathf.Min(2, players.Count) : 1;
            var targets = new List<Transform>();
            for (int i = 0; i < count; i++)
            {
                Transform pick = players[Random.Range(0, players.Count)];
                players.Remove(pick);
                targets.Add(pick);
            }

            float lockTime = Warn(infectionLockTime);
            float flight = infectionFlightTime;
            Vector2 aim = (Vector2)targets[0].position - Position; // 대포 방향 (오른쪽 위 그림을 노리는 쪽으로 뒤집는다)
            var spots = new Vector2[count];
            var circles = new BossTelegraph[count];
            var lines = new BossTelegraph[count];
            var reticles = new InfectionReticle[count];
            for (int i = 0; i < count; i++)
            {
                spots[i] = ClampToArena(targets[i].position);
                circles[i] = Track(BossTelegraph.Circle(spots[i], infectionRadius, lockTime + CannonUpFlashDelay + flight, debuffColor));
                lines[i] = Track(BossTelegraph.Rect(Position, spots[i], .22f, lockTime, debuffColor).Steady(.5f));
                // 바깥에서 조여 오는 고리: 다 조이면 발사 (남은 시간이 보인다)
                reticles[i] = InfectionReticle.Spawn(spots[i], infectionRadius, lockTime, debuffColor);
                patternObjects.Add(reticles[i].gameObject);
            }
            Animate(BossClip.CannonUpForm, Mathf.Min(.3f, lockTime * .5f), aim); // 빠른 변신

            // 조준: 원이 대상을 따라다닌다 (끝나기 직전에 멈춰 마지막에 피할 틈을 준다)
            float lockEnd = Time.time + lockTime;
            float freezeAt = lockEnd - Mathf.Min(.45f, lockTime * .3f);
            while (Time.time < lockEnd)
            {
                if (health.IsDead) yield break;
                for (int i = 0; i < count; i++)
                {
                    if (Time.time < freezeAt && targets[i] != null && targets[i].GetComponent<Health>() is Health h && !h.IsDead)
                        spots[i] = ClampToArena(targets[i].position);
                    if (circles[i] != null) circles[i].transform.position = spots[i];
                    if (lines[i] != null) lines[i].Reshape(Position, spots[i], .22f);
                    if (reticles[i] != null) reticles[i].Center = spots[i];
                }
                yield return null;
            }

            // 발사: 대포 입구에서 높이 솟은 포탄이 포물선을 그리며 표시된 자리로 떨어진다
            Sprite shell = Animated && art.DebuffRock != null && art.DebuffRock.Length > 0 ? art.DebuffRock[0] : RockSprite;
            Animate(BossClip.CannonUpFire, CannonUpFireTime, aim);
            for (int i = 0; i < count; i++)
            {
                if (lines[i] != null) { telegraphs.Remove(lines[i]); lines[i].Cancel(); }
                if (reticles[i] != null) Destroy(reticles[i].gameObject);
            }
            // 포탄은 불꽃이 번쩍이는 장면(21번)에 맞춰 나간다
            yield return new WaitForSeconds(CannonUpFlashDelay);
            if (health.IsDead) yield break;
            Vector2 mouth = CannonMouth();
            for (int i = 0; i < count; i++)
            {
                float peak = Mathf.Max(4f, Vector2.Distance(mouth, spots[i]) * .6f);
                GolemArcShell.Spawn(mouth, spots[i], flight, peak, shell, 1.8f, debuffColor, poison: true);
            }
            if (quakeShake > 0f) CameraFollow.Shake(quakeShake * .6f, .25f);
            yield return new WaitForSeconds(flight);
            if (health.IsDead) yield break;

            // 착탄: 폭발 피해 + 디버프, 그리고 전염 지대
            for (int i = 0; i < count; i++)
            {
                Fire(circles[i]);
                Vector2 spot = spots[i];
                InfectPlayers(p => Vector2.Distance(p, spot) <= infectionRadius, infectionBlastDamage);
                BossTelegraph.Shockwave(spot, infectionRadius * 1.1f, debuffColor);
                StartCoroutine(SecondShockwave(spot)); // 0.12초 뒤 한 겹 더
                InfectionSplash.Spawn(spot, infectionRadius, debuffColor);
                GroundBurst.Rubble(spot, infectionRadius * .5f, quakeDebrisSprites, 10, 6, 0f, .9f);
                InfectionZone zone = InfectionZone.Spawn(spot, infectionRadius, infectionDuration, debuffColor);
                patternObjects.Add(zone.gameObject);
                StartCoroutine(InfectionTicks(zone));
            }
            if (quakeShake > 0f) CameraFollow.Shake(quakeShake * 1.3f, .45f);
            Animate(BossClip.CannonUpReturn, .35f, aim); // 빠른 변신 해제
            yield return new WaitForSeconds(.3f);
        }

        private IEnumerator SecondShockwave(Vector2 spot)
        {
            yield return new WaitForSeconds(.12f);
            BossTelegraph.Shockwave(spot, infectionRadius * 1.5f, Color.Lerp(debuffColor, Color.white, .3f));
        }

        // 전염 지대 위에 있는 플레이어에게 일정 간격으로 피해 + 디버프
        private IEnumerator InfectionTicks(InfectionZone zone)
        {
            yield return new WaitForSeconds(.3f); // 폭발 피해와 겹치지 않게 첫 틱은 조금 뒤
            while (zone != null && zone.Alive && !health.IsDead)
            {
                InfectionZone z = zone;
                InfectPlayers(p => z != null && z.Contains(p), infectionTickDamage);
                yield return new WaitForSeconds(Mathf.Max(.1f, infectionTickInterval));
            }
        }

        // 피해를 먼저 주고 디버프를 건다 (그 틱 피해까지 2배가 되지 않게)
        private void InfectPlayers(System.Predicate<Vector2> inside, int damage)
        {
            foreach (Transform player in AlivePlayers())
            {
                if (!inside(player.position)) continue;
                Health h = player.GetComponent<Health>();
                h.TryDamage(damage, Faction.Enemy, gameObject);
                if (h.IsDead) continue;
                (player.GetComponent<CombatStatus>() ?? player.gameObject.AddComponent<CombatStatus>()).ApplyVulnerability(infectionDebuffSeconds);
            }
        }

        // 박격포 한 발 동작 시간 (18번 세 번 + 19~36번 = 21장), 그중 불꽃이 번쩍이는 21번(6번째 장)까지 걸리는 시간
        private const float CannonUpFireTime = 1.4f;
        private const float CannonUpFlashDelay = CannonUpFireTime * 5f / 21f;

        // 하늘 대포 입구 위치: 그림 영역(모든 프레임 합친 크기)의 아래에서 65% 높이가 세운 대포의 입구다
        private Vector2 CannonMouth()
        {
            if (Animated && GetComponent<SpriteRenderer>() is SpriteRenderer visual && visual.sprite != null)
            {
                // 박격포 그림에서 불꽃 중심: 그림 영역의 왼쪽에서 66%, 아래에서 66% (왼쪽을 볼 때는 좌우가 뒤집힌다)
                Bounds b = visual.bounds;
                float x = visual.flipX ? b.max.x - b.size.x * .66f : b.min.x + b.size.x * .66f;
                return new Vector2(x, b.min.y + b.size.y * .66f);
            }
            return Position + Vector2.up * 1.2f;
        }

        private bool InfectionActive()
        {
            foreach (GameObject obj in patternObjects)
                if (obj != null && obj.GetComponent<InfectionZone>() != null) return true;
            return false;
        }

        // 페이즈 전환: 20초 동안 보스 정지. 조각상 4개를 모두 부수면 그중 1곳에 십자가 안전지대가 생긴다.
        // 20초 뒤 즉사기 발동, 십자가 위에 있는 플레이어만 살아남는다.
        private IEnumerator PhaseTransition()
        {
            phaseTwo = true;
            inTransition = true;
            performing = true;
            health.Invulnerable = true; // 페이즈 전환 동안 보스는 피해를 받지 않는다
            CurrentPattern = "PhaseTransition";
            ClearTelegraphs();
            TintPhaseTwo();
            Animate(BossClip.Stand, 1f);

            var statues = new List<Health>();
            var statuePositions = new List<Vector2>();
            foreach (Vector2 offset in statueOffsets)
            {
                Vector2 pos = ClampToArena(arenaCenter + offset);
                statuePositions.Add(pos);
                statues.Add(CreateStatue(pos));
            }

            TextMesh countdown = CreateLabel();
            GameObject safeZone = null;
            SafeCrossEffect safeFx = null;
            Vector2 safeCenter = Vector2.zero;
            BossTelegraph finalWarning = null;
            DoomEffect doom = null;
            float endsAt = Time.time + transitionDuration;
            float nextWaveAt = Time.time + minionFirstDelay;
            var minions = new List<GameObject>();
            while (Time.time < endsAt)
            {
                if (health.IsDead) yield break;

                // 기둥을 부수는 동안 잡몹이 계속 나와 방해한다. 즉사기 3초 전부터는 더 부르지 않는다.
                minions.RemoveAll(m => m == null);
                if (minionPrefabs != null && minionPrefabs.Length > 0 && Time.time >= nextWaveAt && endsAt - Time.time > 3f + minionWarnTime)
                {
                    nextWaveAt = Time.time + minionInterval;
                    for (int i = 0; i < minionsPerWave && minions.Count + summoning < maxMinions; i++)
                        StartCoroutine(SummonMinion(minionPrefabs[Random.Range(0, minionPrefabs.Length)], MinionSpot(), minions));
                }
                int broken = 0;
                foreach (Health statue in statues)
                    if (statue == null || statue.IsDead) broken++;

                if (safeZone == null && broken == statues.Count && statuePositions.Count > 0)
                {
                    safeCenter = statuePositions[Random.Range(0, statuePositions.Count)];
                    safeZone = CreateSafeZone(safeCenter, endsAt);
                    safeFx = safeZone.GetComponent<SafeCrossEffect>();
                }
                if (safeFx != null)
                {
                    bool occupied = false;
                    foreach (Transform player in AlivePlayers())
                        if (InsideCross(player.position, safeCenter)) { occupied = true; break; }
                    safeFx.Occupied = occupied;
                }

                float remaining = endsAt - Time.time;
                if (doom == null && remaining <= DoomEffect.LeadTime)
                    doom = DoomEffect.Begin(health, Position, arenaCenter, arenaHalfSize, endsAt);
                if (finalWarning == null && remaining <= 3f)
                {
                    Vector2 half = arenaHalfSize + Vector2.one * 1.5f;
                    finalWarning = Rect(arenaCenter - new Vector2(half.x, 0f), arenaCenter + new Vector2(half.x, 0f), half.y * 2f, remaining);
                }

                // 보스가 화면 밖에 있어도 보이도록 화면 위쪽 가운데에 고정
                Camera cam = Camera.main;
                countdown.transform.position = cam != null
                    ? (Vector2)cam.ViewportToWorldPoint(new Vector3(.5f, .8f, 0f))
                    : Position + Vector2.up * 1.6f;
                countdown.text = safeZone != null
                    ? $"즉사기 {Mathf.CeilToInt(remaining)}초\n십자가 마법진 위로 피하세요!"
                    : $"즉사기 {Mathf.CeilToInt(remaining)}초\n조각상을 모두 부수세요 {broken}/{statues.Count}";
                yield return null;
            }

            Fire(finalWarning);
            if (doom != null) doom.Detonate();
            if (safeFx != null) safeFx.Shield();
            foreach (Transform player in AlivePlayers())
            {
                bool safe = safeZone != null && InsideCross(player.position, safeCenter);
                if (!safe) player.GetComponent<Health>().TryDamage(instantDeathDamage, Faction.Enemy, gameObject);
            }

            yield return new WaitForSeconds(.8f);
            foreach (GameObject obj in transitionObjects)
                if (obj != null) Destroy(obj);
            transitionObjects.Clear();
            inTransition = false;
            performing = false;
            health.Invulnerable = false;
            CurrentPattern = string.Empty;
            if (Animated) art.PlayMove();
            yield return new WaitForSeconds(1f);
        }

        // ---------- 페이즈 전환 오브젝트 ----------

        // position은 기둥 몸통 가운데. 그림이 있으면 땅에서 솟아오르고, 부서지면 부서진 기둥으로 남는다.
        private Health CreateStatue(Vector2 position)
        {
            GameObject statue = new GameObject("Boss Statue");
            Health statueHealthComponent;
            if (statueSprite == null)
            {
                statue.transform.position = position;
                statue.AddComponent<PlaceholderVisual>().Configure(statueColor, new Vector2(.9f, 1.4f));
                statue.AddComponent<BoxCollider2D>().size = Vector2.one;
                statue.AddComponent<WorldDepthSort>();
                statueHealthComponent = statue.AddComponent<Health>();
                statueHealthComponent.Configure(Faction.Enemy, statueHealth);
            }
            else
            {
                Vector2 size = statueSprite.bounds.size;
                statue.transform.position = position - Vector2.up * size.y * .5f;
                SpriteRenderer body = PersistentWorld.Networking.NetworkVisualRegistry.AddSprite(statue);
                body.sprite = statueSprite;
                SpriteRenderer glow = null;
                if (statueGlowSprite != null)
                {
                    var glowObject = new GameObject("Glow");
                    glowObject.transform.SetParent(statue.transform, false);
                    glowObject.transform.localPosition = new Vector3(statueGlowOffset.x, statueGlowOffset.y, -.5f);
                    glow = PersistentWorld.Networking.NetworkVisualRegistry.AddSprite(glowObject);
                    glow.sprite = statueGlowSprite;
                    glow.color = statueGlowColor;
                }
                var box = statue.AddComponent<BoxCollider2D>();
                box.size = new Vector2(size.x * .9f, size.y * .9f);
                box.offset = Vector2.up * size.y * .5f;
                statue.AddComponent<WorldDepthSort>();
                statueHealthComponent = statue.AddComponent<Health>();
                statueHealthComponent.Configure(Faction.Enemy, statueHealth, false);
                statueHealthComponent.Died += _ =>
                {
                    box.enabled = false;
                    if (glow != null) glow.enabled = false;
                    if (statueBrokenSprite != null) body.sprite = statueBrokenSprite;
                    else body.enabled = false;
                };
                StartCoroutine(RiseStatue(statue.transform));
                ActorShadow.Attach(statue.transform, size.x * 1.25f, 0f, false);
            }
            statue.AddComponent<CombatStatus>().Immovable = true; // 넉백 스킬에 밀리지 않게
            CombatFeedback.Attach(statueHealthComponent);
            if (statue.GetComponent<CombatFeedback>() is CombatFeedback feedback) feedback.ShowHealthAlways(1.2f, .18f, true);
            transitionObjects.Add(statue);
            return statueHealthComponent;
        }

        // 플레이어와 너무 가깝지 않은 아레나 안 임의 지점
        private Vector2 MinionSpot()
        {
            Vector2 half = arenaHalfSize - Vector2.one;
            Vector2 spot = arenaCenter;
            for (int i = 0; i < 12; i++)
            {
                spot = arenaCenter + new Vector2(Random.Range(-half.x, half.x), Random.Range(-half.y, half.y));
                Transform nearest = null;
                float best = float.MaxValue;
                foreach (Transform p in AlivePlayers())
                {
                    float d = Vector2.Distance(p.position, spot);
                    if (d < best) { best = d; nearest = p; }
                }
                if (nearest == null || best >= 3f) break;
            }
            return spot;
        }

        // 바닥 경고 뒤에 잡몹이 흙먼지와 함께 튀어나온다. 전환이 끝나면 transitionObjects와 함께 사라진다.
        private IEnumerator SummonMinion(GameObject prefab, Vector2 spot, List<GameObject> minions)
        {
            summoning++; // 경고 중인 것도 세어 최대치를 넘지 않게 한다
            BossTelegraph warning = Circle(spot, .8f, minionWarnTime);
            yield return new WaitForSeconds(minionWarnTime);
            summoning--;
            Fire(warning);
            if (!inTransition) yield break;
            GameObject minion = Instantiate(prefab, spot, Quaternion.identity);
            minions.Add(minion);
            transitionObjects.Add(minion);
            if (minion.GetComponent<Health>() is Health minionHealth) CombatFeedback.Attach(minionHealth);
            GroundBurst.Spawn(spot, 1.2f, quakeDebrisSprites, 18, 8);
        }

        // 납작한 상태에서 흔들리며 길어져 살짝 넘쳤다가 제 크기로 선다. 발밑에 먼지 고리를 퍼뜨린다.
        private IEnumerator RiseStatue(Transform statue)
        {
            Vector3 basePosition = statue.position;
            BossTelegraph.Shockwave(basePosition, 1.1f, statueColor);
            float start = Time.time;
            while (statue != null && Time.time < start + statueRiseTime)
            {
                float t = (Time.time - start) / statueRiseTime;
                float height = t < .8f ? Mathf.Lerp(0f, 1.08f, t / .8f) : Mathf.Lerp(1.08f, 1f, (t - .8f) / .2f);
                statue.localScale = new Vector3(1f, Mathf.Max(.01f, height), 1f);
                statue.position = basePosition + Vector3.right * Mathf.Sin(Time.time * 70f) * .04f * (1f - t);
                yield return null;
            }
            if (statue == null) yield break;
            statue.localScale = Vector3.one;
            statue.position = basePosition;
        }

        // 화려한 연출(SafeCrossEffect)을 쓰고, 그림이 없거나 팔 비율이 그림과 다르면 예전처럼 반투명 막대 두 개로 그린다
        private GameObject CreateSafeZone(Vector2 center, float endsAt)
        {
            SafeCrossEffect fx = SafeCrossEffect.Create(center, safeZoneArmLength, safeZoneArmWidth, safeZoneColor, endsAt);
            if (fx != null)
            {
                transitionObjects.Add(fx.gameObject);
                return fx.gameObject;
            }
            GameObject root = new GameObject("Safe Cross");
            root.transform.position = center;
            float length = safeZoneArmLength * 2f;
            CreateBar(root.transform, new Vector2(length, safeZoneArmWidth));
            CreateBar(root.transform, new Vector2(safeZoneArmWidth, length));
            transitionObjects.Add(root);
            return root;
        }

        private void CreateBar(Transform parent, Vector2 size)
        {
            GameObject bar = new GameObject("Bar");
            bar.transform.SetParent(parent, false);
            bar.transform.localScale = new Vector3(size.x, size.y, 1f);
            SpriteRenderer renderer = PersistentWorld.Networking.NetworkVisualRegistry.AddSprite(bar);
            renderer.sprite = CombatFeedback.Square;
            renderer.color = new Color(safeZoneColor.r, safeZoneColor.g, safeZoneColor.b, .5f);
            renderer.sortingOrder = -450;
        }

        // 연출만 보기: 경기장 가운데에 십자가 안전지대를 8초 띄우고 끝에 즉사기 보호막까지 보여 준다 (판정 없음)
        [ContextMenu("테스트: 십자가 안전지대 연출")]
        private void TestSafeCross()
        {
            if (!Application.isPlaying) return;
            StartCoroutine(PreviewSafeCross());
        }

        private IEnumerator PreviewSafeCross()
        {
            float endsAt = Time.time + 8f;
            SafeCrossEffect fx = SafeCrossEffect.Create(arenaCenter, safeZoneArmLength, safeZoneArmWidth, safeZoneColor, endsAt);
            if (fx == null) yield break;
            while (fx != null && Time.time < endsAt)
            {
                bool occupied = false;
                foreach (Transform player in AlivePlayers())
                    if (InsideCross(player.position, arenaCenter)) { occupied = true; break; }
                fx.Occupied = occupied;
                yield return null;
            }
            if (fx == null) yield break;
            fx.Shield();
            yield return new WaitForSeconds(.8f);
            if (fx != null) Destroy(fx.gameObject);
        }

        private bool InsideCross(Vector2 point, Vector2 center)
        {
            Vector2 d = point - center;
            float half = safeZoneArmWidth * .5f;
            return (Mathf.Abs(d.x) <= safeZoneArmLength && Mathf.Abs(d.y) <= half) ||
                   (Mathf.Abs(d.y) <= safeZoneArmLength && Mathf.Abs(d.x) <= half);
        }

        private TextMesh CreateLabel()
        {
            GameObject obj = new GameObject("Phase Countdown");
            TextMesh text = obj.AddComponent<TextMesh>();
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.font = font;
            text.fontSize = 64;
            text.characterSize = .07f;
            text.fontStyle = FontStyle.Bold;
            text.anchor = TextAnchor.LowerCenter;
            text.alignment = TextAlignment.Center;
            text.color = Color.white;
            MeshRenderer renderer = obj.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = font.material;
            renderer.sortingOrder = 5000;
            // 글자 자체는 숨기고 화면 위쪽 경고 띠로 보여 준다 (온라인 서버는 이 글자 내용을 클라이언트에 보낸다)
            renderer.enabled = false;
            obj.AddComponent<BossNoticeView>();
            transitionObjects.Add(obj);
            return text;
        }

        // ---------- 도우미 ----------

        private List<Transform> AlivePlayers()
        {
            var result = new List<Transform>();
            foreach (GameObject player in GameObject.FindGameObjectsWithTag("Player"))
                if (player.GetComponent<Health>() is Health h && !h.IsDead && PersistentWorld.Networking.NetworkGameWorld.SameArea(player.transform.position, Position)) result.Add(player.transform);
            return result;
        }

        private Transform RandomPlayer()
        {
            List<Transform> players = AlivePlayers();
            return players.Count == 0 ? null : players[Random.Range(0, players.Count)];
        }

        private List<Transform> PlayersFartherThan(float distance)
        {
            List<Transform> players = AlivePlayers();
            players.RemoveAll(p => Vector2.Distance(p.position, Position) <= distance);
            return players;
        }

        private Transform NearestPlayer()
        {
            Transform best = null;
            float bestDistance = float.MaxValue;
            foreach (Transform player in AlivePlayers())
            {
                float d = Vector2.Distance(player.position, Position);
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = player;
                }
            }
            return best;
        }

        private void HitPlayers(System.Predicate<Vector2> inside, int damage, HashSet<Health> alreadyHit = null)
        {
            foreach (Transform player in AlivePlayers())
            {
                Health h = player.GetComponent<Health>();
                if (alreadyHit != null && alreadyHit.Contains(h)) continue;
                if (!inside(player.position)) continue;
                if (h.TryDamage(damage, Faction.Enemy, gameObject)) alreadyHit?.Add(h);
            }
        }

        private Projectile Shoot(Vector2 direction, float speed, float lifetime, int damage, Color color) =>
            Projectile.Spawn(Position, direction, damage, Faction.Enemy, gameObject, color, speed, lifetime);

        // 벽·구조물(WorldObstacle)에 닿을 때까지의 끝 지점과 벽면 방향
        private Vector2 CastToWall(Vector2 start, Vector2 dir, out Vector2 normal)
        {
            float radius = bodyCollider != null ? Mathf.Min(bodyCollider.bounds.extents.x, bodyCollider.bounds.extents.y) * .8f : .7f;
            RaycastHit2D best = default;
            float bestDistance = float.MaxValue;
            foreach (RaycastHit2D hit in Physics2D.CircleCastAll(start, radius, dir, 40f))
            {
                if (hit.collider == null || hit.collider.isTrigger || hit.collider == bodyCollider) continue;
                if (hit.collider.GetComponentInParent<WorldObstacle>() == null) continue;
                if (hit.distance < .05f) continue;
                if (hit.distance < bestDistance)
                {
                    bestDistance = hit.distance;
                    best = hit;
                }
            }

            if (best.collider != null)
            {
                normal = best.normal;
                return start + dir * best.distance;
            }
            return RayToArena(start, dir, out normal);
        }

        // 벽에 맞고 튕겨 나가는 방향. 벽면에 너무 붙어 미끄러지면 최소 각도만큼 벽에서 떨어지게 꺾는다.
        private Vector2 Bounce(Vector2 dir, Vector2 normal)
        {
            Vector2 next = Vector2.Reflect(dir, normal).normalized;
            float fromWall = 90f - Vector2.Angle(next, normal);
            if (fromWall < minBounceAngle)
            {
                float side = Mathf.Sign(normal.x * next.y - normal.y * next.x);
                if (side == 0f) side = 1f;
                next = Quaternion.Euler(0f, 0f, side * (90f - minBounceAngle)) * normal;
            }
            return next;
        }

        // 다음 돌진 방향: 반사 각도 주변 후보 중 이전 경로와 가장 덜 겹치고, 플레이어를 지나가는 방향을 고른다
        private Vector2 ChooseBounce(Vector2 from, Vector2 dir, Vector2 normal, List<Vector2> path)
        {
            Vector2 reflected = Bounce(dir, normal);
            Vector2 best = reflected;
            float bestScore = float.MinValue;
            float minLeave = Mathf.Sin(minBounceAngle * Mathf.Deg2Rad);
            List<Transform> players = AlivePlayers();
            // 1차: 반사 각도 ±bounceSearchAngle / 2차(모서리 등에서 1차가 모두 막힌 경우): 벽에서 멀어지는 모든 방향
            for (int pass = 0; pass < 2 && bestScore < 0f; pass++) // 1차 후보가 전부 겹치면 2차로 넓혀 찾는다
            for (float offset = pass == 0 ? -bounceSearchAngle : -180f; offset <= (pass == 0 ? bounceSearchAngle : 180f) + .01f; offset += pass == 0 ? 10f : 15f)
            {
                Vector2 candidate = (Quaternion.Euler(0f, 0f, offset) * reflected).normalized;
                if (Vector2.Dot(candidate, normal) < (pass == 0 ? minLeave : .1f)) continue; // 벽을 타고 미끄러지는 방향 제외
                Vector2 end = CastToWall(from, candidate, out _);
                if (Vector2.Distance(from, end) < 2.5f) continue; // 너무 짧은 돌진 제외

                float cover = 0f;
                for (int k = 1; k <= 6; k++)
                    cover += Mathf.Min(DistanceToPath(Vector2.Lerp(from, end, k / 6f), path), 4f);
                cover /= 6f;

                float playerBonus = 0f;
                foreach (Transform player in players)
                    if (DistanceToSegment(player.position, from, end) <= chargeWidth * .5f + 1f) playerBonus = 1.5f;

                // 이전 경로와 거의 겹치면(평균 거리 2.0 미만) 크게 감점. 플레이어 보너스는 새 공간을 덮을 때만 준다.
                bool overlaps = cover < 2f;
                float score = cover * 2f + (overlaps ? -5f : playerBonus) - Mathf.Abs(offset) * .01f - pass * 1f;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = candidate;
                }
            }
            // 그래도 갈 곳이 없으면 아레나 중앙 쪽으로
            if (bestScore == float.MinValue)
            {
                Vector2 toCenter = arenaCenter - from;
                return toCenter.sqrMagnitude > .01f ? toCenter.normalized : reflected;
            }
            return best;
        }

        private static float DistanceToPath(Vector2 point, List<Vector2> path)
        {
            float min = float.MaxValue;
            for (int i = 0; i < path.Count - 1; i++) min = Mathf.Min(min, DistanceToSegment(point, path[i], path[i + 1]));
            return min;
        }

        private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = ab.sqrMagnitude > 0f ? Mathf.Clamp01(Vector2.Dot(point - a, ab) / ab.sqrMagnitude) : 0f;
            return Vector2.Distance(point, a + ab * t);
        }

        private Vector2 RayToArena(Vector2 start, Vector2 dir, out Vector2 normal)
        {
            Vector2 min = arenaCenter - arenaHalfSize;
            Vector2 max = arenaCenter + arenaHalfSize;
            float t = 40f;
            normal = -dir;
            if (dir.x > .0001f && (max.x - start.x) / dir.x < t) { t = (max.x - start.x) / dir.x; normal = Vector2.left; }
            if (dir.x < -.0001f && (min.x - start.x) / dir.x < t) { t = (min.x - start.x) / dir.x; normal = Vector2.right; }
            if (dir.y > .0001f && (max.y - start.y) / dir.y < t) { t = (max.y - start.y) / dir.y; normal = Vector2.down; }
            if (dir.y < -.0001f && (min.y - start.y) / dir.y < t) { t = (min.y - start.y) / dir.y; normal = Vector2.up; }
            return start + dir * Mathf.Max(0f, t);
        }

        private Vector2 ClampToArena(Vector2 point) => new Vector2(
            Mathf.Clamp(point.x, arenaCenter.x - arenaHalfSize.x, arenaCenter.x + arenaHalfSize.x),
            Mathf.Clamp(point.y, arenaCenter.y - arenaHalfSize.y, arenaCenter.y + arenaHalfSize.y));

        private BossTelegraph Circle(Vector2 center, float radius, float warn) =>
            Track(BossTelegraph.Circle(center, radius, warn, telegraphColor));

        private BossTelegraph Rect(Vector2 start, Vector2 end, float width, float warn) =>
            Track(BossTelegraph.Rect(start, end, width, warn, telegraphColor));

        private BossTelegraph Track(BossTelegraph telegraph)
        {
            telegraphs.Add(telegraph);
            return telegraph;
        }

        private void Fire(BossTelegraph telegraph)
        {
            if (telegraph == null) return;
            telegraphs.Remove(telegraph);
            telegraph.Fire();
        }

        private void ClearTelegraphs()
        {
            foreach (BossTelegraph telegraph in telegraphs)
                if (telegraph != null) telegraph.Cancel();
            telegraphs.Clear();
        }

        private static Vector2 Direction(float degrees) =>
            new Vector2(Mathf.Cos(degrees * Mathf.Deg2Rad), Mathf.Sin(degrees * Mathf.Deg2Rad));
    }
}
