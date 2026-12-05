using System;
using System.IO;
using System.Collections.Generic;
using System.IO.Compression;
using System.Linq;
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
        public static void Bake()
        {
            const string path = "Assets/Resources/ServerSpriteAlpha.bytes";
            string[] paths = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath).Where(p => p.Contains("/Resources/Characters/"))
                .Where(p => AssetDatabase.LoadAssetAtPath<Texture2D>(p).isReadable)
                .OrderBy(p => p, StringComparer.Ordinal).ToArray();
            var layouts = JsonUtility.FromJson<Layouts>(Resources.Load<TextAsset>("Characters/FourDirection/FrameLayout").text);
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
                        var cells = new HashSet<(RectInt rect, bool foot)> { (new RectInt(0, 0, texture.width, texture.height), false) };
                        Layout layout = source.Contains("/FourDirection/") ? layouts.sheets.FirstOrDefault(l => l.name == texture.name) : null;
                        if (layout != null)
                        {
                            if (layout.width != texture.width || layout.height != texture.height) throw new InvalidDataException("Stale authored sprite layout: " + source);
                            foreach (Cell cell in layout.frames) cells.Add((new RectInt(cell.x, cell.y, cell.width, cell.height), true));
                        }
                        foreach (string character in new[] { "Archer", "Warrior", "Healer" })
                            if (texture.name == character + "Run")
                            {
                                int columns = character == "Warrior" ? 11 : 4, rows = character == "Warrior" ? 1 : character == "Healer" ? 3 : 2;
                                int w = texture.width / columns, h = texture.height / rows;
                                for (int i = 0; i < columns * rows; i++) cells.Add((new RectInt(i % columns * w, (rows - 1 - i / columns) * h, w, h), false));
                            }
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
