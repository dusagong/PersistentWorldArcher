using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using PersistentWorld.Combat;
using PersistentWorld.Core;
using PersistentWorld.Items;
using PersistentWorld.Player;
using PersistentWorld.UI;
using PersistentWorld.World;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace PersistentWorld.Networking
{
    [DefaultExecutionOrder(-200)]
    public sealed partial class NetworkGameWorld : MonoBehaviour
    {
        public static NetworkGameWorld Instance { get; private set; }
        public NetworkManager manager;
        public GameObject actorPrefab, bossPrefab, wolfPrefab;
        public Transform[] maps;
        public NetworkGameAssets assets;
        public Camera gameCamera;
        public Color[] mapBackgrounds;
        public float[] mapCameraSizes;
        public Vector2[] mapSpawns;
        public readonly PartyState Parties = new PartyState();
        public readonly Dictionary<ulong, ArcherController> Actors = new Dictionary<ulong, ArcherController>();
        public GameFrame Frame { get; private set; }
        public PlayerFrame Local => Frame?.players?.FirstOrDefault(p => p.id == manager.LocalClientId);
        public bool BossBattleActive => Parties.BossParty != 0 && CurrentBoss != null && !CurrentBoss.GetComponent<Health>().IsDead;
        public BossController CurrentBoss { get; private set; }
        // 늑대 보스방(두 번째 필드의 보스)
        public WolfBossController CurrentWolf { get; private set; }
        private GameArea caveEntryArea = GameArea.Field2;
        private CaveDungeonFloor CaveFloor => maps != null && maps.Length > (int)GameArea.CaveFloor1 && maps[(int)GameArea.CaveFloor1] != null
            ? maps[(int)GameArea.CaveFloor1].GetComponentInChildren<CaveDungeonFloor>(true) : null;
        private CaveDungeonSecondFloor CaveSecondFloor => maps != null && maps.Length > (int)GameArea.CaveFloor2 && maps[(int)GameArea.CaveFloor2] != null
            ? maps[(int)GameArea.CaveFloor2].GetComponentInChildren<CaveDungeonSecondFloor>(true) : null;
        private CaveDungeonBossRoom CaveBossRoom => maps != null && maps.Length > (int)GameArea.CaveFloor3 && maps[(int)GameArea.CaveFloor3] != null
            ? maps[(int)GameArea.CaveFloor3].GetComponentInChildren<CaveDungeonBossRoom>(true) : null;
        public bool BattleActiveIn(GameArea area) => area.IsDungeon()
            ? Parties.RoomParty(GameArea.CaveFloor1) != 0 && (area == GameArea.CaveFloor1
                ? CaveFloor != null && CaveFloor.Active : area == GameArea.CaveFloor2
                ? CaveSecondFloor != null && CaveSecondFloor.Active : CaveBossRoom != null && CaveBossRoom.Active && !CaveBossRoom.Cleared)
            : area == GameArea.WolfArena
            ? Parties.RoomParty(GameArea.WolfArena) != 0 && CurrentWolf != null && !CurrentWolf.GetComponent<Health>().IsDead
            : BossBattleActive;
        public int ValidationStage { get; set; }
        private readonly HashSet<SpriteRenderer> scenery = new HashSet<SpriteRenderer>();
        private readonly Dictionary<ulong, string> messages = new Dictionary<ulong, string>();
        private readonly Dictionary<ulong, float> messageTimes = new Dictionary<ulong, float>();
        private ServerWorldEntity boss, wolf;
        // 늑대 이펙트 신호: 그림 보간과 같은 시각(0.1초 늦게)에 재생하려고 잠깐 모아 둔다
        private readonly List<EffectFrame> pendingWolfFx = new List<EffectFrame>();
        private GameArea bossResultArea;
        private int previousWolfParty;
        private NetworkGameView view;
        // 클라이언트 화면에 그려진 그림 (id = SpriteFrame.id). 화면 연출(나무 뒤 실루엣)이 읽기만 한다
        public SpriteRenderer ClientVisual(int id) => view != null ? view.Visual(id) : null;
        public Vector3 RenderedPosition(int visual, Vector3 fallback) => view != null ? view.Position(visual, fallback) : fallback;
        private NetworkPartyHud hud;
        private float nextFrame;
        private int hitSequence;
        private readonly List<HitFrame> recentHits = new List<HitFrame>();
        private int lastHit;
        // 보이기만 하는 연출 신호: 서버는 기록만 하고, 클라이언트가 받아서 직접 그린다
        private int effectSequence, lastEffect;
        private readonly List<EffectFrame> recentEffects = new List<EffectFrame>();
        private PersistentWorld.World.DoomEffect clientDoom;
        // 보스를 잡으면 만든 딜량표. 참가자가 보스방에 있는 동안 그 사람의 프레임에 싣는다.
        private BossResultFrame bossResult;
        private static int bossResultSequence;

        public static bool IsServerWorld => Instance != null && Instance.manager != null && Instance.manager.IsServer;

        // 온라인 서버면 연출 신호를 기록하고 true. 그 외(혼자 하기·클라이언트)는 false라 호출한 쪽이 직접 그린다.
        public static bool RecordEffect(EffectFrame effect)
        {
            if (!IsServerWorld) return false;
            effect.sequence = ++Instance.effectSequence;
            effect.time = Time.unscaledTimeAsDouble;
            Instance.recentEffects.Add(effect);
            return true;
        }

        public Sprite[] BossDebris => bossPrefab != null && bossPrefab.GetComponent<BossController>() is BossController boss ? boss.QuakeDebris : null;

        private void PlayEffect(EffectFrame effect)
        {
            switch (effect.kind)
            {
                case EffectFrame.Burst:
                    PersistentWorld.World.GroundBurst.Replay(effect, effect.debris == 1 ? BossDebris : null);
                    break;
                case EffectFrame.DoomBegin:
                    if (clientDoom != null) Destroy(clientDoom.gameObject);
                    clientDoom = PersistentWorld.World.DoomEffect.Begin(null, effect.position, effect.direction, effect.size, Time.time + effect.duration);
                    break;
                case EffectFrame.DoomDetonate:
                    if (clientDoom != null) clientDoom.Detonate();
                    clientDoom = null;
                    break;
                case EffectFrame.DoomCancel:
                    if (clientDoom != null) Destroy(clientDoom.gameObject);
                    clientDoom = null;
                    break;
                case EffectFrame.WolfFx:
                    WolfFxNet.Replay(effect);
                    break;
                case EffectFrame.ChargeWarn:
                    // 신호가 기록된 뒤 이 화면 정보가 만들어지기까지 지난 시간(서버 기준)만큼 경고를 줄여 보스 출발과 맞춘다
                    if (Frame != null) effect.duration -= Mathf.Max(0f, (float)(Frame.time - effect.time));
                    PersistentWorld.World.ChargeWarning.Replay(effect);
                    break;
            }
        }
        private readonly Dictionary<ulong, int> tutorialProgress = new Dictionary<ulong, int>();
        private readonly Dictionary<ulong, int> attackSequences = new Dictionary<ulong, int>();
        private int previousBossParty;
        private int viewedArea = -1;
        private bool headlessLoadClient;
        public static Vector2 Origin(GameArea area) => Vector2.right * ((int)area * 1000);
        public static GameArea AreaAt(Vector2 position) => (GameArea)Mathf.Clamp(Mathf.RoundToInt(position.x / 1000), 0, (int)GameArea.CaveFloor3);
        public static bool SameArea(Vector2 a, Vector2 b) => Instance == null || AreaAt(a) == AreaAt(b);

        private void Awake()
        {
            Debug.Log("PWA_WORLD_INITIALIZING");
            Instance = this;
            Health.DamageApplied += RecordHit;
            Application.runInBackground = true;
            bool server = NetworkSandbox.HasArgument("-pwa-server");
            if (server && NetworkSandbox.HasArgument("-pwa-skill-visibility-validation")) gameObject.AddComponent<SkillVisibilityProbe>();
            if (server && NetworkSandbox.HasArgument("-pwa-projectile-input-validation")) gameObject.AddComponent<ProjectileInputProbe>();
#if UNITY_SERVER && !UNITY_EDITOR
            server = true;
#endif
            NetworkVisualRegistry.Begin(server);
            DamageNumber.PrewarmFont();
            headlessLoadClient = !server && Application.isBatchMode && NetworkSandbox.HasArgument("-pwa-load-client") &&
                SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null;
            if ((server || headlessLoadClient) && SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                ServerSpriteAlpha.Prepare(assets);
            gameCamera.enabled = !server;
            PrepareProgress(server);
            foreach (Transform map in maps)
            {
                foreach (SpriteRenderer sprite in map.GetComponentsInChildren<SpriteRenderer>(true))
                    if (sprite.GetComponentInParent<ServerWorldEntity>() == null) scenery.Add(sprite);
                foreach (Collider2D collider in map.GetComponentsInChildren<Collider2D>(true))
                    collider.enabled = collider.enabled && (server || (collider.GetComponentInParent<WorldObstacle>() != null && collider.GetComponentInParent<ServerWorldEntity>() == null));
                foreach (Rigidbody2D body in map.GetComponentsInChildren<Rigidbody2D>(true))
                    if (!server) body.simulated = body.bodyType == RigidbodyType2D.Static &&
                        body.GetComponentsInChildren<Collider2D>().Any(c => c.enabled && c.GetComponentInParent<WorldObstacle>() != null);
                foreach (ServerWorldEntity entity in map.GetComponentsInChildren<ServerWorldEntity>(true))
                {
                    entity.SetSimulation(false);
                    if (!server) foreach (Renderer renderer in entity.GetComponentsInChildren<Renderer>(true)) renderer.enabled = false;
                    if (entity.GetComponent<WolfBossController>() != null) { wolf = entity; CurrentWolf = entity.GetComponent<WolfBossController>(); }
                    else if (entity.GetComponent<BossController>() != null) { boss = entity; CurrentBoss = entity.GetComponent<BossController>(); }
                }
            }
            if (server)
            {
                foreach (SpriteRenderer sprite in FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None))
                    if (!scenery.Contains(sprite)) NetworkVisualRegistry.Track(sprite);
                foreach (LineRenderer line in FindObjectsByType<LineRenderer>(FindObjectsSortMode.None)) NetworkVisualRegistry.Track(line);
            }
            manager.OnServerStarted += ServerStarted;
            manager.OnClientConnectedCallback += ClientConnected;
            if (!server)
            {
                Application.targetFrameRate = 60;
                for (int i = 1; i < maps.Length; i++) maps[i].gameObject.SetActive(false);
                view = new NetworkGameView(assets, new GameObject("Server Render Proxies").transform);
                hud = gameObject.AddComponent<NetworkPartyHud>();
                gameObject.AddComponent<QuestWindow>().Bind(this);
                if (!Application.isBatchMode || NetworkSandbox.HasArgument("-pwa-capture"))
                    gameObject.AddComponent<PersistentWorld.UI.CombatHud>().BindOnline(this, hud);
            }
            Debug.Log("PWA_WORLD_INITIALIZED server=" + server);
        }
        private void ServerStarted()
        {
            manager.CustomMessagingManager.RegisterNamedMessageHandler("GameResync", RequestResync);
            StartQuests();
            CurrentBoss.GetComponent<Health>().Died += AwardBoss;
            if (CurrentWolf != null) CurrentWolf.GetComponent<Health>().Died += AwardWolf;
            if (CaveBossRoom != null) CaveBossRoom.Defeated += AwardCaveBoss;
            foreach (ServerWorldEntity entity in FindObjectsByType<ServerWorldEntity>(FindObjectsSortMode.None))
            {
                if (entity.area == GameArea.Field || entity.area == GameArea.Field2) PrepareFieldEnemy(entity);
                if (!entity.area.IsBoss() && entity.area != GameArea.CaveFloor3) entity.SetSimulation(true);
            }
        }
        private void ClientConnected(ulong id)
        {
            if (!manager.IsServer && id == manager.LocalClientId)
            {
                manager.CustomMessagingManager.RegisterNamedMessageHandler("GameFrame", Receive);
                manager.CustomMessagingManager.RegisterNamedMessageHandler("GamePrivate", ReceivePersonal);
            }
        }
        private void Start()
        {
            if (view != null)
                foreach (ServerWorldEntity entity in FindObjectsByType<ServerWorldEntity>(FindObjectsSortMode.None))
                    foreach (Renderer renderer in entity.GetComponentsInChildren<Renderer>(true)) renderer.enabled = false;
        }
        public void Spawn(NetworkSandboxPlayer pawn)
        {
            if (!manager.IsServer) return;
            WakeArea(GameArea.Town);
            ArcherController actor = Instantiate(actorPrefab).GetComponent<ArcherController>();
            foreach (SpriteRenderer renderer in actor.GetComponentsInChildren<SpriteRenderer>(true)) NetworkVisualRegistry.Track(renderer);
            NetworkActorContext context = actor.GetComponent<NetworkActorContext>();
            context.ClientId = pawn.OwnerClientId; context.Area = GameArea.Town;
            actor.AcceptLocalInput = false; actor.name = "Player " + pawn.OwnerClientId;
            BindCharacter(pawn.OwnerClientId, actor);
            actor.transform.position = TownSpawn(pawn.OwnerClientId);
            ActorShadow.Attach(actor.transform, .62f, 0);
            Actors[pawn.OwnerClientId] = actor;
            Parties.Add(pawn.OwnerClientId, manager.GetComponent<NetworkSandbox>().PlayerName(pawn.OwnerClientId));
            if (Application.isBatchMode && NetworkSandbox.HasArgument("-pwa-field-soak-validation"))
            {
                GameArea validationArea = NetworkSandbox.Argument("-pwa-validation-area") == "Field2" ? GameArea.Field2 : GameArea.Field;
                Teleport(pawn.OwnerClientId, validationArea, mapSpawns[(int)validationArea]);
            }
            pawn.Position.Value = actor.transform.position;
        }
        public void Remove(ulong id)
        {
            movementClocks.Remove(id);
            recipientAreas.Remove(id); personalState.Remove(id); personalSent.Remove(id); resyncRequests.Remove(id);
            ClearQuestClient(id);
            ClearPractice(id);
            Parties.Remove(id);
            if (Actors.TryGetValue(id, out ArcherController actor)) Destroy(actor.gameObject);
            Actors.Remove(id); messages.Remove(id); messageTimes.Remove(id);
            tutorialProgress.Remove(id);
            attackSequences.Remove(id);
            ReleaseCharacter(id);
        }
        public Transform NearestLivingPlayer(Vector2 position)
        {
            Transform nearest = null;
            float distance = float.PositiveInfinity;
            foreach (ArcherController actor in Actors.Values)
            {
                if (actor == null || actor.Health.IsDead || !SameArea(position, actor.transform.position)) continue;
                float squared = ((Vector2)actor.transform.position - position).sqrMagnitude;
                if (squared >= distance) continue;
                distance = squared; nearest = actor.transform;
            }
            return nearest;
        }
        public void Input(ulong id, Vector2 movement, Vector2 aim, Vector2 target, int buttons, double sentAt = 0)
        {
            if (!Actors.TryGetValue(id, out ArcherController actor)) return;
            if (!Finite(movement) || !Finite(aim) || !Finite(target)) return;
            RecordMovementClock(id, sentAt);
            actor.SetExternalMovement(movement, aim);
            actor.Skills.UpdateTarget(target);
            if (actor.Health.IsDead) return;
            if (movement.sqrMagnitude > .01f) RecordPractice(id, 1);
            if ((buttons & 1024) != 0) ItemAction(id, ItemCommand.UsePotion, "", 0);
            if ((buttons & 2048) != 0) ItemAction(id, ItemCommand.UsePotion, "", 1);
            if ((buttons & 4) != 0 && actor.TryBackstep()) { RecordPractice(id, 4); QuestDashSucceeded(id); }
            if ((buttons & 8) != 0 && actor.Skills.BeginSkill(0, target)) RecordPractice(id, 8);
            if ((buttons & 16) != 0 && actor.Skills.BeginSkill(1, target)) RecordPractice(id, 8);
            if ((buttons & 32) != 0 && actor.Skills.BeginSkill(2, target)) RecordPractice(id, 8);
            if ((buttons & 64) != 0) actor.Skills.ReleaseSkill(0);
            if ((buttons & 128) != 0) actor.Skills.ReleaseSkill(1);
            if ((buttons & 256) != 0) actor.Skills.ReleaseSkill(2);
            if ((buttons & 2) != 0 && actor.Skills.TrySpecial()) RecordPractice(id, 16);
            if ((buttons & 1) != 0 && actor.TryBasicAttack())
            { attackSequences.TryGetValue(id, out int sequence); attackSequences[id] = sequence + 1; RecordPractice(id, 2); }
            if ((buttons & 512) != 0 && !actor.Skills.IsHolding) Interact(id);
        }
        public static bool Finite(Vector2 value) => !float.IsNaN(value.x) && !float.IsNaN(value.y) && !float.IsInfinity(value.x) && !float.IsInfinity(value.y);
        public void Command(ulong id, PartyCommand command, ulong target, int first, int second)
        {
            if (!Actors.TryGetValue(id, out ArcherController actor)) return;
            string reason = "";
            switch (command)
            {
                case PartyCommand.QuestAction: QuestAction(id, first, second); break;
                case PartyCommand.Create: Parties.Create(id, out reason); break;
                case PartyCommand.Invite: Parties.Invite(id, target, Time.unscaledTime, out reason); break;
                case PartyCommand.Accept: Parties.Respond(id, true, Time.unscaledTime, out reason); break;
                case PartyCommand.Decline: Parties.Respond(id, false, Time.unscaledTime, out reason); break;
                case PartyCommand.Leave:
                    bool inPartyRoom = Parties.Members[id].Area.IsPartyRoom();
                    if (Parties.Leave(id, out reason) && inPartyRoom) ReturnToTown(id);
                    break;
                case PartyCommand.Interact: Interact(id); break;
                case PartyCommand.Equip:
                    if (actor.Health.IsDead) { reason = "사망 중에는 스킬을 바꿀 수 없습니다."; break; }
                    reason = actor.Loadout.Equip(first, (SkillId)second) ? "스킬 장착을 변경했습니다." : "스킬 교체는 마을에서만 가능합니다. 중복·다른 직업 스킬도 장착할 수 없습니다.";
                    break;
                case PartyCommand.ChangeClass:
                    if (!actor.Loadout.CanChangeSkills || actor.Health.IsDead || !Enum.IsDefined(typeof(CharacterClass), first)) { reason = "마을에서만 직업을 바꿀 수 있습니다."; break; }
                    ChangeOnlineClass(id, actor, (CharacterClass)first);
                    reason = "직업을 변경했습니다."; break;
                case PartyCommand.LearnBossSkill:
                    if (!actor.Health.IsDead && actor.Loadout.CanChangeSkills && actor.Loadout.UseBossSkillBook())
                        reason = "보스 스킬을 배웠습니다.";
                    break;
                case PartyCommand.Menu: actor.SetMenuOpen(first != 0); break;
                case PartyCommand.Tutorial:
                    if (Parties.Members[id].Area.IsPartyRoom() || actor.Health.IsDead)
                    { reason = "보스전 또는 사망 중에는 연습장에 입장할 수 없습니다."; break; }
                    if (Parties.Members[id].Area == GameArea.Tutorial) ReturnToTown(id);
                    else
                    {
                        Teleport(id, GameArea.Tutorial, PracticeSpawn(id));
                        ResetPractice(id);
                    }
                    break;
                case PartyCommand.ResetPractice:
                    if (Parties.Members[id].Area == GameArea.Tutorial && !actor.Health.IsDead) ResetPractice(id);
                    break;
                case PartyCommand.Logout:
                    characters[id].Forget = true;
                    manager.DisconnectClient(id, "로그아웃했습니다.");
                    return;
            }
            if (!string.IsNullOrEmpty(reason)) Message(id, reason);
        }
        public void Message(ulong id, string text) { messages[id] = text; messageTimes[id] = Time.unscaledTime + 4; }
        public string LastMessage(ulong id) => messages.TryGetValue(id, out string text) ? text : "";
        private void Interact(ulong id)
        {
            ArcherController actor = Actors[id];
            if (actor.Health.IsDead) return;
            if (NearSmith(id, actor, 1.3f))
            {
                QuestShow(id, "NPC_ROOT");
                // A '?' means this player can report/finish: use the existing validated
                // quest route immediately instead of asking about crafting first.
                if (Quest(id).Ready(QuestMaterials(id))) QuestAction(id, 0, Conversation(id).sequence);
                return;
            }
            ScenePortal portal = FindObjectsByType<ScenePortal>(FindObjectsSortMode.None)
                .Where(p => Vector2.Distance(p.transform.position, actor.transform.position) <= 1.3f).OrderBy(p => Vector2.Distance(p.transform.position, actor.transform.position)).FirstOrDefault();
            if (portal != null) { UsePortal(id, portal); return; }
            NpcDialogue npc = FindObjectsByType<NpcDialogue>(FindObjectsSortMode.None)
                .FirstOrDefault(p => Vector2.Distance(p.transform.position, actor.transform.position) <= 1.3f);
            if (npc != null) { npc.Interact(actor.gameObject); Message(id, DialogueState.Speaker + ": " + DialogueState.Line); DialogueState.Clear(); }
        }
        public void UsePortal(ulong id, ScenePortal portal)
        {
            if (!manager.IsServer || !Actors.TryGetValue(id, out ArcherController actor) || actor.Health.IsDead ||
                Vector2.Distance(actor.transform.position, portal.transform.position) > 1.3f) return;
            GameArea sourceArea = Parties.Members[id].Area;
            if (DefeatRemaining(sourceArea) > 0) return;
            if (victoryPortals.TryGetValue(sourceArea, out var victory) && victory == portal)
            {
                if (sourceArea == GameArea.CaveFloor3)
                { EndCaveRun(false, true); return; }
                int index = 0;
                foreach (var member in Parties.Group(Parties.Members[id].Party).Where(m => m.Area == sourceArea))
                    ReturnToTownAt(member.Id, ClearLanding(FountainArrival() + Vector2.right * (.5f * index++)));
                return;
            }
            if (portal.Destination == "CaveFloor1")
            {
                CaveDungeonFloor floor = CaveFloor;
                if (floor == null || !floor.Ready) { Message(id, "동굴이 아직 준비되지 않았습니다."); return; }
                SyncMembers();
                if (!Parties.EnterDungeon(id, out ulong[] enteringCave, out string caveReason)) { Message(id, caveReason); return; }
                caveEntryArea = sourceArea;
                for (int i = 0; i < enteringCave.Length; i++)
                    Teleport(enteringCave[i], GameArea.CaveFloor1, mapSpawns[(int)GameArea.CaveFloor1] + Vector2.right * (.6f * i));
                floor.StartRun((ulong)Parties.RoomParty(GameArea.CaveFloor1), enteringCave.Length);
                foreach (ulong member in enteringCave) Message(member, "파티가 동굴 1층에 입장했습니다.");
                return;
            }
            if (Parties.Members[id].Area.IsDungeon())
            {
                if (portal.Destination == "CaveExit") EndCaveRun(true);
                else if (portal.Destination == "CaveNext")
                {
                    if (Parties.Members[id].Area == GameArea.CaveFloor1)
                        ChangeCaveFloor(id, GameArea.CaveFloor2);
                    else if (Parties.Members[id].Area == GameArea.CaveFloor2)
                        ChangeCaveFloor(id, GameArea.CaveFloor3);
                }
                else if (portal.Destination == "CavePrevious")
                {
                    if (sourceArea == GameArea.CaveFloor2) ChangeCaveFloor(id, GameArea.CaveFloor1);
                    else if (sourceArea == GameArea.CaveFloor3)
                    {
                        if (CaveBossRoom != null && CaveBossRoom.Cleared) EndCaveRun(true);
                        else ChangeCaveFloor(id, GameArea.CaveFloor2);
                    }
                }
                return;
            }
            if (portal.Destination == "BossArena" || portal.Destination == "WolfArena")
            {
                GameArea room = portal.Destination == "WolfArena" ? GameArea.WolfArena : GameArea.BossArena;
                int previousOwner = room == GameArea.WolfArena ? previousWolfParty : previousBossParty;
                if (Parties.RoomParty(room) == 0 && (previousOwner != 0 || victoryPortals.ContainsKey(room) || defeatEnds.ContainsKey(room)))
                {
                    if (room == GameArea.WolfArena) ResetWolf(); else ResetBoss();
                }
                ServerWorldEntity entity = room == GameArea.WolfArena ? wolf : boss;
                if (entity == null) { Message(id, "보스가 아직 준비되지 않았습니다."); return; }
                SyncMembers();
                if (!Parties.EnterBoss(id, room, out ulong[] entering, out string reason)) { Message(id, reason); return; }
                for (int i = 0; i < entering.Length; i++) Teleport(entering[i], room, mapSpawns[(int)room] + Vector2.right * (.6f * i));
                // 들어온 인원수만큼 보스 체력을 늘린다 (1인 1.0 / 2인 1.4 / 3인 1.8 / 4인 2.2)
                if (entity.GetComponent<WolfBossController>() is WolfBossController wolfBoss) wolfBoss.ScaleForParty(entering.Length);
                else if (entity.GetComponent<BossController>() is BossController golemBoss) golemBoss.ScaleForParty(entering.Length);
                entity.SetSimulation(true);
                if (room == GameArea.WolfArena) previousWolfParty = Parties.RoomParty(room); else previousBossParty = Parties.BossParty;
                foreach (ulong member in entering) Message(member, reason);
            }
            else if (Parties.Members[id].Area.IsBoss())
            {
                // 보스방에서 나가는 문: 그 방의 파티원이 함께 나간다 (살아 있으면 문이 가리키는 필드로, 아니면 마을로)
                GameArea room = Parties.Members[id].Area;
                GameArea? field = portal.Destination == "Field" ? GameArea.Field : portal.Destination == "Field2" ? GameArea.Field2 : (GameArea?)null;
                foreach (PartyMember member in Parties.Group(Parties.Members[id].Party))
                {
                    if (member.Area != room) continue;
                    if (field is GameArea target && !Actors[member.Id].Health.IsDead)
                        TravelTo(member.Id, room, target);
                    else ReturnToTown(member.Id);
                }
            }
            else if (portal.Destination == "Field") TravelTo(id, sourceArea, GameArea.Field);
            else if (portal.Destination == "Field2") TravelTo(id, sourceArea, GameArea.Field2);
            else if (portal.Destination == "Town") TravelTo(id, sourceArea, GameArea.Town);
        }
        public void ReturnToTown(ulong id)
        {
            if (!Actors.TryGetValue(id, out ArcherController actor)) return;
            ReturnToTownAt(id, Origin(GameArea.Town) + TownSpawn(id));
        }
        private Vector2 TownSpawn(ulong id) => mapSpawns[(int)GameArea.Town] + new Vector2((int)(id % 4) - 1.5f, 0);
        private void ChangeCaveFloor(ulong id, GameArea destination)
        {
            SyncMembers();
            GameArea source = Parties.Members[id].Area;
            if (!Parties.CanChangeDungeonFloor(id, source, out ulong[] moving, out string reason)) { Message(id, reason); return; }
            if (moving.Any(member => !Actors.ContainsKey(member))) { Message(id, "파티원 연결을 확인해주세요."); return; }
            Vector2 spawn;
            if (source == GameArea.CaveFloor1 && destination == GameArea.CaveFloor2)
            {
                // Existing floors intentionally have no kill gate.
                if (CaveFloor == null || !CaveFloor.Active || CaveSecondFloor == null || !CaveSecondFloor.Ready ||
                    mapSpawns == null || mapSpawns.Length <= (int)destination)
                { Message(id, "동굴 2층이 아직 준비되지 않았습니다."); return; }
                WakeArea(destination);
                spawn = mapSpawns[(int)destination];
                if (!CaveSecondFloor.Active)
                    CaveSecondFloor.StartRun((ulong)Parties.RoomParty(GameArea.CaveFloor1), CaveFloor.PartySize);
            }
            else if (source == GameArea.CaveFloor2 && destination == GameArea.CaveFloor3)
            {
                if (CaveFloor == null || !CaveFloor.Active || CaveSecondFloor == null || !CaveSecondFloor.Active ||
                    CaveBossRoom == null || !CaveBossRoom.Ready || mapSpawns == null || mapSpawns.Length <= (int)destination)
                { Message(id, "동굴 3층이 아직 준비되지 않았습니다."); return; }
                WakeArea(destination);
                spawn = mapSpawns[(int)destination];
                if (!CaveBossRoom.Active)
                {
                    if (bossResultArea == GameArea.CaveFloor3) bossResult = null;
                    CaveBossRoom.StartRun((ulong)Parties.RoomParty(GameArea.CaveFloor1), CaveFloor.PartySize);
                }
                if (!CaveBossRoom.Active) { Message(id, "보스전을 시작하지 못했습니다."); return; }
            }
            else if ((source == GameArea.CaveFloor2 && destination == GameArea.CaveFloor1) ||
                     (source == GameArea.CaveFloor3 && destination == GameArea.CaveFloor2))
            {
                ScenePortal previous = maps[(int)destination].GetComponentsInChildren<ScenePortal>(true)
                    .FirstOrDefault(p => p.Destination == "CaveNext");
                if (previous == null || CaveFloor == null || !CaveFloor.Active ||
                    (destination == GameArea.CaveFloor2 && (CaveSecondFloor == null || !CaveSecondFloor.Active)))
                { Message(id, "이전 층 출구가 아직 준비되지 않았습니다."); return; }
                spawn = (Vector2)previous.transform.position - Origin(destination) + Vector2.down;
                if (source == GameArea.CaveFloor3)
                {
                    CaveBossRoom?.ResetRun();
                    if (bossResultArea == GameArea.CaveFloor3) bossResult = null;
                    ClearRoom(GameArea.CaveFloor3);
                }
            }
            else return;
            for (int i = 0; i < moving.Length; i++)
            {
                // The boss entrance narrows at the sides: extending one row to the
                // right places player four outside its wall. Keep the party inside.
                Vector2 offset = destination == GameArea.CaveFloor3 && moving.Length > 1
                    ? new Vector2(i % 2 == 0 ? -.4f : .4f, (i / 2) * .8f)
                    : Vector2.right * (.6f * i);
                Teleport(moving[i], destination, spawn + offset);
                Message(moving[i], $"동굴 {(int)destination - (int)GameArea.CaveFloor1 + 1}층으로 이동했습니다.");
            }
        }
        private void EndCaveRun(bool returnToEntrance = false, bool returnToFountain = false)
        {
            ClearBattleTravel(GameArea.CaveFloor3);
            CaveFloor?.ResetRun();
            CaveSecondFloor?.ResetRun();
            CaveBossRoom?.ResetRun();
            if (bossResultArea == GameArea.CaveFloor3) bossResult = null;
            int arrival = 0;
            foreach (PartyMember member in Parties.Members.Values.Where(m => m.Area.IsDungeon()).ToArray())
                if (returnToEntrance && Actors.TryGetValue(member.Id, out var actor) && !actor.Health.IsDead)
                    TravelTo(member.Id, GameArea.CaveFloor1, caveEntryArea);
                else if (returnToFountain)
                    ReturnToTownAt(member.Id, ClearLanding(FountainArrival() + Vector2.right * (.5f * arrival++)));
                else ReturnToTown(member.Id);
            ClearRoom(GameArea.CaveFloor1);
            if (maps != null && maps.Length > (int)GameArea.CaveFloor2 && maps[(int)GameArea.CaveFloor2] != null)
                ClearRoom(GameArea.CaveFloor2);
            if (maps != null && maps.Length > (int)GameArea.CaveFloor3 && maps[(int)GameArea.CaveFloor3] != null)
                ClearRoom(GameArea.CaveFloor3);
        }
        public void Teleport(ulong id, GameArea area, Vector2 local)
        {
            if (!Actors.TryGetValue(id, out ArcherController actor)) return;
            WakeArea(area);
            QuestClose(id);
            if (area != GameArea.Tutorial) ClearPractice(id);
            actor.Skills.Cancel(); actor.SetMenuOpen(false); actor.SetExternalMovement(Vector2.zero, Vector2.right);
            actor.GetComponent<Rigidbody2D>().linearVelocity = Vector2.zero;
            actor.transform.position = Origin(area) + local; actor.GetComponent<NetworkActorContext>().Area = area;
            actor.Health.Invulnerable = area == GameArea.Tutorial;
            Parties.Move(id, area); Physics2D.SyncTransforms();
        }
        private void SyncMembers()
        {
            foreach (var pair in Actors) if (Parties.Members.TryGetValue(pair.Key, out PartyMember member)) member.Alive = !pair.Value.Health.IsDead;
        }

        // Also used by the memory-only local dungeon launcher, without running account/save ticks.
        public void TickDungeonTravel()
        {
            if (!IsServerWorld) return;
            SyncMembers();
            int caveParty = Parties.RoomParty(GameArea.CaveFloor1);
            if (caveParty != 0) TickCaveTravel(caveParty);
            else if ((CaveFloor != null && CaveFloor.Active) || (CaveSecondFloor != null && CaveSecondFloor.Active) ||
                (CaveBossRoom != null && CaveBossRoom.Active)) EndCaveRun();
        }
        private void Update()
        {
            if (!manager.IsListening)
            {
                Frame = null; personal = null; decoder.Reset(); localPrediction.Reset(); LocalMovement = Vector2.zero;
                viewedArea = -1;
                view?.Clear();
                WolfPuppet.Remove();
                AbyssBossPuppet.Remove();
                pendingWolfFx.Clear();
                ApplyInventory(null);
                clientSmithRequest = 0;
                return;
            }
            if (!manager.IsServer) return;
            // Active Update matches the existing 50Hz physics. Clients still render at 60fps.
            int serverRate = Actors.Count == 0 ? 10 : 50;
            if (Application.targetFrameRate != serverRate) Application.targetFrameRate = serverRate;
            UpdateAreaActivity();
            QuestTick();
            if (Time.unscaledTime >= nextSave)
            {
                nextSave = Time.unscaledTime + 1;
                SaveProgress();
            }
            if (Application.isBatchMode && NetworkSandbox.HasArgument("-pwa-field-soak-validation"))
                foreach (var pair in Actors)
                    if (Parties.Members[pair.Key].Area == GameArea.Town && !pair.Value.Health.IsDead)
                    {
                        GameArea area = NetworkSandbox.Argument("-pwa-validation-area") == "Field2" ? GameArea.Field2 : GameArea.Field;
                        Teleport(pair.Key, area, mapSpawns[(int)area]);
                    }
            Parties.Expire(Time.unscaledTime);
            TickDungeonTravel();
            // 보스방마다: 들어간 파티가 전멸하면 마을로
            TickBattleTravel();
            if (previousBossParty != 0 && Parties.BossParty == 0) ResetBoss();
            previousBossParty = Parties.BossParty;
            int wolfParty = Parties.RoomParty(GameArea.WolfArena);
            if (previousWolfParty != 0 && wolfParty == 0) ResetWolf();
            previousWolfParty = wolfParty;
            if (Time.unscaledTime < nextFrame) return;
            nextFrame += .1f;
            if (Time.unscaledTime - nextFrame > .1f) nextFrame = Time.unscaledTime + .1f;
            recentHits.RemoveAll(hit => Time.unscaledTimeAsDouble - hit.time > 1);
            // 늑대 이펙트는 아주 잦아서 짧게만 들고 있는다 (화면 정보는 0.1초마다 빠짐없이 가므로 충분하다)
            recentEffects.RemoveAll(effect => Time.unscaledTimeAsDouble - effect.time > (effect.kind == EffectFrame.WolfFx ? .5 : 1));
            if (Actors.Count == 0) return;
            long tickStart = System.Diagnostics.Stopwatch.GetTimestamp();
            var renderers = NetworkVisualRegistry.Sprites();
            var lineRenderers = NetworkVisualRegistry.Lines();
            var frames = new GameFrame[maps.Length];
            var packets = new byte[maps.Length][];
            foreach (ulong recipient in Actors.Keys)
            {
                if (!manager.ConnectedClients.ContainsKey(recipient)) continue;
                GameArea area = Parties.Members[recipient].Area;
                if (packets[(int)area] == null)
                {
                    GameFrame frame = frames[(int)area] = Capture(area, renderers, lineRenderers);
                    if (!encoders.TryGetValue(area, out var encoder)) encoders[area] = encoder = new WorldFrameEncoder(area);
                    long encodeStart = System.Diagnostics.Stopwatch.GetTimestamp();
                    packets[(int)area] = encoder.Encode(frame, NeedsFull(area));
                    ProfileFrame(encodeStart, encoder.CompressionStarted, packets[(int)area].Length);
                }
                SendPersonal(recipient, area);
                SendPacket("GameFrame", recipient, packets[(int)area]);
                recipientAreas[recipient] = area;
            }
            fullFrames.Clear();
            ProfileTick(tickStart);
        }
        private void ResetBoss()
        {
            ClearBattleTravel(GameArea.BossArena);
            if (bossResultArea == GameArea.BossArena) bossResult = null;
            if (boss != null) { boss.SetSimulation(false); Destroy(boss.gameObject); }
            ClearRoom(GameArea.BossArena);
            boss = Instantiate(bossPrefab, maps[(int)GameArea.BossArena]).GetComponent<ServerWorldEntity>();
            boss.SetSimulation(false); CurrentBoss = boss.GetComponent<BossController>();
            CurrentBoss.GetComponent<Health>().Died += AwardBoss;
        }
        // 늑대방을 비우고 새 늑대를 세운다 (파티가 나가거나 전멸했을 때)
        private void ResetWolf()
        {
            ClearBattleTravel(GameArea.WolfArena);
            if (bossResultArea == GameArea.WolfArena) bossResult = null;
            if (wolf != null) { wolf.SetSimulation(false); Destroy(wolf.gameObject); }
            WolfWipeBanner.Hide();
            WolfSliceZone.ClearAll();
            WolfRed.Set(0f);
            ClearRoom(GameArea.WolfArena);
            if (wolfPrefab == null) { wolf = null; CurrentWolf = null; return; }
            wolf = Instantiate(wolfPrefab, maps[(int)GameArea.WolfArena]).GetComponent<ServerWorldEntity>();
            wolf.SetSimulation(false); CurrentWolf = wolf.GetComponent<WolfBossController>();
            CurrentWolf.GetComponent<Health>().Died += AwardWolf;
        }
        // 보스방에 남은 연출 조각(경고 장판·투사체 등)을 지운다
        private void ClearRoom(GameArea room)
        {
            // NetworkManager moves this object to DontDestroyOnLoad; room effects stay in the map scene.
            foreach (GameObject root in maps[(int)room].gameObject.scene.GetRootGameObjects())
                if (root != gameObject && root.transform.parent == null && root.GetComponent<NetworkObject>() == null &&
                    root.GetComponent<NetworkActorContext>() == null && AreaAt(root.transform.position) == room &&
                    !maps.Any(m => m.gameObject == root)) Destroy(root);
        }
        // 화면 정보는 초당 10번, 그림 수백 개를 훑는다. 그림마다 붙은 부품을 매번 GetComponent로 열 번 넘게 찾지 않도록 기억해 둔다.
        // 막 생긴 그림(2초 이내)은 부품이 뒤늦게 붙을 수 있어 매번 다시 찾는다. 부모가 바뀌면 부모 쪽 Health도 다시 찾는다.
        private sealed class VisualParts
        {
            public float seen;
            public bool resolved, hitFlash, abyss, wolf, sandboxPlayer;
            public ActorShadow shadow;
            public ClassSheetEffect sheet;
            public BasicAttackEffect bow;
            public PowerShotEffect power;
            public SwordSwingEffect swing;
            public Component clip;
            public Transform parent;
            public Health parentHealth;
        }
        private readonly Dictionary<SpriteRenderer, VisualParts> visualParts = new();
        private VisualParts PartsOf(SpriteRenderer renderer)
        {
            if (!visualParts.TryGetValue(renderer, out VisualParts parts))
                visualParts[renderer] = parts = new VisualParts { seen = Time.unscaledTime };
            bool young = Time.unscaledTime - parts.seen < 2f;
            if (!parts.resolved || young)
            {
                parts.resolved = true;
                parts.hitFlash = renderer.name == "Hit Flash";
                parts.abyss = renderer.GetComponent<AbyssBossController>() != null;
                parts.wolf = renderer.GetComponent<WolfBossController>() != null;
                parts.sandboxPlayer = renderer.GetComponent<NetworkSandboxPlayer>() != null;
                parts.shadow = renderer.GetComponent<ActorShadow>();
                parts.sheet = renderer.GetComponent<ClassSheetEffect>();
                parts.bow = renderer.GetComponent<BasicAttackEffect>();
                parts.power = renderer.GetComponent<PowerShotEffect>();
                parts.swing = renderer.GetComponent<SwordSwingEffect>();
                parts.clip = NetworkSpriteAnimation.ClipSource(renderer);
            }
            Transform parent = renderer.transform.parent;
            if (parent != parts.parent || young)
            {
                parts.parent = parent;
                parts.parentHealth = parent != null ? renderer.GetComponentInParent<Health>() : null;
            }
            return parts;
        }
        private void ForgetDeadVisuals(int alive)
        {
            if (visualParts.Count < alive + 512) return;
            var dead = new List<SpriteRenderer>();
            foreach (SpriteRenderer key in visualParts.Keys) if (key == null) dead.Add(key);
            foreach (SpriteRenderer key in dead) visualParts.Remove(key);
        }
        private GameFrame Capture(GameArea area, SpriteRenderer[] renderers, LineRenderer[] lineRenderers)
        {
            List<SpriteFrame> visuals = new List<SpriteFrame>();
            ForgetDeadVisuals(renderers.Length);
            foreach (SpriteRenderer renderer in renderers)
            {
                if (renderer == null) continue;
                VisualParts parts = PartsOf(renderer);
                if (parts.shadow != null) parts.shadow.CapturePose();
                bool abyssAnchor = area == GameArea.CaveFloor3 && parts.abyss && CaveBossRoom != null && CaveBossRoom.Active;
                if ((!renderer.enabled && !abyssAnchor) || renderer.sprite == null || parts.hitFlash || scenery.Contains(renderer) || AreaAt(renderer.transform.position) != area || parts.sandboxPlayer) continue;
                Sprite sprite = renderer.sprite;
                int texture = -1;
                if (parts.wolf) texture = -8; // 늑대 몸: 위치만 보낸다 (그림은 클라이언트 인형이)
                else if (assets.TryGetId(sprite.texture, out int textureId)) texture = textureId;
                else if (parts.shadow != null) texture = -2;
                else if (sprite.name == GroundBurst.CircleSpriteName) texture = -3;
                else if (sprite.name == "Jump Warning Circle") texture = -6;
                else if (sprite.name == "Boss Telegraph Circle") texture = -4;
                else if (sprite.name == "Boss Telegraph Frame") texture = -5;
                else if (sprite.name == DroppedItem.CircleSpriteName) texture = -7;
                else if (sprite.name == TrainingDummy.SpriteName) texture = TrainingDummy.NetworkTexture;
                Transform follow = parts.shadow != null ? parts.shadow.Target : null;
                if (parts.sheet != null) follow = parts.sheet.Owner;
                if (parts.bow != null) follow = parts.bow.Owner;
                if (parts.power != null && !parts.power.IsFlight) follow = parts.power.Caster;
                SwordSwingEffect swing = parts.swing != null ? parts.swing : null;
                if (swing != null) follow = swing.Owner;
                if (follow == null && renderer.transform.parent != null && parts.parentHealth != null)
                    follow = parts.parentHealth.transform;
                SpriteRenderer parent = follow != null ? follow.GetComponent<SpriteRenderer>() : null;
                visuals.Add(new SpriteFrame { animation = NetworkSpriteAnimation.Capture(parts.clip), id = renderer.GetInstanceID(), texture = texture, rect = sprite.rect, layer = renderer.sortingLayerID,
                    drawMode = (int)renderer.drawMode, size = renderer.size,
                    swordSwing = swing != null, aim = swing != null ? swing.Aim : Vector2.zero,
                    follow = parent != null && parent != renderer ? parent.GetInstanceID() : 0,
                    followOffset = parts.shadow != null ? parts.shadow.Offset : follow != null ? renderer.transform.position - follow.position : Vector3.zero,
                    pivot = new Vector2(sprite.pivot.x / sprite.rect.width, sprite.pivot.y / sprite.rect.height), ppu = sprite.pixelsPerUnit, order = renderer.sortingOrder,
                    position = renderer.transform.position, scale = renderer.transform.lossyScale, angle = renderer.transform.eulerAngles.z,
                    color = renderer.color, flipX = renderer.flipX, flipY = renderer.flipY });
                if (visuals.Count >= 300) break;
            }
            List<LineFrame> lines = new List<LineFrame>();
            foreach (LineRenderer line in lineRenderers)
            {
                if (!line.enabled || line.positionCount == 0 || line.positionCount > 128) continue;
                Vector3[] points = new Vector3[line.positionCount]; line.GetPositions(points);
                if (!line.useWorldSpace) for (int i = 0; i < points.Length; i++) points[i] = line.transform.TransformPoint(points[i]);
                if (AreaAt(points[0]) != area) continue;
                lines.Add(new LineFrame { id = line.GetInstanceID(), points = points, width = line.startWidth, color = line.startColor, layer = line.sortingLayerID, order = line.sortingOrder, loop = line.loop });
                if (lines.Count >= 100) break;
            }
            PlayerFrame[] players = Actors.Select(pair =>
            {
                ArcherController actor = pair.Value; PartyMember member = Parties.Members[pair.Key];
                return new PlayerFrame { id = pair.Key, name = member.Name, party = member.Party, area = (int)member.Area,
                    hp = actor.Health.Current, maximum = actor.Health.Maximum, mp = actor.Mana.Current,
                    movementAt = AcknowledgedMovement(pair.Key), moveSpeed = actor.MovementSpeed, movementBlocked = actor.MovementBlocked,
                    character = (int)actor.Loadout.Class, slots = actor.Loadout.Slots.Select(s => (int)s).ToArray(),
                    cooldowns = actor.Loadout.Slots.Select(s => actor.Skills.Cooldown(s)).ToArray(), charge = actor.Skills.Charge,
                    held = (int)actor.Skills.HoldingSkill, special = actor.Skills.SpecialRemaining,
                    dodge = actor.BackstepRemaining, dodgeDuration = actor.BackstepCooldown, dodging = actor.IsDashing,
                    specialDuration = actor.Skills.SpecialCooldownDuration, specialActive = actor.Skills.SpecialActive,
                    specialEffect = actor.Skills.SpecialActiveRemaining, specialEffectDuration = actor.Skills.SpecialActiveDuration,
                    specialEnabled = PlayerSkills.SpecialSkillsEnabled, hasWeapon = actor.HasWeapon,
                    cooldownDurations = actor.Loadout.Slots.Select(actor.Skills.CooldownDuration).ToArray(),
                    activeSkills = actor.Loadout.Slots.Select(actor.Skills.IsUsingSkill).ToArray(),
                    position = actor.transform.position, aim = actor.AimDirection, leader = Parties.Leader(member.Party) == pair.Key,
                    visual = actor.GetComponent<SpriteRenderer>().GetInstanceID(),
                    attacks = attackSequences.TryGetValue(pair.Key, out int attacks) ? attacks : 0,
                    bossLearned = actor.Loadout.BossLearned, books = actor.Loadout.BossSkillBooks };
            }).ToArray();
            bool wolfRoom = area == GameArea.WolfArena;
            bool caveBoss = area == GameArea.CaveFloor3;
            Health bossHealth = caveBoss ? (CaveBossRoom != null && CaveBossRoom.boss != null ? CaveBossRoom.boss.Health : null) : wolfRoom ? (CurrentWolf != null ? CurrentWolf.GetComponent<Health>() : null) : (CurrentBoss != null ? CurrentBoss.GetComponent<Health>() : null);
            int bossHp = bossHealth != null ? bossHealth.Current : 0, bossMax = bossHealth != null ? bossHealth.Maximum : 0;
            if (wolfRoom && CurrentWolf != null) CurrentWolf.BarValues(out bossHp, out bossMax); // 늑대는 페이즈마다 한 줄
            GameFrame frame = new GameFrame { time = Time.unscaledTimeAsDouble,
                hits = recentHits.Where(hit => AreaAt(hit.position) == area).ToArray(),
                effects = recentEffects.Where(effect => AreaAt(effect.position) == area).ToArray(),
                players = players, sprites = visuals.ToArray(), lines = lines.ToArray(),
                bossParty = caveBoss ? Parties.RoomParty(GameArea.CaveFloor3) : wolfRoom ? Parties.RoomParty(GameArea.WolfArena) : Parties.BossParty, validationStage = ValidationStage,
                bossHp = bossHp, bossMax = bossMax, bossDefeatRemaining = DefeatRemaining(area),
                bossPhaseTwo = !caveBoss && (wolfRoom ? CurrentWolf != null && CurrentWolf.IsPhaseTwo : CurrentBoss != null && CurrentBoss.IsPhaseTwo),
                bossTitle = caveBoss ? "심연의 감시자" : "보스" };
            if (area == GameArea.BossArena)
                frame.bossNotice = BossNoticeView.All.FirstOrDefault(t => t.Text != null && t.Text.Contains("즉사기") && SameArea(t.transform.position, Origin(area)))?.Text;
            if (wolfRoom)
            {
                frame.bossNotice = WolfWipeBanner.Current;
                frame.wolf = WolfSnapshot();
            }
            if (caveBoss) { frame.abyss = AbyssSnapshot(); frame.bossNotice = CaveBossRoom?.boss?.Notice; }
            return frame;
        }
        // 클라이언트: 그 번호 사람이 화면에 그려지는 위치 (같은 구역에 없으면 null)
        public Vector3? PlayerRenderedPosition(ulong id)
        {
            PlayerFrame player = Frame?.players?.FirstOrDefault(p => p.id == id);
            if (player == null || Local == null || player.area != Local.area || player.hp <= 0) return null;
            return player.renderedPosition;
        }

        // 클라이언트 늑대 인형에게 보낼 지금 상태
        private WolfFrame WolfSnapshot()
        {
            if (CurrentWolf == null || !CurrentWolf.isActiveAndEnabled) return null;
            WolfSpriteAnimator art = CurrentWolf.GetComponent<WolfSpriteAnimator>();
            SpriteRenderer body = CurrentWolf.GetComponent<SpriteRenderer>();
            if (art == null || body == null || !art.Ready) return null;
            Vector2 shape = art.ShapeTarget;
            return new WolfFrame
            {
                visual = body.GetInstanceID(), clip = art.CurrentClip, clipStart = Time.unscaledTimeAsDouble - art.ClipElapsed,
                right = art.LookingRight, alive = !CurrentWolf.GetComponent<Health>().IsDead, lift = art.Lift,
                shapeX = shape.x, shapeY = shape.y, shapeSpeed = art.ShapeSpeed, red = WolfRed.Amount, scale = art.BaseScale, sortBias = art.SortBias
            };
        }
        private AbyssFrame AbyssSnapshot()
        {
            AbyssBossController controller = CaveBossRoom != null ? CaveBossRoom.boss : null;
            if (controller == null || !CaveBossRoom.Active) return null;
            AbyssBossAnimator art = controller.GetComponent<AbyssBossAnimator>();
            SpriteRenderer body = controller.GetComponent<SpriteRenderer>();
            if (art == null || body == null || body.sprite == null) return null;
            return new AbyssFrame
            {
                visual = body.GetInstanceID(), visible = art.Visibility, sheet = art.Sheet,
                first = art.First, last = art.Last, duration = art.Duration, loop = art.Loop, flip = art.Flip,
                clipStart = Time.unscaledTimeAsDouble - art.Elapsed
            };
        }
        private void Receive(ulong sender, FastBufferReader reader)
        {
            if (sender != NetworkManager.ServerClientId || manager.IsServer) return;
            reader.ReadValueSafe(out int size);
            if (size < 0 || size > 100000 || reader.Length - reader.Position < size) return;
            byte[] data = new byte[size]; reader.ReadBytesSafe(ref data, size);
            try
            {
                GameFrame previous = Frame;
                Frame = decoder.Decode(data);
                ApplyPersonal(Frame);
                if (Frame.players == null || Frame.lines == null || Frame.sprites == null) throw new InvalidDataException("Missing frame arrays.");
                foreach (PlayerFrame player in Frame.players)
                {
                    PlayerFrame old = previous?.players?.FirstOrDefault(p => p.id == player.id && p.area == player.area && p.hp > 0);
                    player.renderedPosition = old != null ? old.renderedPosition : (Vector3)player.position;
                }
                PlayerFrame local = Local;
                if (local == null) return;
                // Load generators still decode all server frames and send real gameplay RPCs,
                // but do not allocate presentation textures/proxies on a machine with no display.
                if (headlessLoadClient) { ApplyInventory(Frame.inventory); return; }
                GameAudio.SetArea((GameArea)local.area);
                ApplyInventory(Frame.inventory);
                if (Frame.smithRequest != clientSmithRequest)
                {
                    clientSmithRequest = Frame.smithRequest;
                    if (clientSmithRequest != 0 && CanUseSmith) GetComponent<PersistentWorld.UI.BlacksmithWindow>()?.OpenOnline();
                }
                if (viewedArea != local.area)
                {
                    viewedArea = local.area;
                    view.Clear();
                    WolfPuppet.Remove();
                    AbyssBossPuppet.Remove();
                    pendingWolfFx.Clear();
                    ClearBossWarnings();
                    gameCamera.transform.position = CameraTarget(local);
                    cameraBase = gameCamera.transform.position; cameraBaseReady = true;
                    gameCamera.backgroundColor = mapBackgrounds[viewedArea];
                    gameCamera.orthographicSize = mapCameraSizes[viewedArea];
                    for (int i = 0; i < maps.Length; i++) maps[i].gameObject.SetActive(i == viewedArea);
                    // 보스방에 들어가면 보스 얼굴과 이름을 잠깐 보여 준다 (서버 보스도 그동안 공격하지 않는다)
                    if (viewedArea == (int)GameArea.BossArena && bossPrefab != null && bossPrefab.GetComponent<BossController>() is BossController bossInfo)
                        PersistentWorld.World.BossIntro.Show(bossInfo.DisplayName, bossInfo.DisplayTitle, bossInfo.Portrait);
                    if (viewedArea == (int)GameArea.WolfArena && wolfPrefab != null && wolfPrefab.GetComponent<WolfBossController>() is WolfBossController wolfInfo)
                        PersistentWorld.World.BossIntro.Show(wolfInfo.DisplayName, wolfInfo.DisplayTitle, wolfInfo.Portrait);
                    if (viewedArea == (int)GameArea.CaveFloor3 && CaveBossRoom?.boss is AbyssBossController abyssInfo)
                        PersistentWorld.World.BossIntro.Show(abyssInfo.DisplayName, abyssInfo.DisplayTitle, abyssInfo.Portrait);
                }
                view.Apply(Frame);
                localPrediction.Observe(local.position, local.movementAt, local.moveSpeed, local.movementBlocked, local.dodging, local.area, Time.unscaledTimeAsDouble);
                WolfPuppet.Sync(Frame, viewedArea == (int)GameArea.WolfArena, maps[(int)GameArea.WolfArena]);
                AbyssBossPuppet.Sync(Frame, viewedArea == (int)GameArea.CaveFloor3);
                PlayerFrame oldLocal = previous?.players?.FirstOrDefault(p => p.id == local.id);
                if (oldLocal != null && oldLocal.area == local.area)
                {
                    if (local.attacks > oldLocal.attacks) GameAudio.Attack((CharacterClass)local.character);
                    if (oldLocal.hp > 0 && local.hp == 0) GameAudio.Death();
                    if (local.special > oldLocal.special + .5f || local.dodge > oldLocal.dodge + .5f ||
                        local.cooldowns.Where((value, i) => value > oldLocal.cooldowns[i] + .5f).Any()) GameAudio.Action(true);
                    if (Frame.potionCooldowns != null && previous.potionCooldowns != null &&
                        Frame.potionCooldowns.Where((value, i) => value > previous.potionCooldowns[i] + .5f).Any()) GameAudio.Action(isPotion: true);
                }
                if (Frame.hits != null) foreach (HitFrame hit in Frame.hits)
                {
                    if (hit.sequence <= lastHit) continue;
                    lastHit = hit.sequence;
                    DamageNumber.Spawn(hit.position, hit.amount.ToString(), hit.player ? new Color(1, .5f, .4f) : Color.white);
                    if (!WolfPuppet.Flash(hit.visual) && !AbyssBossPuppet.Flash(hit.visual)) view.Flash(hit.visual);
                    if (!hit.player) view.React(hit.visual, NearestPlayerPosition(hit.position));
                    GameAudio.Hit(hit.player);
                }
                if (Frame.effects != null) foreach (EffectFrame effect in Frame.effects)
                {
                    if (effect.sequence <= lastEffect) continue;
                    lastEffect = effect.sequence;
                    if (effect.kind == EffectFrame.WolfFx || (effect.kind == EffectFrame.ChargeWarn && effect.crater)) pendingWolfFx.Add(effect); // 늑대 몸과 같은 시각에 재생
                    else PlayEffect(effect);
                }
            }
            catch (Exception error) { Resync(); Debug.LogWarning("Game frame rejected: " + error.Message); }
        }
        // 클라이언트가 다른 구역으로 옮겨 가면, 이 PC가 신호를 받아 직접 그린 보스 경고를 모두 지운다.
        // "지워/터져" 신호는 그 구역에 있는 사람에게만 가므로, 죽어서 마을로 가면 못 받고 옛 경고가 보스방에 남기 때문이다.
        private void ClearBossWarnings()
        {
            WolfSliceZone.ClearAll(); // 클라이언트 조각은 신호를 보내지 않고 지우기만 한다
            foreach (BossTelegraph t in FindObjectsByType<BossTelegraph>(FindObjectsSortMode.None)) Destroy(t.gameObject);
            foreach (ChargeWarning w in FindObjectsByType<ChargeWarning>(FindObjectsSortMode.None)) Destroy(w.gameObject);
            foreach (WolfAimPath a in FindObjectsByType<WolfAimPath>(FindObjectsSortMode.None)) Destroy(a.gameObject);
            if (clientDoom != null) Destroy(clientDoom.gameObject);
            clientDoom = null;
        }
        // 피격 연출의 밀리는 방향을 정할 때 쓴다 (때린 사람은 전송하지 않으므로 가장 가까운 플레이어로 본다)
        private Vector2 NearestPlayerPosition(Vector3 from)
        {
            Vector2 best = from;
            float bestDistance = float.MaxValue;
            if (Frame?.players != null)
                foreach (PlayerFrame player in Frame.players)
                {
                    float d = (player.position - (Vector2)from).sqrMagnitude;
                    if (d < bestDistance) { bestDistance = d; best = player.position; }
                }
            return best;
        }
        private Vector3 cameraBase;
        private bool cameraBaseReady;
        private static Vector3 CameraTarget(PlayerFrame local) => new Vector3(local.position.x, local.position.y + .4f, -10);
        private void LateUpdate()
        {
            if (headlessLoadClient || view == null || Local is not PlayerFrame local) return;
            float blend = 1 - Mathf.Exp(-20 * Time.unscaledDeltaTime);
            // A predicted dodge keeps the local character on the prediction path; other locks show the server position.
            bool locked = local.movementBlocked && localPrediction.Locked;
            float? dodgeAt = Time.unscaledTimeAsDouble - predictedDodgeAt < .6 ? (float)predictedDodgeAt : null;
            view.Animate(blend, locked ? 0 : local.visual, PredictedLocalPosition(local), locked ? Vector2.zero : LocalMovement, dodgeAt);
            WolfPuppet.Animate(view);
            AbyssBossPuppet.Animate(view);
            // 늑대 이펙트: 그림이 보간되어 그려지는 서버 시각(0.1초 전)에 이르면 재생한다 (너무 밀리면 바로)
            if (pendingWolfFx.Count > 0)
            {
                double renderTime = view.RenderTime;
                for (int i = 0; i < pendingWolfFx.Count; i++)
                {
                    EffectFrame effect = pendingWolfFx[i];
                    if (effect.time > renderTime && effect.time - renderTime < .5) continue;
                    pendingWolfFx.RemoveAt(i--);
                    if (effect.kind == EffectFrame.ChargeWarn) PersistentWorld.World.ChargeWarning.Replay(effect);
                    else WolfFxNet.Replay(effect);
                }
            }
            foreach (PlayerFrame player in Frame.players)
                player.renderedPosition = view.Position(player.visual, player.position);
            Vector3 target = new Vector3(local.renderedPosition.x, local.renderedPosition.y + .4f, -10);
            Transform cameraBody = gameCamera.transform;
            // 따라가기는 흔들림을 뺀 위치로 계산하고, 흔들림(늑대 연출 신호 등)은 마지막에 더한다
            if (!cameraBaseReady) { cameraBase = cameraBody.position; cameraBaseReady = true; }
            cameraBase = Vector3.Lerp(cameraBase, target, (cameraBase - target).sqrMagnitude > 25 ? 1 : blend);
            cameraBody.position = cameraBase + (Vector3)CameraFollow.ShakeOffset;
        }
        public static byte[] Compress(string json)
        {
            using MemoryStream output = new MemoryStream();
            using (GZipStream gzip = new GZipStream(output, System.IO.Compression.CompressionLevel.Fastest, true))
            { byte[] data = Encoding.UTF8.GetBytes(json); gzip.Write(data, 0, data.Length); }
            return output.ToArray();
        }
        public static string Decompress(byte[] data)
        {
            using MemoryStream input = new MemoryStream(data); using GZipStream gzip = new GZipStream(input, CompressionMode.Decompress);
            using StreamReader reader = new StreamReader(gzip, Encoding.UTF8); return reader.ReadToEnd();
        }
        private void OnDestroy()
        {
            NetworkVisualRegistry.Begin(false);
            StopQuests();
            if (CaveBossRoom != null) CaveBossRoom.Defeated -= AwardCaveBoss;
            if (Instance == this) Instance = null;
            Health.DamageApplied -= RecordHit;
            if (manager != null) { manager.OnServerStarted -= ServerStarted; manager.OnClientConnectedCallback -= ClientConnected; }
            view?.Clear();
            AbyssBossPuppet.Remove();
        }

        private void RecordHit(Health target, int amount)
        {
            if (!manager.IsServer) return;
            if (target.GetComponent<TrainingCompanion>() is TrainingCompanion companion && companion.Initializing) return;
            SpriteRenderer visual = target.GetComponent<SpriteRenderer>();
            recentHits.Add(new HitFrame { sequence = ++hitSequence, visual = visual != null ? visual.GetInstanceID() : 0,
                amount = amount, player = target.Faction == Faction.Player,
                position = target.transform.position + Vector3.up * .9f, time = Time.unscaledTimeAsDouble });
        }

        private string NearbyPrompt(ArcherController actor)
        {
            if (actor.Health.IsDead) return "";
            if (Parties.Members.TryGetValue(actor.GetComponent<NetworkActorContext>().ClientId, out PartyMember member) &&
                member.Area == GameArea.Town && Vector2.Distance(actor.transform.position, onlineBlacksmith.transform.position) <= 1.3f)
                return "F · 대장장이 제작 / 강화";
            ScenePortal portal = FindObjectsByType<ScenePortal>(FindObjectsSortMode.None)
                .Where(p => Vector2.Distance(p.transform.position, actor.transform.position) <= 1.3f)
                .OrderBy(p => Vector2.Distance(p.transform.position, actor.transform.position)).FirstOrDefault();
            if (portal != null) return "F · " + portal.Prompt;
            NpcDialogue npc = FindObjectsByType<NpcDialogue>(FindObjectsSortMode.None)
                .FirstOrDefault(p => Vector2.Distance(p.transform.position, actor.transform.position) <= 1.3f);
            return npc != null ? "F · 대화하기" : "";
        }
    }
}
