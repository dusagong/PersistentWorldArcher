using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEngine;

namespace PersistentWorld.Networking
{
    // Protocol 13: binary shared state, immutable visual deltas, periodic/full-on-entry recovery.
    public sealed class WorldFrameEncoder
    {
        private const ushort All = 1023;
        private readonly GameArea area;
        private Dictionary<int, SpriteFrame> sprites = new();
        private Dictionary<int, LineFrame> lines = new();
        private int sequence;
        private double nextFull;
        public long CompressionStarted { get; private set; }
        public WorldFrameEncoder(GameArea area) { this.area = area; }
        private static ushort Changes(SpriteFrame a, SpriteFrame b)
        {
            if (a == null) return All;
            ushort mask = 0;
            if (a.texture != b.texture || a.layer != b.layer || a.drawMode != b.drawMode || a.swordSwing != b.swordSwing || a.follow != b.follow || !a.followOffset.Equals(b.followOffset)) mask |= 1;
            if (!a.rect.Equals(b.rect) || !a.pivot.Equals(b.pivot) || a.ppu != b.ppu) mask |= 2;
            if (!a.position.Equals(b.position)) mask |= 4;
            if (!a.scale.Equals(b.scale)) mask |= 8;
            if (a.angle != b.angle) mask |= 16;
            if (!a.color.Equals(b.color)) mask |= 32;
            if (a.order != b.order) mask |= 64;
            if (a.flipX != b.flipX || a.flipY != b.flipY) mask |= 128;
            if (!a.size.Equals(b.size) || !a.aim.Equals(b.aim)) mask |= 256;
            if (!FrameBinarySchema.Same(a.animation, b.animation)) mask |= 512;
            return mask;
        }
        private static bool Same(LineFrame a, LineFrame b) => a != null && a.layer == b.layer && a.order == b.order && a.width == b.width && a.color.Equals(b.color) && a.loop == b.loop && a.points.SequenceEqual(b.points);
        private static void WriteChange(BinaryWriter w, SpriteFrame v, ushort mask)
        {
            w.Write(v.id); w.Write(mask);
            if (mask == All) { FrameBinarySchema.Write(w, v); return; }
            if ((mask & 1) != 0) { w.Write(v.texture); w.Write(v.layer); w.Write(v.drawMode); w.Write(v.swordSwing); w.Write(v.follow); FrameBinarySchema.Write(w, v.followOffset); }
            if ((mask & 2) != 0) { FrameBinarySchema.Write(w, v.rect); FrameBinarySchema.Write(w, v.pivot); w.Write(v.ppu); }
            if ((mask & 4) != 0) FrameBinarySchema.Write(w, v.position);
            if ((mask & 8) != 0) FrameBinarySchema.Write(w, v.scale);
            if ((mask & 16) != 0) w.Write(v.angle);
            if ((mask & 32) != 0) FrameBinarySchema.Write(w, v.color);
            if ((mask & 64) != 0) w.Write(v.order);
            if ((mask & 128) != 0) { w.Write(v.flipX); w.Write(v.flipY); }
            if ((mask & 256) != 0) { FrameBinarySchema.Write(w, v.size); FrameBinarySchema.Write(w, v.aim); }
            if ((mask & 512) != 0) FrameBinarySchema.Write(w, v.animation);
        }
        public byte[] Encode(GameFrame frame, bool full = false)
        {
            full |= sequence == 0 || frame.time >= nextFull;
            if (full) nextFull = frame.time + 2;
            int previous = sequence++;
            var nextSprites = frame.sprites.ToDictionary(v => v.id);
            var nextLines = frame.lines.ToDictionary(v => v.id);
            using var raw = new MemoryStream(8192);
            using (var w = new BinaryWriter(raw, System.Text.Encoding.UTF8, true))
            {
                w.Write(0x50574133); w.Write((byte)area); w.Write(sequence); w.Write(full ? 0 : previous);
                FrameBinarySchema.Write(w, frame.SharedOnly());
                int[] removed = full ? Array.Empty<int>() : sprites.Keys.Where(id => !nextSprites.ContainsKey(id)).ToArray();
                w.Write(removed.Length); foreach (int id in removed) w.Write(id);
                var changed = new List<(SpriteFrame value, ushort mask)>();
                foreach (SpriteFrame visual in frame.sprites)
                {
                    sprites.TryGetValue(visual.id, out var old);
                    ushort mask = full ? All : Changes(old, visual);
                    if (mask != 0) changed.Add((visual, mask));
                }
                w.Write(changed.Count); foreach (var item in changed) WriteChange(w, item.value, item.mask);
                int[] retiredLines = full ? Array.Empty<int>() : lines.Keys.Where(id => !nextLines.ContainsKey(id)).ToArray();
                w.Write(retiredLines.Length); foreach (int id in retiredLines) w.Write(id);
                var changedLines = frame.lines.Where(v => full || !lines.TryGetValue(v.id, out var old) || !Same(old, v)).ToArray();
                w.Write(changedLines.Length); foreach (LineFrame line in changedLines) FrameBinarySchema.Write(w, line);
            }
            CompressionStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            using var packed = new MemoryStream();
            using (var zip = new GZipStream(packed, System.IO.Compression.CompressionLevel.Fastest, true))
                zip.Write(raw.GetBuffer(), 0, (int)raw.Length);
            sprites = nextSprites; lines = nextLines;
            return packed.ToArray();
        }
    }
    public sealed class WorldFrameDecoder
    {
        private const ushort All = 1023;
        private readonly Dictionary<int, SpriteFrame> sprites = new();
        private readonly Dictionary<int, LineFrame> lines = new();
        private int sequence;
        public int Area { get; private set; } = -1;
        public void Reset() { Area = -1; sequence = 0; sprites.Clear(); lines.Clear(); }
        private static int Count(BinaryReader r, int maximum)
        { int n = r.ReadInt32(); if (n < 0 || n > maximum) throw new InvalidDataException("Invalid snapshot count."); return n; }
        private SpriteFrame ReadChange(BinaryReader r)
        {
            int id = r.ReadInt32(); ushort mask = r.ReadUInt16();
            if ((mask & ~All) != 0 || mask == 0) throw new InvalidDataException("Invalid visual mask.");
            if (mask == All)
            { SpriteFrame value = FrameBinarySchema.ReadSpriteFrame(r); if (value == null || value.id != id) throw new InvalidDataException("Invalid visual identity."); return value; }
            if (!sprites.TryGetValue(id, out var old)) throw new InvalidDataException("Missing visual baseline.");
            SpriteFrame v = old.Copy();
            if ((mask & 1) != 0) { v.texture = r.ReadInt32(); v.layer = r.ReadInt32(); v.drawMode = r.ReadInt32(); v.swordSwing = r.ReadBoolean(); v.follow = r.ReadInt32(); v.followOffset = FrameBinarySchema.ReadVector3(r); }
            if ((mask & 2) != 0) { v.rect = FrameBinarySchema.ReadRect(r); v.pivot = FrameBinarySchema.ReadVector2(r); v.ppu = r.ReadSingle(); }
            if ((mask & 4) != 0) v.position = FrameBinarySchema.ReadVector3(r);
            if ((mask & 8) != 0) v.scale = FrameBinarySchema.ReadVector3(r);
            if ((mask & 16) != 0) v.angle = r.ReadSingle();
            if ((mask & 32) != 0) v.color = FrameBinarySchema.ReadColor(r);
            if ((mask & 64) != 0) v.order = r.ReadInt32();
            if ((mask & 128) != 0) { v.flipX = r.ReadBoolean(); v.flipY = r.ReadBoolean(); }
            if ((mask & 256) != 0) { v.size = FrameBinarySchema.ReadVector2(r); v.aim = FrameBinarySchema.ReadVector2(r); }
            if ((mask & 512) != 0) v.animation = FrameBinarySchema.ReadAnimationFrame(r);
            return v;
        }
        public GameFrame Decode(byte[] bytes)
        {
            using var input = new MemoryStream(bytes);
            using var zip = new GZipStream(input, CompressionMode.Decompress);
            using var raw = new MemoryStream();
            var buffer = new byte[4096]; int size;
            while ((size = zip.Read(buffer, 0, buffer.Length)) > 0)
            { if (raw.Length + size > 4 * 1024 * 1024) throw new InvalidDataException("Snapshot too large."); raw.Write(buffer, 0, size); }
            raw.Position = 0;
            using var r = new BinaryReader(raw);
            if (r.ReadInt32() != 0x50574133) throw new InvalidDataException("Invalid snapshot version.");
            int area = r.ReadByte(), next = r.ReadInt32(), baseline = r.ReadInt32();
            if (area > (int)GameArea.CaveFloor3 || next <= 0) throw new InvalidDataException("Invalid snapshot header.");
            if (baseline != 0 && (Area != area || sequence != baseline)) throw new InvalidDataException("Snapshot resync required.");
            if (baseline == 0) { sprites.Clear(); lines.Clear(); }
            GameFrame frame = FrameBinarySchema.ReadGameFrame(r);
            if (frame == null) throw new InvalidDataException("Missing world state.");
            int n = Count(r, 300); for (int i = 0; i < n; i++) sprites.Remove(r.ReadInt32());
            n = Count(r, 300); for (int i = 0; i < n; i++) { var v = ReadChange(r); sprites[v.id] = v; }
            n = Count(r, 100); for (int i = 0; i < n; i++) lines.Remove(r.ReadInt32());
            n = Count(r, 100); for (int i = 0; i < n; i++) { var v = FrameBinarySchema.ReadLineFrame(r); if (v == null) throw new InvalidDataException("Missing line."); lines[v.id] = v; }
            if (raw.Position != raw.Length || sprites.Count > 300 || lines.Count > 100) throw new InvalidDataException("Invalid snapshot payload.");
            frame.sprites = sprites.Values.ToArray(); frame.lines = lines.Values.ToArray();
            Area = area; sequence = next; return frame;
        }
    }
}
