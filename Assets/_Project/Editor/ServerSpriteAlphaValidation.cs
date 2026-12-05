using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using PersistentWorld.Networking;
using PersistentWorld.Player;
using UnityEditor;
using UnityEngine;

namespace PersistentWorld.Editor
{
    // Run in a separate batch editor after builds: this intentionally releases imported CPU pixels in memory.
    public static class ServerSpriteAlphaValidation
    {
        private readonly struct Signature : IEquatable<Signature>
        {
            private readonly Rect rect;
            private readonly Vector2 pivot;
            private readonly float ppu;
            public Signature(Sprite sprite)
            {
                if (sprite == null) throw new InvalidOperationException("Missing animation frame.");
                rect = sprite.rect; pivot = sprite.pivot; ppu = sprite.pixelsPerUnit;
            }
            public bool Equals(Signature other) => rect == other.rect && pivot == other.pivot && ppu == other.ppu;
        }
        private static void Clear(Type type, string field) => ((IDictionary)type.GetField(field, BindingFlags.NonPublic | BindingFlags.Static).GetValue(null)).Clear();
        private static List<Signature> Capture()
        {
            var result = new List<Signature>();
            foreach (CharacterClass character in Enum.GetValues(typeof(CharacterClass)))
            {
                foreach (Sprite frame in ArcherSpriteAnimator.RunFrames(character)) result.Add(new Signature(frame));
                foreach (Sprite frame in ArcherSpriteAnimator.DashFrames(character)) result.Add(new Signature(frame));
                foreach (CharacterMotion motion in Enum.GetValues(typeof(CharacterMotion)))
                    for (int direction = 0; direction < 4; direction++)
                        for (int phase = 0; phase < 4; phase++)
                        {
                            float elapsed = motion == CharacterMotion.Walk ? (phase + .1f) * .1f : (phase + .1f) * FourDirectionCharacterArt.Duration(character, motion) / 4;
                            result.Add(new Signature(FourDirectionCharacterArt.Frame(character, motion, direction, elapsed)));
                        }
            }
            MethodInfo death = typeof(PlayerDeathVisual).GetMethod("LoadSprite", BindingFlags.NonPublic | BindingFlags.Static);
            foreach (string path in new[] { "Characters/DeathGravestone", "Characters/DeathGhost" })
                result.Add(new Signature((Sprite)death.Invoke(null, new object[] { path })));
            return result;
        }
        public static void Run()
        {
            PartyValidation.Run();
            CaveBossIntegrationValidation.Run();
            ServerSpriteAlphaBuild.Bake();
            List<Signature> before = Capture();
            var geometry = new List<(Texture2D texture, RectInt rect, bool foot, RectInt bounds)>();
            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (texture == null || !texture.isReadable) continue;
                var reader = ServerSpriteAlpha.Read(texture);
                foreach (var cell in ServerSpriteAlphaBuild.Cells(path, texture)) geometry.Add((texture, cell.rect, cell.foot, reader.Bounds(cell.rect, cell.foot)));
            }
            Clear(typeof(ArcherSpriteAnimator), "Runs"); Clear(typeof(ArcherSpriteAnimator), "Dashes");
            Clear(typeof(FourDirectionCharacterArt), "Atlases"); Clear(typeof(FourDirectionCharacterArt), "Heights");
            Clear(typeof(SteamCharacterArt), "Sheets");
            Clear(typeof(PlayerDeathVisual), "Sprites");
            ServerSpriteAlpha.Prepare(AssetDatabase.LoadAssetAtPath<NetworkGameAssets>(NetworkGameBuild.Folder + "/NetworkGameAssets.asset"));
            foreach (var cell in geometry)
                if (!ServerSpriteAlpha.Read(cell.texture).Bounds(cell.rect, cell.foot).Equals(cell.bounds)) throw new InvalidOperationException("Server image boundary differs: " + cell.texture.name);
            List<Signature> after = Capture();
            if (before.Count != after.Count) throw new InvalidOperationException("Sprite frame count differs.");
            for (int i = 0; i < before.Count; i++)
                if (!before[i].Equals(after[i])) throw new InvalidOperationException("Server sprite geometry differs at " + i);
            Debug.Log("PWA_SERVER_ALPHA_VALIDATION_OK frames=" + before.Count + " bounds=" + geometry.Count);
        }
    }
}
