using System.Collections.Generic;
using UnityEngine;

namespace PersistentWorld.Player
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(SpriteRenderer), typeof(Rigidbody2D), typeof(ArcherController))]
    public sealed class ArcherSpriteAnimator : MonoBehaviour
    {
        [SerializeField] private float framesPerSecond = 12.5f;
        private static readonly Dictionary<CharacterClass, Sprite[]> Runs = new Dictionary<CharacterClass, Sprite[]>();
        private static readonly Dictionary<CharacterClass, Sprite[]> Dashes = new Dictionary<CharacterClass, Sprite[]>();
        private SpriteRenderer visual;
        private Rigidbody2D body;
        private ArcherController controller;
        private Sprite[] runFrames, dashFrames;
        private CharacterClass loadedClass = (CharacterClass)(-1);
        private float frameTimer, dashStartedAt;
        private int frameIndex;
        private bool playingDash;
        private int facing;
        private const float DashDuration = .6f;

        private void Awake()
        {
            visual = GetComponent<SpriteRenderer>(); body = GetComponent<Rigidbody2D>();
            controller = GetComponent<ArcherController>();
            RefreshClass();
        }

        public bool RefreshClass()
        {
            if (controller == null) controller = GetComponent<ArcherController>();
            if (visual == null) visual = GetComponent<SpriteRenderer>();
            // Unity may awaken the animator before the controller creates its runtime loadout.
            if (controller == null || controller.Loadout == null) return false;
            CharacterClass type = controller.Loadout.Class;
            runFrames = RunFrames(type); dashFrames = DashFrames(type);
            if (runFrames == null || dashFrames == null) return false;
            loadedClass = type; playingDash = false; frameIndex = 0; frameTimer = 0;
            visual.color = Color.white;
            Sprite directional = PersistentWorld.Networking.NetworkGameWorld.Instance == null
                ? FourDirectionCharacterArt.Frame(type, CharacterMotion.Idle, facing, 0) : null;
            visual.sprite = directional != null ? directional : runFrames[0];
            if (directional != null) visual.flipX = false;
            return true;
        }

        private void OnEnable()
        {
            controller = GetComponent<ArcherController>();
            controller.BackstepStarted += PlayDash;
        }
        private void OnDisable() { controller.BackstepStarted -= PlayDash; playingDash = false; }
        private void PlayDash()
        {
            if (PersistentWorld.Networking.NetworkVisualRegistry.Active || dashFrames == null) return;
            dashStartedAt = Time.time; playingDash = true;
            visual.flipX = controller.AimDirection.x < 0;
            visual.sprite = dashFrames[0];
        }
        private void Update()
        {
            if (controller.Loadout == null) return;
            if (loadedClass != controller.Loadout.Class && !RefreshClass()) return;
            if (PersistentWorld.Networking.NetworkVisualRegistry.Active) return;
            if (DrawDirectional()) return;
            if (playingDash)
            {
                float progress = (Time.time - dashStartedAt) / DashDuration;
                if (progress < 1)
                {
                    visual.sprite = dashFrames[Mathf.Min((int)(progress * dashFrames.Length), dashFrames.Length - 1)];
                    return;
                }
                playingDash = false;
            }
            if (Mathf.Abs(controller.AimDirection.x) > .01f) visual.flipX = controller.AimDirection.x < 0;
            if (body.linearVelocity.sqrMagnitude < .01f)
            { frameTimer = 0; frameIndex = 0; visual.sprite = runFrames[0]; return; }
            frameTimer += Time.deltaTime;
            float interval = 1 / Mathf.Max(1, framesPerSecond);
            if (frameTimer >= interval)
            { frameIndex = (frameIndex + Mathf.FloorToInt(frameTimer / interval)) % runFrames.Length; frameTimer %= interval; }
            visual.sprite = runFrames[frameIndex];
        }

        private bool DrawDirectional()
        {
            // Online bodies are presented by NetworkGameView. Keep server texture IDs compatible.
            if (PersistentWorld.Networking.NetworkGameWorld.Instance != null) return false;
            if (controller.Health != null && controller.Health.IsDead) return true;
            PlayerSkills skills = controller.Skills;
            Vector2 movement = body.linearVelocity;
            bool moving = movement.sqrMagnitude > .01f;
            CharacterMotion motion = moving ? CharacterMotion.Walk : CharacterMotion.Idle;
            float elapsed = Time.time;
            bool holding = false;
            if (moving) facing = FourDirectionCharacterArt.Face(movement.normalized, facing);
            if (skills != null && skills.IsHolding)
            {
                motion = moving && skills.HoldingSkill == SkillId.ArrowRain ? CharacterMotion.Walk
                    : FourDirectionCharacterArt.ForSkill(skills.HoldingSkill);
                holding = motion != CharacterMotion.Walk;
                facing = FourDirectionCharacterArt.Face(controller.AimDirection, facing);
            }
            else if (skills != null && skills.VisualMotion != CharacterMotion.Idle &&
                !(moving && skills.VisualMotion == CharacterMotion.BasicAttack) &&
                Time.time - skills.VisualMotionAt < FourDirectionCharacterArt.Duration(loadedClass, skills.VisualMotion))
            {
                motion = skills.VisualMotion; elapsed = Time.time - skills.VisualMotionAt;
                facing = FourDirectionCharacterArt.Face(skills.VisualAim, facing);
            }
            else if (skills != null && skills.SpecialActive && loadedClass == CharacterClass.Warrior && !moving)
            { motion = CharacterMotion.Special; holding = true; facing = FourDirectionCharacterArt.Face(controller.AimDirection, facing); }
            if (controller.IsDashing)
            {
                motion = CharacterMotion.Dodge; elapsed = Time.time - dashStartedAt; holding = false;
                facing = FourDirectionCharacterArt.Face(moving ? movement.normalized : controller.AimDirection, facing);
            }
            Sprite frame = FourDirectionCharacterArt.Frame(loadedClass, motion, facing, elapsed, holding);
            if (frame == null) return false;
            visual.sprite = frame; visual.flipX = SteamCharacterArt.Flip(loadedClass, motion, facing);
            return true;
        }

        public static Sprite[] RunFrames(CharacterClass type)
        {
            if (Runs.TryGetValue(type, out Sprite[] frames)) return frames;
            int columns = type == CharacterClass.Warrior ? 11 : 4;
            int rows = type == CharacterClass.Warrior ? 1 : type == CharacterClass.Healer ? 3 : 2;
            Texture2D texture = Resources.Load<Texture2D>("Characters/" + type + "Run");
            if (!ServerSpriteAlpha.Available(texture)) return null;
            int width = texture.width / columns, height = texture.height / rows;
            var pixels = ServerSpriteAlpha.Read(texture);
            frames = new Sprite[columns * rows];
            float ppu = PixelsPerUnit(texture, columns);
            for (int i = 0; i < frames.Length; i++)
            {
                int x = i % columns * width, y = (rows - 1 - i / columns) * height;
                RectInt opaque = pixels.Bounds(new RectInt(x, y, width, height));
                int minX = opaque.xMin, minY = opaque.yMin, maxX = opaque.xMax - 1, maxY = opaque.yMax - 1;
                Rect rect;
                if (maxX < minX) rect = new Rect(x, y, width, height);
                else
                {
                    minX = Mathf.Max(x, minX - 8); minY = Mathf.Max(y, minY - 8);
                    maxX = Mathf.Min(x + width - 1, maxX + 8); maxY = Mathf.Min(y + height - 1, maxY + 8);
                    rect = new Rect(minX, minY, maxX - minX + 1, maxY - minY + 1);
                }
                frames[i] = Sprite.Create(texture, rect, new Vector2(.5f, .03f), ppu, 0, SpriteMeshType.FullRect);
                frames[i].name = type + "Run_" + i.ToString("00");
            }
            Runs[type] = frames;
            return frames;
        }

        public static Sprite[] DashFrames(CharacterClass type)
        {
            if (Dashes.TryGetValue(type, out Sprite[] frames)) return frames;
            int columns = type == CharacterClass.Healer ? 6 : 4;
            int rows = type == CharacterClass.Healer ? 4 : 3;
            Texture2D texture = Resources.Load<Texture2D>("Characters/" + type + "Dash");
            if (texture == null) return null;
            int width = texture.width / columns, height = texture.height / rows;
            float ppu = PixelsPerUnit(texture, columns);
            frames = new Sprite[columns * rows];
            for (int i = 0; i < frames.Length; i++)
            {
                frames[i] = Sprite.Create(texture, new Rect(i % columns * width, (rows - 1 - i / columns) * height, width, height), new Vector2(.5f, .06f), ppu, 0, SpriteMeshType.FullRect);
                frames[i].name = type + "Dash_" + i.ToString("00");
            }
            Dashes[type] = frames;
            return frames;
        }

        private static float PixelsPerUnit(Texture2D texture, int columns)
        {
            Texture2D archer = Resources.Load<Texture2D>("Characters/ArcherRun");
            // Preserve the original archer's world size, including its existing import downscale.
            return 300f * texture.width / (columns * 640f) * 2560f / archer.width;
        }
    }
}
