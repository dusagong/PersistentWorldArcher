using System;
using System.Collections.Generic;
using UnityEngine;

namespace PersistentWorld.Networking
{
    [Serializable] public sealed class TutorialQuestState
    {
        public int quest, step, kills, replacement, replacementSlot = -1;
        public bool accepted, crafted;
        public int[] originalSlots;
        public void Accept(int[] slots)
        {
            if (accepted || quest >= 4) return;
            accepted = true; step = 0; kills = 0; crafted = false; replacement = 0; replacementSlot = -1;
            originalSlots = slots == null ? null : (int[])slots.Clone();
        }
        public bool ReachMove() => Advance(0, 0);
        public bool HitBasic() => Advance(0, 1);
        public bool Dash() => Advance(0, 2);
        public bool OpenSkills() => Advance(1, 0);
        public bool Replace(int slot, int skill)
        {
            if (!accepted || quest != 1 || step != 1 || originalSlots == null || slot < 0 || slot > 1 ||
                slot >= originalSlots.Length || skill == 0 || skill == originalSlots[slot]) return false;
            if (originalSlots[slot] == 0) { originalSlots[slot] = skill; return false; }
            replacement = skill; replacementSlot = slot; step = 2; return true;
        }
        public bool Cast(int skill) => accepted && quest == 1 && step == 2 && skill == replacement && Advance(1, 2);
        public bool Kill() { if (!accepted || quest != 2) return false; kills++; return true; }
        public void ChangeClass(int[] slots)
        {
            if (!accepted || quest != 1 || step >= 3) return;
            step = 0; replacement = 0; replacementSlot = -1;
            originalSlots = slots == null ? null : (int[])slots.Clone();
        }
        public bool Ready(int materialCount) => IsReady(quest, step, kills, materialCount, accepted, crafted);
        public static bool IsReady(int quest, int step, int kills, int materials, bool accepted, bool crafted) =>
            accepted && (quest < 2 ? step >= 3 : quest == 2 ? kills > 0 && materials >= 5 : quest == 3 && crafted);
        public bool Finish(int materialCount)
        {
            if (!Ready(materialCount)) return false;
            quest++; accepted = false; step = 0; kills = 0; crafted = false; originalSlots = null; return true;
        }
        private bool Advance(int chapter, int expected)
        { if (!accepted || quest != chapter || step != expected) return false; step++; return true; }
    }

    [Serializable] public sealed class QuestChoice { public string text, next; }
    [Serializable] public sealed class QuestDialogueNode
    { public string id, quest, situation, speaker, text, next; public QuestChoice[] choices; }
    [Serializable] internal sealed class QuestDialogueFile { public QuestDialogueNode[] nodes; }
    public static class TutorialQuestCatalog
    {
        public static readonly string[] Titles = { "다시, 첫걸음", "손에 맞는 기술", "쓸 만한 재료", "내 손으로 만든 장비" };
        private static Dictionary<string, QuestDialogueNode> nodes;
        public static QuestDialogueNode Get(string id)
        {
            if (nodes == null)
            {
                nodes = new Dictionary<string, QuestDialogueNode>();
                TextAsset data = Resources.Load<TextAsset>("Quests/TutorialDialogue");
                var file = data == null ? null : JsonUtility.FromJson<QuestDialogueFile>(data.text);
                if (file?.nodes != null) foreach (var node in file.nodes) nodes[node.id] = node;
            }
            return id != null && nodes.TryGetValue(id, out var result) ? result : null;
        }
    }
    [Serializable] public sealed class QuestFrame
    {
        public int quest, step, kills, materials, sequence, replacementSlot;
        public bool accepted, crafted, craftOpen;
        public string node, speaker, materialName, equipmentName, replacementName, notice;
        public Vector2 moveTarget, dummyTarget;
    }
}
