using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using PersistentWorld.Networking;
using UnityEngine;

namespace PersistentWorld.Player
{
    // Only the dedicated server uses baked bounds. Clients retain the original pixels and art.
    // Exact bounds preserve both the >8 trim and >=96 foot-anchor calculations without runtime scans.
    public static class ServerSpriteAlpha
    {
        public sealed class Reader
        {
            private readonly Color32[] pixels;
            private readonly int width;
            private readonly Dictionary<(RectInt, bool), RectInt> bounds = new();
            public Reader(Color32[] pixels, int width) { this.pixels = pixels; this.width = width; }
            public Reader() { }
            public void Add(RectInt cell, bool foot, RectInt result) => bounds.Add((cell, foot), result);
            public RectInt Bounds(RectInt cell, bool foot = false)
            {
                if (bounds.TryGetValue((cell, foot), out RectInt cached)) return cached;
                if (pixels == null) throw new InvalidDataException("Missing baked sprite bounds: " + cell);
                int minX = cell.xMax, minY = cell.yMax, maxX = -1, maxY = -1;
                for (int y = cell.yMin; y < cell.yMax; y++)
                    for (int x = cell.xMin; x < cell.xMax; x++)
                        if (pixels[y * width + x].a >= (foot ? 96 : 9))
                        { minX = Mathf.Min(minX, x); minY = Mathf.Min(minY, y); maxX = Mathf.Max(maxX, x); maxY = Mathf.Max(maxY, y); }
                return maxX < minX ? new RectInt() : new RectInt(minX, minY, maxX - minX + 1, maxY - minY + 1);
            }
        }
        private static readonly Dictionary<Texture2D, Reader> packed = new();
        public static bool Available(Texture2D texture) => texture != null && (texture.isReadable || packed.ContainsKey(texture));
        public static Reader Read(Texture2D texture) => packed.TryGetValue(texture, out Reader data) ? data : new Reader(texture.GetPixels32(), texture.width);

        private static RectInt ReadRect(BinaryReader r) => new RectInt(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32());

        public static void Prepare(NetworkGameAssets assets)
        {
            if (assets == null) return;
            TextAsset file = Resources.Load<TextAsset>("ServerSpriteAlpha");
            if (file == null) throw new InvalidOperationException("Build server sprite alpha before releasing texture pixels.");
            var masks = new Dictionary<int, (int width, int height, Reader data)>();
            using (var input = new MemoryStream(file.bytes))
            using (var gzip = new GZipStream(input, CompressionMode.Decompress))
            using (var reader = new BinaryReader(gzip))
            {
                if (reader.ReadInt32() != 2) throw new InvalidDataException("Unsupported sprite alpha version.");
                int count = reader.ReadInt32();
                for (int i = 0; i < count; i++)
                {
                    int id = reader.ReadInt32(), w = reader.ReadInt32(), h = reader.ReadInt32();
                    int entries = reader.ReadInt32();
                    var data = new Reader();
                    for (int entry = 0; entry < entries; entry++)
                    {
                        RectInt cell = ReadRect(reader); bool foot = reader.ReadBoolean();
                        data.Add(cell, foot, ReadRect(reader));
                    }
                    masks.Add(id, (w, h, data));
                }
            }
            // Validate every entry before freeing any texture, so stale metadata fails safely.
            for (int i = 0; i < assets.textures.Length; i++)
                if (masks.TryGetValue(assets.ids[i], out var mask))
                {
                    Texture2D texture = assets.textures[i];
                    if (texture.width != mask.width || texture.height != mask.height)
                        throw new InvalidDataException("Sprite alpha dimensions differ: " + texture.name);
                    packed[texture] = mask.data;
                }
            long released = 0;
            for (int i = 0; i < assets.textures.Length; i++)
            {
                Texture2D texture = assets.textures[i];
                if (texture == null || !texture.isReadable) continue;
                // DeathBurst samples original monster/boss colors; those remain readable.
                // Only explicitly baked character textures are released in this first pass.
                if (!packed.ContainsKey(texture)) continue;
                released += (long)texture.width * texture.height * 4;
                texture.Apply(false, true);
            }
            Resources.UnloadAsset(file);
            Debug.Log("PWA_SERVER_ALPHA_READY textures=" + packed.Count + " pixelBytesReleased=" + released);
        }
    }
}
