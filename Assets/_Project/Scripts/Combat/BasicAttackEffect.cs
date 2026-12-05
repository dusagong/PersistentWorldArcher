using UnityEngine;
using PersistentWorld.Player;

namespace PersistentWorld.Combat
{
    public sealed class BasicAttackEffect : MonoBehaviour
    {
        public const float FrameDuration = .06f;
        public const float ReleaseDelay = FrameDuration * 3;
        private static Sprite[] frames;
        private static Sprite arrow;
        private Transform owner;
        private Health health;
        private SpriteRenderer visual;
        private Vector2 direction;
        private float startedAt;
        public Transform Owner => owner;
        public PersistentWorld.Networking.AnimationFrame NetworkClip => new PersistentWorld.Networking.AnimationFrame { kind = 2, start = startedAt, loop = IsBuff };
        public static Sprite NetworkFrame(float elapsed, bool repeat)
        { if (!LoadArt()) return null; int index = Mathf.FloorToInt(elapsed / FrameDuration); return frames[repeat ? index % 4 : Mathf.Min(index, 3)]; }
        public bool IsBuff { get; private set; }

        public static BasicAttackEffect PlayBuff(Transform caster, Vector2 aim)
        {
            foreach (BasicAttackEffect existing in Object.FindObjectsByType<BasicAttackEffect>(FindObjectsSortMode.None))
            {
                if (existing.Owner != caster) continue;
                if (existing.IsBuff)
                {
                    // Sync an actual shot to the shared bow without extending the buff lifetime.
                    existing.startedAt = Time.time;
                    return existing;
                }
                existing.gameObject.SetActive(false);
                Destroy(existing.gameObject);
            }
            BasicAttackEffect effect = PlayCast(caster, aim);
            if (effect != null)
            {
                effect.IsBuff = true;
                effect.name = "Archer Special - Bow Loop";
            }
            return effect;
        }

        public static bool LoadArt()
        {
            if (frames != null && arrow != null) return true;
            Texture2D bowTexture = Resources.Load<Texture2D>("Effects/BasicAttackBow");
            Texture2D arrowTexture = Resources.Load<Texture2D>("Effects/BasicAttackArrow");
            if (bowTexture == null || arrowTexture == null) return false;
            frames = new Sprite[4];
            for (int i = 0; i < frames.Length; i++)
            {
                frames[i] = Sprite.Create(bowTexture, new Rect((i % 2) * 627, (1 - i / 2) * 627, 627, 627), new Vector2(.5f, .5f), 750f, 0, SpriteMeshType.FullRect);
                frames[i].name = "BasicBow_" + i;
            }
            arrow = Sprite.Create(arrowTexture, new Rect(0, 0, 1254, 1254), new Vector2(.87f, .85f), 1500f, 0, SpriteMeshType.FullRect);
            arrow.name = "BasicArrow";
            return true;
        }

        public static BasicAttackEffect PlayCast(Transform caster, Vector2 aim)
        {
            if (!LoadArt()) return null;
            GameObject obj = new GameObject("Basic Attack Bow");
            BasicAttackEffect effect = obj.AddComponent<BasicAttackEffect>();
            effect.owner = caster;
            effect.health = caster.GetComponent<Health>();
            effect.direction = aim;
            effect.startedAt = Time.time;
            effect.visual = PersistentWorld.Networking.NetworkVisualRegistry.AddSprite(obj);
            effect.visual.sprite = frames[0];
            obj.transform.rotation = Quaternion.Euler(0, 0, Mathf.Atan2(aim.y, aim.x) * Mathf.Rad2Deg - 45f);
            effect.Update();
            return effect;
        }

        public static void AttachArrow(Projectile projectile)
        {
            if (!LoadArt()) return;
            projectile.name = "Basic Attack Arrow";
            projectile.GetComponent<SpriteRenderer>().enabled = false;
            projectile.transform.localScale = Vector3.one;
            GameObject obj = new GameObject("Arrow Visual");
            obj.transform.SetParent(projectile.transform, false);
            obj.transform.localRotation = Quaternion.Euler(0, 0, -45f);
            SpriteRenderer renderer = PersistentWorld.Networking.NetworkVisualRegistry.AddSprite(obj);
            renderer.sprite = arrow;
            if (projectile.UpgradeLevel > 0) renderer.color = WeaponUpgradeVisuals.ColorFor(projectile.UpgradeLevel);
            renderer.sortingOrder = PersistentWorld.World.WorldDepthSort.OrderAt(projectile.transform.position, 100);
        }

        private void Update()
        {
            int frame = Mathf.FloorToInt((Time.time - startedAt) / FrameDuration);
            if (owner == null || health == null || health.IsDead || !owner.gameObject.activeInHierarchy || (!IsBuff && frame >= 4))
            {
                Destroy(gameObject);
                return;
            }
            if (IsBuff)
            {
                ArcherController controller = owner.GetComponent<ArcherController>();
                PlayerSkills skills = owner.GetComponent<PlayerSkills>();
                if (controller == null || !controller.isActiveAndEnabled || skills == null || !skills.isActiveAndEnabled || !skills.SpecialActive || controller.Loadout.Class != CharacterClass.Archer)
                {
                    Destroy(gameObject);
                    return;
                }
                direction = controller.AimDirection;
                transform.rotation = Quaternion.Euler(0, 0, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 45f);
                frame %= 4;
            }
            transform.position = owner.position + Vector3.up * .35f + (Vector3)direction * .3f;
            if (!PersistentWorld.Networking.NetworkVisualRegistry.Active) visual.sprite = frames[frame];
            visual.sortingOrder = PersistentWorld.World.WorldDepthSort.OrderAt(transform.position, 100);
        }
    }
}
