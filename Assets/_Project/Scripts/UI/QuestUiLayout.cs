using PersistentWorld.Networking;
using UnityEngine;

namespace PersistentWorld.UI
{
    public static class QuestUiLayout
    {
        public static string DialogueText(string id) => id == "NPC_ROOT"
            ? "무엇을 도와줄까?\n퀘스트 대화를 선택하면 이야기를 이어갈 수 있어."
            : TutorialQuestCatalog.Get(id)?.text ?? "대화를 준비하고 있습니다. 잠시 후 다시 말을 걸어 주세요.";
        public static int VisibleCharacters(string text, bool reveal, float elapsed, float speed) =>
            string.IsNullOrEmpty(text) ? 0 : reveal ? text.Length : Mathf.Clamp(Mathf.FloorToInt(Mathf.Max(0, elapsed) * Mathf.Max(1, speed)), 1, text.Length);
        public static bool KeyboardAdvanceAllowed(QuestDialogueNode node) => node != null && (node.choices == null || node.choices.Length == 0);
        public static Rect Tracker(Rect guide, bool open) => new Rect(guide.x, guide.yMax + 8, guide.width, open ? 156 : 40);
        public static Rect Dialogue(float width, float height) => new Rect((width - Mathf.Min(1160, width - 48)) / 2, height - 332, Mathf.Min(1160, width - 48), 308);
        public static bool MarkerVisible(Rect marker, Rect tracker, bool modal) => !modal && !marker.Overlaps(tracker);
        public static void TextColor(GUIStyle style, Color color)
        {
            foreach (var state in new[] { style.normal, style.hover, style.active, style.focused,
                style.onNormal, style.onHover, style.onActive, style.onFocused }) state.textColor = color;
        }
        public static string Marker(QuestFrame quest)
        {
            if (quest == null || quest.quest >= TutorialQuestCatalog.Titles.Length) return "";
            if (!quest.accepted) return "!";
            return TutorialQuestState.IsReady(quest.quest, quest.step, quest.kills, quest.materials, quest.accepted, quest.crafted) ? "?" : "...";
        }
        public static bool PlayerSpeaker(string speaker, string nickname) => speaker == "플레이어" || speaker == "나" ||
            speaker == "{플레이어}" || speaker == "{플레이어명}" || speaker == "{닉네임}" || (!string.IsNullOrEmpty(nickname) && speaker == nickname);
    }
}
