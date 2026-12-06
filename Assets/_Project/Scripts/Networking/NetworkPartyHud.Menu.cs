using System.Linq;
using PersistentWorld.Player;
using UnityEngine;

namespace PersistentWorld.Networking
{
    public sealed partial class NetworkPartyHud
    {
        private readonly RpgGuiTheme menuTheme = new RpgGuiTheme();
        private Vector2 menuScroll;
        // 메뉴가 열리거나 페이지가 바뀔 때 통통 튀며 나타나는 연출
        private float menuOpenedAt = -10f, menuPopFrom = .9f;
        private int menuDrawnFrame = -10;
        private MenuPage poppedPage;
        private void ReleaseMenuStyle() => menuTheme.Dispose();
        private void CloseMenu() { menu = false; Send(PartyCommand.Menu); PersistentWorld.UI.UiSound.Close(); }
        private void OpenMenuPage(MenuPage value) { page = value; scroll = menuScroll = Vector2.zero; if (value == MenuPage.Skills) Send(PartyCommand.QuestAction, first: 4); }
        internal void DismissForQuest() { menu = context = false; }
        private static string AccountTitle(bool demo) => demo ? "일회성 데모 계정" : "플레이어 계정";
        private static string AccountNotice(bool demo) => demo ? "로그아웃 시 진행 내용이 삭제됩니다." : "플레이어 코드로 진행 내용이 서버에 저장됩니다.";

        private void DrawNotice(string text, float y, float preferredWidth, Color accent, bool bottomAligned = false)
        {
            float width = Mathf.Min(preferredWidth, Width - 32);
            float height = Mathf.Ceil(menuTheme.Notice.CalcHeight(new GUIContent(text), width - 32)) + 24;
            var rect = new Rect((Width - width) / 2, bottomAligned ? y - height : y, width, height);
            RpgGuiTheme.Panel(rect, accent);
            GUI.Label(new Rect(rect.x + 16, rect.y + 12, width - 32, height - 24), text, menuTheme.Notice);
        }

        private static void DrawHealthGauge(Rect rect, float ratio)
        {
            RpgGuiTheme.Fill(rect, new Color32(14, 24, 20, 255));
            var inside = new Rect(rect.x + 1, rect.y + 1, Mathf.Max(0, rect.width - 2) * Mathf.Clamp01(ratio), Mathf.Max(0, rect.height - 2));
            RpgGuiTheme.Fill(inside, new Color32(101, 166, 125, 255));
            RpgGuiTheme.Border(rect, new Color32(88, 112, 93, 255));
        }

        // ---- 왼쪽 위 파티 목록: 틀 없이 이름과 얇은 체력 막대만 (내 체력은 아래 전투 HUD에 있어 뺀다) ----
        private static readonly Color PartyText = new Color32(237, 235, 220, 255);
        private static readonly Color PartyMuted = new Color32(237, 235, 220, 150);
        private static readonly Color PartyHp = new Color32(205, 55, 64, 255);      // 아래 전투 HUD 체력 막대와 같은 빨강
        private static readonly Color PartyDanger = new Color32(255, 90, 90, 255);
        private static readonly Color PartyTrack = new Color32(16, 14, 12, 180);
        private const float PartyDangerRatio = .3f;
        private GUIStyle partyNameStyle, partyCaptionStyle, partyValueStyle, partyHintStyle, partyButtonStyle, partyButtonSubStyle;
        private readonly System.Collections.Generic.Dictionary<int, Texture2D> partyPortraits = new System.Collections.Generic.Dictionary<int, Texture2D>();
        private static readonly Color PartyOutline = new Color32(23, 19, 15, 255);
        private static readonly Color PartyBrass = new Color32(122, 85, 32, 255);
        private static readonly Color PartyBrassLight = new Color32(236, 199, 122, 255);
        // 초상화: 인벤토리 캐릭터 그림에서 얼굴 부분만 잘라 쓴다 (텍스처 좌표, 아래가 0)
        private static readonly Rect PortraitFace = new Rect(.3f, .47f, .4f, .4f);
        private static readonly string[] CrestIcon =
        {
            "xxxxxxxxx", "x.......x", "x..xxx..x", "x..xxx..x", "x...x...x", ".x.....x.", "..x...x..", "...x.x...", "....x....",
        };
        private static readonly string[] CrownIcon = { "x..x..x", "xx.x.xx", "xxxxxxx", "xxxxxxx" };

