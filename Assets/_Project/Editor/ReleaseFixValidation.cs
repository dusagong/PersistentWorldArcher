using System;
using System.Linq;
using System.Reflection;
using PersistentWorld.Networking;
using PersistentWorld.World;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PersistentWorld.Editor
{
    public static class ReleaseFixValidation
    {
        private static int checks;
        private static void Check(bool value, string label)
        { if (!value) throw new InvalidOperationException("RELEASE_FIX_FAILED " + label); checks++; }
        public static void Run()
        {
            checks = 0;
            var limits = new ServerCapacity();
            Check(limits.Total == 100 && limits.Town == 100 && limits.Field == 100, "default hundred player limits");
            Check(limits.CanAdmit(99, 99, 0, out _) && !limits.CanAdmit(100, 100, 0, out _), "hundredth accepted, hundred and first refused");
            var small = new ServerCapacity(100, 2, 3);
            Check(!small.CanAdmit(2, 1, 1, out _), "pending town arrivals reserve slots");
            Check(small.CanEnter(GameArea.Field, 2, out _) && !small.CanEnter(GameArea.Field, 3, out _), "field full boundary");
            Check(!small.CanEnter(GameArea.Field2, 3, out _) && !small.CanEnter(GameArea.Town, 2, out _), "second field and town limit");
            Check(PartyState.Capacity == 4, "party stays four");

            var root = new GameObject("Dummy visual fixture");
            var registry = ScriptableObject.CreateInstance<NetworkGameAssets>();
            try
            {
                var target = TrainingDummy.AddVisual(root);
                Check(target.enabled && target.sprite.texture.GetPixels32().Count(p => p.a > 0) > 300, "target has visible opaque pixels without monster template");
                Check(Mathf.Abs(target.bounds.size.y - 1.25f) < .001f && target.sprite.bounds.min.y == 0, "dummy height and foot pivot");
                var frame = new GameFrame { time = 1, players = Array.Empty<PlayerFrame>(), lines = Array.Empty<LineFrame>(),
                    sprites = new[] { new SpriteFrame { id = 1, texture = TrainingDummy.NetworkTexture, rect = target.sprite.rect,
                        pivot = new Vector2(.5f, 0), ppu = 32, scale = root.transform.localScale, color = Color.white } } };
                var view = new NetworkGameView(registry, root.transform);
                view.Apply(frame);
                Check(view.Visual(1).enabled && view.Visual(1).sprite == TrainingDummy.TargetSprite, "client renders built-in target without texture registry entry");
                view.Clear();
            }
            finally { Object.DestroyImmediate(root); Object.DestroyImmediate(registry); }

            var audio = new GameObject("Music mute fixture");
            var source = audio.AddComponent<AudioSource>();
            var town = AudioClip.Create("Test Town", 4410, 1, 44100, false);
            var field = AudioClip.Create("Test Field", 4410, 1, 44100, false);
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var musicField = typeof(GameAudio).GetField("music", flags);
            var townField = typeof(GameAudio).GetField("town", flags);
            var fieldField = typeof(GameAudio).GetField("field", flags);
            object oldMusic = musicField.GetValue(null), oldTown = townField.GetValue(null), oldField = fieldField.GetValue(null);
            bool hadPreference = PlayerPrefs.HasKey("pwa-music-volume"); float oldVolume = GameAudio.MusicVolume;
            try
            {
                musicField.SetValue(null, source); townField.SetValue(null, town); fieldField.SetValue(null, field);
                GameAudio.MusicVolume = .003f;
                Check(GameAudio.MusicVolume == 0 && source.volume == 0 && source.mute && !source.isPlaying, "rounded zero percent stops and mutes music");
                GameAudio.SetArea(GameArea.Field);
                Check(source.clip == field && source.mute && !source.isPlaying, "area change cannot restart muted music");
                GameAudio.MusicVolume = .3f;
                Check(!source.mute && Mathf.Abs(source.volume - .3f) < .001f, "volume restore clears mute");
                GameAudio.MusicVolume = 0; GameAudio.StartMusic();
                Check(source.clip == town && source.mute && !source.isPlaying, "login music respects saved zero");
            }
            finally
            {
                musicField.SetValue(null, oldMusic); townField.SetValue(null, oldTown); fieldField.SetValue(null, oldField);
                if (hadPreference) PlayerPrefs.SetFloat("pwa-music-volume", oldVolume); else PlayerPrefs.DeleteKey("pwa-music-volume");
                PlayerPrefs.Save(); Object.DestroyImmediate(audio); Object.DestroyImmediate(town); Object.DestroyImmediate(field);
            }
            Debug.Log("PWA_RELEASE_FIX_VALIDATION_OK checks=" + checks);
        }
        public static void BuildWindows()
        { SteamCharacterArtValidation.Run(); Run(); QuestValidation.Run(); NetworkGameBuild.BuildWindows(); }
    }
}
