using PersistentWorld.Combat;
using UnityEngine;

namespace PersistentWorld.World
{
    [RequireComponent(typeof(Health))]
    public sealed class TrainingDummy : MonoBehaviour
    {
        public const string SpriteName = "Training Dummy Target";
        public const int NetworkTexture = -9;
        private static Sprite targetSprite;
        // A small built-in target also works when the tutorial map is asleep or has no enemy art.
        public static Sprite TargetSprite
        {
            get
            {
                if (targetSprite != null) return targetSprite;
                var texture = new Texture2D(32, 48, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
                var pixels = new Color32[32 * 48];
                for (int y = 2; y < 46; y++) for (int x = 2; x < 30; x++)
                {
                    Color32 color = default;
                    if (y < 25 && x >= 14 && x <= 17) color = new Color32(105, 66, 35, 255);
                    if (y >= 4 && y <= 7 && x >= 8 && x <= 23) color = new Color32(75, 47, 28, 255);
                    int dx = x - 16, dy = y - 31, r = dx * dx + dy * dy;
                    if (r <= 169) color = r > 121 ? new Color32(75, 47, 28, 255) :
                        r > 64 ? new Color32(238, 200, 121, 255) :
                        r > 16 ? new Color32(180, 66, 42, 255) : new Color32(255, 232, 176, 255);
                    pixels[y * 32 + x] = color;
                }
                texture.SetPixels32(pixels); texture.Apply();
                targetSprite = Sprite.Create(texture, new Rect(0, 0, 32, 48), new Vector2(.5f, 0), 32);
                targetSprite.name = SpriteName;
                return targetSprite;
            }
        }
        public static SpriteRenderer AddVisual(GameObject target)
        {
            var renderer = PersistentWorld.Networking.NetworkVisualRegistry.AddSprite(target);
            renderer.sprite = TargetSprite;
            target.transform.localScale = Vector3.one * (1.25f / TargetSprite.bounds.size.y);
            renderer.sortingOrder = 1000 - Mathf.RoundToInt(target.transform.position.y * 100);
            return renderer;
        }
        private Health health;
        private float lastHit;
        private void Awake() { health = GetComponent<Health>(); health.KeepOnDeath(); GetComponent<CombatStatus>().Immovable = true; }
        private void OnEnable() { if (health == null) health = GetComponent<Health>(); health.Changed += Changed; }
        private void OnDisable() { if (health != null) health.Changed -= Changed; }
        private void Changed(int current, int maximum) => lastHit = Time.time;
        private void Update()
        {
            if (Time.time - lastHit < 3) return;
            if (health.IsDead) health.Revive(1, 0);
            else if (health.Current < health.Maximum) health.Heal(health.Maximum);
        }
    }
}
