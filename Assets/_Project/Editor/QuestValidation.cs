using System;
using System.IO;
using System.Linq;
using PersistentWorld.Networking;
using UnityEngine;
using UnityEditor;
using PersistentWorld.UI;

namespace PersistentWorld.Editor
{
    public static class QuestValidation
    {
        private static int checks;
        private static void Check(bool value, string label)
        { if (!value) throw new InvalidOperationException("Quest: " + label); checks++; }
        [Serializable] private class DialogueFile { public QuestDialogueNode[] nodes; }
        public static void BuildReview()
        {
            Run();
            if (Resources.Load<QuestPortraitSettings>("Quests/PortraitSettings") == null)
            {
                var settings = ScriptableObject.CreateInstance<QuestPortraitSettings>();
                AssetDatabase.CreateAsset(settings, "Assets/_Project/Resources/Quests/PortraitSettings.asset");
                AssetDatabase.SaveAssets();
            }
            NetworkGameBuild.BuildWindows();
        }
        public static void Run()
        {
            checks = 0;
            Check(!string.IsNullOrWhiteSpace(QuestUiLayout.DialogueText("NPC_ROOT")), "first NPC interaction always has greeting text");
            Check(!string.IsNullOrWhiteSpace(QuestUiLayout.DialogueText("missing-node")), "unknown dialogue never produces an empty panel");
            Check(QuestUiLayout.VisibleCharacters("첫 대화", false, 0, 0) == 1, "first dialogue render and invalid speed never hide all text");
            var marker = new Rect(100, 100, 72, 60);
            Check(!QuestUiLayout.MarkerVisible(marker, new Rect(110, 90, 300, 156), false), "tracker hides overlapping world marker");
            Check(QuestUiLayout.MarkerVisible(marker, new Rect(500, 90, 300, 156), false), "uncovered world marker visible");
            Check(!QuestUiLayout.MarkerVisible(marker, new Rect(500, 90, 300, 156), true), "menu hides world marker");
            var label = new GUIStyle(); var ink = (Color)new Color32(49, 43, 38, 255);
            QuestUiLayout.TextColor(label, ink);
            foreach (var state in new[] { label.normal, label.hover, label.active, label.focused, label.onNormal, label.onHover, label.onActive, label.onFocused })
                Check(state.textColor == ink, "dialogue ink retained across GUI states");
            var q = new TutorialQuestState();
            Check(!q.ReachMove() && !q.Finish(99), "unaccepted cannot advance");
            int[] slots = { 1, 2, 0 }; q.Accept(slots); slots[0] = 3;
            Check(q.originalSlots[0] == 1, "baseline is a copy");
            Check(!q.HitBasic() && !q.Dash() && !q.Cast(1), "out of order actions rejected");
            Check(q.ReachMove() && !q.ReachMove(), "movement exactly once");
            Check(q.HitBasic() && !q.HitBasic() && !q.Finish(99), "hit is not dash");
            Check(q.Dash() && q.Finish(0) && q.quest == 1, "first chapter complete");
            Check(!q.Finish(99), "duplicate report rejected");
            q.Accept(new[] { 1, 2, 0 });
            Check(!q.Replace(0, 3) && !q.Cast(3), "must open skills first");
            Check(q.OpenSkills() && !q.Replace(0, 1) && !q.Replace(0, 0) && !q.Replace(2, 3), "same empty and boss slots rejected");
            Check(q.Replace(0, 3) && !q.Cast(2), "exact replacement required");
            q = JsonUtility.FromJson<TutorialQuestState>(JsonUtility.ToJson(q));
            Check(q.step == 2 && q.replacement == 3 && q.replacementSlot == 0, "reconnect keeps replacement");
            Check(q.Cast(3) && !q.Cast(3) && q.Finish(0), "successful new cast completes once");
            q.Accept(null);
            Check(!q.Finish(100), "existing materials do not replace a kill");
            Check(q.Kill() && !q.Finish(4) && q.Ready(5), "kill and current material count required");
            Check(!q.Ready(0) && q.Finish(5) && q.quest == 3, "report rechecks current stock");
            q.Accept(null); Check(!q.Finish(100), "materials alone do not count crafting");
            q.crafted = true; Check(q.Finish(0) && q.quest == 4 && !q.Finish(100), "final completion exactly once");
            q.Accept(null); Check(!q.accepted, "completed quest never restarts");
            q = new TutorialQuestState { quest = 1 }; q.Accept(new[] { 0, 2, 0 }); q.OpenSkills();
            Check(!q.Replace(0, 3), "empty slot fill does not count as replacement");
            q.ChangeClass(new[] { 4, 5, 0 });
            Check(q.step == 0 && !q.Replace(0, 6) && q.OpenSkills() && q.Replace(0, 6), "class change resets replacement baseline");
            var file = JsonUtility.FromJson<DialogueFile>(Resources.Load<TextAsset>("Quests/TutorialDialogue").text);
            Check(file.nodes.Length == 52 && file.nodes.Select(n => n.id).Distinct().Count() == 52, "52 unique authored lines");
            foreach (var node in file.nodes)
            {
                Check(TutorialQuestCatalog.Get(node.id) != null, "catalog " + node.id);
                if (node.choices != null) foreach (var choice in node.choices)
                    Check(TutorialQuestCatalog.Get(choice.next) != null || choice.next == "END", "choice target " + node.id);
                if ((node.choices == null || node.choices.Length == 0) && node.next != "END" && !node.next.Contains("/"))
                    Check(TutorialQuestCatalog.Get(node.next) != null, "next target " + node.id);
            }
            PartyValidation.Run();
            Check(QuestUiLayout.KeyboardAdvanceAllowed(TutorialQuestCatalog.Get("Q01_001")), "space advances plain dialogue");
            Check(!QuestUiLayout.KeyboardAdvanceAllowed(TutorialQuestCatalog.Get("Q01_002")), "space cannot accept or decline a quest");
            Check(!QuestUiLayout.KeyboardAdvanceAllowed(null), "space cannot choose root NPC actions");
            Check(QuestUiLayout.Marker(new QuestFrame()) == "!", "available NPC marker");
            Check(QuestUiLayout.Marker(new QuestFrame { accepted = true }) == "...", "unfinished NPC marker");
            Check(QuestUiLayout.Marker(new QuestFrame { accepted = true, step = 3 }) == "?", "ready NPC marker");
            Check(QuestUiLayout.Marker(new QuestFrame { quest = 2, accepted = true, kills = 1, materials = 4 }) == "...", "material shortage keeps progress marker");
            Check(QuestUiLayout.Marker(new QuestFrame { quest = 2, accepted = true, kills = 1, materials = 5 }) == "?", "material requirement controls marker");
            Check(QuestUiLayout.Marker(new QuestFrame { quest = 4 }) == "", "no marker after final quest");
            Check(QuestUiLayout.PlayerSpeaker("{플레이어명}", "검수") && QuestUiLayout.PlayerSpeaker("검수", "검수") && !QuestUiLayout.PlayerSpeaker("{NPC명}", "검수"), "dialogue speaker identity");
            foreach (var size in new[] { new Vector2(1280, 720), new Vector2(1707, 720), new Vector2(1280, 960) })
            {
                Rect panel = QuestUiLayout.Dialogue(size.x, size.y);
                Check(panel.xMin >= 0 && panel.xMax <= size.x && panel.yMin >= 0 && panel.yMax <= size.y && panel.width > 920 && panel.height > 270, "larger dialogue within viewport " + size);
                var guide = new Rect(size.x - 330, 12, 318, 220);
                var closedGuide = new Rect(guide.x, guide.y, guide.width, 40);
                Rect tracker = QuestUiLayout.Tracker(guide, true), folded = QuestUiLayout.Tracker(closedGuide, false);
                Check(tracker.y > guide.yMax && folded.y > closedGuide.yMax && folded.y < tracker.y && folded.height < tracker.height, "tracker follows guide and folds " + size);
            }
            Directory.CreateDirectory("Library/Validation");
            File.WriteAllText("Library/Validation/quest-validation.json", JsonUtility.ToJson(new Result { checks = checks, passed = true }, true));
            Debug.Log("PWA_QUEST_VALIDATION_OK " + checks);
        }
        [Serializable] private class Result { public int checks; public bool passed; }
    }
}
