using System.Collections.Generic;
using PersistentWorld.World;
using PersistentWorld.Player;
using UnityEngine;

namespace PersistentWorld.Networking
{
    public sealed class AbyssBossPuppet : MonoBehaviour
    {
        private static AbyssBossPuppet instance;
        private readonly List<(double time, AbyssFrame frame)> history = new();
        private AbyssBossAnimator art;
        private SpriteRenderer body;
        private float flashUntil;
        private double soundedStart = -1;
        private int id;
        public static void Sync(GameFrame frame, bool viewing)
        {
            if (!viewing || frame.abyss == null) { Remove(); return; }
            if (instance == null)
            {
                var obj = new GameObject("Abyss Boss Puppet"); instance = obj.AddComponent<AbyssBossPuppet>();
                instance.body = PersistentWorld.Networking.NetworkVisualRegistry.AddSprite(obj); instance.art = obj.AddComponent<AbyssBossAnimator>(); instance.art.Puppet = true;
            }
            instance.id = frame.abyss.visual; instance.history.Add((frame.time, frame.abyss));
            if (instance.history.Count > 12) instance.history.RemoveAt(0);
        }
        public static void Animate(NetworkGameView view)
        {
            if (instance == null || instance.history.Count == 0) return;
            double time = view.RenderTime; AbyssFrame f = instance.history[0].frame;
            foreach (var sample in instance.history) if (sample.time <= time) f = sample.frame;
            instance.transform.position = view.Position(instance.id, instance.transform.position);
            instance.art.Pose(f.sheet, f.first, f.last, f.duration, f.loop, f.flip, (float)(time - f.clipStart), f.visible);
            instance.body.color = Time.unscaledTime < instance.flashUntil ? new Color(1, .55f, .7f) : Color.white;
            bool impact = f.sheet == "at01_01" && f.first == 7 || f.sheet == "at03_01" && f.first == 15 || f.sheet == "at02_01" && f.first == 12 || f.sheet == "Directions" && f.first % 4 == 1;
            if (impact && System.Math.Abs(f.clipStart - instance.soundedStart) > .05) { instance.soundedStart = f.clipStart; GameAudio.Attack(CharacterClass.Warrior); }
            else if (f.sheet == "debuff_03" && f.first == 0 && System.Math.Abs(f.clipStart - instance.soundedStart) > .05) { instance.soundedStart = f.clipStart; GameAudio.Action(true); }
        }
        public static bool Flash(int visual)
        { if (instance == null || visual != instance.id) return false; instance.flashUntil = Time.unscaledTime + .12f; return true; }
        public static void Remove() { if (instance != null) Destroy(instance.gameObject); instance = null; }
    }
}
