using System.Collections.Generic;
using UnityEngine;

namespace PersistentWorld.World
{
    // 골렘 페이즈 전환의 십자가 안전지대 연출. 판정은 BossController.InsideCross가 하고 이것은 보이기만 한다.
    // 안전한 곳은 십자가 모양뿐이라, 둥근 것(마법진·원형 빛·원형 충격파)은 하나도 쓰지 않고 십자가 테두리를 강조한다.
    // - 나타날 때: 크게 번쩍이던 십자가 테두리가 제자리로 줄어들며 십자가가 튀어나오고, 팔 끝마다 빛기둥이 솟는다.
    // - 기다리는 동안: 테두리가 숨 쉬듯 빛나고, 테두리 모양 빛이 바깥에서 십자가 경계로 조여 든다(경계를 짚어 준다).
    //   반짝이는 십자가 안에서만 피어오른다. 즉사기가 가까울수록 모두 빨라진다.
    // - 누군가 위에 서 있으면 십자가가 더 밝게 빛난다.
    // - 즉사기 순간(Shield): 십자가가 하얗게 번쩍이며 테두리가 한 번 크게 울린다.
    // 그림은 Resources/Boss의 SafeCross*.png라 온라인 클라이언트에서도 같은 모양으로 보인다.
    public sealed class SafeCrossEffect : MonoBehaviour
    {
        // 그림 기준 크기: 팔 끝까지 1.6칸, 팔 굵기 1칸 (SafeCross.png 128px / 32PPU)
        public const float ArtArmLength = 1.6f, ArtArmWidth = 1f;
        private const float Ppu = 32f, AppearTime = .55f;
        private const float TipDistance = 42f / Ppu;  // 팔 끝 보석 자리 (그림에서 가운데로부터 42px)
        private const int FloorOrder = -7590;          // 즉사기 어둠(-7650)보다 위라 어두워져도 밝게 보인다. 캐릭터보다는 아래
        private const int SparkOrder = 4500;           // 캐릭터 위, 즉사기 충격파(5000) 아래
        private const int MaxSparks = 16;              // 온라인 화면 정보는 한 번에 그림 300개까지라 적게 쓴다
        private const int PulseCount = 2;

        private sealed class Spark
        {
            public SpriteRenderer View;
            public Vector2 From;
            public float BornAt, Life, Rise, Sway, Size;
        }

        private sealed class Pulse
        {
            public SpriteRenderer View;
            public float BornAt = -1f;
        }

        private static Sprite crossSprite, edgeSprite, beamSprite, sparkSprite;

        private readonly List<Spark> sparks = new List<Spark>();
        private readonly List<Pulse> pulses = new List<Pulse>();
        private readonly List<SpriteRenderer> tipBeams = new List<SpriteRenderer>();
        private SpriteRenderer cross, edge, beam, flash;
        private Color tint;
        private Vector2 center;
        private float scale, bornAt, endsAt, nextSparkAt, nextPulseAt, shieldAt = -1f;

        // 누군가 십자가 위에 서 있으면 BossController가 매 프레임 true로 알려 준다
        public bool Occupied { get; set; }

        // armLength·armWidth가 그림 비율(1.6 : 1)과 다르면 그림이 판정과 어긋나므로 null을 돌려준다 (예전 막대로 대신 그린다)
        public static SafeCrossEffect Create(Vector2 center, float armLength, float armWidth, Color tint, float endsAt)
        {
            if (armLength <= 0f || Mathf.Abs(armWidth / armLength - ArtArmWidth / ArtArmLength) > .03f || !LoadSprites()) return null;
            var effect = new GameObject("Safe Cross").AddComponent<SafeCrossEffect>();
            effect.transform.position = center;
            effect.center = center;
            effect.tint = tint;
            effect.scale = armLength / ArtArmLength;
            effect.bornAt = Time.time;
            effect.endsAt = endsAt;

            effect.cross = effect.Create("Safe Cross Plate", crossSprite, center, FloorOrder);
            effect.edge = effect.Create("Safe Cross Edge", edgeSprite, center, FloorOrder + 1);
            for (int i = 0; i < PulseCount; i++)
            {
                var pulse = new Pulse { View = effect.Create("Safe Cross Pulse", edgeSprite, center, FloorOrder + 2) };
                pulse.View.enabled = false;
                effect.pulses.Add(pulse);
            }
            effect.beam = effect.Create("Safe Cross Beam", beamSprite, center, FloorOrder + 3);
            foreach (Vector2 dir in new[] { Vector2.right, Vector2.left, Vector2.up, Vector2.down })
                effect.tipBeams.Add(effect.Create("Safe Cross Tip Beam", beamSprite, center + dir * TipDistance * effect.scale, FloorOrder + 3));
            // 번쩍임도 십자가 모양 (둥근 빛을 쓰면 원 안이 다 안전한 줄 안다)
            effect.flash = effect.Create("Safe Cross Flash", edgeSprite, center, SparkOrder + 1);
            for (int i = 0; i < MaxSparks; i++)
            {
                var spark = new Spark { View = effect.Create("Safe Cross Spark", sparkSprite, center, SparkOrder) };
                spark.View.enabled = false;
                effect.sparks.Add(spark);
            }

            effect.Tick(Time.time);
            return effect;
        }

