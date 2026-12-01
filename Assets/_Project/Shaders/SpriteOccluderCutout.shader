// 내 캐릭터를 가리는 나무 잎·큰 소품에 씌우는 스프라이트 셰이더 (기본 Sprites/Default와 같은 그림 + 원형 컷아웃).
// 캐릭터 주변 원 안쪽은 비우고, 가장자리는 도트 게임처럼 체크무늬(4x4 베이어 디더)로 점점 채운다.
// 원 위치·반지름은 OccluderCutout 스크립트가 전역 값(_PwaCutout)으로, 켜짐 정도(0~1)는 그림마다 _PwaFade로 준다.
Shader "PersistentWorld/Sprite Occluder Cutout"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        [MaterialToggle] PixelSnap ("Pixel snap", Float) = 0
        [HideInInspector] _RendererColor ("RendererColor", Color) = (1,1,1,1)
        [HideInInspector] _Flip ("Flip", Vector) = (1,1,1,1)
        [PerRendererData] _AlphaTex ("External Alpha", 2D) = "white" {}
        [PerRendererData] _EnableExternalAlpha ("Enable External Alpha", Float) = 0
        [PerRendererData] _PwaFade ("Cutout Fade", Float) = 0
        _PwaPixels ("Pixels Per Unit (dither grid)", Float) = 32
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "PreviewType"="Plane"
            "CanUseSpriteAtlas"="True"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        Blend One OneMinusSrcAlpha
        // 가리는 그림이 있는 픽셀에 표시(스텐실 1)를 남긴다: 뒤에 숨은 캐릭터 실루엣이 이 자리에만 그려진다
        Stencil
        {
            Ref 1
            Comp Always
            Pass Replace
        }

        Pass
        {
        CGPROGRAM
            #pragma vertex CutoutVert
            #pragma fragment CutoutFrag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ PIXELSNAP_ON
            #pragma multi_compile _ ETC1_EXTERNAL_ALPHA
            #include "UnitySprites.cginc"

            float4 _PwaCutout; // xy: 원 중심(월드), z: 반지름(월드 유닛)
            float _PwaFade;    // 0: 그대로, 1: 원이 다 뚫림
            float _PwaPixels;

            struct CutoutV2F
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 texcoord : TEXCOORD0;
                float2 world : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CutoutV2F CutoutVert(appdata_t IN)
            {
                v2f s = SpriteVert(IN);
                CutoutV2F o;
                UNITY_INITIALIZE_OUTPUT(CutoutV2F, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.vertex = s.vertex;
                o.color = s.color;
                o.texcoord = s.texcoord;
                o.world = mul(unity_ObjectToWorld, float4(IN.vertex.xyz, 1.0)).xy;
                return o;
            }

            // 4x4 베이어 행렬 (0~1): 같은 밝기라도 픽셀마다 문턱이 달라 체크무늬처럼 비워진다
            float Bayer4(float2 p)
            {
                p = p - 4.0 * floor(p / 4.0);
                int x = (int)p.x, y = (int)p.y;
                const float m[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
                return (m[y * 4 + x] + .5) / 16.0;
            }

            fixed4 CutoutFrag(CutoutV2F IN) : SV_Target
            {
                fixed4 c = SampleSpriteTexture(IN.texcoord) * IN.color;
                clip(c.a - .05); // 빈 픽셀은 그리지도, 스텐실을 남기지도 않는다
                c.rgb *= c.a;
                float radius = _PwaCutout.z;
                if (radius > 0.0 && _PwaFade > 0.0)
                {
                    float dist = distance(IN.world, _PwaCutout.xy);
                    // 0: 원 안쪽(다 비움) ~ 1: 원 밖(그대로). 반지름의 바깥 45%가 체크무늬로 섞이는 띠
                    float keep = saturate((dist - radius * .55) / (radius * .45));
                    keep = lerp(1.0, keep, _PwaFade);
                    // 그림 픽셀 격자에 맞춘 체크무늬 (픽셀 아트와 어긋나지 않게)
                    if (keep < 1.0 && keep <= Bayer4(floor(IN.world * _PwaPixels))) discard;
                }
                return c;
            }
        ENDCG
        }
    }
}
