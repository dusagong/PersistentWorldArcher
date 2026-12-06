using System.Collections.Generic;
using PersistentWorld.Combat;
using UnityEngine;

namespace PersistentWorld.World
{
    // 나무 잎·큰 소품 뒤로 가려진 캐릭터를 보이게 한다 (화면에만 영향, 서버·네트워크와 무관, 화면 없는 서버에서는 돌지 않는다).
    // 1) 내 캐릭터: 가리는 물체에 캐릭터 주변을 동그랗게 뚫는다 (가장자리는 체크무늬).
    // 2) 다른 캐릭터(파티원·다른 플레이어·몬스터·보스): 가려진 부분만 색 실루엣으로 보여 준다.
    //    파티원은 하늘색, 다른 플레이어는 흰색, 몬스터는 붉은색.
    // 가리는 물체 = 발 높이로 앞뒤를 정하는 배경(WorldDepthSort) 중 몸이 없는(Health 없음) 키 큰 그림.
    // 가리는 물체는 그 순간에만 컷아웃 재질로 바뀌는데, 이 재질이 그림 자리에 스텐실 표시를 남기고 실루엣은 그 위에만 그려진다.
    public sealed class OccluderCutout : MonoBehaviour
    {
        private const float Radius = 1f;           // 뚫는 원 반지름 (월드 유닛)
        private const float ChestHeight = .55f;    // 원 중심: 발에서 이만큼 위
        private const float MinHeight = .9f;       // 이보다 낮은 그림(풀·울타리)은 가릴 일이 없어 제외
        private const float FadeTime = .15f;       // 뚫리고 메워지는 시간
        private const float RescanInterval = 2f;   // 맵이 바뀌었을 수 있으니 가끔 대상을 다시 모은다
        private const int SilhouetteOrder = 32000; // 모든 그림 위 (스텐실로 가려진 부분에만 보인다)

        private static readonly int CutoutId = Shader.PropertyToID("_PwaCutout");
        private static readonly int FadeId = Shader.PropertyToID("_PwaFade");
        private static readonly Color AllyColor = new Color(.45f, .85f, 1f, .6f);
        private static readonly Color PlayerColor = new Color(.9f, .9f, .9f, .5f);
        private static readonly Color EnemyColor = new Color(1f, .35f, .3f, .55f);

        private sealed class Target
        {
            public SpriteRenderer Renderer;
            public Material Original;
            public float Fade;      // 내 캐릭터 주변 뚫림 정도
            public bool Swapped;    // 지금 컷아웃 재질인지
            public bool HidesOther; // 이번 프레임에 다른 캐릭터를 가리는지
            public bool InView;     // 이번 프레임에 화면 안인지
        }

        private struct Body
        {
            public SpriteRenderer Renderer;
            public Color Color;
        }

