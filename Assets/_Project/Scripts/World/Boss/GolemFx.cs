using PersistentWorld.Combat;
using UnityEngine;

namespace PersistentWorld.World
{
    // 골렘 패턴에 쓰는 연출 조각들 (낙석·지진 파동).
    // 모두 보스가 있는 쪽(혼자 하기는 내 PC, 온라인은 서버)에서 만드는 평범한 그림·선이다.
    // 온라인에서는 다른 그림처럼 화면 정보에 실려 각 클라이언트에 그대로 보인다 (따로 신호를 보낼 필요가 없다).

    // 지진 파동 경고: 보스를 중심으로 한 고리(inner~outer) 바닥 경고.
    // 터질 차례가 가까울수록 진하고 빠르게 깜빡이고, Fire()가 불리면 번쩍인 뒤 사라진다.
    public sealed class GolemRingWarning : MonoBehaviour
    {
        private const int Segments = 64;
        private const int Order = -500; // 다른 바닥 경고와 같은 층
        private static Material material;

        private LineRenderer band, edgeIn, edgeOut;
        private Color color;
        private float fireAt, firedAt = -1f;

        public static GolemRingWarning Spawn(Vector2 center, float inner, float outer, float fireAt, Color color)
        {
            var obj = new GameObject("Golem Ring Warning");
            obj.transform.position = center;
            var ring = obj.AddComponent<GolemRingWarning>();
            ring.color = color;
            ring.fireAt = fireAt;
            // 두꺼운 선 하나로 고리 면을 칠한다 (선 굵기 = 고리 폭). 안쪽이 0이면 가운데까지 꽉 찬 원이 된다.
            ring.band = ring.Line("Band", center, (inner + outer) * .5f, outer - inner, Order);
            ring.edgeOut = ring.Line("Edge", center, outer, .08f, Order + 2);
            if (inner > .05f) ring.edgeIn = ring.Line("Edge In", center, inner, .08f, Order + 2);
            ring.Update();
            return ring;
        }

        public void Fire()
        {
            if (firedAt < 0f) firedAt = Time.time;
        }

        private LineRenderer Line(string name, Vector2 center, float radius, float width, int order)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(transform, false);
            LineRenderer line = PersistentWorld.Networking.NetworkVisualRegistry.AddLine(obj);
            line.sharedMaterial = Material;
            line.useWorldSpace = true;
            line.loop = true;
            line.widthMultiplier = width;
            line.numCornerVertices = 2;
            line.sortingOrder = order;
            line.positionCount = Segments;
            for (int i = 0; i < Segments; i++)
            {
                float a = i * Mathf.PI * 2f / Segments;
                line.SetPosition(i, center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius);
            }
            return line;
        }

        private void Update()
        {
            if (firedAt >= 0f)
            {
                float k = Mathf.Clamp01((Time.time - firedAt) / .3f);
                Color flash = Color.Lerp(new Color(1f, .5f, .42f), color, k); // 터질 때 밝은 빨강으로 번쩍 (흰색 없이 붉은 계열)
                Paint(band, flash, .7f * (1f - k));
                Paint(edgeOut, flash, 1f - k);
                Paint(edgeIn, flash, 1f - k);
                if (k >= 1f) Destroy(gameObject);
                return;
            }
            // 주인이 사라진 경고(보스가 쓰러짐 등)는 잠시 뒤 스스로 치운다
            float left = fireAt - Time.time;
            if (left < -3f) { Destroy(gameObject); return; }
            // 차례가 가까울수록(1.2초 안쪽) 진해지고 빨리 깜빡인다
            float urgency = Mathf.Clamp01(1f - left / 1.2f);
            float blink = .5f + .5f * Mathf.Sin(Time.time * Mathf.Lerp(4f, 22f, urgency));
            Color bright = Color.Lerp(color, new Color(1f, .4f, .35f), blink * .5f * urgency); // 깜빡임도 붉은 계열
            // 순서 미리보기: 정해진 순간 잠깐 하얗게 번쩍여 "이 차례로 터진다"를 보여 준다
            float preview = previewAt >= 0f ? Mathf.Clamp01(1f - Mathf.Abs(Time.time - previewAt - .09f) / .09f) : 0f;
            bright = Color.Lerp(bright, new Color(1f, .55f, .45f), preview * .8f); // 미리보기 번쩍임도 밝은 빨강
            Paint(band, bright, Mathf.Lerp(.08f, .2f, urgency) + .12f * blink * urgency + .35f * preview);
            Paint(edgeOut, bright, Mathf.Max(Mathf.Lerp(.35f, 1f, urgency), preview));
            Paint(edgeIn, bright, Mathf.Max(Mathf.Lerp(.35f, 1f, urgency), preview));
        }