        private static Color ClassColor(int character) => (CharacterClass)character switch
        {
            CharacterClass.Warrior => new Color32(224, 163, 60, 255),
            CharacterClass.Healer => new Color32(124, 207, 138, 255),
            _ => new Color32(127, 182, 232, 255),
        };

        // 배경이 밝아도 읽히도록 1px 아래에 검은 글자를 먼저 깐다
        private static void ShadowLabel(Rect rect, string text, GUIStyle style, Color color)
        {
            Color previous = style.normal.textColor;
            style.normal.textColor = new Color(0, 0, 0, .75f * color.a);
            GUI.Label(new Rect(rect.x, rect.y + 1, rect.width, rect.height), text, style);
            style.normal.textColor = color;
            GUI.Label(rect, text, style);
            style.normal.textColor = previous;
        }

        // 도트 아이콘: x 칸만 칠한다. 검은 그림자를 1칸 아래에 먼저 깐다.
        private static void PixelIcon(Vector2 at, string[] rows, Color color, float pixel = 1)
        {
            for (int pass = 0; pass < 2; pass++)
                for (int y = 0; y < rows.Length; y++)
                    for (int x = 0; x < rows[y].Length; x++)
                        if (rows[y][x] == 'x')
                            RpgGuiTheme.Fill(new Rect(at.x + x * pixel, at.y + (y + (pass == 0 ? 1 : 0)) * pixel, pixel, pixel),
                                pass == 0 ? new Color(0, 0, 0, .7f * color.a) : color);
        }

        // 게임 창(돌 테두리 + 황동 모서리)을 작게 줄인 틀: 반투명 먹색 바탕, 1px 황동 안쪽 선, 네 귀퉁이 황동 징
        private static void PartyFrame(Rect r, bool lit = false, float alpha = 1)
        {
            RpgGuiTheme.Fill(new Rect(r.x + 2, r.y + 3, r.width, r.height), new Color(0, 0, 0, .35f * alpha));
            RpgGuiTheme.Fill(r, WithAlpha(RpgGuiTheme.Ink, .84f * alpha));
            RpgGuiTheme.Fill(new Rect(r.x + 2, r.y + 2, r.width - 4, r.height * .45f), new Color(1, 1, 1, (lit ? .06f : .025f) * alpha));
            RpgGuiTheme.Border(r, WithAlpha(PartyOutline, alpha));
            RpgGuiTheme.Border(new Rect(r.x + 1, r.y + 1, r.width - 2, r.height - 2), WithAlpha(lit ? RpgGuiTheme.Gold : PartyBrass, alpha));
            foreach (Vector2 c in new[] { new Vector2(r.x, r.y), new Vector2(r.xMax - 5, r.y), new Vector2(r.x, r.yMax - 5), new Vector2(r.xMax - 5, r.yMax - 5) })
            {
                RpgGuiTheme.Fill(new Rect(c.x, c.y, 5, 5), WithAlpha(PartyOutline, alpha));
                RpgGuiTheme.Fill(new Rect(c.x + 1, c.y + 1, 3, 3), WithAlpha(RpgGuiTheme.Gold, alpha));
                RpgGuiTheme.Fill(new Rect(c.x + 1, c.y + 1, 2, 1), WithAlpha(PartyBrassLight, alpha));
            }
        }

        private void EnsurePartyStyles()
        {
            menuTheme.Ensure();
            if (partyNameStyle != null && partyNameStyle.font == menuTheme.SmallLeft.font) return;
            partyNameStyle = new GUIStyle(menuTheme.SmallLeft) { fontSize = 12, alignment = TextAnchor.MiddleLeft, wordWrap = false, clipping = TextClipping.Clip, padding = new RectOffset(), margin = new RectOffset(), normal = { background = null } };
            partyCaptionStyle = new GUIStyle(partyNameStyle) { fontSize = 12 };
            partyValueStyle = new GUIStyle(partyNameStyle) { fontSize = 11, alignment = TextAnchor.MiddleRight };
            partyHintStyle = new GUIStyle(partyNameStyle) { fontSize = 11 };
            partyButtonStyle = new GUIStyle(partyNameStyle) { fontSize = 13 };
            partyButtonSubStyle = new GUIStyle(partyNameStyle) { fontSize = 10 };
        }

