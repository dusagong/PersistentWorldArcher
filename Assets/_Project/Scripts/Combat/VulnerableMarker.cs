using PersistentWorld.World;
using UnityEngine;

namespace PersistentWorld.Combat
{
    // 약화(받는 피해 2배) 표시: 발밑에 숨 쉬듯 일렁이는 보라색 고리 + 머리 옆에 금 간 방패 아이콘.
    // 끝나기 1.5초 전부터 빠르게 깜빡여 곧 풀린다는 걸 알려 준다. 해제(Cleanse)되면 바로 사라진다.
    // 몸의 자식 그림이라 온라인에서도 서버 화면 정보에 실려 모두에게 그대로 보인다 (따로 신호를 보낼 필요가 없다).
    // CombatStatus가 약화를 걸 때 스스로 붙인다.
    [DisallowMultipleComponent]
    public sealed class VulnerableMarker : MonoBehaviour
    {
        private const float WarnBeforeEnd = 1.5f;
        private static readonly Color Purple = new Color(.68f, .32f, 1f);
        private static Sprite icon;
        private static bool iconLoaded;

        private CombatStatus status;
        private Health health;
        private SpriteRenderer body, aura, badge;
        private bool isPlayer;

        private void Awake()
        {
            status = GetComponent<CombatStatus>();
            health = GetComponent<Health>();
            body = GetComponent<SpriteRenderer>();
            isPlayer = GetComponent<PersistentWorld.Player.ArcherController>() != null;
            aura = Child("Vulnerable Aura", BossTelegraph.CircleSprite);
            badge = Child("Vulnerable Icon", Icon);
            LateUpdate();
        }

        private SpriteRenderer Child(string name, Sprite sprite)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(transform, false);
            var renderer = PersistentWorld.Networking.NetworkVisualRegistry.AddSprite(obj);
            renderer.sprite = sprite;
            renderer.enabled = false;
            return renderer;
        }

        private void LateUpdate()
        {
            bool on = status != null && status.Vulnerable && (health == null || !health.IsDead);
            aura.enabled = on;
            badge.enabled = on && badge.sprite != null;
            if (!on) return;

            float remaining = status.VulnerableRemaining;
            float blink = remaining < WarnBeforeEnd ? (Mathf.Sin(Time.time * 26f) > 0f ? 1f : .25f) : 1f;
            float pulse = .5f + .5f * Mathf.Sin(Time.time * 5f);
            int order = body != null ? body.sortingOrder : 0;

            // 몸 크기: 플레이어는 키 약 1유닛(발이 기준점), 그 밖(보스·허수아비)은 그림 영역으로 잰다
            Vector3 feet = transform.position;
            float width = .9f, top = 1f;
            if (!isPlayer && body != null && body.sprite != null)
            {
                Bounds b = body.bounds;
                width = Mathf.Max(.6f, b.size.x * .7f);
                top = b.max.y - feet.y;
                feet = new Vector3(b.center.x, b.min.y + b.size.y * .05f, feet.z);
            }

            // 발밑 고리: 납작한 타원이 숨 쉬듯 커졌다 작아진다
            aura.transform.position = feet;
            aura.transform.localScale = Divide(new Vector3(width * (1.05f + .1f * pulse), width * (.42f + .04f * pulse), 1f));
            aura.color = new Color(Purple.r, Purple.g, Purple.b, (.45f + .3f * pulse) * blink);
            aura.sortingOrder = order - 1;

            // 금 간 방패: 플레이어는 머리 오른쪽 옆(위의 이름표와 겹치지 않게), 그 밖은 머리 위. 살짝 위아래로 떠다닌다
            float bob = Mathf.Sin(Time.time * 3f) * .04f;
            Vector3 at = isPlayer ? transform.position + new Vector3(.42f, .82f + bob, 0f) : new Vector3(feet.x, feet.y + top + .3f + bob, feet.z);
            badge.transform.position = at;
            badge.transform.localScale = Divide(Vector3.one * (isPlayer ? .45f : .7f) / Mathf.Max(.01f, badge.sprite != null ? badge.sprite.bounds.size.y : 1f));
            badge.color = new Color(1f, 1f, 1f, blink);
            badge.sortingOrder = order + 20;
        }

        // 부모 크기(보스처럼 키운 경우)에 상관없이 원하는 월드 크기가 되게
        private Vector3 Divide(Vector3 world)
        {
            Vector3 parent = transform.lossyScale;
            return new Vector3(world.x / Mathf.Max(.001f, Mathf.Abs(parent.x)), world.y / Mathf.Max(.001f, Mathf.Abs(parent.y)), 1f);
        }

        private static Sprite Icon
        {
            get
            {
                if (!iconLoaded) { icon = Resources.Load<Sprite>("Effects/StatusVulnerable"); iconLoaded = true; }
                return icon;
            }
        }
    }
}
