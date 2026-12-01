// 나무 뒤에 숨은 캐릭터 실루엣: 그림 모양을 한 가지 색으로 칠하되, 가리는 그림이 남긴 표시(스텐실 1) 위에만 그린다.
// 그래서 보이는 부분은 그대로, 가려진 부분만 색 윤곽으로 드러난다. 색·투명도는 SpriteRenderer.color로 준다.
Shader "PersistentWorld/Sprite Silhouette"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        [HideInInspector] _RendererColor ("RendererColor", Color) = (1,1,1,1)
        [HideInInspector] _Flip ("Flip", Vector) = (1,1,1,1)
        [PerRendererData] _AlphaTex ("External Alpha", 2D) = "white" {}
        [PerRendererData] _EnableExternalAlpha ("Enable External Alpha", Float) = 0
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
        Stencil
        {
            Ref 1
            Comp Equal
            Pass Keep
        }

        Pass
        {
        CGPROGRAM
            #pragma vertex SpriteVert
            #pragma fragment SilhouetteFrag
            #pragma target 2.0
            #pragma multi_compile_instancing
            #pragma multi_compile _ ETC1_EXTERNAL_ALPHA
            #include "UnitySprites.cginc"

            fixed4 SilhouetteFrag(v2f IN) : SV_Target
            {
                fixed a = SampleSpriteTexture(IN.texcoord).a;
                clip(a - .3);
                // 그림 색은 버리고 지정한 색 한 가지로 (IN.color = 렌더러 색)
                fixed4 c = fixed4(IN.color.rgb, IN.color.a);
                c.rgb *= c.a;
                return c;
            }
        ENDCG
        }
    }
}