        private Texture2D PartyPortrait(int character)
        {
            if (!partyPortraits.TryGetValue(character, out Texture2D texture))
                partyPortraits[character] = texture = Resources.Load<Texture2D>("Characters/" + (CharacterClass)character + "InventoryIdle");
            return texture;
        }

        private void DrawPartyPanel(PlayerFrame me)
        {
            EnsurePartyStyles();
            Rect rect = PartyRect;
            if (me.party == 0) { DrawPartyCreate(rect, me); return; }

            PlayerFrame[] members = world.Frame.players.Where(p => p.party == me.party).ToArray();
            PartyFrame(rect);
            GUI.BeginGroup(rect);
            // 머리 줄: 문장 · 파티 · (파티장이면 왕관) ............ 인원 n/4   (창 아무 데나 우클릭하면 탈퇴 메뉴)
            PixelIcon(new Vector2(10, 8), CrestIcon, RpgGuiTheme.Gold);
            ShadowLabel(new Rect(24, 5, 60, 16), "파티", partyCaptionStyle, RpgGuiTheme.Text);
            if (me.leader)
            {
                PixelIcon(new Vector2(52, 10), CrownIcon, RpgGuiTheme.Gold);
                ShadowLabel(new Rect(62, 5, 50, 16), "파티장", partyHintStyle, WithAlpha(PartyBrassLight, .9f));
            }
            ShadowLabel(new Rect(rect.width - 50, 5, 40, 16), members.Length + "/" + PartyState.Capacity, partyValueStyle, PartyMuted);
            RpgGuiTheme.Fill(new Rect(9, PartyHeader - 3, rect.width - 18, 1), WithAlpha(PartyBrass, .9f));
            RpgGuiTheme.Fill(new Rect(9, PartyHeader - 4, 3, 3), RpgGuiTheme.Gold);
            RpgGuiTheme.Fill(new Rect(rect.width - 12, PartyHeader - 4, 3, 3), RpgGuiTheme.Gold);

            int row = 0;
            foreach (PlayerFrame member in members)
            {
                if (member.id == me.id) continue;
                DrawPartyMember(new Rect(9, PartyHeader + 3 + row++ * PartyRow, rect.width - 18, PartyRow - 4), member);
            }
            if (row == 0) ShadowLabel(new Rect(10, PartyHeader + 3, rect.width - 20, 18), "캐릭터를 우클릭해 동료 초대", partyHintStyle, PartyMuted);
            GUI.EndGroup();
        }

