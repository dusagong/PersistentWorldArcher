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
        private void ReleaseMenuStyle()
        {
            menuTheme.Dispose();
            foreach (var portrait in partyPortraits.Values) if (portrait.built && portrait.texture != null) Destroy(portrait.texture);
            partyPortraits.Clear();
        }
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
        // 파티원 HP 막대 색: 여유(50% 이상) 초록, 주의 주황, 위험(30% 미만) 빨강
        private static readonly Color PartyHpHigh = new Color32(92, 186, 104, 255);
        private static readonly Color PartyHpMid = new Color32(228, 168, 58, 255);
        private static readonly Color PartyHpLow = new Color32(226, 60, 60, 255);
        private const float PartyMidRatio = .5f;
        private static readonly Color PartyDanger = new Color32(255, 90, 90, 255);
        private static readonly Color PartyTrack = new Color32(16, 14, 12, 180);
        private const float PartyDangerRatio = .3f;
        private GUIStyle partyNameStyle, partyCaptionStyle, partyValueStyle, partyHintStyle, partyButtonStyle, partyButtonSubStyle, partyLeaveStyle;
        private readonly System.Collections.Generic.Dictionary<int, (Texture2D texture, Rect uv, bool built)> partyPortraits = new System.Collections.Generic.Dictionary<int, (Texture2D, Rect, bool)>();
        private static readonly Color PartyOutline = new Color32(23, 19, 15, 255);
        private static readonly Color PartyBrass = new Color32(122, 85, 32, 255);
        private static readonly Color PartyBrassLight = new Color32(236, 199, 122, 255);
        // 초상화: 새 캐릭터 그림(오른쪽을 보는 옆모습 첫 장)에서 얼굴 부분만 잘라 쓴다. 그림 영역 안의 비율, 아래가 0
        private const int PortraitDirection = 3; // 3 = 오른쪽
        private static Rect PortraitFace(CharacterClass character) => character switch
        {
            CharacterClass.Healer => new Rect(.49f, .468f, .52f, .323f),
            CharacterClass.Warrior => new Rect(.37f, .504f, .56f, .372f),
            _ => new Rect(.24f, .528f, .72f, .364f),
        };
        // 새 그림이 없을 때 쓰는 예전 인벤토리 그림의 얼굴 자리 (텍스처 좌표, 아래가 0)
        private static readonly Rect LegacyPortraitFace = new Rect(.3f, .47f, .4f, .4f);
        private const int PortraitSize = 48;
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
            partyButtonStyle = new GUIStyle(partyNameStyle) { fontSize = 16 };
            partyButtonSubStyle = new GUIStyle(partyNameStyle) { fontSize = 12 };
            partyLeaveStyle = new GUIStyle(partyNameStyle) { fontSize = 11, alignment = TextAnchor.MiddleCenter };
        }

        private (Texture2D texture, Rect uv, bool built) PartyPortrait(int character)
        {
            if (!partyPortraits.TryGetValue(character, out var portrait))
            {
                Texture2D built = BuildPortrait((CharacterClass)character);
                portrait = built != null ? (built, new Rect(0, 0, 1, 1), true)
                    : (Resources.Load<Texture2D>("Characters/" + (CharacterClass)character + "InventoryIdle"), LegacyPortraitFace, false);
                partyPortraits[character] = portrait;
            }
            return portrait;
        }

        // 큰 원본에서 얼굴만 잘라 작은 그림으로 한 번 줄여 둔다. 원본(수백 px)을 20px로 바로 그리면 밉맵이 없어 거칠게 깨진다.
        private static Texture2D BuildPortrait(CharacterClass character)
        {
            Sprite sprite = PersistentWorld.Player.SteamCharacterArt.Frame(character, PersistentWorld.Player.CharacterMotion.Idle, PortraitDirection, 0);
            if (sprite == null || !sprite.texture.isReadable) return null;
            Texture2D source = sprite.texture;
            Rect area = sprite.rect, face = PortraitFace(character);
            int side = Mathf.Max(PortraitSize, Mathf.RoundToInt(face.width * area.width));
            int x0 = Mathf.Clamp(Mathf.RoundToInt(area.x + face.x * area.width), 0, source.width - side);
            int y0 = Mathf.Clamp(Mathf.RoundToInt(area.y + face.y * area.height), 0, source.height - side);
            Color[] pixels;
            try { pixels = source.GetPixels(x0, y0, side, side); }
            catch (UnityException) { return null; }
            var result = new Color[PortraitSize * PortraitSize];
            for (int y = 0; y < PortraitSize; y++)
                for (int x = 0; x < PortraitSize; x++)
                {
                    // 상자 평균 (알파를 곱해 섞어 가장자리에 검은 테가 끼지 않게)
                    int sx0 = x * side / PortraitSize, sx1 = Mathf.Max(sx0 + 1, (x + 1) * side / PortraitSize);
                    int sy0 = y * side / PortraitSize, sy1 = Mathf.Max(sy0 + 1, (y + 1) * side / PortraitSize);
                    float r = 0, g = 0, b = 0, a = 0; int count = 0;
                    for (int sy = sy0; sy < sy1; sy++)
                        for (int sx = sx0; sx < sx1; sx++)
                        {
                            Color c = pixels[sy * side + sx];
                            r += c.r * c.a; g += c.g * c.a; b += c.b * c.a; a += c.a; count++;
                        }
                    result[y * PortraitSize + x] = a > 0 ? new Color(r / a, g / a, b / a, a / count) : Color.clear;
                }
            var texture = new Texture2D(PortraitSize, PortraitSize, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = character + " Party Portrait" };
            texture.SetPixels(result);
            texture.Apply(false, true);
            return texture;
        }

        private void DrawPartyPanel(PlayerFrame me)
        {
            EnsurePartyStyles();
            Rect rect = PartyRect;
            if (me.party == 0) { DrawPartyCreate(rect, me); return; }

            PlayerFrame[] members = world.Frame.players.Where(p => p.party == me.party).ToArray();
            bool compact = PartyCompact;
            bool hover = rect.Contains(Event.current.mousePosition);
            // 던전·보스방에서는 틀(배경) 없이 초상화·이름·HP 막대만 띄운다
            if (!compact) PartyFrame(rect);
            GUI.BeginGroup(rect);
            float header = compact ? PartyCompactHeader : PartyHeader;
            if (compact)
            {
                // 작은 머리 줄(글자만): 문장 · 파티 (· 왕관) ........ n/4, 마우스를 올렸을 때만 탈퇴 버튼
                PixelIcon(new Vector2(2, 6), CrestIcon, RpgGuiTheme.Gold);
                ShadowLabel(new Rect(14, 2, 40, 16), "파티", partyHintStyle, RpgGuiTheme.Text);
                if (me.leader) PixelIcon(new Vector2(40, 8), CrownIcon, RpgGuiTheme.Gold);
                if (hover) DrawLeaveButton(rect, new Rect(rect.width - 34, 3, 32, 15));
                else ShadowLabel(new Rect(rect.width - 42, 2, 40, 16), members.Length + "/" + PartyState.Capacity, partyValueStyle, PartyMuted);
            }
            else
            {
                // 머리 줄: 문장 · 파티 · (파티장이면 왕관) ...... 인원 n/4 [탈퇴]   (창 아무 데나 우클릭해도 탈퇴 메뉴)
                PixelIcon(new Vector2(10, 8), CrestIcon, RpgGuiTheme.Gold);
                ShadowLabel(new Rect(24, 5, 60, 16), "파티", partyCaptionStyle, RpgGuiTheme.Text);
                if (me.leader)
                {
                    PixelIcon(new Vector2(52, 10), CrownIcon, RpgGuiTheme.Gold);
                    ShadowLabel(new Rect(62, 5, 50, 16), "파티장", partyHintStyle, WithAlpha(PartyBrassLight, .9f));
                }
                DrawLeaveButton(rect, new Rect(rect.width - 48, 5, 38, 17));
                ShadowLabel(new Rect(rect.width - 94, 5, 40, 16), members.Length + "/" + PartyState.Capacity, partyValueStyle, PartyMuted);
                RpgGuiTheme.Fill(new Rect(9, header - 3, rect.width - 18, 1), WithAlpha(PartyBrass, .9f));
                RpgGuiTheme.Fill(new Rect(9, header - 4, 3, 3), RpgGuiTheme.Gold);
                RpgGuiTheme.Fill(new Rect(rect.width - 12, header - 4, 3, 3), RpgGuiTheme.Gold);
            }

            int row = 0;
            float rowHeight = compact ? PartyCompactRow : PartyRow;
            foreach (PlayerFrame member in members)
            {
                if (member.id == me.id) continue;
                DrawPartyMember(new Rect(compact ? 2 : 9, header + (compact ? 2 : 3) + row++ * rowHeight, rect.width - (compact ? 4 : 18), rowHeight - 4), member, compact);
            }
            // 던전 안에서는 초대가 막혀 있으니 안내도 띄우지 않는다
            if (row == 0 && !compact) ShadowLabel(new Rect(10, header + 3, rect.width - 20, 18), "캐릭터를 우클릭해 동료 초대", partyHintStyle, PartyMuted);
            GUI.EndGroup();
        }

        // 탈퇴 버튼: 누르면 확인용 탈퇴 메뉴를 바로 아래에 연다 (파티 방에서는 마을 귀환도 같이 안내)
        private void DrawLeaveButton(Rect panel, Rect leave)
        {
            bool leaveHover = leave.Contains(Event.current.mousePosition);
            RpgGuiTheme.Fill(leave, PartyOutline);
            RpgGuiTheme.Fill(new Rect(leave.x + 1, leave.y + 1, leave.width - 2, leave.height - 2), leaveHover ? new Color32(96, 34, 34, 255) : new Color32(52, 30, 26, 255));
            RpgGuiTheme.Border(new Rect(leave.x + 1, leave.y + 1, leave.width - 2, leave.height - 2), leaveHover ? RpgGuiTheme.Gold : PartyBrass);
            ShadowLabel(leave, "탈퇴", partyLeaveStyle, leaveHover ? PartyBrassLight : PartyText);
            if (RpgGuiJuice.Button(leave, GUIContent.none, GUIStyle.none))
            { context = partyContext = true; contextAt = new Vector2(panel.x + leave.x, panel.y + leave.yMax + 4); }
        }

        // 남은 HP에 따라 초록 → 주황 → 빨강
        private static Color HpColor(float ratio) => ratio >= PartyMidRatio ? PartyHpHigh : ratio >= PartyDangerRatio ? PartyHpMid : PartyHpLow;

        private void DrawPartyMember(Rect r, PlayerFrame member, bool compact)
        {
            bool down = member.hp <= 0;
            float ratio = member.hp / (float)Mathf.Max(1, member.maximum);
            bool danger = !down && ratio < PartyDangerRatio;
            float alpha = down ? .5f : 1f;
            float pulse = danger ? .5f + .5f * Mathf.Sin(Time.unscaledTime * 7) : 0;
            Color classColor = ClassColor(member.character);

            // 위험: 줄 전체에 붉은 기운이 맥박처럼 번지고 왼쪽에 빨간 띠
            if (danger)
            {
                var glow = new Rect(r.x - 3, r.y - 2, r.width + 6, r.height + 3);
                RpgGuiTheme.Fill(glow, new Color(.85f, .12f, .12f, .10f + .16f * pulse));
                RpgGuiTheme.Fill(new Rect(glow.x, glow.y, 2, glow.height), new Color(1f, .3f, .3f, .55f + .45f * pulse));
            }

            // 초상화: 검은 테 + 직업색 안쪽 테 (위험하면 빨갛게 번쩍) + 얼굴
            float size = compact ? 18 : 26;
            var face = new Rect(r.x, r.y + 1, size, size);
            RpgGuiTheme.Fill(face, PartyOutline);
            Color rim = danger ? Color.Lerp(classColor, PartyHpLow, pulse) : classColor;
            RpgGuiTheme.Fill(new Rect(face.x + 1, face.y + 1, face.width - 2, face.height - 2), WithAlpha(rim, alpha));
            var inner = new Rect(face.x + 2, face.y + 2, face.width - 4, face.height - 4);
            RpgGuiTheme.Fill(inner, new Color32(28, 26, 30, 255));
            var portrait = PartyPortrait(member.character);
            if (Event.current.type == EventType.Repaint && portrait.texture != null)
            {
                Color previous = GUI.color;
                GUI.color = down ? new Color(.55f, .55f, .55f, .8f) : Color.white;
                GUI.DrawTextureWithTexCoords(inner, portrait.texture, portrait.uv);
                GUI.color = previous;
            }

            // 이름 (+ 파티장 왕관) · 위험하면 오른쪽에 남은 HP, 쓰러지면 "쓰러짐"
            GUIStyle nameStyle = partyNameStyle;
            float left = face.xMax + (compact ? 5 : 7), width = r.xMax - left;
            float lineY = compact ? r.y - 3 : r.y - 1, lineH = compact ? 14 : 16;
            float valueWidth = danger ? 30 : down ? 40 : 0;
            float nameRoom = width - valueWidth - (member.leader ? 11 : 0);
            string name = member.name;
            while (name.Length > 1 && nameStyle.CalcSize(new GUIContent(name)).x > nameRoom)
                name = name.Substring(0, name.Length - (name.EndsWith("…") ? 2 : 1)) + "…";
            ShadowLabel(new Rect(left, lineY, nameRoom, lineH), name, nameStyle, WithAlpha(PartyText, alpha));
            if (member.leader)
                PixelIcon(new Vector2(left + Mathf.Min(nameRoom, nameStyle.CalcSize(new GUIContent(name)).x) + 4, lineY + 6), CrownIcon, WithAlpha(RpgGuiTheme.Gold, alpha));
            if (danger) ShadowLabel(new Rect(r.xMax - valueWidth, lineY, valueWidth, lineH), member.hp.ToString(), partyValueStyle, Color.Lerp(PartyHpLow, Color.white, .35f * pulse));
            if (down) ShadowLabel(new Rect(r.xMax - valueWidth, lineY, valueWidth, lineH), "쓰러짐", partyValueStyle, WithAlpha(PartyDanger, .85f));

            // HP 막대: 검은 테 + 어두운 홈 + 남은 양에 따른 색(윗줄은 밝게). 쓰러지면 비운 채 표시
            var bar = new Rect(left, compact ? r.y + 13 : r.y + 17, width, compact ? 6 : 7);
            RpgGuiTheme.Fill(bar, PartyOutline);
            RpgGuiTheme.Fill(new Rect(bar.x + 1, bar.y + 1, bar.width - 2, bar.height - 2), WithAlpha(PartyTrack, alpha));
            if (down) return;
            Color fill = HpColor(ratio);
            if (danger) fill = Color.Lerp(fill, new Color(1f, .55f, .5f), .45f * pulse);
            var filled = new Rect(bar.x + 1, bar.y + 1, (bar.width - 2) * Mathf.Clamp01(ratio), bar.height - 2);
            RpgGuiTheme.Fill(filled, fill);
            RpgGuiTheme.Fill(new Rect(filled.x, filled.y, filled.width, 1), Color.Lerp(fill, Color.white, .4f));
        }

        // 파티가 없을 때: 게임 창과 같은 틀의 "파티 결성" 버튼 (혼자서도 보스 입장용 1인 파티가 된다)
        private void DrawPartyCreate(Rect rect, PlayerFrame me)
        {
            bool allowed = !((GameArea)me.area).IsPartyRoom();
            bool hover = allowed && rect.Contains(Event.current.mousePosition);
            float alpha = allowed ? 1 : .55f;
            PartyFrame(rect, hover, alpha);
            PixelIcon(new Vector2(rect.x + 13, rect.y + 14), CrestIcon, WithAlpha(hover ? PartyBrassLight : RpgGuiTheme.Gold, alpha), 3);
            ShadowLabel(new Rect(rect.x + 50, rect.y + 7, rect.width - 58, 24), "파티 결성", partyButtonStyle, WithAlpha(hover ? PartyBrassLight : RpgGuiTheme.Text, alpha));
            ShadowLabel(new Rect(rect.x + 50, rect.y + 30, rect.width - 58, 18), allowed ? "혼자서도 보스 입장" : "여기서는 만들 수 없음", partyButtonSubStyle, WithAlpha(PartyMuted, alpha));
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
                    SteamCharacterArt.DrawPreview(GUILayoutUtility.GetRect(1, 96, GUILayout.ExpandWidth(true)), type);
                    if (RpgGuiJuice.LayoutButton(SkillCatalog.ClassName(type) + "로 변경")) Send(PartyCommand.ChangeClass, first: (int)type);
                    GUILayout.EndVertical(); GUILayout.Space(8);
                }
            GUI.enabled = true;
        }
    }
}