        private float previewAt = -1f;
        public void Preview(float at) => previewAt = at;

        private static void Paint(LineRenderer line, Color c, float alpha)
        {
            if (line == null) return;
            line.startColor = line.endColor = new Color(c.r, c.g, c.b, alpha);
        }

        private static Material Material
        {
            get
            {
                if (material == null) material = new Material(Shader.Find("Sprites/Default")) { name = "Golem Ring Warning" };
                return material;
            }
        }
    }

    // 바위 송곳: 지진 고리가 터질 때 고리를 따라 땅에서 바위가 솟았다가 가라앉는다 (0.6초)
    public sealed class GolemRockSpike : MonoBehaviour
    {
        private const float Rise = .1f, Hold = .28f, Sink = .22f;
        private SpriteRenderer sprite;
        private Vector2 ground;
        private float start, scale, tilt;

        public static void Spawn(Vector2 ground, Sprite sprite, float size, float delay)
        {
            if (sprite == null) return;
            var obj = new GameObject("Golem Rock Spike");
            var spike = obj.AddComponent<GolemRockSpike>();
            spike.ground = ground;
            spike.start = Time.time + delay;
            spike.scale = size / Mathf.Max(.01f, Mathf.Max(sprite.bounds.size.x, sprite.bounds.size.y));
            spike.tilt = Random.Range(-18f, 18f);
            spike.sprite = PersistentWorld.Networking.NetworkVisualRegistry.AddSprite(obj);
            spike.sprite.sprite = sprite;
            spike.sprite.flipX = Random.value < .5f;
            spike.sprite.sortingOrder = 1000 - Mathf.RoundToInt(ground.y * 100f); // 발 높이로 앞뒤 (플레이어와 같은 기준)
            spike.Update();
        }

        private void Update()
        {
            float t = Time.time - start;
            if (t < 0f) { sprite.enabled = false; return; }
            sprite.enabled = true;
            if (t > Rise + Hold + Sink) { Destroy(gameObject); return; }
            // 확 솟구쳤다가(살짝 넘치게) 잠시 버티고 땅속으로 들어간다
            float h = t < Rise ? Mathf.Sin(t / Rise * Mathf.PI * .5f) * 1.15f
                : t < Rise + Hold ? Mathf.Lerp(1.15f, 1f, (t - Rise) / .08f)
                : 1f - (t - Rise - Hold) / Sink;
            h = Mathf.Max(0f, h);
            transform.localScale = new Vector3(scale * Mathf.Lerp(.7f, 1f, Mathf.Min(1f, h)), scale * h, 1f);
            transform.rotation = Quaternion.Euler(0f, 0f, tilt);
            // 그림 아래쪽이 바닥에 닿게 (기준점이 어디든) 조금 묻힌 채로 솟는다
            transform.position = ground + Vector2.up * (-sprite.sprite.bounds.min.y * scale * h - .1f);
        }
    }

    // 땅 갈라짐: 마지막 내려찍기 때 중심에서 지그재그 균열이 쫙 뻗어 나가 잠시 남았다가 사라진다 (선 몇 개)
    public sealed class GolemCracks : MonoBehaviour
    {
        private const float Grow = .16f, Stay = 1.2f, Fade = .4f;
        private static Material material;
        private LineRenderer[] lines;
        private Vector3[][] paths;
        private float start;

        public static void Spawn(Vector2 center, float length, int count)
        {
            var obj = new GameObject("Golem Cracks");
            var cracks = obj.AddComponent<GolemCracks>();
            cracks.start = Time.time;
            cracks.lines = new LineRenderer[count];
            cracks.paths = new Vector3[count][];
            if (material == null) material = new Material(Shader.Find("Sprites/Default")) { name = "Golem Cracks" };
            float turn = Random.Range(0f, 360f);
            for (int i = 0; i < count; i++)
            {
                float angle = (turn + i * 360f / count + Random.Range(-14f, 14f)) * Mathf.Deg2Rad;
                Vector2 dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                Vector2 side = new Vector2(-dir.y, dir.x);
                float len = length * Random.Range(.7f, 1f);
                const int points = 7;
                var path = new Vector3[points];
                for (int p = 0; p < points; p++)
                {
                    float d = len * p / (points - 1);
                    float wobble = p == 0 ? 0f : Random.Range(-.35f, .35f) * Mathf.Min(1f, d);
                    path[p] = center + dir * d + side * wobble;
                }
                cracks.paths[i] = path;
                var lineObj = new GameObject("Crack");
                lineObj.transform.SetParent(obj.transform, false);
                LineRenderer line = PersistentWorld.Networking.NetworkVisualRegistry.AddLine(lineObj);
                line.sharedMaterial = material;
                line.useWorldSpace = true;
                line.numCornerVertices = 1;
                line.sortingOrder = -495; // 바닥 경고 위, 캐릭터 아래
                line.widthCurve = new AnimationCurve(new Keyframe(0f, .2f), new Keyframe(1f, .03f));
                cracks.lines[i] = line;
            }
            cracks.Update();
        }

        private void Update()
        {
            float t = Time.time - start;
            if (t > Grow + Stay + Fade) { Destroy(gameObject); return; }
            float grow = Mathf.Clamp01(t / Grow);
            float alpha = t < Grow + Stay ? 1f : 1f - (t - Grow - Stay) / Fade;
            // 갓 갈라질 때는 안쪽이 달아올라 붉게 빛나다가 어두운 틈으로 식는다
            Color hot = Color.Lerp(new Color(1f, .55f, .2f), new Color(.16f, .1f, .07f), Mathf.Clamp01(t / .6f));
            for (int i = 0; i < lines.Length; i++)
            {
                Vector3[] path = paths[i];
                int shown = Mathf.Max(2, Mathf.CeilToInt(grow * (path.Length - 1)) + 1);
                lines[i].positionCount = shown;
                for (int p = 0; p < shown; p++) lines[i].SetPosition(p, path[p]);
                lines[i].startColor = lines[i].endColor = new Color(hot.r, hot.g, hot.b, .9f * alpha);
            }
        }
    }

    // 전염 지대: 전염탄이 떨어진 자리에 남는 보라색 장판 (그림만. 피해·디버프는 보스가 틱마다 준다)
    // 경고 원과 같은 원 그림(온라인에서 그대로 보임) 두 겹 + 가장자리 선. 꿀렁이며 숨 쉬듯 진해졌다 옅어지고, 끝나기 1.5초 전부터 깜빡인다.
    public sealed class InfectionZone : MonoBehaviour
    {
        private const int Order = -499; // 바닥 경고 바로 위
        private static Material edgeMaterial;
        private SpriteRenderer fill, core;
        private LineRenderer edge;
        private Color color;
        private float start, life, radius;

        public float Radius => radius;
        public bool Alive => Time.time - start < life;
        public bool Contains(Vector2 point) => Alive && Vector2.Distance(point, transform.position) <= radius;

        public static InfectionZone Spawn(Vector2 center, float radius, float life, Color color)
        {
            var obj = new GameObject("Golem Infection Zone");
            obj.transform.position = center;
            var zone = obj.AddComponent<InfectionZone>();
            zone.color = color;
            zone.start = Time.time;
            zone.life = life;
            zone.radius = radius;
            zone.fill = zone.Disc("Fill", radius * 2f, Order);
            zone.core = zone.Disc("Core", radius * 1.2f, Order + 1);
            var edgeObj = new GameObject("Edge");
            edgeObj.transform.SetParent(obj.transform, false);
            zone.edge = PersistentWorld.Networking.NetworkVisualRegistry.AddLine(edgeObj);
            if (edgeMaterial == null) edgeMaterial = new Material(Shader.Find("Sprites/Default")) { name = "Infection Edge" };
            zone.edge.sharedMaterial = edgeMaterial;
            zone.edge.useWorldSpace = true;
            zone.edge.loop = true;
            zone.edge.widthMultiplier = .12f;
            zone.edge.sortingOrder = Order + 2;
            zone.edge.positionCount = 64;
            for (int i = 0; i < 64; i++)
            {
                float a = i * Mathf.PI * 2f / 64;
                zone.edge.SetPosition(i, center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius);
            }
            zone.Update();
            return zone;
        }

        private SpriteRenderer Disc(string name, float diameter, int order)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(transform, false);
            obj.transform.localScale = Vector3.one * diameter;
            var renderer = PersistentWorld.Networking.NetworkVisualRegistry.AddSprite(obj);
            renderer.sprite = BossTelegraph.CircleSprite;
            renderer.sortingOrder = order;
            return renderer;
        }

        private void Update()
        {
            float age = Time.time - start;
            if (age >= life) { Destroy(gameObject); return; }
            float grow = Mathf.Clamp01(age / .25f); // 터지며 빠르게 퍼진다
            float pulse = .5f + .5f * Mathf.Sin(age * 5f);
            float fade = Mathf.Clamp01((life - age) / .4f);
            bool ending = life - age < 1.5f;
            float blink = ending ? .5f + .5f * Mathf.Sin(age * 22f) : 1f;
            fill.transform.localScale = Vector3.one * radius * 2f * Mathf.Lerp(.4f, 1f, grow);
            core.transform.localScale = Vector3.one * radius * 2f * Mathf.Lerp(.25f, .55f + .1f * pulse, grow);
            fill.color = new Color(color.r, color.g, color.b, (.55f + .15f * pulse) * fade * Mathf.Lerp(.5f, 1f, blink));
            core.color = new Color(Mathf.Min(1f, color.r + .25f), color.g * .6f, Mathf.Min(1f, color.b + .1f), (.35f + .2f * pulse) * fade);
            edge.enabled = grow >= 1f;
            edge.startColor = edge.endColor = new Color(Mathf.Min(1f, color.r + .3f), Mathf.Min(1f, color.g + .3f), 1f, .9f * fade * blink);
            Bubbles(age, fade);
        }

        // 독이 끓는 거품: 그림 4개를 돌려 쓴다 (새로 만들지 않아 서버 부담이 거의 없다).
        // 하나씩 차례로 장판 안 아무 곳에서 부풀었다가 톡 터진다.
        private const int BubbleCount = 4;
        private const float BubbleLife = .8f;
        private SpriteRenderer[] bubbles;
        private float[] bubbleBorn;

        private void Bubbles(float age, float fade)
        {
            if (bubbles == null)
            {
                bubbles = new SpriteRenderer[BubbleCount];
                bubbleBorn = new float[BubbleCount];
                for (int i = 0; i < BubbleCount; i++)
                {
                    bubbles[i] = Disc("Bubble", .1f, Order + 3);
                    bubbleBorn[i] = Time.time - BubbleLife + i * BubbleLife / BubbleCount + .3f; // 터진 뒤 조금씩 어긋나게 시작
                }
            }
            for (int i = 0; i < BubbleCount; i++)
            {
                SpriteRenderer b = bubbles[i];
                float t = (Time.time - bubbleBorn[i]) / BubbleLife;
                if (t >= 1f)
                {
                    bubbleBorn[i] = Time.time;
                    b.transform.position = (Vector2)transform.position + Random.insideUnitCircle * radius * .8f;
                    t = 0f;
                }
                // 부풀다가(0~85%) 마지막에 확 커지며 사라진다 (톡)
                float size = t < .85f ? Mathf.Lerp(.12f, .42f, t / .85f) : Mathf.Lerp(.42f, .6f, (t - .85f) / .15f);
                float alpha = t < .85f ? .85f : Mathf.Lerp(.85f, 0f, (t - .85f) / .15f);
                b.transform.localScale = Vector3.one * size;
                b.color = new Color(Mathf.Min(1f, color.r + .35f), Mathf.Min(1f, color.g + .45f), 1f, alpha * fade);
            }
        }
    }

    // 조준 고리: 노린 자리 둘레에서 바깥부터 안쪽으로 조여 들어와, 다 조이면 발사된다 (남은 시간이 눈에 보인다)
    // 선 하나(48점)라 가볍다. 보스가 Center를 매 프레임 옮겨 대상을 따라가게 한다.
    public sealed class InfectionReticle : MonoBehaviour
    {
        private const int Points = 48;
        private static Material material;
        private LineRenderer line;
        private float start, duration, radius;
        private Color color;
        public Vector2 Center { get; set; }

        public static InfectionReticle Spawn(Vector2 center, float radius, float duration, Color color)
        {
            var obj = new GameObject("Infection Reticle");
            var reticle = obj.AddComponent<InfectionReticle>();
            reticle.Center = center;
            reticle.radius = radius;
            reticle.duration = Mathf.Max(.1f, duration);
            reticle.start = Time.time;
            reticle.color = color;
            reticle.line = PersistentWorld.Networking.NetworkVisualRegistry.AddLine(obj);
            if (material == null) material = new Material(Shader.Find("Sprites/Default")) { name = "Infection Reticle" };
            reticle.line.sharedMaterial = material;
            reticle.line.useWorldSpace = true;
            reticle.line.loop = true;
            reticle.line.positionCount = Points;
            reticle.line.sortingOrder = -497;
            reticle.Update();
            return reticle;
        }

        private void Update()
        {
            float t = Mathf.Clamp01((Time.time - start) / duration);
            if (Time.time - start > duration + 3f) { Destroy(gameObject); return; } // 주인이 사라졌을 때
            float r = radius * Mathf.Lerp(1.9f, 1f, t * t * (3f - 2f * t));
            line.widthMultiplier = Mathf.Lerp(.08f, .2f, t);
            float blink = .5f + .5f * Mathf.Sin(Time.time * Mathf.Lerp(6f, 24f, t));
            Color c = Color.Lerp(color, Color.white, .35f * blink * t);
            line.startColor = line.endColor = new Color(c.r, c.g, c.b, Mathf.Lerp(.5f, 1f, t));
            for (int i = 0; i < Points; i++)
            {
                float a = i * Mathf.PI * 2f / Points;
                line.SetPosition(i, Center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r);
            }
        }
    }

    // 독 폭발: 착탄 순간 가운데가 번쩍 부풀고, 보라색 독방울 8개가 사방으로 포물선을 그리며 튄다 (0.6초, 그림 9개)
    public sealed class InfectionSplash : MonoBehaviour
    {
        private const int Drops = 8;
        private const float Life = .6f;
        private SpriteRenderer flash;
        private SpriteRenderer[] drops;
        private Vector2[] targets;
        private Vector2 center;
        private float start, radius;
        private Color color;

        public static void Spawn(Vector2 center, float radius, Color color)
        {
            var obj = new GameObject("Infection Splash");
            obj.transform.position = center;
            var splash = obj.AddComponent<InfectionSplash>();
            splash.center = center;
            splash.radius = radius;
            splash.color = color;
            splash.start = Time.time;
            splash.flash = splash.Blob("Flash", 1450);
            splash.drops = new SpriteRenderer[Drops];
            splash.targets = new Vector2[Drops];
            for (int i = 0; i < Drops; i++)
            {
                splash.drops[i] = splash.Blob("Drop", 1500);
                float a = (i + Random.Range(-.3f, .3f)) * Mathf.PI * 2f / Drops;
                splash.targets[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius * Random.Range(.7f, 1.05f);
            }
            splash.Update();
        }

        private SpriteRenderer Blob(string name, int order)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(transform, false);
            var renderer = PersistentWorld.Networking.NetworkVisualRegistry.AddSprite(obj);
            renderer.sprite = BossTelegraph.CircleSprite;
            renderer.sortingOrder = order;
            return renderer;
        }

        private void Update()
        {
            float t = Mathf.Clamp01((Time.time - start) / Life);
            if (t >= 1f) { Destroy(gameObject); return; }
            // 가운데 번쩍임: 빠르게 부풀며 사라진다
            float f = Mathf.Clamp01(t / .4f);
            flash.transform.localScale = Vector3.one * radius * Mathf.Lerp(.6f, 2.2f, 1f - (1f - f) * (1f - f));
            flash.color = new Color(Mathf.Min(1f, color.r + .4f), Mathf.Min(1f, color.g + .5f), 1f, .8f * (1f - f));
            // 독방울: 바깥으로 날아가며 위로 솟았다 떨어진다
            float e = 1f - (1f - t) * (1f - t);
            for (int i = 0; i < Drops; i++)
            {
                Vector2 p = center + targets[i] * e + Vector2.up * (4f * .9f * t * (1f - t));
                drops[i].transform.position = p;
                drops[i].transform.localScale = Vector3.one * Mathf.Lerp(.42f, .2f, t);
                drops[i].color = new Color(color.r, color.g, color.b, t < .75f ? 1f : (1f - t) / .25f);
            }
        }
    }

    // 독방울 한 방울: 포탄에서 떨어져 잠깐 아래로 흐르다 사라진다
    public sealed class InfectionDrip : MonoBehaviour
    {
        private const float Life = .4f;
        private SpriteRenderer sprite;
        private Vector2 from;
        private float start, size;
        private Color color;

        public static void Spawn(Vector2 at, float size, Color color)
        {
            var obj = new GameObject("Infection Drip");
            var drip = obj.AddComponent<InfectionDrip>();
            drip.from = at;
            drip.size = size;
            drip.color = color;
            drip.start = Time.time;
            drip.sprite = PersistentWorld.Networking.NetworkVisualRegistry.AddSprite(obj);
            drip.sprite.sprite = BossTelegraph.CircleSprite;
            drip.sprite.sortingOrder = 1598;
            drip.Update();
        }

        private void Update()
        {
            float t = (Time.time - start) / Life;
            if (t >= 1f) { Destroy(gameObject); return; }
            transform.position = from + Vector2.down * (.7f * t * t);
            transform.localScale = new Vector3(size * (1f - .4f * t), size * (1f + .3f * t), 1f); // 떨어지며 길쭉해진다
            sprite.color = new Color(color.r, color.g, color.b, .9f * (1f - t));
        }
    }

    // 포물선 포탄: 대포 입구에서 높이 솟아올라 포물선을 그리며 목표 자리에 떨어진다 (그림만. 피해는 보스가 닿는 순간 준다)
    // 꼬리 선(LineRenderer)을 남겨 날아가는 길이 보인다. 온라인에서도 다른 그림·선처럼 그대로 보인다.
    public sealed class GolemArcShell : MonoBehaviour
    {
        private const int TrailPoints = 14;
        private static Material trailMaterial;
        private Vector2 from, to;
        private float start, flight, peak, spin, baseScale, lastPush, lastDrip, size;
        private LineRenderer trail;
        private SpriteRenderer glow; // 독탄: 포탄 뒤에서 일렁이는 보라 빛무리 (따로 둔 그림이라 포탄 크기·회전과 무관)
        private Color poisonColor;
        private bool poison;
        private readonly Vector3[] history = new Vector3[TrailPoints];
        private int filled;

        // poison: 빛무리를 두르고 날아가는 동안 독방울을 뚝뚝 떨어뜨린다
        public static void Spawn(Vector2 from, Vector2 to, float flight, float peak, Sprite sprite, float size, Color trailColor, bool poison = false)
        {
            var obj = new GameObject("Golem Arc Shell");
            var shell = obj.AddComponent<GolemArcShell>();
            shell.from = from;
            shell.to = to;
            shell.start = Time.time;
            shell.flight = Mathf.Max(.1f, flight);
            shell.peak = peak;
            shell.spin = Random.Range(-540f, 540f);
            shell.size = size;
            shell.poison = poison;
            shell.poisonColor = trailColor;
            shell.lastDrip = Time.time;
            if (poison)
            {
                var glowObj = new GameObject("Golem Shell Glow");
                shell.glow = PersistentWorld.Networking.NetworkVisualRegistry.AddSprite(glowObj);
                shell.glow.sprite = BossTelegraph.CircleSprite;
                shell.glow.sortingOrder = 1598;
            }
            var renderer = PersistentWorld.Networking.NetworkVisualRegistry.AddSprite(obj);
            renderer.sortingOrder = 1600; // 공중에 있으니 모든 것 위에
            if (sprite != null)
            {
                renderer.sprite = sprite;
                shell.baseScale = size / Mathf.Max(.01f, Mathf.Max(sprite.bounds.size.x, sprite.bounds.size.y));
            }
            else
            {
                renderer.sprite = CombatFeedback.Square;
                renderer.color = trailColor;
                shell.baseScale = size * .7f;
            }

            var trailObj = new GameObject("Trail");
            trailObj.transform.SetParent(obj.transform, false);
            shell.trail = PersistentWorld.Networking.NetworkVisualRegistry.AddLine(trailObj);
            if (trailMaterial == null) trailMaterial = new Material(Shader.Find("Sprites/Default")) { name = "Golem Shell Trail" };
            shell.trail.sharedMaterial = trailMaterial;
            shell.trail.useWorldSpace = true;
            shell.trail.numCapVertices = 2;
            shell.trail.sortingOrder = 1599;
            shell.trail.widthCurve = new AnimationCurve(new Keyframe(0f, .05f), new Keyframe(1f, size * .45f));
            shell.trail.colorGradient = new Gradient
            {
                colorKeys = new[] { new GradientColorKey(trailColor, 0f), new GradientColorKey(Color.Lerp(trailColor, Color.white, .5f), 1f) },
                alphaKeys = new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(.75f, 1f) }
            };
            shell.trail.positionCount = 0;
            shell.Update();
        }

        private void Update()
        {
            float t = Mathf.Clamp01((Time.time - start) / flight);
            Vector2 pos = Vector2.Lerp(from, to, t) + Vector2.up * (4f * peak * t * (1f - t));
            transform.position = pos;
            transform.rotation = Quaternion.Euler(0f, 0f, spin * t);
            // 꼭대기에서 살짝 작아졌다가 떨어지며 커져 원근감을 준다
            transform.localScale = Vector3.one * baseScale * Mathf.Lerp(1f, .8f, 4f * t * (1f - t));

            // 꼬리는 프레임 수가 아니라 시간 간격(0.03초)으로 점을 남긴다 (서버처럼 프레임이 빠른 곳에서도 길이가 같게)
            if (filled == 0 || Time.time - lastPush >= .03f)
            {
                for (int i = TrailPoints - 1; i > 0; i--) history[i] = history[i - 1];
                filled = Mathf.Min(TrailPoints, filled + 1);
                lastPush = Time.time;
            }
            history[0] = pos;
            trail.positionCount = filled;
            for (int i = 0; i < filled; i++) trail.SetPosition(i, history[filled - 1 - i]);

            if (poison)
            {
                float pulse = .5f + .5f * Mathf.Sin(Time.time * 18f);
                glow.transform.position = pos;
                glow.transform.localScale = Vector3.one * size * (1.5f + .25f * pulse);
                glow.color = new Color(Mathf.Min(1f, poisonColor.r + .2f), poisonColor.g, 1f, .45f + .2f * pulse);
                // 0.1초마다 한 방울 (한 번에 4개 정도만 남아 있다)
                if (Time.time - lastDrip >= .1f)
                {
                    lastDrip = Time.time;
                    InfectionDrip.Spawn(pos + Random.insideUnitCircle * size * .2f, size * .22f, poisonColor);
                }
            }

            if (t >= 1f) Destroy(gameObject);
        }

        private void OnDestroy()
        {
            if (glow != null) Destroy(glow.gameObject);
        }
    }

    // 낙석: 하늘에서 바위가 빙글 돌며 떨어져 바닥 경고 자리에 닿는다 (그림만. 피해는 보스가 닿는 순간 준다)
    public sealed class GolemFallingRock : MonoBehaviour
    {
        private const float Height = 7f;
        private Vector2 ground;
        private float start, fall, spin;

        public static void Spawn(Vector2 ground, float fall, Sprite sprite, float size)
        {
            var obj = new GameObject("Golem Falling Rock");
            var rock = obj.AddComponent<GolemFallingRock>();
            rock.ground = ground;
            rock.start = Time.time;
            rock.fall = Mathf.Max(.05f, fall);
            rock.spin = Random.Range(-360f, 360f);
            var renderer = PersistentWorld.Networking.NetworkVisualRegistry.AddSprite(obj);
            renderer.sortingOrder = 1600; // 공중에 있으니 모든 것 위에
            if (sprite != null)
            {
                renderer.sprite = sprite;
                obj.transform.localScale = Vector3.one * size / Mathf.Max(.01f, Mathf.Max(sprite.bounds.size.x, sprite.bounds.size.y));
            }
            else
            {
                renderer.sprite = CombatFeedback.Square;
                renderer.color = new Color(.45f, .42f, .38f);
                obj.transform.localScale = Vector3.one * size * .8f;
            }
            rock.Update();
        }

        private void Update()
        {
            float t = Mathf.Clamp01((Time.time - start) / fall);
            // 점점 빨라지며 떨어진다
            transform.position = ground + Vector2.up * Height * (1f - t * t);
            transform.rotation = Quaternion.Euler(0f, 0f, spin * t);
            if (t >= 1f) Destroy(gameObject);
        }
    }
}