        private void DrawPartyMember(Rect r, PlayerFrame member)
        {
            bool down = member.hp <= 0;
            float ratio = member.hp / (float)Mathf.Max(1, member.maximum);
            bool danger = !down && ratio < PartyDangerRatio;
            float alpha = down ? .5f : 1f;
            Color classColor = ClassColor(member.character);

            // 초상화: 검은 테 + 직업색 안쪽 테 + 얼굴
            var face = new Rect(r.x, r.y + 1, 26, 26);
            RpgGuiTheme.Fill(face, PartyOutline);
            RpgGuiTheme.Fill(new Rect(face.x + 1, face.y + 1, face.width - 2, face.height - 2), WithAlpha(classColor, alpha));
            var inner = new Rect(face.x + 2, face.y + 2, face.width - 4, face.height - 4);
            RpgGuiTheme.Fill(inner, new Color32(28, 26, 30, 255));
            if (Event.current.type == EventType.Repaint && PartyPortrait(member.character) is Texture2D portrait)
            {
                Color previous = GUI.color;
                GUI.color = down ? new Color(.55f, .55f, .55f, .8f) : Color.white;
                GUI.DrawTextureWithTexCoords(inner, portrait, PortraitFace);
                GUI.color = previous;
            }

            // 이름 (+ 파티장 왕관) · 위험하면 오른쪽에 남은 HP
            float left = face.xMax + 7, width = r.xMax - left;
            float valueWidth = danger ? 30 : down ? 40 : 0;
            float nameRoom = width - valueWidth - (member.leader ? 11 : 0);
            string name = member.name;
            while (name.Length > 1 && partyNameStyle.CalcSize(new GUIContent(name)).x > nameRoom)
                name = name.Substring(0, name.Length - (name.EndsWith("…") ? 2 : 1)) + "…";
            ShadowLabel(new Rect(left, r.y - 1, nameRoom, 16), name, partyNameStyle, WithAlpha(PartyText, alpha));
            if (member.leader)
                PixelIcon(new Vector2(left + Mathf.Min(nameRoom, partyNameStyle.CalcSize(new GUIContent(name)).x) + 4, r.y + 5), CrownIcon, WithAlpha(RpgGuiTheme.Gold, alpha));
            if (danger) ShadowLabel(new Rect(r.xMax - valueWidth, r.y - 1, valueWidth, 16), member.hp.ToString(), partyValueStyle, PartyDanger);
            if (down) ShadowLabel(new Rect(r.xMax - valueWidth, r.y - 1, valueWidth, 16), "쓰러짐", partyValueStyle, WithAlpha(PartyDanger, .85f));

            // HP 막대: 검은 테 + 어두운 홈 + 빨간 채움(윗줄은 밝게). 위험하면 깜빡이고, 쓰러지면 비운 채 표시
            var bar = new Rect(left, r.y + 17, width, 7);
            RpgGuiTheme.Fill(bar, PartyOutline);
            RpgGuiTheme.Fill(new Rect(bar.x + 1, bar.y + 1, bar.width - 2, bar.height - 2), WithAlpha(PartyTrack, alpha));
            if (down) return;
            float pulse = danger ? .75f + .25f * Mathf.Sin(Time.unscaledTime * 8) : 1;
            Color fill = danger ? Color.Lerp(PartyHp, PartyDanger, pulse) : PartyHp;
            var filled = new Rect(bar.x + 1, bar.y + 1, (bar.width - 2) * Mathf.Clamp01(ratio), bar.height - 2);
            RpgGuiTheme.Fill(filled, fill);
            RpgGuiTheme.Fill(new Rect(filled.x, filled.y, filled.width, 1), Color.Lerp(fill, Color.white, .35f));
        }

        // 파티가 없을 때: 게임 창과 같은 틀의 "파티 결성" 버튼 (혼자서도 보스 입장용 1인 파티가 된다)
        private void DrawPartyCreate(Rect rect, PlayerFrame me)
        {
            bool allowed = !((GameArea)me.area).IsPartyRoom();
            bool hover = allowed && rect.Contains(Event.current.mousePosition);
            float alpha = allowed ? 1 : .55f;
            PartyFrame(rect, hover, alpha);
            PixelIcon(new Vector2(rect.x + 11, rect.y + 9), CrestIcon, WithAlpha(hover ? PartyBrassLight : RpgGuiTheme.Gold, alpha), 2);
            ShadowLabel(new Rect(rect.x + 36, rect.y + 4, rect.width - 42, 18), "파티 결성", partyButtonStyle, WithAlpha(hover ? PartyBrassLight : RpgGuiTheme.Text, alpha));
            ShadowLabel(new Rect(rect.x + 36, rect.y + 20, rect.width - 42, 14), allowed ? "혼자서도 보스 입장" : "여기서는 만들 수 없음", partyButtonSubStyle, WithAlpha(PartyMuted, alpha));
            GUI.enabled = allowed;
            if (RpgGuiJuice.Button(rect, GUIContent.none, GUIStyle.none)) Send(PartyCommand.Create);
            GUI.enabled = true;
        }

        private static Color WithAlpha(Color color, float alpha) { color.a *= alpha; return color; }

