using System.Collections.Generic;
using PersistentWorld.Networking;
using PersistentWorld.Player;
using UnityEngine;

namespace PersistentWorld.UI
{
    public sealed class QuestWindow : MonoBehaviour
    {
        private static QuestWindow instance;
        private NetworkGameWorld world;
        private bool journal, reveal;
        private bool? trackerOpen;
        private const string TrackerPreference = "pwa-quest-tracker-open-v1";
        private int selected, historyIndex, sequence = -1;
        private string previousNode = "";
        private float openedAt;
        private readonly List<string> history = new List<string>();
        private readonly HashSet<string> captured = new HashSet<string>();
        private GUIStyle body, heading, button, small, link, markerStyle, nameStyle;
        private Font font;
        private QuestPortraitSettings portraits;
        private QuestFrame Frame => world != null ? world.Frame?.quest : null;
        private bool OtherWindow => InventoryWindow.IsOpen || BlacksmithWindow.IsOpen;
        private bool Dialogue => Frame != null && !string.IsNullOrEmpty(Frame.node) && !OtherWindow;
        public static bool BlocksGameplay => instance != null && instance.Frame != null && (instance.journal || instance.Dialogue);
        private static float Scale => Mathf.Max(.5f, Mathf.Min(Screen.width / 1280f, Screen.height / 720f));
        private static float Width => Screen.width / Scale;
        private static float Height => Screen.height / Scale;
        private bool TrackerOpen => trackerOpen ??= PlayerPrefs.GetInt(TrackerPreference, 1) == 1;
        private Rect Tracker => QuestUiLayout.Tracker(NetworkPartyHud.Instance != null ? NetworkPartyHud.Instance.ControlGuideBounds : new Rect(Width - 330, 12, 318, 40), TrackerOpen);
        public static bool PointerOnUI => instance != null && instance.Frame != null &&
            (BlocksGameplay || (!instance.OtherWindow && instance.Tracker.Contains(new Vector2(Input.mousePosition.x / Scale, Height - Input.mousePosition.y / Scale))));
        public void Bind(NetworkGameWorld value)
        {
            world = value; instance = this;
            if (!string.IsNullOrEmpty(NetworkSandbox.Argument("-pwa-quest-capture")))
            {
                trackerOpen = !NetworkSandbox.HasArgument("-pwa-quest-preview-tracker-folded");
                NetworkPartyHud.Instance?.SetControlGuideOpen(!NetworkSandbox.HasArgument("-pwa-quest-preview-guide-folded"), false);
            }
            // Explicit local screenshot preview only. The authored resource and server quest data remain unchanged.
            if (!string.IsNullOrEmpty(NetworkSandbox.Argument("-pwa-quest-capture")) && NetworkSandbox.HasArgument("-pwa-quest-preview-player"))
            {
                var preview = TutorialQuestCatalog.Get("Q01_001");
                preview.speaker = "{플레이어명}";
                preview.text = "(UI 미리보기) 내 대사는 왼쪽 캐릭터 이미지 옆에 표시됩니다.";
            }
        }
        private void OnDestroy() { if (instance == this) instance = null; }
        private void LateUpdate()
        {
            string folder = NetworkSandbox.Argument("-pwa-quest-capture");
            if (string.IsNullOrEmpty(folder) || Frame == null || Application.isBatchMode) return;
            string stage = BlacksmithWindow.IsOpen ? (Frame.crafted ? "crafted-main" : "craft-main") : Frame.node;
            if (string.IsNullOrEmpty(stage) && world.Local?.area == (int)GameArea.Town && world.gameCamera != null &&
                QuestUiLayout.Marker(Frame).Length > 0 && NpcMarkerRect().Overlaps(Tracker)) stage = "marker-behind-tracker";
            if (world.Local != null && world.Frame.bossDefeatRemaining > 0) stage = "boss-defeat-" + world.Local.area + "-" + Mathf.CeilToInt(world.Frame.bossDefeatRemaining);
            else if (world.Local != null && GameAreas.IsBoss(world.Local.area) && world.Frame.bossResult != null) stage = "boss-victory-" + world.Local.area;
            if (string.IsNullOrEmpty(stage)) stage = "tracker-" + (Frame.quest >= 4 ? "finished" : !Frame.accepted ? "available" : QuestUiLayout.Marker(Frame) == "?" ? "ready" : "progress");
            if (string.IsNullOrEmpty(stage) || !captured.Add(stage)) return;
            System.IO.Directory.CreateDirectory(folder);
            reveal = true;
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, stage + ".png"));
        }
        private void Send(int action) => NetworkSandboxPlayer.LocalPlayer?.CommandRpc((byte)PartyCommand.QuestAction, 0, action, Frame?.sequence ?? 0);
        private void Update()
        {
            var q = Frame;
            if (q == null || world.Local == null) { journal = false; history.Clear(); return; }
            if (q.sequence != sequence || q.node != previousNode)
            {
                if (!string.IsNullOrEmpty(q.node))
                {
                    if (q.node == "NPC_ROOT" || previousNode == "") history.Clear();
                    history.Add(q.node); historyIndex = history.Count - 1;
                    openedAt = Time.unscaledTime; reveal = false; journal = false;
                    GetComponent<BlacksmithWindow>()?.Close();
                    GetComponent<InventoryWindow>()?.Close();
                    NetworkPartyHud.Instance?.DismissForQuest();
                }
                else history.Clear();
                previousNode = q.node; sequence = q.sequence;
            }
            if (Input.GetKeyDown(KeyCode.Escape) && (Dialogue || journal)) { Close(); return; }
            if (OtherWindow) { journal = false; return; }
            if (Dialogue && Input.GetKeyDown(KeyCode.Space)) { AdvanceDialogue(); return; }
            if (Input.GetKeyDown(KeyCode.J) && !Dialogue && !InventoryWindow.IsOpen && !BlacksmithWindow.IsOpen)
            {
                journal = !journal; selected = Mathf.Clamp(q.quest, 0, 3);
                if (journal) NetworkPartyHud.Instance?.DismissForQuest();
                NetworkSandboxPlayer.LocalPlayer?.CommandRpc((byte)PartyCommand.Menu, 0, journal ? 1 : 0, 0);
                ItemWindows.ConsumeClose();
            }
        }
        private void Close()
        {
            if (Dialogue) Send(9);
            if (journal) { journal = false; NetworkSandboxPlayer.LocalPlayer?.CommandRpc((byte)PartyCommand.Menu, 0, 0, 0); }
            ItemWindows.ConsumeClose();
        }
        private void EnsureStyles()
        {
            if (body != null) return;
            font = Resources.Load<Font>("UI/Fonts/Galmuri11");
            portraits = Resources.Load<QuestPortraitSettings>("Quests/PortraitSettings");
            body = new GUIStyle(GUI.skin.label) { font = font, fontSize = 21, wordWrap = true, richText = false, normal = { textColor = new Color32(49, 43, 38, 255) } };
            heading = new GUIStyle(body) { fontSize = 25, fontStyle = FontStyle.Bold };
            small = new GUIStyle(body) { fontSize = 15 };
            button = new GUIStyle(GUI.skin.button) { font = font, fontSize = 17, wordWrap = true };
            link = new GUIStyle(button) { fontStyle = FontStyle.Bold };
            markerStyle = new GUIStyle(heading) { fontSize = 48, alignment = TextAnchor.MiddleCenter, wordWrap = false, normal = { textColor = Color.white } };
            nameStyle = new GUIStyle(heading) { fontSize = 21, alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white } };
            foreach (var style in new[] { body, heading, small }) QuestUiLayout.TextColor(style, new Color32(49, 43, 38, 255));
            foreach (var style in new[] { markerStyle, nameStyle }) QuestUiLayout.TextColor(style, Color.white);
        }
        private static void Fill(Rect rect, Color color) { var old = GUI.color; GUI.color = color; GUI.DrawTexture(rect, Texture2D.whiteTexture); GUI.color = old; }
        private static void Paper(Rect rect)
        {
            Fill(new Rect(rect.x + 4, rect.y + 5, rect.width, rect.height), new Color(0, 0, 0, .3f));
            Fill(rect, new Color32(123, 93, 60, 255));
            Fill(new Rect(rect.x + 3, rect.y + 3, rect.width - 6, rect.height - 6), new Color32(255, 252, 238, 255));
        }
        private string Expand(string text)
        {
            var q = Frame;
            if (q == null) return text ?? "";
            return (text ?? "").Replace("{NPC명}", "대장장이").Replace("{플레이어명}", world.Local.name).Replace("{닉네임}", world.Local.name).Replace("{이동안내}", "W: 위  A: 왼쪽  S: 아래  D: 오른쪽")
                .Replace("{평타키}", "마우스 오른쪽 버튼").Replace("{대시키}", "Space").Replace("{메뉴키}", "Esc")
                .Replace("{상호작용키}", "F").Replace("{교체스킬명}", q.replacementName).Replace("{연습슬롯키}", q.replacementSlot == 1 ? "E" : "Q")
                .Replace("{대상몬스터명}", "첫 필드의 근접 일반 몬스터").Replace("{재료명}", q.materialName)
                .Replace("{필요수량}", "5").Replace("{보유수량}", q.materials.ToString()).Replace("{제작장비명}", q.equipmentName);
        }
        private string Objective()
        {
            var q = Frame;
            if (q.quest >= 4) return "튜토리얼을 모두 마쳤습니다.";
            if (!q.accepted) return "대장장이에게 F로 말을 걸어 퀘스트를 수락하세요.";
            if (q.quest == 0) return new[] { "표시된 지점까지 이동하기", "표시된 허수아비에 평타 맞히기 0/1", "Space로 대시 사용하기 0/1", "대장장이에게 보고하기" }[Mathf.Clamp(q.step, 0, 3)];
            if (q.quest == 1) return new[] { "Esc → 스킬 또는 K로 스킬창 열기", "다른 일반 스킬을 Q/E에 교체하기 0/1", q.replacementName + " 사용하기 0/1", "대장장이에게 보고하기" }[Mathf.Clamp(q.step, 0, 3)];
            if (q.quest == 2) return "첫 필드 일반 몬스터 처치 " + Mathf.Min(1, q.kills) + "/1\n" + q.materialName + " " + q.materials + "/5" + (q.kills > 0 && q.materials >= 5 ? "\n대장장이에게 보고하기" : "");
            return q.crafted ? "제작창을 닫고 마무리 대사 듣기" : q.equipmentName + " 제작하기 0/1";
        }
        private void Portrait(Rect rect, bool player)
        {
            CharacterClass type = (CharacterClass)world.Local.character;
            Sprite sprite = portraits == null ? null : !player ? portraits.npcPortrait : type == CharacterClass.Warrior ? portraits.warriorPortrait : type == CharacterClass.Healer ? portraits.healerPortrait : portraits.archerPortrait;
            if (sprite == null) sprite = player ? FourDirectionCharacterArt.Frame(type, CharacterMotion.Idle, 0, Time.unscaledTime) : world.QuestNpcPortrait;
            if (sprite == null) { GUI.Label(rect, "NPC", heading); return; }
            var r = sprite.rect;
            float ratio = r.width / r.height;
            float h = Mathf.Min(rect.height, rect.width / ratio), w = h * ratio;
            var uv = new Rect(r.x / sprite.texture.width, r.y / sprite.texture.height, r.width / sprite.texture.width, r.height / sprite.texture.height);
            GUI.DrawTextureWithTexCoords(new Rect(rect.center.x - w / 2, rect.yMax - h, w, h), sprite.texture, uv, true);
        }
        private void OnGUI()
        {
            if (Application.isBatchMode || Frame == null || world.Local == null || OtherWindow) return;
            EnsureStyles(); var old = GUI.matrix; var oldColor = GUI.color; var oldContent = GUI.contentColor; bool oldEnabled = GUI.enabled;
            GUI.matrix = Matrix4x4.Scale(Vector3.one * Scale); GUI.color = GUI.contentColor = Color.white; GUI.enabled = true;
            if (Dialogue && (Event.current.type == EventType.KeyDown || Event.current.type == EventType.KeyUp) &&
                (Event.current.keyCode == KeyCode.Space || Event.current.keyCode == KeyCode.Return || Event.current.keyCode == KeyCode.KeypadEnter)) Event.current.Use();
            try
            {
                if (!Dialogue && !journal)
                {
                    DrawWorldTarget();
                    DrawNpcMarker();
                    DrawTracker();
                }
                if (journal) DrawJournal();
                if (!string.IsNullOrEmpty(Frame.node)) DrawDialogue();
            }
            finally { GUI.matrix = old; GUI.color = oldColor; GUI.contentColor = oldContent; GUI.enabled = oldEnabled; }
        }
        private void DrawTracker()
        {
            Rect r = Tracker; Paper(r);
            GUI.Label(new Rect(r.x + 12, r.y + 7, r.width - 150, 28), "퀘스트", small);
            if (GUI.Button(new Rect(r.xMax - 132, r.y + 6, 78, 28), "J 목록", button))
            { journal = true; selected = Mathf.Clamp(Frame.quest, 0, 3); NetworkPartyHud.Instance?.DismissForQuest(); NetworkSandboxPlayer.LocalPlayer?.CommandRpc((byte)PartyCommand.Menu, 0, 1, 0); }
            if (GUI.Button(new Rect(r.xMax - 47, r.y + 6, 36, 28), TrackerOpen ? "−" : "+", button))
            { trackerOpen = !TrackerOpen; PlayerPrefs.SetInt(TrackerPreference, trackerOpen.Value ? 1 : 0); }
            if (!TrackerOpen) return;
            GUI.Label(new Rect(r.x + 12, r.y + 45, r.width - 24, 28), Frame.quest < 4 ? TutorialQuestCatalog.Titles[Frame.quest] : "튜토리얼 완료", small);
            GUI.Label(new Rect(r.x + 12, r.y + 77, r.width - 24, 76), Objective(), small);
        }
        private void DrawNpcMarker()
        {
            string symbol = QuestUiLayout.Marker(Frame);
            if (symbol.Length == 0 || world.Local.area != (int)GameArea.Town || world.gameCamera == null) return;
            Vector3 point = world.gameCamera.WorldToScreenPoint(world.BlacksmithPosition + Vector2.up * 1.25f);
            if (point.z < 0) return;
            var r = NpcMarkerRect();
            if (r.xMax < 0 || r.yMax < 0 || r.xMin > Width || r.yMin > Height) return;
            var hud = NetworkPartyHud.Instance;
            if (!QuestUiLayout.MarkerVisible(r, Tracker, hud != null && hud.CoversWorldMarker(r))) return;
            var old = GUI.color;
            GUI.color = Color.black;
            for (int y = -3; y <= 3; y++) for (int x = -3; x <= 3; x++)
                if (x != 0 || y != 0) GUI.Label(new Rect(r.x + x, r.y + y, r.width, r.height), symbol, markerStyle);
            GUI.color = symbol == "..." ? new Color32(213, 217, 225, 255) : new Color32(255, 213, 73, 255);
            GUI.Label(r, symbol, markerStyle); GUI.color = old;
        }
        private Rect NpcMarkerRect()
        {
            Vector3 point = world.gameCamera.WorldToScreenPoint(world.BlacksmithPosition + Vector2.up * 1.25f);
            return new Rect(point.x / Scale - 36, (Screen.height - point.y) / Scale - 60, 72, 60);
        }
        private void DrawWorldTarget()
        {
            if (!Frame.accepted || Frame.quest != 0 || Frame.step > 1 || world.Local.area != (int)GameArea.Town || Camera.main == null) return;
            Vector3 point = Camera.main.WorldToScreenPoint(Frame.step == 0 ? Frame.moveTarget : Frame.dummyTarget);
            if (point.z < 0) return;
            var rect = new Rect(point.x / Scale - 90, (Screen.height - point.y) / Scale - 64, 180, 50);
            var old = GUI.color; GUI.color = Color.yellow;
            GUI.Label(rect, Frame.step == 0 ? "▼ 이동 목표" : "▼ 평타 연습", heading); GUI.color = old;
        }
        private void DrawJournal()
        {
            var r = new Rect((Width - 850) / 2, Mathf.Max(30, (Height - 460) / 2), 850, 460); Paper(r);
            GUI.Label(new Rect(r.x + 24, r.y + 18, 700, 35), "퀘스트 목록", heading);
            for (int i = 0; i < 4; i++)
            {
                string state = i < Frame.quest ? "완료" : i == Frame.quest && Frame.accepted ? "진행 중" : i == Frame.quest ? "시작 가능" : "잠김";
                if (GUI.Button(new Rect(r.x + 22, r.y + 76 + i * 67, 280, 55), TutorialQuestCatalog.Titles[i] + "\n" + state, button)) selected = i;
            }
            GUI.Label(new Rect(r.x + 330, r.y + 80, 485, 40), TutorialQuestCatalog.Titles[selected], heading);
            string description = selected < Frame.quest ? "완료한 퀘스트입니다." : selected > Frame.quest ? "앞선 퀘스트를 완료하면 시작할 수 있습니다." : Objective();
            GUI.Label(new Rect(r.x + 330, r.y + 139, 485, 205), description, body);
            if (GUI.Button(new Rect(r.xMax - 150, r.yMax - 60, 125, 38), "닫기", button)) Close();
        }
        private void AdvanceDialogue()
        {
            if (Frame == null || Frame.node == "NPC_ROOT" || OtherWindow) return;
            if (historyIndex < history.Count - 1) { historyIndex++; reveal = true; return; }
            var node = TutorialQuestCatalog.Get(Frame.node);
            if (!QuestUiLayout.KeyboardAdvanceAllowed(node)) return;
            string text = Expand(node.text);
            float speed = portraits != null ? portraits.charactersPerSecond : 38;
            if (!reveal && (Time.unscaledTime - openedAt) * speed < text.Length) { reveal = true; return; }
            Send(0);
        }
        private void DrawDialogue()
        {
            string id = history.Count > 0 ? history[Mathf.Clamp(historyIndex, 0, history.Count - 1)] : Frame.node;
            var node = TutorialQuestCatalog.Get(id);
            bool player = QuestUiLayout.PlayerSpeaker(node?.speaker, world.Local.name);
            string speaker = player ? world.Local.name : node?.speaker == "시스템" ? "안내" : Expand(node?.speaker ?? Frame.speaker);
            var r = QuestUiLayout.Dialogue(Width, Height); Paper(r);
            float portraitX = player ? r.x + 20 : r.xMax - 256;
            Portrait(new Rect(portraitX, r.y - 36, 236, 276), player);
            var plate = new Rect(portraitX + 4, r.yMax - 58, 228, 40);
            Fill(plate, new Color32(33, 101, 122, 255));
            GUI.Label(plate, speaker, nameStyle);
            float left = player ? r.x + 280 : r.x + 30;
            float textWidth = r.width - 310;
            GUI.Label(new Rect(left, r.y + 18, textWidth - 35, 32), "퀘스트 대화", small);
            if (GUI.Button(new Rect(r.xMax - 44, r.y + 12, 30, 30), "×", button)) Close();
            if (Frame.node == "NPC_ROOT")
            {
                GUI.Label(new Rect(left, r.y + 68, textWidth, 80), QuestUiLayout.DialogueText("NPC_ROOT"), body);
                float width = (textWidth - 20) / 2;
                if (GUI.Button(new Rect(left, r.y + 155, width, 48), Frame.quest < 4 ? "퀘스트 대화" : "튜토리얼 완료 안내", link)) Send(0);
                if (GUI.Button(new Rect(left + width + 20, r.y + 155, width, 48), "장비 제작 · 강화", button)) Send(1);
                return;
            }
            var text = Expand(QuestUiLayout.DialogueText(id));
            int count = QuestUiLayout.VisibleCharacters(text, reveal || historyIndex < history.Count - 1,
                Time.unscaledTime - openedAt, portraits != null ? portraits.charactersPerSecond : 38);
            GUI.Label(new Rect(left, r.y + 65, textWidth, 169), text.Substring(0, count), body);
            if (node == null) return;
            GUI.enabled = historyIndex > 0;
            if (GUI.Button(new Rect(left, r.yMax - 55, 104, 38), "이전", button)) { historyIndex--; reveal = true; }
            GUI.enabled = true;
            if (historyIndex < history.Count - 1)
            {
                if (GUI.Button(new Rect(left + textWidth - 128, r.yMax - 55, 128, 38), "다음", button)) historyIndex++;
            }
            else if (node.choices != null && node.choices.Length > 0)
            {
                float width = Mathf.Min(290, (textWidth - 130 - (node.choices.Length - 1) * 12) / node.choices.Length);
                for (int i = 0; i < node.choices.Length; i++)
                    if (GUI.Button(new Rect(left + textWidth - node.choices.Length * width - (node.choices.Length - 1) * 12 + i * (width + 12), r.yMax - 60, width, 46), Expand(node.choices[i].text), link))
                    { if (count < text.Length) reveal = true; else Send(i); }
            }
            else if (GUI.Button(new Rect(left + textWidth - 158, r.yMax - 55, 158, 38), node.next == "END" ? "확인 [Space]" : "다음 [Space]", link)) AdvanceDialogue();
        }
    }
}
