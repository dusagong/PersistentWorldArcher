using System.Collections.Generic;
using UnityEngine;

namespace PersistentWorld.Player
{
    // Original PNGs are preserved. Numbers in their source names are not motion identifiers.
    public static class SteamCharacterArt
    {
        private static readonly Dictionary<string, Sprite[]> Sheets = new();
        public const string Root = "Characters/SteamCharacters/";
        public const float PlayerHeight = 1.08f;
        public static (int columns, int rows) Grid(string name)
        {
            if (name == "GuideIdle") return (4, 7);
            if (name.EndsWith("IdleFront") || name.EndsWith("IdleBack") || name.EndsWith("IdleSide")) return (1, 1);
            if (name.EndsWith("Dodge")) return (4, 3);
            return name.StartsWith("Archer") ? (5, 2) : (3, 3);
        }
        public static Sprite[] Frames(string name)
        {
            string key = name;
            if (Sheets.TryGetValue(key, out var frames)) return frames;
            Texture2D texture = Resources.Load<Texture2D>(Root + name);
            if (!ServerSpriteAlpha.Available(texture)) return null;
            var grid = Grid(name);
            int w = texture.width / grid.columns, h = texture.height / grid.rows;
            if (texture.width % grid.columns != 0 || texture.height % grid.rows != 0)
                throw new System.InvalidOperationException("Unexpected character sheet dimensions: " + name);
            var pixels = ServerSpriteAlpha.Read(texture);
            RectInt first = pixels.Bounds(new RectInt(0, (grid.rows - 1) * h, w, h));
            // Preserve one scale for the complete clip, regardless of changing pose extents.
            float ppu = Mathf.Max(1, first.height) / (name == "GuideIdle" ? 1.2f : PlayerHeight);
            frames = new Sprite[grid.columns * grid.rows];
            for (int i = 0; i < frames.Length; i++)
            {
                int x = i % grid.columns * w, y = (grid.rows - 1 - i / grid.columns) * h;
                var cell = new RectInt(x, y, w, h);
                RectInt opaque = pixels.Bounds(cell);
                if (opaque.height == 0) throw new System.InvalidOperationException("Empty character frame: " + name + "/" + i);
                // Trim transparency while preserving the authored horizontal cell centre and ground contact.
                var rect = new Rect(opaque.x, opaque.y, opaque.width, opaque.height);
                var pivot = new Vector2((x + w * .5f - opaque.x) / opaque.width, 0);
                Sprite sprite = Sprite.Create(texture, rect, pivot, ppu, 0, SpriteMeshType.FullRect);
                sprite.name = key + "_" + i;
                frames[i] = sprite;
            }
            Sheets[key] = frames;
            return frames;
        }
        public static Sprite Frame(CharacterClass character, CharacterMotion motion, int direction, float elapsed)
        {
            bool dodge = motion == CharacterMotion.Dodge;
            // The supplied idle PNGs are single poses, not walking sheets. Use them for
            // standing casts too; the separate skill effects continue their own animation.
            if (!dodge && motion != CharacterMotion.Walk)
            {
                Sprite[] idle = Frames(character + (direction == 0 ? "IdleFront" : direction == 2 ? "IdleBack" : "IdleSide"));
                if (idle != null) return idle[0];
            }
            string suffix = dodge ? "Dodge" : direction == 2 ? "Back" : direction == 1 || direction == 3 ? "Side" : "Front";
            Sprite[] frames = Frames(character + suffix);
            if (frames == null) return null;
            int index = dodge ? Mathf.Clamp(Mathf.FloorToInt(Mathf.Max(0, elapsed) / FourDirectionCharacterArt.Duration(character, motion) * frames.Length), 0, frames.Length - 1)
                : motion == CharacterMotion.Walk ? Mathf.FloorToInt(Mathf.Max(0, elapsed) * 12.5f) % frames.Length : 0;
            return frames[index];
        }
        public static bool Flip(CharacterClass character, CharacterMotion motion, int direction) => direction == 1 &&
            Frames(character + (motion == CharacterMotion.Dodge ? "Dodge" : "Side")) != null;

        public static void DrawPreview(Rect rect, CharacterClass character)
        {
            Sprite sprite = FourDirectionCharacterArt.Frame(character, CharacterMotion.Idle, 0, 0);
            if (sprite == null) return;
            Rect source = sprite.rect;
            float scale = Mathf.Min(rect.width / source.width, rect.height / source.height);
            Rect target = new Rect(rect.center.x - source.width * scale / 2, rect.yMax - source.height * scale,
                source.width * scale, source.height * scale);
            GUI.DrawTextureWithTexCoords(target, sprite.texture, new Rect(source.x / sprite.texture.width,
                source.y / sprite.texture.height, source.width / sprite.texture.width, source.height / sprite.texture.height), true);
        }
    }
}
