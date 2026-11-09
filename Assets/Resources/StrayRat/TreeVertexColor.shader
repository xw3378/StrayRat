// @role 树的材质：把顶点色当反照率（扫描件没有 UV，颜色全在顶点上）。
// @usedby SRTreeFactory
Shader "StrayRat/TreeVertexColor"
{
    Properties
    {
        _Color ("Tint", Color) = (1,1,1,1)
        _Smoothness ("Smoothness", Range(0, 1)) = 0.08
        _Saturation ("Saturation", Range(0, 2)) = 1.15
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows vertex:vert addshadow
        #pragma target 3.5

        struct Input
        {
            float4 vcol : COLOR;
        };

        fixed4 _Color;
        half _Smoothness;
        half _Saturation;

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.vcol = v.color;
        }

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            float3 c = IN.vcol.rgb * _Color.rgb;
            float lum = dot(c, float3(0.299, 0.587, 0.114));
            c = lerp(lum.xxx, c, _Saturation);

            o.Albedo = c;
            o.Metallic = 0;
            o.Smoothness = _Smoothness;
            o.Occlusion = 1;
        }
        ENDCG
    }

    FallBack "Diffuse"
}