        // 즉사기 순간: 십자가가 하얗게 번쩍이며 테두리가 한 번 크게 울린다
        public void Shield()
        {
            if (shieldAt >= 0f) return;
            shieldAt = Time.time;
        }

        private void Update()
        {
            // 판정 쪽에서 치우지 못했을 때를 대비해 즉사기가 끝난 지 3초가 지나면 스스로 사라진다
            if (Time.time > endsAt + 3f) { Destroy(gameObject); return; }
            Tick(Time.time);
        }

        private void Tick(float now)
        {
            float age = now - bornAt;
            float remaining = Mathf.Max(0f, endsAt - now);
            float tension = Mathf.Clamp01(1f - remaining / 5f);           // 즉사기 5초 전부터 0 → 1
            float beat = Mathf.Sin(age * Mathf.Lerp(3.5f, 11f, tension)) * .5f + .5f;
            float appear = Mathf.Clamp01(age / AppearTime);
            float pop = BackOut(appear);                                   // 살짝 넘쳤다가 제자리로
            float bright = Occupied ? 1f : .85f;

            cross.transform.localScale = Vector3.one * scale * Mathf.Lerp(.25f, 1f, pop);
            cross.color = new Color(1f, 1f, 1f, appear * Mathf.Lerp(bright - .1f, bright, beat));

            // 테두리: 크기는 판정 그대로 두고 밝기만 숨 쉬듯 바뀐다 (경계가 흔들려 보이지 않게)
            edge.transform.localScale = cross.transform.localScale;
            edge.color = new Color(tint.r, tint.g, tint.b, appear * Mathf.Lerp(.55f, 1f, Occupied ? 1f : beat));

            float flicker = Mathf.Sin(age * 9.3f) * .5f + .5f;
            beam.transform.localScale = new Vector3(scale * (1f + .12f * flicker + .2f * tension), scale * appear * (1f + .08f * beat), 1f);
            beam.color = new Color(1f, 1f, 1f, appear * Mathf.Lerp(.45f, .8f, Mathf.Max(flicker * .6f, tension)));
            for (int i = 0; i < tipBeams.Count; i++)
            {
                // 팔 끝 기둥은 하나씩 엇갈려 반짝이며 십자가 네 끝을 짚어 준다
                float tipBeat = Mathf.Sin(age * Mathf.Lerp(4f, 10f, tension) - i * 1.57f) * .5f + .5f;
                float rise = Mathf.Clamp01((age - .1f * i) / AppearTime);
                tipBeams[i].transform.localScale = new Vector3(scale * .55f, scale * .5f * rise * (1f + .15f * tipBeat), 1f);
                tipBeams[i].color = new Color(tint.r, tint.g, tint.b, rise * Mathf.Lerp(.35f, .75f, tipBeat));
            }

            // 등장 번쩍임: 크게 그려진 십자가 테두리가 제자리로 줄어들며 사라진다
            float flashT = Mathf.Clamp01(age / .4f);
            flash.transform.localScale = Vector3.one * scale * Mathf.Lerp(1.8f, 1f, 1f - (1f - flashT) * (1f - flashT));
            flash.color = new Color(1f, 1f, 1f, .95f * (1f - flashT));

            // 조여 드는 테두리: 바깥에서 십자가 경계로 줄어들며 나타났다 사라진다. 즉사기가 가까울수록 자주
            if (age > AppearTime && now >= nextPulseAt)
            {
                nextPulseAt = now + Mathf.Lerp(1.3f, .45f, tension);
                foreach (Pulse p in pulses) if (p.BornAt < 0f) { p.BornAt = now; p.View.enabled = true; break; }
            }
            foreach (Pulse p in pulses) AnimatePulse(p, now);

            if (now >= nextSparkAt)
            {
                nextSparkAt = now + Mathf.Lerp(.11f, .045f, tension);
                Emit(now);
            }
            foreach (Spark spark in sparks) Animate(spark, now);

            if (shieldAt >= 0f) Shielding(now - shieldAt);
        }

