using PersistentWorld.Combat;
using PersistentWorld.Player;
using PersistentWorld.World;
using UnityEngine;

namespace PersistentWorld.Networking
{
    // Descriptors contain gameplay-confirmed clip/time, never a per-render-frame sprite selection.
    public static class NetworkSpriteAnimation
    {
        public static AnimationFrame Capture(SpriteRenderer renderer) => Capture(ClipSource(renderer));
        // 애니메이션 정보를 가진 부품. 화면 정보를 만들 때마다 찾지 않도록 서버가 한 번 찾아 기억해 둔다.
        public static Component ClipSource(SpriteRenderer renderer)
        {
            if (renderer.TryGetComponent(out ClassSheetEffect sheet)) return sheet;
            if (renderer.TryGetComponent(out BasicAttackEffect bow)) return bow;
            if (renderer.TryGetComponent(out PowerShotEffect power)) return power;
            if (renderer.TryGetComponent(out SkillOneEffect volley)) return volley;
            if (renderer.TryGetComponent(out ArrowRainEffect rain)) return rain;
            if (renderer.TryGetComponent(out MonsterSpriteAnimator monster)) return monster;
            if (renderer.TryGetComponent(out BossSpriteAnimator boss)) return boss;
            return null;
        }
        public static AnimationFrame Capture(Component source)
        {
            if (source == null) return null;
            AnimationFrame clip = source switch
            {
                ClassSheetEffect sheet => sheet.NetworkClip,
                BasicAttackEffect bow => bow.NetworkClip,
                PowerShotEffect power => power.NetworkClip,
                SkillOneEffect volley => volley.NetworkClip,
                ArrowRainEffect rain => rain.NetworkClip,
                MonsterSpriteAnimator monster => monster.NetworkClip,
                BossSpriteAnimator boss => boss.NetworkClip,
                _ => null
            };
            // Combat effects/boss clips use scaled game time; snapshots/render interpolation use
            // unscaled time. A startup stall or maximumDeltaTime clamp separates those clocks.
            // Preserve the current clip age on the snapshot clock instead of jumping to its end.
            // Monster descriptors already use unscaled time and must not be converted twice.
            if (clip != null && clip.kind != 7 && (clip.kind != 8 || clip.start > 0))
                clip.start += Time.unscaledTimeAsDouble - Time.timeAsDouble;
            return clip;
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