        // ---- 오른쪽 위 조작키 안내: 접으면 이름 줄만, 펼치면 키캡 모양으로 조작키를 보여준다 (H 또는 클릭) ----
        private const string GuidePref = "pwa.controlGuideOpen";
        private const float GuideWidth = 300, GuideHeader = 44, GuideRow = 28;
        // 왼쪽 칸 / 오른쪽 칸: 누르는 키들, 설명
        private static readonly (string[] keys, string text)[,] GuideRows =
        {
            { (new[] { "W", "A", "S", "D" }, "이동"), (new[] { "Space" }, "회피") },
            { (new[] { "우클릭" }, "평타"), (new[] { "좌클릭" }, "특수") },
            { (new[] { "Q", "E", "Shift" }, "스킬"), (new[] { "F" }, "상호작용") },
            { (new[] { "1", "2" }, "포션"), (new[] { "K" }, "스킬창") },
            { (new[] { "I" }, "인벤토리"), (new[] { "ESC" }, "메뉴") },
        };
        private bool? guideOpen;
        private GUIStyle keyCapStyle, guideTextStyle, guideTitleStyle;

        private bool GuideOpen
        {
            get
            {
                if (guideOpen == null) guideOpen = PlayerPrefs.GetInt(GuidePref, 1) == 1; // 처음엔 펼쳐서 보여준다
                return guideOpen.Value;
            }
        }
        private Rect GuideRect => new Rect(Mathf.Max(12, Width - GuideWidth - 12), 12, GuideWidth,
            GuideOpen ? GuideHeader + GuideRows.GetLength(0) * GuideRow + 14 : GuideHeader);
        public Rect ControlGuideBounds => GuideRect;

        private void ToggleGuide()
        {
            SetControlGuideOpen(!GuideOpen);
            if (guideOpen.Value) PersistentWorld.UI.UiSound.Open(); else PersistentWorld.UI.UiSound.Close();
        }
        public void SetControlGuideOpen(bool open, bool remember = true)
        {
            guideOpen = open;
            if (remember) PlayerPrefs.SetInt(GuidePref, open ? 1 : 0);
        }

        private static string AreaTitle(GameArea area) => area switch
        {
            GameArea.Town => "마을",
            GameArea.Field => "필드",
            GameArea.Field2 => "두 번째 필드",
            GameArea.BossArena => "보스방",
            GameArea.WolfArena => "늑대 보스방",
            GameArea.Tutorial => "튜토리얼",
            GameArea.CaveFloor1 => "동굴 1층",
            _ => area.ToString(),
        };

        private void DrawControlGuide(PlayerFrame me)
        {
            EnsureGuideStyles();
            Rect rect = GuideRect;
            bool open = GuideOpen;
            RpgGuiTheme.Panel(rect, RpgGuiTheme.Blue);

            // 머리 줄: 이름 · 직업 · 지역 + 오른쪽에 [H] ▾/▴ (머리 줄 아무 데나 눌러도 접고 펼친다)
            var header = new Rect(rect.x, rect.y, rect.width, GuideHeader);
            float hintWidth = KeyCapWidth("H") + 18;
            GUI.Label(new Rect(rect.x + 14, rect.y + 11, rect.width - 28 - hintWidth, 22),
                me.name + " · " + SkillCatalog.ClassName((CharacterClass)me.character) + " · " + AreaTitle((GameArea)me.area), guideTitleStyle);
            bool hover = header.Contains(Event.current.mousePosition);
            float hx = rect.xMax - 14 - hintWidth;
            DrawKeyCap(new Vector2(hx, rect.y + 11), "H", hover);
            GUI.Label(new Rect(hx + KeyCapWidth("H") + 4, rect.y + 11, 16, 22), open ? "▴" : "▾", guideTextStyle);
            if (!menu && GUI.Button(header, GUIContent.none, GUIStyle.none)) ToggleGuide();
            if (!open) return;

            RpgGuiTheme.Divider(new Rect(rect.x + 14, rect.y + GuideHeader - 4, rect.width - 28, 5), RpgGuiTheme.Blue);
            for (int row = 0; row < GuideRows.GetLength(0); row++)
            {
                float y = rect.y + GuideHeader + 6 + row * GuideRow;
                DrawGuideEntry(new Vector2(rect.x + 14, y), GuideRows[row, 0]);
                DrawGuideEntry(new Vector2(rect.x + 164, y), GuideRows[row, 1]);
            }
        }

