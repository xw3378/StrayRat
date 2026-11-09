// @role 远景天际线：只吃颜色 + 雾 + 高度渐变的 Unlit 体块，用来在街区外围堆出「城市还在继续」的剪影。
// @usedby SRBlock（BuildSkyline）
//
// 为什么必须是 Unlit：
// 远景楼在 60~200 米外，雾已经把它们的明暗关系抹平了，Standard 材质受主光/环境光影响反而会在
// 背光面出现一块死黑、在受光面出现一条高光线 —— 那是「另一排可玩的楼」，不是背景。
// 这里只做两件事：给一个固定色，再按世界高度往上混到天空色，最后交给 fog 宏吞掉。
Shader "StrayRat/Skyline"
{
    Properties
    {
        _Color ("Base Color", Color) = (0.26, 0.22, 0.22, 1)
        _TopColor ("Top Color", Color) = (0.46, 0.36, 0.34, 1)
        _BottomY ("Gradient Bottom Y", Float) = -1
        _TopY ("Gradient Top Y", Float) = 26
    }

    SubShader
    {
        Tags { "Queue" = "Geometry" "RenderType" = "Opaque" "IgnoreProjector" = "True" }
        Cull Back
        ZWrite On

        Pass
        {
            Tags { "LightMode" = "ForwardBase" }

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            fixed4 _Color;
            fixed4 _TopColor;
            float _BottomY;
            float _TopY;

            struct appdata
            {
                float4 vertex : POSITION;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float h : TEXCOORD0;
                UNITY_FOG_COORDS(1)
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                float wy = mul(unity_ObjectToWorld, v.vertex).y;
                o.h = saturate((wy - _BottomY) / max(0.001, _TopY - _BottomY));
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 c = lerp(_Color, _TopColor, i.h);
                UNITY_APPLY_FOG(i.fogCoord, c);
                return c;
            }
            ENDCG
        }
    }

    FallBack Off
}
