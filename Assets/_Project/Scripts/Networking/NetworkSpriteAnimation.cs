using PersistentWorld.Combat;
using PersistentWorld.Player;
using PersistentWorld.World;
using UnityEngine;

namespace PersistentWorld.Networking
{
    // Descriptors contain gameplay-confirmed clip/time, never a per-render-frame sprite selection.
    public static class NetworkSpriteAnimation
    {
        public static AnimationFrame Capture(SpriteRenderer renderer)
        {
            if (renderer.TryGetComponent(out ClassSheetEffect sheet)) return sheet.NetworkClip;
            if (renderer.TryGetComponent(out BasicAttackEffect bow)) return bow.NetworkClip;
            if (renderer.TryGetComponent(out PowerShotEffect power)) return power.NetworkClip;
            if (renderer.TryGetComponent(out SkillOneEffect volley)) return volley.NetworkClip;
            if (renderer.TryGetComponent(out ArrowRainEffect rain)) return rain.NetworkClip;
            if (renderer.TryGetComponent(out MonsterSpriteAnimator monster)) return monster.NetworkClip;
            if (renderer.TryGetComponent(out BossSpriteAnimator boss)) return boss.NetworkClip;
            return null;
        }
        public static Sprite Sample(AnimationFrame clip, double now, ref bool flip)
        {
            if (clip == null) return null;
            float elapsed = Mathf.Max(0, (float)(now - clip.start));
            switch (clip.kind)
            {
                case 1: return ClassSheetEffect.NetworkFrame((ClassArtEffect)clip.clip, elapsed, clip.loop);
                case 2: return BasicAttackEffect.NetworkFrame(elapsed, clip.loop);
                case 3: case 4: return PowerShotEffect.NetworkFrame(elapsed, clip.kind == 4);
                case 5: return SkillOneEffect.NetworkFrame(elapsed);
                case 6: return ArrowRainEffect.NetworkFrame(elapsed);
                case 7: return MonsterSpriteAnimator.NetworkFrame(clip, elapsed, ref flip);
                case 8:
                    var template = NetworkGameWorld.Instance != null ? NetworkGameWorld.Instance.bossPrefab : null;
                    return template != null ? template.GetComponent<BossSpriteAnimator>().NetworkFrame((BossClip)clip.clip, elapsed, clip.duration) : null;
                default: return null;
            }
        }
    }
}