        private void DrawGuideEntry(Vector2 at, (string[] keys, string text) entry)
        {
            float x = at.x;
            foreach (string key in entry.keys) x += DrawKeyCap(new Vector2(x, at.y), key, false) + 2;
            GUI.Label(new Rect(x + 4, at.y, 120, 22), entry.text, guideTextStyle);
        }

        private float KeyCapWidth(string key) => Mathf.Max(22, Mathf.Ceil(keyCapStyle.CalcSize(new GUIContent(key)).x) + 10);

        // 키보드 키 모양: 검은 테두리 + 밝은 윗면 + 아래쪽 두꺼운 그림자 턱
        private float DrawKeyCap(Vector2 at, string key, bool lit)
        {
            float w = KeyCapWidth(key);
            var r = new Rect(at.x, at.y, w, 22);
            RpgGuiTheme.Fill(r, new Color32(23, 19, 15, 255));
            RpgGuiTheme.Fill(new Rect(r.x + 1, r.y + 1, r.width - 2, r.height - 2), new Color32(120, 112, 100, 255)); // 턱
            Color top = lit ? (Color)new Color32(236, 214, 160, 255) : new Color32(204, 194, 172, 255);
            RpgGuiTheme.Fill(new Rect(r.x + 1, r.y + 1, r.width - 2, r.height - 5), top);
            RpgGuiTheme.Fill(new Rect(r.x + 2, r.y + 2, r.width - 4, 1), new Color(1, 1, 1, .35f)); // 윗면 반짝
            GUI.Label(new Rect(r.x, r.y, r.width, r.height - 3), key, keyCapStyle);
            return w;
        }

        private void EnsureGuideStyles()
        {
            if (keyCapStyle != null && keyCapStyle.font == menuTheme.SmallLeft.font) return;
            keyCapStyle = new GUIStyle(menuTheme.SmallLeft) { fontSize = 12, alignment = TextAnchor.MiddleCenter, normal = { textColor = RpgGuiTheme.Ink } };
            guideTextStyle = new GUIStyle(menuTheme.SmallLeft) { fontSize = 13, normal = { textColor = new Color32(214, 204, 184, 255) } };
            guideTitleStyle = new GUIStyle(menuTheme.SmallLeft) { fontSize = 14, normal = { textColor = RpgGuiTheme.Text } };
        }

