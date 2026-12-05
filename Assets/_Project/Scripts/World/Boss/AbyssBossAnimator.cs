using System.Collections.Generic;
using UnityEngine;

namespace PersistentWorld.World
{
    // All frames keep a sheet-wide foot anchor. Never normalize individual attack silhouettes.
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class AbyssBossAnimator : MonoBehaviour
    {
        private static readonly Dictionary<string, Sprite[]> Cache = new();
        private SpriteRenderer body;
        private float started;
        private float flashedUntil;
        public string Sheet { get; private set; } = "front08";
        public int First { get; private set; }
        public int Last { get; private set; } = 23;
        public float Duration { get; private set; } = 2f;
        public bool Loop { get; private set; } = true;
        public bool Flip { get; private set; }
        public float Elapsed => Mathf.Max(0, Time.time - started);
        public bool Visibility { get; set; } = true;
        public bool Puppet { get; set; }
        public Sprite CurrentSprite => body != null ? body.sprite : null;
        public bool Ready => Frames("front08") != null && Frames("Directions") != null;
        public void Flash() => flashedUntil = Time.time + .12f;

        private void Awake() { body = GetComponent<SpriteRenderer>(); Draw(); }
        private void Start()
        {
            if (!Puppet)
                ActorShadow.Attach(transform, 1.35f, 0).GetComponent<SpriteRenderer>().sortingOrder = -90;
        }
        public void Play(string sheet, int first, int last, float duration, bool loop = false, bool flip = false)
        {
            Sheet = sheet; First = first; Last = last; Duration = Mathf.Max(.02f, duration);
            Loop = loop; Flip = flip; started = Time.time; Visibility = true; Draw();
        }
        public void Pose(string sheet, int first, int last, float duration, bool loop, bool flip, float elapsed, bool visible)
        {
            Sheet = sheet; First = first; Last = last; Duration = Mathf.Max(.02f, duration);
            Loop = loop; Flip = flip; started = Time.time - Mathf.Max(0, elapsed); Visibility = visible; Draw();
        }
        public void Idle() { if (Sheet != "front08" || !Loop) Play("front08", 0, 23, 2f, true); }
        public void Walk(Vector2 direction)
        {
            string sheet = Mathf.Abs(direction.y) > Mathf.Abs(direction.x) ? (direction.y > 0 ? "back05" : "front08") : "side03";
            bool flip = direction.x < 0 && sheet == "side03";
            if (Sheet != sheet || Flip != flip || !Loop) Play(sheet, 0, sheet == "back05" ? 17 : sheet == "side03" ? 11 : 23,
                sheet == "front08" ? 1.4f : .8f, true, flip);
        }
        // The newly painted vertical rows contain anticipation, acceleration, impact and recovery.
        public void Directional(bool pierce, Vector2 direction, int phase, float duration)
        {
            if (Mathf.Abs(direction.y) > Mathf.Abs(direction.x))
            {
                int row = (pierce ? 2 : 0) + (direction.y > 0 ? 1 : 0);
                Play("Directions", row * 4 + (phase == 0 ? 0 : phase == 1 ? 1 : 3),
                    row * 4 + (phase == 0 ? 0 : phase == 1 ? 2 : 3), duration);
            }
            else if (pierce)
                Play("at03_01", phase == 0 ? 0 : phase == 1 ? 15 : 30,
                    phase == 0 ? 14 : phase == 1 ? 29 : 35, duration, false, direction.x < 0);
            else
                Play("at01_01", phase == 0 ? 0 : phase == 1 ? 7 : 18,
                    phase == 0 ? 6 : phase == 1 ? 17 : 35, duration, false, direction.x < 0);
        }
        private void LateUpdate() => Draw();
        private void Draw()
        {
            if (body == null) body = GetComponent<SpriteRenderer>();
            // World Awake disables this scene template before its later Animator Awake.
            // Never let Draw re-enable it on a client; only the network puppet is visible.
            if (!Puppet && PersistentWorld.Networking.NetworkGameWorld.Instance != null &&
                !PersistentWorld.Networking.NetworkGameWorld.IsServerWorld &&
                !PersistentWorld.Networking.NetworkVisualRegistry.Active)
            { body.enabled = false; return; }
            Sprite[] frames = Frames(Sheet);
            if (frames == null || frames.Length == 0) { body.enabled = false; return; }
            float t = Loop ? Mathf.Repeat(Elapsed / Duration, 1) : Mathf.Clamp01(Elapsed / Duration);
            int count = Mathf.Abs(Last - First) + 1;
            int index = First + (Last >= First ? 1 : -1) * Mathf.Min(count - 1, Mathf.FloorToInt(t * count));
            body.sprite = frames[PersistentWorld.Networking.NetworkVisualRegistry.Active ? 0 : Mathf.Clamp(index, 0, frames.Length - 1)];
            body.flipX = Flip; body.enabled = Visibility;
            if (!Puppet) body.color = Time.time < flashedUntil ? new Color(1, .55f, .7f) : Color.white;
            body.sortingOrder = 10000 - Mathf.RoundToInt(transform.position.y * 100);
        }
        public static Sprite[] Frames(string sheet)
        {
            if (Cache.TryGetValue(sheet, out Sprite[] cached)) return cached;
            Texture2D texture = Resources.Load<Texture2D>("Boss/Abyss/" + sheet);
            if (!PersistentWorld.Player.ServerSpriteAlpha.Available(texture)) return null;
            int columns = sheet == "side03" || sheet == "Directions" ? 4 : 6;
            int rows = sheet == "back05" || sheet == "side03" ? 3 : sheet == "front08" || sheet == "Directions" ? 4 : 6;
            int w = texture.width / columns, h = texture.height / rows;
            float ppu = h / 2.85f;
            Vector2 pivot;
            if (sheet == "Directions") { pivot = new Vector2(.5f, .115f); ppu = h * .70f / 2.85f; }
            else
            {
                RectInt first = SpriteSheetSlicer.FirstFrameBounds(texture, columns, rows);
                pivot = new Vector2(first.center.x / w, Mathf.Max(0, first.y + 3) / (float)h);
            }
            Sprite[] result = new Sprite[columns * rows];
            for (int i = 0; i < result.Length; i++)
            {
                Vector2 framePivot = pivot;
                // Generated rows have separately authored foot lines, fixed across all four poses in each row.
                if (sheet == "Directions") framePivot.y = new[] { .105f, .115f, .14f, .15f }[i / columns];
                result[i] = Sprite.Create(texture, new Rect(i % columns * w, (rows - 1 - i / columns) * h, w, h), framePivot, ppu, 0, SpriteMeshType.FullRect);
                result[i].name = "Abyss_" + sheet + "_" + i;
            }
            Cache[sheet] = result; return result;
        }
    }
}
