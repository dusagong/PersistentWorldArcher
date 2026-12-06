using System;
using System.Linq;
using PersistentWorld.Player;
using PersistentWorld.UI;
using UnityEngine;

namespace PersistentWorld.Networking
{
    [DefaultExecutionOrder(-100)]
    public sealed partial class NetworkPartyHud : MonoBehaviour
    {
        public static NetworkPartyHud Instance { get; private set; }
        private NetworkGameWorld world;
        private bool menu, context, partyContext;
        private enum MenuPage { Main, Skills, Class, Tutorial }
        private MenuPage page;
        private ulong target;
        private Vector2 contextAt, scroll;
        private GUIStyle playerNameStyle;
        private GUIStyle playerHealthStyle;
        private GUIStyle practiceButtonStyle;
        private CombatHud combatHud;
        private Rect practicePanelRect = new Rect(12, 220, 300, 330);
        // 보스 딜량표: 서버가 보낸 결과를 한 번만 띄운다
        private BossResultFrame result;
        private int shownResult;
        private float resultOpenedAt;
        private static float Scale => Mathf.Max(.5f, Mathf.Min(Screen.width / 1280f, Screen.height / 720f));
        private static float Width => Screen.width / Scale;
        private static float Height => Screen.height / Scale;
        private static Vector2 Pointer => new Vector2(Input.mousePosition.x / Scale, Height - Input.mousePosition.y / Scale);
        private float CombatTop => combatHud != null ? combatHud.TopScreenY / Scale : Height - 124;
        internal void BindCombatHud(CombatHud value) => combatHud = value;
        // 왼쪽 위 파티 창: 파티가 없으면 "파티 결성" 버튼, 있으면 머리 줄 + 나를 뺀 파티원(초상화·이름·HP) 줄
        // 던전·보스방에서는 전투에 방해되지 않게 작은 모양(compact)으로 그린다
        private const float PartyWidth = 210, PartyHeader = 28, PartyRow = 32;
        private const float PartyCompactWidth = 168, PartyCompactHeader = 21, PartyCompactRow = 24;
        private bool PartyCompact => world.Local != null && ((GameArea)world.Local.area).IsPartyRoom();
        private Rect PartyRect
        {
            get
            {
                PlayerFrame me = world.Local;
                if (me == null || me.party == 0) return new Rect(14, 12, PartyWidth, 56);
                int others = world.Frame.players.Count(p => p.party == me.party && p.id != me.id);
                if (PartyCompact) return new Rect(12, 10, PartyCompactWidth, PartyCompactHeader + others * PartyCompactRow + (others > 0 ? 4 : 0));
                return new Rect(14, 12, PartyWidth, PartyHeader + 9 + Mathf.Max(1, others) * PartyRow - (others > 0 ? 0 : 10));
            }
        }
        private Rect InviteRect => new Rect(Mathf.Max(0, Width - 352),
            Mathf.Max(0, CombatTop - 118), Mathf.Min(Width, 340), 110);
        private Rect ContextRect => new Rect(Mathf.Clamp(contextAt.x, 0, Mathf.Max(0, Width - 240)), Mathf.Clamp(contextAt.y, 0, Mathf.Max(0, Height - 140)), 240, 140);
        public bool MenuOpen => menu;
        public bool BlocksWorldMarkers => menu || context || result != null;
        public bool CoversWorldMarker(Rect rect) => BlocksWorldMarkers || PartyRect.Overlaps(rect) || GuideRect.Overlaps(rect) ||
            rect.yMax >= CombatTop || (world.Frame != null && world.Frame.inviteRemaining > 0 && InviteRect.Overlaps(rect));
        // An invitation context menu must never immobilize the player.
        public bool BlocksKeyboard => menu;
        public bool BlocksPointer
        {
            get
            {
                Vector2 point = Pointer;
                return context || BlocksKeyboard || result != null || PartyRect.Contains(point) || GuideRect.Contains(point) ||
                    (world.Local?.area == (int)GameArea.Tutorial && practicePanelRect.Contains(point)) ||
                    (world.Frame != null && world.Frame.inviteRemaining > 0 && InviteRect.Contains(point));
            }
        }
        private void Awake() { Instance = this; world = GetComponent<NetworkGameWorld>(); }
        private void OnDestroy() { ReleaseMenuStyle(); if (Instance == this) Instance = null; }
        private void Send(PartyCommand command, ulong id = 0, int first = 0, int second = 0) => NetworkSandboxPlayer.LocalPlayer?.CommandRpc((byte)command, id, first, second);
        private bool DismissContextForInput(Vector2 movement, bool keyboardPressed, bool escape)
        {
            if (!context || (movement == Vector2.zero && !keyboardPressed && !escape)) return false;
            context = partyContext = false;
            // Escape dismisses only this menu. Gameplay keys continue through the normal input path this frame.
            return escape;
        }
        private bool SkipContextClick(bool gameplayInput)
        {
            if (!context && !gameplayInput) return false;
            context = partyContext = false;
            return true;
        }
        private void Update()
        {
            PlayerFrame me = world.Local;
            if (me == null) { menu = context = false; return; }
            bool keyboardPressed = Input.anyKeyDown && !Input.GetMouseButtonDown(0) && !Input.GetMouseButtonDown(1) && !Input.GetMouseButtonDown(2);
            Vector2 movement = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
            bool gameplayInput = movement != Vector2.zero || Input.GetKey(KeyCode.Space) || Input.GetKey(KeyCode.Q) ||
                Input.GetKey(KeyCode.E) || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.F) ||
                Input.GetKey(KeyCode.Alpha1) || Input.GetKey(KeyCode.Alpha2) ||
                Input.GetKey(KeyCode.Keypad1) || Input.GetKey(KeyCode.Keypad2);
            if (DismissContextForInput(movement, keyboardPressed || gameplayInput, Input.GetKeyDown(KeyCode.Escape))) return;
            if (ItemWindows.BlocksGameplay) return;
            BossResultFrame incoming = world.Frame?.bossResult;
            if (incoming != null && incoming.sequence > 0 && incoming.sequence != shownResult && world.Frame.time >= incoming.showAt)
            {
                shownResult = incoming.sequence; result = incoming; resultOpenedAt = Time.unscaledTime;
                if (menu) Send(PartyCommand.Menu, first: 0);
                menu = context = false;
                PersistentWorld.UI.UiSound.Open();
            }
            if (result != null && Input.GetKeyDown(KeyCode.Escape)) { CloseResult(); return; }
            if (Input.GetKeyDown(KeyCode.I) && me.hp > 0 && world.ClientInventory != null)
            {
                menu = context = false; Send(PartyCommand.Menu); GetComponent<InventoryWindow>()?.OpenOnline(); return;
            }
            if (Input.GetKeyDown(KeyCode.H) && !menu) ToggleGuide();
            if (Input.GetKeyDown(KeyCode.K))
            {
                Send(PartyCommand.QuestAction, first: 4);
                menu = !(menu && page == MenuPage.Skills); page = MenuPage.Skills; context = false;
                Send(PartyCommand.Menu, first: menu ? 1 : 0);
            }
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                menu = !menu;
                page = MenuPage.Main;
                context = false;
                Send(PartyCommand.Menu, first: menu ? 1 : 0);
                if (!menu) PersistentWorld.UI.UiSound.Close();
            }
            Vector2 point = Pointer;
            if (Input.GetMouseButtonDown(1) && !menu)
            {
                // A second right click resumes attacking; held gameplay input must not reopen the menu.
                if (SkipContextClick(gameplayInput)) return;
                if (me.party != 0 && PartyRect.Contains(point)) { context = partyContext = true; contextAt = point; return; }
                PlayerFrame selected = null; float best = 45;
                foreach (PlayerFrame player in world.Frame.players)
                {
                    if (player.id == me.id || player.area != me.area) continue;
                    Vector3 screen = world.gameCamera.WorldToScreenPoint(player.renderedPosition + Vector3.up * .5f) / Scale;
                    float distance = Vector2.Distance(point, new Vector2(screen.x, Height - screen.y));
                    if (distance < best) { selected = player; best = distance; }
                }
                if (selected != null) { target = selected.id; context = true; partyContext = false; contextAt = point; }
                else context = partyContext = false;
            }
            if (Input.GetMouseButtonDown(0) && context && !ContextRect.Contains(point)) context = false;
        }
        private void OnGUI()
        {
            if ((Application.isBatchMode && !NetworkSandbox.HasArgument("-pwa-capture")) || world.Local == null || ItemWindows.BlocksGameplay) return;
            PlayerFrame me = world.Local;
            Matrix4x4 previous = GUI.matrix; GUI.matrix = Matrix4x4.Scale(new Vector3(Scale, Scale, 1));
            menuTheme.Ensure();
            GUISkin previousSkin = GUI.skin;
            bool previousEnabled = GUI.enabled;
            GUI.skin = menuTheme.Skin;
            try
            {
            if (!menu && !ItemWindows.BlocksGameplay) DrawPlayerNames(me.area);
            DrawPartyPanel(me);
            DrawControlGuide(me);
            if (world.Frame.inviteRemaining > 0)
            {
                GUILayout.BeginArea(InviteRect, GUI.skin.box);
                GUILayout.Label(world.Frame.inviterName + "님의 파티 초대 · " + Mathf.CeilToInt(world.Frame.inviteRemaining) + "초");
                GUILayout.BeginHorizontal();
                if (RpgGuiJuice.LayoutButton("수락")) Send(PartyCommand.Accept);
                if (RpgGuiJuice.LayoutButton("거절")) Send(PartyCommand.Decline);
                GUILayout.EndHorizontal(); GUILayout.EndArea();
            }
            if (context)
            {
                GUILayout.BeginArea(ContextRect, GUI.skin.box);
                if (partyContext)
                {
                    if (RpgGuiJuice.LayoutButton(((GameArea)me.area).IsPartyRoom() ? "탈퇴하기 · 마을 귀환" : "탈퇴하기")) { Send(PartyCommand.Leave); context = false; }
                }
                else
                {
                    PlayerFrame selected = world.Frame.players.FirstOrDefault(p => p.id == target);
                    GUI.enabled = selected != null && selected.party == 0 && !((GameArea)me.area).IsPartyRoom();
                    if (RpgGuiJuice.LayoutButton("파티 초대")) { Send(PartyCommand.Invite, target); context = false; }
                    GUI.enabled = true;
                }
                if (RpgGuiJuice.LayoutButton("닫기")) context = false;
                GUILayout.EndArea();
            }
            if (!string.IsNullOrEmpty(world.Frame.message)) DrawNotice(world.Frame.message, 18, 600, RpgGuiTheme.Gold);
            if ((GameAreas.IsBoss(me.area) || me.area == (int)GameArea.CaveFloor3) && world.Frame.bossMax > 0)
            {
                float width = Mathf.Min(360, Width - 24);
                var bossBar = new Rect((Width - width) / 2, 78, width, 46);
                RpgGuiTheme.Panel(bossBar, RpgGuiTheme.Red);
                GUI.Label(new Rect(bossBar.x + 12, bossBar.y + 6, width - 24, 22), $"{world.Frame.bossTitle ?? "보스"} HP {world.Frame.bossHp}/{world.Frame.bossMax}" + (world.Frame.bossPhaseTwo ? " · 광폭화" : ""), menuTheme.Center);
                Bar(new Rect(bossBar.x + 12, bossBar.y + 32, bossBar.width - 24, 5),
                    world.Frame.bossHp / (float)world.Frame.bossMax, new Color(.82f, .18f, .24f));
            }
            if ((GameAreas.IsBoss(me.area) || me.area == (int)GameArea.CaveFloor3) && !string.IsNullOrEmpty(world.Frame.bossNotice)) PersistentWorld.World.BossWarningBanner.Draw(world.Frame.bossNotice, Width, 134);
            if (world.Frame.bossDefeatRemaining > 0) DrawNotice("토벌 실패\n" + Mathf.CeilToInt(world.Frame.bossDefeatRemaining) + "초 후 마을로 이동", Height / 2f - 35, 440, RpgGuiTheme.Red);
            else if (me.hp == 0) DrawNotice("사망\n" + (((GameArea)me.area).IsDungeon() ? "파티 전멸 또는 힐러 부활까지 대기" : GameAreas.IsBoss(me.area) ? "보스전 종료 또는 힐러 부활까지 대기" : "10초 후 마을 귀환"), Height / 2f - 35, 400, RpgGuiTheme.Red);
            if (!menu && !ItemWindows.BlocksGameplay && !string.IsNullOrEmpty(world.Frame.prompt))
                DrawNotice(world.Frame.prompt, CombatTop - 12, 400, RpgGuiTheme.Gold, true);
            if (!menu && me.area == (int)GameArea.Tutorial)
            {
                string Check(int flag) => (world.Frame.tutorial & flag) != 0 ? "완료" : "대기";
                string practiceText = "조작 연습 · 피해와 아이템 소비 없음\n" +
                    $"WASD 이동 [{Check(1)}]\n우클릭 평타 [{Check(2)}]\nSpace 회피 [{Check(4)}]\nQ / E 스킬 조준 후 놓기 [{Check(8)}]\n좌클릭 직업 특수 [{Check(16)}]\n앞의 표적을 공격해보세요.";
                if ((CharacterClass)me.character == CharacterClass.Healer)
                    practiceText += $"\n회복 대상에 힐링 존 [{Check(32)}]\n보라색 대상에 정화 [{Check(64)}]\n쓰러진 대상 옆에서 좌클릭 [{Check(128)}]";
                float practiceHeight = Mathf.Ceil(GUI.skin.box.CalcHeight(new GUIContent(practiceText), 300));
                GUI.Box(new Rect(12, 220, 300, practiceHeight), practiceText);
                practicePanelRect = new Rect(12, 220, 300, practiceHeight + 76);
                if (world.Frame.practice != null) foreach (PracticeFrame practice in world.Frame.practice)
                {
                    Vector3 rendered = world.RenderedPosition(practice.visual, practice.position);
                    Vector3 at = world.gameCamera.WorldToScreenPoint(rendered + Vector3.up * .9f) / Scale;
                    string label = practice.kind == 0 ? "회복 연습" : practice.kind == 1 ? "정화 연습" : "부활 연습";
                    GUI.Box(new Rect(at.x - 63, Height - at.y - 18, 126, 38), label + (practice.complete ? " · 완료" : "") + $"\nHP {practice.hp}/{practice.maximum}");
                }
                practiceButtonStyle ??= new GUIStyle(menuTheme.SmallButton) { wordWrap = false };
                if (RpgGuiJuice.Button(new Rect(22, 220 + practiceHeight + 9, 280, 30), "연습 초기화 · HP / MP / 쿨타임", practiceButtonStyle)) Send(PartyCommand.ResetPractice);
                if (RpgGuiJuice.Button(new Rect(22, 220 + practiceHeight + 46, 280, 30), "연습 종료 · 마을로", practiceButtonStyle)) Send(PartyCommand.Tutorial);
            }
            if (menu) DrawMenu(me);
            if (result != null && PersistentWorld.World.BossResultWindow.Draw(result, Time.unscaledTime - resultOpenedAt, me.id, Width, Height, menuTheme)) CloseResult();
            }
            finally { GUI.enabled = previousEnabled; GUI.skin = previousSkin; GUI.matrix = previous; }
        }

        private void CloseResult()
        {
            result = null;
            PersistentWorld.UI.UiSound.Close();
        }
        private void DrawPlayerNames(int area)
        {
            playerNameStyle ??= new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 12,
                richText = false,
                wordWrap = false,
                padding = new RectOffset(),
                margin = new RectOffset(),
                normal = { background = null, textColor = new Color32(244, 239, 220, 255) }
            };
            playerHealthStyle ??= new GUIStyle(playerNameStyle) { fontSize = 9 };
            foreach (PlayerFrame player in world.Frame.players)
            {
                if (player.area != area || player.hp <= 0 || string.IsNullOrEmpty(player.name)) continue;
                Vector3 screen = world.gameCamera.WorldToScreenPoint(player.renderedPosition + Vector3.up * 1.05f) / Scale;
                if (screen.z <= 0 || screen.x < 0 || screen.x > Width || screen.y < 0 || screen.y > Height) continue;
                float width = Mathf.Max(40, playerNameStyle.CalcSize(new GUIContent(player.name)).x + 8);
                GUI.Label(new Rect(screen.x - width / 2, Height - screen.y - 30, width, 20), player.name, playerNameStyle);
                if (world.Local.party != 0 && player.party == world.Local.party)
                {
                    Rect bar = new Rect(screen.x - 30, Height - screen.y - 6, 60, 4);
                    DrawHealthGauge(bar, player.hp / (float)Mathf.Max(1, player.maximum));
                    GUI.Label(new Rect(screen.x - 34, bar.yMax + 1, 68, 12), $"{player.hp}/{player.maximum}", playerHealthStyle);
                }
            }
        }
        private void DrawSkills(PlayerFrame me)
        {
            if (!me.bossLearned && me.books > 0 && RpgGuiJuice.LayoutButton("보스 스킬 북 사용")) Send(PartyCommand.LearnBossSkill);
            if (me.bossLearned && RpgGuiJuice.LayoutButton("Shift · 보스 스킬 장착")) Send(PartyCommand.Equip, first: 2, second: (int)SkillId.BossBlast);
            for (int i = 0; i < me.slots.Length; i++)
                if (RpgGuiJuice.LayoutButton((i == 0 ? "Q " : i == 1 ? "E " : "Shift ") + SkillCatalog.Name((SkillId)me.slots[i]) + " 해제")) Send(PartyCommand.Equip, first: i, second: 0);
            foreach (SkillId skill in SkillCatalog.ForClass((CharacterClass)me.character))
            {
                GUILayout.Label(SkillCatalog.Name(skill) + " · " + SkillCatalog.Description(skill)); GUILayout.BeginHorizontal();
                if (RpgGuiJuice.LayoutButton("Q 장착")) Send(PartyCommand.Equip, first: 0, second: (int)skill);
                if (RpgGuiJuice.LayoutButton("E 장착")) Send(PartyCommand.Equip, first: 1, second: (int)skill);
                GUILayout.EndHorizontal();
            }
        }
        private static void Bar(Rect rect, float ratio, Color color)
        {
            Color previous = GUI.color; GUI.color = Color.black; GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = color; GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width * Mathf.Clamp01(ratio), rect.height), Texture2D.whiteTexture); GUI.color = previous;
        }
    }
}
