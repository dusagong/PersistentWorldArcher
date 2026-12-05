using System.Collections.Generic;
using UnityEngine;

namespace PersistentWorld.Networking
{
    // Lifetime registration replaces repeated whole-scene searches. No Update on the marker.
    public static class NetworkVisualRegistry
    {
        private static readonly HashSet<SpriteRenderer> sprites = new();
        private static readonly HashSet<LineRenderer> lines = new();
        public static bool Active { get; private set; }
        public static void Begin(bool server) { sprites.Clear(); lines.Clear(); Active = server; }
        public static SpriteRenderer AddSprite(GameObject obj)
        { var renderer = obj.AddComponent<SpriteRenderer>(); Track(renderer); return renderer; }
        public static LineRenderer AddLine(GameObject obj)
        { var renderer = obj.AddComponent<LineRenderer>(); Track(renderer); return renderer; }
        public static void Track(Component renderer)
        {
            if (!Active || renderer == null) return;
            if (renderer.GetComponent<NetworkVisualIdentity>() == null) renderer.gameObject.AddComponent<NetworkVisualIdentity>();
            if (!renderer.gameObject.activeInHierarchy) return;
            if (renderer is SpriteRenderer sprite) sprites.Add(sprite);
            if (renderer is LineRenderer line) lines.Add(line);
        }
        internal static void Remove(GameObject obj)
        {
            if (obj.TryGetComponent(out SpriteRenderer sprite)) sprites.Remove(sprite);
            if (obj.TryGetComponent(out LineRenderer line)) lines.Remove(line);
        }
        public static SpriteRenderer[] Sprites() { sprites.RemoveWhere(s => s == null); var result = new SpriteRenderer[sprites.Count]; sprites.CopyTo(result); return result; }
        public static LineRenderer[] Lines() { lines.RemoveWhere(l => l == null); var result = new LineRenderer[lines.Count]; lines.CopyTo(result); return result; }
    }
}
