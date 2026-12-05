using System;
using System.IO;
using System.Collections.Generic;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Collections;
using PersistentWorld.World;
using PersistentWorld.Networking;
using UnityEditor;
using UnityEngine;

namespace PersistentWorld.Editor
{
    public static class ServerSpriteAlphaBuild
    {
        [Serializable] private sealed class Layouts { public Layout[] sheets; }
        [Serializable] private sealed class Layout { public string name; public int width, height, columns, rows; public Cell[] frames; }
        [Serializable] private sealed class Cell { public int x, y, width, height; }
        private static void WriteRect(BinaryWriter writer, RectInt rect)
        { writer.Write(rect.x); writer.Write(rect.y); writer.Write(rect.width); writer.Write(rect.height); }
        private static Dictionary<string, (int columns, int rows)> grids;
        private static Layouts layouts;
        private static Dictionary<string, (int columns, int rows)> Grids()
        {
            if (grids != null) return grids;
            grids = new Dictionary<string, (int, int)>();
            foreach (var spec in new[] { (typeof(BossSpriteAnimator), "Sheets", "Boss"), (typeof(BossSpriteAnimator), "OptionalSheets", "Boss"), (typeof(WolfSpriteAnimator), "Sheets", "Wolf") })
            {
                var sheets = (IDictionary)spec.Item1.GetField(spec.Item2, BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                foreach (DictionaryEntry item in sheets)
                {
                    Type value = item.Value.GetType();
                    string cx = spec.Item1 == typeof(WolfSpriteAnimator) ? "Columns" : "Item1", ry = spec.Item1 == typeof(WolfSpriteAnimator) ? "Rows" : "Item2";
                    grids[spec.Item3 + (string)item.Key] = ((int)value.GetField(cx).GetValue(item.Value), (int)value.GetField(ry).GetValue(item.Value));
                }
            }
            foreach (MonsterArt art in Enum.GetValues(typeof(MonsterArt)))
            {
                object definition = typeof(MonsterSpriteAnimator).GetMethod("Define", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { art });
                foreach (string part in new[] { "Move", "Attack", "Idle" })
                {
                    object sheet = definition.GetType().GetField(part).GetValue(definition); if (sheet == null) continue;
                    Type type = sheet.GetType();
                    grids[art + (string)type.GetField("Suffix").GetValue(sheet)] = ((int)type.GetField("Columns").GetValue(sheet), (int)type.GetField("Rows").GetValue(sheet));
                }
            }
            grids["BossDebuffRock"] = (6, 6);
            return grids;
        }
        public static HashSet<(RectInt rect, bool foot)> Cells(string source, Texture2D texture)
        {
            layouts ??= JsonUtility.FromJson<Layouts>(Resources.Load<TextAsset>("Characters/FourDirection/FrameLayout").text);
            var cells = new HashSet<(RectInt rect, bool foot)> { (new RectInt(0, 0, texture.width, texture.height), false) };
            Layout layout = source.Contains("/FourDirection/") ? layouts.sheets.FirstOrDefault(l => l.name == texture.name) : null;
            if (layout != null)
            {
                if (layout.width != texture.width || layout.height != texture.height) throw new InvalidDataException("Stale authored sprite layout: " + source);
                foreach (Cell cell in layout.frames) cells.Add((new RectInt(cell.x, cell.y, cell.width, cell.height), true));
            }
            var grid = Grids().TryGetValue(texture.name, out var found) ? found : (columns: 1, rows: 1);
            if (source.Contains("/SteamCharacters/")) grid = PersistentWorld.Player.SteamCharacterArt.Grid(texture.name);
            if (source.Contains("/Boss/Abyss/"))
            { string name = texture.name; grid = (name == "side03" || name == "Directions" ? 4 : 6, name == "back05" || name == "side03" ? 3 : name == "front08" || name == "Directions" ? 4 : 6); }
            foreach (string character in new[] { "Archer", "Warrior", "Healer" })
                if (texture.name == character + "Run") grid = (character == "Warrior" ? 11 : 4, character == "Warrior" ? 1 : character == "Healer" ? 3 : 2);
            int w = texture.width / grid.columns, h = texture.height / grid.rows;
            for (int i = 0; i < grid.columns * grid.rows; i++) cells.Add((new RectInt(i % grid.columns * w, (grid.rows - 1 - i / grid.columns) * h, w, h), false));
            return cells;
        }
        public static void Bake()
        {
            const string path = "Assets/Resources/ServerSpriteAlpha.bytes";
            string[] paths = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => AssetDatabase.LoadAssetAtPath<Texture2D>(p).isReadable)
                .OrderBy(p => p, StringComparer.Ordinal).ToArray();
            using (var output = new MemoryStream())
            {
                using (var gzip = new GZipStream(output, System.IO.Compression.CompressionLevel.Optimal, true))
                using (var writer = new BinaryWriter(gzip))
                {
                    writer.Write(2); writer.Write(paths.Length);
                    foreach (string source in paths)
                    {
                        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(source);
                        Color32[] pixels = texture.GetPixels32();
                        var data = new PersistentWorld.Player.ServerSpriteAlpha.Reader(pixels, texture.width);
                        var cells = Cells(source, texture);
                        writer.Write(NetworkGameAssets.IdOf(source)); writer.Write(texture.width); writer.Write(texture.height); writer.Write(cells.Count);
                        foreach (var cell in cells.OrderBy(c => c.rect.y).ThenBy(c => c.rect.x).ThenBy(c => c.rect.width).ThenBy(c => c.rect.height).ThenBy(c => c.foot))
                        {
                            WriteRect(writer, cell.rect); writer.Write(cell.foot); WriteRect(writer, data.Bounds(cell.rect, cell.foot));
                        }
                    }
                }
                byte[] bytes = output.ToArray();
                if (!File.Exists(path) || !File.ReadAllBytes(path).SequenceEqual(bytes)) File.WriteAllBytes(path, bytes);
            }
            AssetDatabase.ImportAsset(path);
            Debug.Log("PWA_SERVER_ALPHA_BAKED textures=" + paths.Length + " bytes=" + new FileInfo(path).Length);
        }
    }
}