        private readonly List<Target> candidates = new List<Target>();
        private readonly List<Target> visible = new List<Target>();
        private readonly HashSet<SpriteRenderer> known = new HashSet<SpriteRenderer>();
        private readonly HashSet<WorldDepthSort> scanned = new HashSet<WorldDepthSort>();
        private readonly List<Body> bodies = new List<Body>();
        private readonly Dictionary<SpriteRenderer, SpriteRenderer> silhouettes = new Dictionary<SpriteRenderer, SpriteRenderer>();
        private readonly HashSet<SpriteRenderer> shownThisFrame = new HashSet<SpriteRenderer>();
        private readonly HashSet<int> shadowed = new HashSet<int>();
        private MaterialPropertyBlock block;
        private Material cutout, silhouette;
        private float nextScan;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Application.isBatchMode) return; // 화면 없는 서버
            var obj = new GameObject("Occluder Cutout");
            DontDestroyOnLoad(obj);
            obj.AddComponent<OccluderCutout>();
        }

        private void Awake()
        {
            cutout = Resources.Load<Material>("Effects/OccluderCutout");
            silhouette = Resources.Load<Material>("Effects/OccluderSilhouette");
            if (cutout == null || cutout.shader == null || !cutout.shader.isSupported) { enabled = false; return; }
            if (silhouette != null && (silhouette.shader == null || !silhouette.shader.isSupported)) silhouette = null;
            block = new MaterialPropertyBlock();
        }

        private void LateUpdate()
        {
            // 플레이 중 스크립트가 다시 불러와지면(도메인 리로드) Awake 없이 값이 비므로 여기서 다시 채운다
            block ??= new MaterialPropertyBlock();
            if (cutout == null) { Awake(); if (!enabled) return; }
            if (Time.time >= nextScan) { Rescan(); nextScan = Time.time + RescanInterval; }

            bool hasFocus = TryFocus(out Vector2 feet, out int localVisual, out int localParty);
            Vector2 center = feet + Vector2.up * ChestHeight;
            int playerOrder = 1000 - Mathf.RoundToInt(feet.y * 100f);
            Shader.SetGlobalVector(CutoutId, new Vector4(center.x, center.y, Radius, 0f));

            // 화면 안의 가리개만 추린다 (매 프레임 수백 개를 다 보지 않게)
            Camera cam = Camera.main;
            Bounds view = ViewBounds(cam);
            visible.Clear();
            foreach (Target t in candidates)
            {
                t.HidesOther = false;
                t.InView = false;
                if (t.Renderer == null || !t.Renderer.enabled || !t.Renderer.gameObject.activeInHierarchy) continue;
                if (cam == null || t.Renderer.bounds.Intersects(view)) { t.InView = true; visible.Add(t); }
            }

            // 다른 캐릭터: 앞에 있는 가리개와 겹치면 실루엣
            CollectBodies(localVisual, localParty);
            shownThisFrame.Clear();
            if (silhouette != null)
                foreach (Body body in bodies)
                {
                    Bounds b = body.Renderer.bounds;
                    bool hidden = false;
                    foreach (Target t in visible)
                    {
                        Bounds o = t.Renderer.bounds;
                        // 몸보다 훨씬 작은 소품(비석·바위) 뒤에 큰 몸(보스)이 일부 가린 건 실루엣을 그리지 않는다:
                        // 몸 대부분이 보이는데 소품 모양대로 색이 채워져 네모처럼 보였다 (골렘 박격포 때 분홍 네모)
                        if (o.size.y < b.size.y * .7f) continue;
                        if (t.Renderer.sortingOrder > body.Renderer.sortingOrder && Overlaps(o, b)) { t.HidesOther = true; hidden = true; }
                    }
                    if (hidden) ShowSilhouette(body);
                }
            HideUnusedSilhouettes();

            // 가리개 재질·뚫림 정도
            float step = Time.deltaTime / FadeTime;
            foreach (Target t in candidates)
            {
                if (t.Renderer == null) continue;
                if (!t.Swapped && !t.InView) continue; // 화면 밖 가리개는 나를 가릴 수 없다
                bool alive = t.Renderer.enabled && t.Renderer.gameObject.activeInHierarchy;
                bool coversMe = hasFocus && alive && Occludes(t.Renderer, center, playerOrder);
                if (!t.Swapped && !coversMe && !t.HidesOther) continue; // 대부분은 여기서 끝
                t.Fade = Mathf.Clamp01(t.Fade + (coversMe ? step : -step));
                bool need = t.Fade > 0f || t.HidesOther;
                if (!need)
                {
                    t.Renderer.sharedMaterial = t.Original;
                    t.Renderer.SetPropertyBlock(null);
                    t.Swapped = false;
                    continue;
                }
                if (!t.Swapped) { t.Renderer.sharedMaterial = cutout; t.Swapped = true; }
                t.Renderer.GetPropertyBlock(block);
                block.SetFloat(FadeId, t.Fade);
                t.Renderer.SetPropertyBlock(block);
            }
        }

        // 정말 내 캐릭터를 가리는지: 원이 스치기만 해도 뚫던 것(집 옆에 붙어 지나가도 집 전체가 뚫림)을,
        // 캐릭터 몸 가운데가 그림 폭 안쪽(가장자리 빈 여백을 뺀)에 들어와 있고 그림이 몸 높이를 덮을 때만으로 좁혔다
        private static bool Occludes(SpriteRenderer renderer, Vector2 center, int playerOrder)
        {
            if (renderer.sortingOrder <= playerOrder) return false; // 내 캐릭터보다 뒤
            Bounds b = renderer.bounds;
            float feetY = center.y - ChestHeight;
            float inset = Mathf.Min(.35f, b.size.x * .15f); // 그림 양옆의 투명한 여백만큼 안쪽으로
            if (center.x < b.min.x + inset || center.x > b.max.x - inset) return false; // 옆에 붙어 지나가는 중
            // 그림이 몸(발 위 0.3 ~ 머리)을 덮고 있어야 한다
            return b.min.y < feetY + .5f && b.max.y > feetY + .7f;
        }

        // 2D로 겹치는지 (몸 영역의 가운데 부분이 가리개 영역 안에 들어오는지: 살짝 스치는 건 무시)
        private static bool Overlaps(Bounds occluder, Bounds body)
        {
            Vector3 c = body.center;
            float hx = body.extents.x * .5f, hy = body.extents.y * .6f;
            return c.x + hx > occluder.min.x && c.x - hx < occluder.max.x && c.y + hy > occluder.min.y && c.y - hy < occluder.max.y;
        }

        private static Bounds ViewBounds(Camera cam)
        {
            if (cam == null || !cam.orthographic) return new Bounds(Vector3.zero, Vector3.one * 100000f);
            float h = cam.orthographicSize * 2f + 4f, w = h * cam.aspect + 4f;
            Vector3 p = cam.transform.position;
            return new Bounds(new Vector3(p.x, p.y, 0f), new Vector3(w, h, 100000f));
        }

        // 내 캐릭터 발 위치: 온라인은 서버가 보낸 내 정보의 그려진 위치, 혼자 하기는 Player 태그 캐릭터
        private static bool TryFocus(out Vector2 feet, out int localVisual, out int localParty)
        {
            feet = Vector2.zero; localVisual = 0; localParty = 0;
            var world = PersistentWorld.Networking.NetworkGameWorld.Instance;
            if (world != null)
            {
                if (world.manager == null || world.manager.IsServer || world.Frame == null) return false;
                var me = world.Local;
                if (me == null) return false;
                localVisual = me.visual; localParty = me.party;
                if (me.hp <= 0) return false;
                feet = me.renderedPosition;
                return true;
            }
            GameObject player = GameObject.FindWithTag("Player");
            if (player == null || (player.GetComponent<Health>() is Health h && h.IsDead)) return false;
            feet = player.transform.position;
            return true;
        }

        // 실루엣을 그릴 다른 캐릭터들
        // 온라인: 서버 화면 정보에서 그림자(ActorShadow)가 따라다니는 그림 = 몸. 플레이어 몸은 플레이어 정보로 구분한다.
        // 혼자 하기: 몸(Health)이 있는 그림 중 내 캐릭터 빼고.
        private void CollectBodies(int localVisual, int localParty)
        {
            bodies.Clear();
            var world = PersistentWorld.Networking.NetworkGameWorld.Instance;
            if (world != null)
            {
                if (world.manager == null || world.manager.IsServer || world.Frame?.sprites == null) return;
                shadowed.Clear();
                foreach (var sprite in world.Frame.sprites)
                    if (sprite.texture == -2 && sprite.follow != 0) shadowed.Add(sprite.follow);
                var players = new Dictionary<int, int>();
                if (world.Frame.players != null)
                    foreach (var p in world.Frame.players)
                        if (p.hp > 0) players[p.visual] = p.party;
                foreach (int id in shadowed)
                {
                    if (id == localVisual) continue;
                    SpriteRenderer r = world.ClientVisual(id);
                    if (r == null || !r.enabled || r.sprite == null) continue;
                    Color color = players.TryGetValue(id, out int party) ? (localParty != 0 && party == localParty ? AllyColor : PlayerColor) : EnemyColor;
                    bodies.Add(new Body { Renderer = r, Color = color });
                }
                return;
            }
            foreach (Health h in FindObjectsByType<Health>(FindObjectsSortMode.None))
            {
                if (h.IsDead || h.CompareTag("Player")) continue;
                SpriteRenderer r = h.GetComponent<SpriteRenderer>();
                if (r == null || !r.enabled || r.sprite == null) continue;
                bodies.Add(new Body { Renderer = r, Color = h.Faction == Faction.Player ? AllyColor : EnemyColor });
            }
        }

        private void ShowSilhouette(Body body)
        {
            if (!silhouettes.TryGetValue(body.Renderer, out SpriteRenderer copy) || copy == null)
            {
                var obj = new GameObject("Occluded Silhouette");
                DontDestroyOnLoad(obj);
                copy = PersistentWorld.Networking.NetworkVisualRegistry.AddSprite(obj);
                copy.sharedMaterial = silhouette;
                copy.sortingOrder = SilhouetteOrder;
                silhouettes[body.Renderer] = copy;
            }
            Transform from = body.Renderer.transform, to = copy.transform;
            to.SetPositionAndRotation(from.position, from.rotation);
            to.localScale = from.lossyScale;
            copy.sprite = body.Renderer.sprite;
            copy.flipX = body.Renderer.flipX;
            copy.flipY = body.Renderer.flipY;
            copy.drawMode = body.Renderer.drawMode;
            if (copy.drawMode != SpriteDrawMode.Simple) copy.size = body.Renderer.size;
            copy.sortingLayerID = body.Renderer.sortingLayerID;
            // 살짝 숨 쉬듯 진해졌다 옅어진다
            float pulse = .85f + .15f * Mathf.Sin(Time.time * 4f);
            copy.color = new Color(body.Color.r, body.Color.g, body.Color.b, body.Color.a * pulse);
            copy.enabled = true;
            shownThisFrame.Add(body.Renderer);
        }

        private void HideUnusedSilhouettes()
        {
            List<SpriteRenderer> gone = null;
            foreach (var pair in silhouettes)
            {
                if (pair.Key == null || pair.Value == null)
                {
                    if (pair.Value != null) Destroy(pair.Value.gameObject);
                    (gone ??= new List<SpriteRenderer>()).Add(pair.Key);
                    continue;
                }
                if (!shownThisFrame.Contains(pair.Key)) pair.Value.enabled = false;
            }
            if (gone != null) foreach (SpriteRenderer key in gone) silhouettes.Remove(key);
        }

        // 가리개 모으기: 발 높이로 앞뒤를 정하는 배경 중 몸(Health)이 없고 키 큰 그림 (특수 재질인 빛·그림자는 제외)
        private void Rescan()
        {
            candidates.RemoveAll(t => t.Renderer == null);
            known.RemoveWhere(r => r == null);
            scanned.RemoveWhere(s => s == null);
            foreach (WorldDepthSort sorter in FindObjectsByType<WorldDepthSort>(FindObjectsSortMode.None))
            {
                // 이미 본 배경은 건너뛴다: 매번 1,500여 개의 부모·자식 검사를 다시 하던 것이 2초마다 끊김을 만들었다
                if (!scanned.Add(sorter)) continue;
                if (sorter.GetComponentInParent<Health>() != null) continue;
                // 캐릭터·NPC(마을 안내인·대장장이 등)는 몸(Health)은 없어도 사람이라 뚫지 않는다
                if (sorter.GetComponentInParent<NpcDialogue>() != null || sorter.GetComponentInParent<BlacksmithNpc>() != null) continue;
                if (sorter.GetComponentInParent<PersistentWorld.Player.ArcherController>() != null || sorter.GetComponentInParent<TrainingCompanion>() != null) continue;
                // 포탈은 길잡이라 캐릭터가 가까이 가도 뚫지 않고 그대로 보인다
                if (sorter.GetComponentInParent<ScenePortal>() != null) continue;
                foreach (SpriteRenderer renderer in sorter.GetComponentsInChildren<SpriteRenderer>(true))
                {
                    if (renderer.sprite == null) { scanned.Remove(sorter); continue; } // 그림이 나중에 들어오면 다음에 다시 본다
                    if (known.Contains(renderer)) continue;
                    known.Add(renderer);
                    if (renderer.bounds.size.y < MinHeight) continue;
                    if (renderer.sharedMaterial == null || renderer.sharedMaterial.shader == null || renderer.sharedMaterial.shader.name != "Sprites/Default") continue;
                    candidates.Add(new Target { Renderer = renderer, Original = renderer.sharedMaterial });
                }
            }
        }
    }
}
