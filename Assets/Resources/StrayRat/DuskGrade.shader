// @role 全屏调色：暖高光 / 冷暗部 + 轻微对比 + 暗角 + 极淡颗粒。没有后处理包，所以自己做一遍。
// @usedby SRGrade.cs（挂在每台相机上）
// 为什么在近似 sRGB 层做：线性空间里直接压对比会把夜景压成死黑，暗角也会失去过渡。
Shader "Hidden/StrayRat/DuskGrade"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _Vignette ("暗角强度", Range(0, 1)) = 0.30
        _Contrast ("对比", Range(0.5, 1.5)) = 1.06
        _Warmth ("暖度", Range(0, 1)) = 0.55
        _Grain ("颗粒", Range(0, 0.1)) = 0.012
    }

    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float _Vignette;
            float _Contrast;
            float _Warmth;
            float _Grain;

            float hash12 (float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            fixed4 frag (v2f_img i) : SV_Target
            {
                float3 c = tex2D(_MainTex, i.uv).rgb;

                // 转到近似 sRGB 再调，避免线性空间里压对比直接死黑
                float3 g = pow(max(c, 1e-5), 1.0 / 2.2);

                // 分离色调：高光偏暖（夕阳），暗部偏冷（天空反射）
                float luma = dot(g, float3(0.299, 0.587, 0.114));
                float3 warm = float3(1.045, 1.005, 0.945);
                float3 cool = float3(0.955, 0.985, 1.055);
                float3 tint = lerp(cool, warm, smoothstep(0.10, 0.75, luma));
                g *= lerp(float3(1, 1, 1), tint, _Warmth);

                // 对比 + 轻微提亮暗部（让阴影里的细节不至于糊成一块）
                g = (g - 0.5) * _Contrast + 0.5;
                g += (1.0 - smoothstep(0.0, 0.35, luma)) * 0.012;

                // 暗角
                float2 d = i.uv - 0.5;
                float v = 1.0 - smoothstep(0.34, 0.78, length(d) * 1.42) * _Vignette;
                g *= v;

                // 颗粒（按 8bit 量化后再加，避免被抖动抹平）
                g += (hash12(i.uv * _ScreenParams.xy + _Time.y * 91.7) - 0.5) * _Grain;

                return fixed4(pow(saturate(g), 2.2), 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