        private void AnimatePulse(Pulse pulse, float now)
        {
            if (pulse.BornAt < 0f) return;
            const float life = .7f;
            float t = (now - pulse.BornAt) / life;
            if (t >= 1f) { pulse.BornAt = -1f; pulse.View.enabled = false; return; }
            float ease = 1f - (1f - t) * (1f - t);
            pulse.View.transform.localScale = Vector3.one * scale * Mathf.Lerp(1.45f, 1f, ease);
            float alpha = t < .25f ? t / .25f : 1f - (t - .25f) / .75f;
            pulse.View.color = new Color(tint.r, tint.g, tint.b, .8f * alpha);
        }

        private void Shielding(float age)
        {
            float t = Mathf.Clamp01(age / .5f);
            cross.color = Color.Lerp(Color.white, cross.color, t);
            edge.color = Color.Lerp(Color.white, edge.color, t);
            // 테두리가 한 번 크게 울렸다가 돌아온다 (모양은 그대로 십자가)
            flash.transform.localScale = Vector3.one * scale * Mathf.Lerp(1f, 1.35f, t);
            flash.color = new Color(1f, 1f, 1f, .95f * (1f - t));
        }

        // 십자가 위 아무 곳에서 반짝이가 피어올라 흔들리며 위로 사라진다
        private void Emit(float now)
        {
            Spark spark = null;
            foreach (Spark s in sparks) if (!s.View.enabled) { spark = s; break; }
            if (spark == null) return;
            float along = Random.Range(-ArtArmLength, ArtArmLength) * scale;
            float across = Random.Range(-ArtArmWidth * .5f, ArtArmWidth * .5f) * scale;
            spark.From = center + (Random.value < .5f ? new Vector2(along, across) : new Vector2(across, along));
            spark.BornAt = now;
            spark.Life = Random.Range(.8f, 1.3f);
            spark.Rise = Random.Range(.9f, 1.6f);
            spark.Sway = Random.Range(-.25f, .25f);
            spark.Size = Random.Range(.7f, 1.25f);
            spark.View.enabled = true;
        }

        private void Animate(Spark spark, float now)
        {
            if (!spark.View.enabled) return;
            float t = (now - spark.BornAt) / spark.Life;
            if (t >= 1f) { spark.View.enabled = false; return; }
            float ease = 1f - (1f - t) * (1f - t);
            spark.View.transform.position = spark.From + new Vector2(Mathf.Sin(t * 6f + spark.Sway * 10f) * spark.Sway, spark.Rise * ease);
            spark.View.transform.localScale = Vector3.one * spark.Size * (t < .2f ? t / .2f : 1f - (t - .2f) * .6f);
            float alpha = t < .15f ? t / .15f : 1f - (t - .15f) / .85f;
            spark.View.color = Color.Lerp(Color.white, tint, t) * new Color(1f, 1f, 1f, alpha);
        }

        private static float BackOut(float t)
        {
            const float s = 1.9f;
            t -= 1f;
            return t * t * ((s + 1f) * t + s) + 1f;
        }

        private SpriteRenderer Create(string name, Sprite sprite, Vector2 at, int order)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(transform, false);
            obj.transform.position = at;
            // 온라인 서버는 등록된 그림만 클라이언트에 보낸다. 그냥 AddComponent하면 클라이언트 화면에 십자가가 안 보인다.
            var view = PersistentWorld.Networking.NetworkVisualRegistry.AddSprite(obj);
            view.sprite = sprite;
            view.sortingOrder = order;
            return view;
        }

        private static bool LoadSprites()
        {
            if (crossSprite != null) return true;
            Texture2D crossTexture = Resources.Load<Texture2D>("Boss/SafeCross");
            Texture2D edgeTexture = Resources.Load<Texture2D>("Boss/SafeCrossEdge");
            Texture2D beamTexture = Resources.Load<Texture2D>("Boss/SafeCrossBeam");
            Texture2D sparkTexture = Resources.Load<Texture2D>("Boss/SafeCrossSpark");
            if (crossTexture == null || edgeTexture == null || beamTexture == null || sparkTexture == null) return false;
            crossSprite = Whole(crossTexture, new Vector2(.5f, .5f), "SafeCross");
            edgeSprite = Whole(edgeTexture, new Vector2(.5f, .5f), "SafeCrossEdge");
            beamSprite = Whole(beamTexture, new Vector2(.5f, 0f), "SafeCrossBeam"); // 발밑에서 위로 솟는다
            sparkSprite = Whole(sparkTexture, new Vector2(.5f, .5f), "SafeCrossSpark");
            return true;
        }

        private static Sprite Whole(Texture2D texture, Vector2 pivot, string name)
        {
            Sprite sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), pivot, Ppu, 0, SpriteMeshType.FullRect);
            sprite.name = name;
            return sprite;
        }
    }
}