        private void DrawMenu(PlayerFrame me)
        {
            menuTheme.Ensure();
            NetworkSandbox login = GetComponent<NetworkSandbox>();
            bool main = page == MenuPage.Main, demo = login.IsDemo;
            float scale = RpgGuiTheme.ScaleFor(Screen.width, Screen.height);
            Rect bounds = RpgGuiTheme.Bounds(Screen.width, Screen.height, main ? 400 : 620, main ? (demo ? 560 : 600) : 560);
            if (Time.frameCount - menuDrawnFrame > 2) { menuOpenedAt = Time.unscaledTime; menuPopFrom = .9f; poppedPage = page; PersistentWorld.UI.UiSound.Open(); }
            else if (page != poppedPage) { menuOpenedAt = Time.unscaledTime; menuPopFrom = .96f; poppedPage = page; }
            menuDrawnFrame = Time.frameCount;
            float popAge = Time.unscaledTime - menuOpenedAt;
            Matrix4x4 previousMatrix = GUI.matrix; GUISkin previousSkin = GUI.skin;
            bool previousEnabled = GUI.enabled;
            Color previousColor = GUI.color;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1)); GUI.skin = menuTheme.Skin;
            try
            {
                RpgGuiTheme.Fill(new Rect(0, 0, Screen.width / scale, Screen.height / scale), new Color(0, 0, 0, .36f));
                GUI.matrix *= RpgGuiJuice.Pop(bounds.center, popAge, menuPopFrom);
                GUI.color = new Color(previousColor.r, previousColor.g, previousColor.b, previousColor.a * RpgGuiJuice.FadeIn(popAge));
                Color accent = page == MenuPage.Skills ? RpgGuiTheme.Blue : page == MenuPage.Class ? RpgGuiTheme.Green : RpgGuiTheme.Gold;
                RpgGuiTheme.Panel(bounds, accent);
                GUI.BeginGroup(bounds);
                string heading = main ? "메뉴" : page == MenuPage.Skills ? "스킬" : page == MenuPage.Class ? "직업 선택" : "조작 튜토리얼";
                GUI.Label(new Rect(42, 13, bounds.width - 84, 38), heading, menuTheme.Heading);
                RpgGuiTheme.Fill(new Rect(bounds.width / 2 - Mathf.Min(82, bounds.width / 3), 29, 4, 4), accent);
                RpgGuiTheme.Fill(new Rect(bounds.width / 2 + Mathf.Min(78, bounds.width / 3), 29, 4, 4), accent);
                Rect close = new Rect(bounds.width - 48, 12, 32, 32);
                if (RpgGuiJuice.Button(close, GUIContent.none, menuTheme.CloseButton)) CloseMenu();
                for (int pixel = -4; pixel <= 4; pixel++)
                {
                    RpgGuiTheme.Fill(new Rect(close.center.x + pixel - 1, close.center.y + pixel - 1, 2, 2), RpgGuiTheme.Text);
                    RpgGuiTheme.Fill(new Rect(close.center.x + pixel - 1, close.center.y - pixel - 1, 2, 2), RpgGuiTheme.Text);
                }
                GUILayout.BeginArea(new Rect(22, 62, bounds.width - 44, Mathf.Max(1, bounds.height - 142)));
                menuScroll = GUILayout.BeginScrollView(menuScroll, false, false);
                if (main) DrawMainMenu(login);
                else DrawMenuPage(me);
                GUILayout.EndScrollView(); GUILayout.EndArea();
                float footer = bounds.height - 72;
                if (main)
                {
                    if (RpgGuiJuice.Button(new Rect(22, footer, 112, 38), "로그아웃")) { menu = context = false; login.Logout(); }
                    if (RpgGuiJuice.Button(new Rect(146, footer, bounds.width - 168, 38), "게임으로 돌아가기", menuTheme.Primary)) CloseMenu();
                }
                else
                {
                    if (RpgGuiJuice.Button(new Rect(22, footer, 112, 38), "뒤로")) OpenMenuPage(MenuPage.Main);
                    if (RpgGuiJuice.Button(new Rect(146, footer, bounds.width - 168, 38), "게임으로 돌아가기", menuTheme.Primary)) CloseMenu();
                }
                GUI.Label(new Rect(22, bounds.height - 30, bounds.width - 44, 20), "ESC 닫기", menuTheme.Muted);
                GUI.EndGroup();
            }
            finally { GUI.enabled = previousEnabled; GUI.skin = previousSkin; GUI.matrix = previousMatrix; GUI.color = previousColor; }
        }

        private void DrawMainMenu(NetworkSandbox login)
        {
            if (RpgGuiJuice.LayoutButton("장비 · 인벤토리") && world.Local.hp > 0 && world.ClientInventory != null)
            { menu = false; Send(PartyCommand.Menu); GetComponent<PersistentWorld.UI.InventoryWindow>()?.OpenOnline(); }
            if (RpgGuiJuice.LayoutButton("스킬")) OpenMenuPage(MenuPage.Skills);
            if (RpgGuiJuice.LayoutButton("직업 선택")) OpenMenuPage(MenuPage.Class);
            if (RpgGuiJuice.LayoutButton("튜토리얼 · 조작 연습")) OpenMenuPage(MenuPage.Tutorial);
            GUILayout.Space(8);
            RpgGuiTheme.Divider(GUILayoutUtility.GetRect(1, 5, GUILayout.ExpandWidth(true)), RpgGuiTheme.Gold);
            GUILayout.Space(8); GUILayout.Label("사운드");
            float value = VolumeControl("BGM", GameAudio.MusicVolume);
            if (!Mathf.Approximately(value, GameAudio.MusicVolume)) GameAudio.MusicVolume = value;
            value = VolumeControl("효과음", GameAudio.EffectVolume);
            if (!Mathf.Approximately(value, GameAudio.EffectVolume)) GameAudio.EffectVolume = value;
            GUILayout.Space(6);
            RpgGuiTheme.Divider(GUILayoutUtility.GetRect(1, 5, GUILayout.ExpandWidth(true)), RpgGuiTheme.Gold);
            GUILayout.Space(8);
            GUILayout.Label(AccountTitle(login.IsDemo), menuTheme.Center);
            GUILayout.Label(AccountNotice(login.IsDemo), menuTheme.Muted);
            if (!login.IsDemo && RpgGuiJuice.LayoutButton("내 플레이어 코드 복사", menuTheme.SmallButton)) GUIUtility.systemCopyBuffer = login.PlayerCode;
        }

        private float VolumeControl(string label, float value)
        {
            Rect line = GUILayoutUtility.GetRect(1, 24, GUILayout.ExpandWidth(true));
            GUI.Label(new Rect(line.x, line.y, line.width - 56, line.height), label);
            GUI.Label(new Rect(line.xMax - 56, line.y, 56, line.height), $"{value * 100:0}%", menuTheme.Center);
            Rect track = GUILayoutUtility.GetRect(1, 20, GUILayout.ExpandWidth(true));
            RpgGuiTheme.Fill(new Rect(track.x, track.y + 3, track.width, 9), new Color32(20, 20, 20, 255));
            RpgGuiTheme.Border(new Rect(track.x, track.y + 3, track.width, 9), new Color32(100, 93, 78, 255));
            RpgGuiTheme.Fill(new Rect(track.x + 4, track.y + 5, (track.width - 8) * value, 5), RpgGuiTheme.Gold);
            return GUI.HorizontalSlider(track, value, 0, 1);
        }

        private void DrawMenuPage(PlayerFrame me)
        {
            if (page == MenuPage.Tutorial)
            {
                GUILayout.Label("WASD로 이동하고 마우스로 조준합니다.\n우클릭: 평타 / 좌클릭: 직업 특수 스킬\nSpace: 회피 / Q·E·Shift: 장착한 스킬\n차징·범위 스킬은 키를 누른 채 조준하고 놓으면 사용됩니다.\n1·2: 장착한 포션 (각 10초 쿨타임)\nF: 가까운 NPC·포탈 상호작용\nK: 스킬 / I: 인벤토리 / ESC: 메뉴\n다른 플레이어 우클릭: 파티 초대\n파티 창 우클릭: 파티 탈퇴\n힐러 부활은 사망한 아군이 가까이 있어야 사용할 수 있습니다.");
                GUILayout.Space(14);
                GUI.enabled = me.hp > 0 && !((GameArea)me.area).IsPartyRoom();
                if (RpgGuiJuice.LayoutButton(me.area == (int)GameArea.Tutorial ? "연습 종료" : "안전한 연습장에서 직접 해보기"))
                { menu = false; Send(PartyCommand.Menu); Send(PartyCommand.Tutorial); }
                GUI.enabled = true; return;
            }
            bool allowed = me.area == (int)GameArea.Town && me.hp > 0;
            if (!allowed) GUILayout.Label("스킬 교체와 직업 변경은 마을에서 할 수 있습니다.", menuTheme.Muted);
            GUI.enabled = allowed;
            if (page == MenuPage.Skills) DrawSkills(me);
            else
                foreach (CharacterClass type in System.Enum.GetValues(typeof(CharacterClass)))
                {
                    GUILayout.BeginVertical(menuTheme.Card);
                    GUILayout.Label(SkillCatalog.ClassName(type), menuTheme.Center);
                    if (RpgGuiJuice.LayoutButton(SkillCatalog.ClassName(type) + "로 변경")) Send(PartyCommand.ChangeClass, first: (int)type);
                    GUILayout.EndVertical(); GUILayout.Space(8);
                }
            GUI.enabled = true;
        }
    }
}
