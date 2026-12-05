using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PersistentWorld.World
{
    // A bounded pool of painted sprites; network capture already understands these renderers.
    public sealed class AbyssBossEffects : MonoBehaviour
    {
        private sealed class Effect
        {
            public SpriteRenderer renderer;
            public Sprite[] frames;
            public int first, count;
            public float start, life;
            public Color tint;
            public bool loop, warning;
        }
        private readonly List<Effect> pool = new();
        private Transform root;
        private static Sprite[] effects, masks;
        private readonly List<AbyssOrb> orbs = new();
        private static readonly Color Violet = new(.67f, .39f, 1f, .35f);
        private void Ensure()
        {
            if (root != null) return;
            var obj = new GameObject("Abyss Effects"); SceneManager.MoveGameObjectToScene(obj, gameObject.scene); root = obj.transform;
            effects ??= Slice("Effects", 4, 4); masks ??= Slice("Masks", 6, 1);
        }
        private static Sprite[] Slice(string file, int cols, int rows)
        {
            var texture = Resources.Load<Texture2D>("Boss/Abyss/" + file); if (texture == null) return null;
            float w = texture.width / cols, h = texture.height / rows;
            var result = new Sprite[cols * rows];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = Sprite.Create(texture, new Rect(i % cols * w, (rows - 1 - i / cols) * h, w, h), new Vector2(.5f, .5f), w, 0, SpriteMeshType.FullRect);
                result[i].name = "Abyss_" + file + i;
            }
            return result;
        }
        private SpriteRenderer Emit(Sprite[] frames, int first, int count, Vector2 position, Vector2 size, float life, Color tint, int order, bool loop = false, bool warning = false)
        {
            Ensure(); if (frames == null || first >= frames.Length) return null;
            Effect e = pool.Find(p => p.renderer != null && !p.renderer.enabled);
            if (e == null)
            {
                if (pool.Count >= 72) return null;
                var obj = new GameObject("Abyss painted effect"); obj.transform.SetParent(root, false);
                e = new Effect { renderer = PersistentWorld.Networking.NetworkVisualRegistry.AddSprite(obj) }; pool.Add(e);
            }
            e.frames = frames; e.first = first; e.count = count; e.start = Time.time; e.life = Mathf.Max(.02f, life); e.tint = tint; e.loop = loop; e.warning = warning;
            e.renderer.transform.SetPositionAndRotation(position, Quaternion.identity); e.renderer.transform.localScale = new Vector3(size.x, size.y, 1);
            e.renderer.color = tint; e.renderer.sprite = frames[first]; e.renderer.sortingOrder = order; e.renderer.enabled = true;
            return e.renderer;
        }
        public SpriteRenderer Cone(Vector2 p, Vector2 aim, float radius, float angle, float life)
        { Ensure(); var r = Emit(masks, 0, 1, p, Vector2.one * radius * 2, life, Violet, 60, false, true); Aim(r, aim); return r; }
        public SpriteRenderer Ring(Vector2 p, float inner, float outer, float life)
        { Ensure(); return Emit(masks, 1, 1, p, Vector2.one * outer * 2, life, Violet, 60, false, true); }
        public SpriteRenderer Lane(Vector2 p, Vector2 aim, float length, float width, float life)
        {
            Ensure(); var r = Emit(masks, 2, 1, p, new Vector2(length * 2, width), life, Violet, 60, false, true); Aim(r, aim); return r;
        }
        public void Aim(SpriteRenderer r, Vector2 aim) { if (r != null) r.transform.rotation = Quaternion.Euler(0, 0, Mathf.Atan2(aim.y, aim.x) * Mathf.Rad2Deg); }
        public void Release(SpriteRenderer r) { if (r != null) r.enabled = false; }
        public void Eruption(Vector2 p, float size, float life)
        { Ensure(); Emit(effects, 0, 4, p + Vector2.up * size * .35f, Vector2.one * size, life, new Color(1, 1, 1, .85f), 10200 - Mathf.RoundToInt(p.y * 100)); }
        public void Thrust(Vector2 p, Vector2 aim, float length, float life)
        {
            Ensure(); var r = Emit(effects, 4, 4, p + aim * length * .5f, new Vector2(length, 2.1f), life, Color.white, 10500);
            Aim(r, aim);
        }
        public void Slash(Vector2 p, Vector2 aim, float radius, float life)
        {
            Ensure();
            // Curved painted tentacles sweep the fan; the body sheet supplies the ivory slash itself.
            for (int i = 0; i < 5; i++)
            {
                Vector2 d = Quaternion.Euler(0, 0, -55 + i * 27.5f) * aim;
                var r = Emit(effects, 4, 4, p + d * radius * .63f, new Vector2(radius * 1.1f, 1), life + i * .015f, new Color(.88f, .8f, 1, .8f), 10400);
                Aim(r, d);
            }
        }
        public void Burst(Vector2 p, float size, float life) { Ensure(); Emit(effects, 12, 4, p, Vector2.one * size, life, Color.white, 11200); }
        public void Charge(Vector2 p, float life) { Ensure(); Emit(effects, 8, 4, p, Vector2.one * 1.4f, life, new Color(1, 1, 1, .75f), 11000, true); }
        public SpriteRenderer Orb(Vector2 p) { Ensure(); return Emit(effects, 8, 4, p, Vector2.one * 1.5f, 10, Color.white, 11000, true); }
        public void Ghost(Vector2 p, float life, float alpha)
        {
            Ensure(); Sprite[] frames = AbyssBossAnimator.Frames("front08"); if (frames == null) return;
            // Body frames use metre-based PPU, unlike the normalized effect sheets.
            Emit(frames, 0, 24, p, Vector2.one, life, new Color(.62f, .45f, 1, alpha), 9900 - Mathf.RoundToInt(p.y * 100), true);
        }
        public void Protection(Vector2 p, float radius, float life)
        {
            Ensure(); Emit(masks, 3, 1, p, Vector2.one * radius * 2, life, new Color(.35f, .9f, 1f, .48f), 65, false, true);
            for (int i = 0; i < 6; i++)
            {
                float a = i * Mathf.PI / 3;
                Vector2 at = p + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (radius + .25f);
                Emit(effects, 1, 2, at + Vector2.up * .35f, Vector2.one * 1.3f, life, new Color(.55f, .9f, 1, .65f), 10300 - Mathf.RoundToInt(at.y * 100), true);
            }
        }
        public void DangerFloor(Rect arena, Vector2 safe, float radius, float life)
        {
            Ensure(); Emit(masks, safe.x < arena.center.x ? 4 : 5, 1, arena.center, arena.size, life, new Color(.29f, .06f, .5f, .42f), 55, false, true);
        }
        public void FloorImpact(Rect arena, Vector2 safe, float radius)
        {
            for (int row = 0; row < 3; row++) for (int col = 0; col < 5; col++)
            {
                Vector2 p = arena.min + new Vector2((col + .5f) * arena.width / 5, (row + .5f) * arena.height / 3);
                if (Vector2.Distance(p, safe) > radius + .8f) Burst(p, 3.6f, .65f);
            }
        }
        public void Track(AbyssOrb orb) => orbs.Add(orb);
        private void Update()
        {
            foreach (Effect e in pool)
            {
                if (e.renderer == null || !e.renderer.enabled) continue;
                float t = (Time.time - e.start) / e.life;
                if (t >= 1) { e.renderer.enabled = false; continue; }
                float frame = e.loop ? Mathf.Repeat((Time.time - e.start) * 10, e.count) : Mathf.Min(e.count - 1, Mathf.Floor(t * e.count));
                e.renderer.sprite = e.frames[e.first + (int)frame];
                Color c = e.tint; c.a *= e.warning ? Mathf.Lerp(.45f, 1, t) : Mathf.Clamp01((1 - t) * 5);
                e.renderer.color = c;
            }
            orbs.RemoveAll(o => o == null);
        }
        public void Clear()
        {
            foreach (var o in orbs.ToArray()) if (o != null) o.Cancel(); orbs.Clear();
            foreach (var e in pool) if (e.renderer != null) e.renderer.enabled = false;
        }
        private void OnDestroy() { Clear(); if (root != null) Destroy(root.gameObject); }
    }
}
