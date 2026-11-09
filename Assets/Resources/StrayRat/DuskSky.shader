// @role 黄昏天空盒：地平线暖橙色带 → 中层灰紫 → 天顶深蓝，加低角度太阳辉光与一层被夕阳打亮的薄云。
// @usedby Assets/Editor/StrayRat/SRDuskSetup.cs（编辑器生成材质）、SRDusk.cs（运行时兜底）
// 用自建 shader 而不是 Skybox/Procedural：procedural 的太阳高度角、色带衰减是写死的，
// 调不出「太阳刚落到楼后面、地平线烧起来」这一段，而这个游戏的全部氛围都在这一段里。
Shader "StrayRat/DuskSky"
{
    Properties
    {
        _ZenithColor  ("天顶",   Color) = (0.10, 0.14, 0.25, 1)
        _MidColor     ("中层",   Color) = (0.46, 0.32, 0.40, 1)
        _HorizonColor ("地平线", Color) = (1.00, 0.60, 0.32, 1)
        _HazeColor    ("地平雾", Color) = (1.00, 0.70, 0.46, 1)
        _GroundColor  ("地平线以下", Color) = (0.12, 0.12, 0.14, 1)
        _SunColor     ("太阳",   Color) = (1.00, 0.82, 0.58, 1)
        _SunDir       ("太阳方向", Vector) = (0.24, 0.24, -0.94, 0)
        _CloudDark    ("云・背光", Color) = (0.16, 0.14, 0.21, 1)
        _CloudWarm    ("云・受光", Color) = (1.00, 0.64, 0.44, 1)
        _CloudAmount  ("云量", Range(0, 1)) = 0.55
        _HorizonGlow  ("地平辉光强度", Range(0, 2)) = 1.0
        _SkyLift      ("整体提亮", Range(0, 2)) = 1.0
    }

    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off
        ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            fixed4 _ZenithColor;
            fixed4 _MidColor;
            fixed4 _HorizonColor;
            fixed4 _HazeColor;
            fixed4 _GroundColor;
            fixed4 _SunColor;
            float4 _SunDir;
            fixed4 _CloudDark;
            fixed4 _CloudWarm;
            float  _CloudAmount;
            float  _HorizonGlow;
            float  _SkyLift;

            struct appdata { float4 vertex : POSITION; };
            struct v2f { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.dir = v.vertex.xyz;
                return o;
            }

            float hash21 (float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float vnoise (float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = hash21(i);
                float b = hash21(i + float2(1, 0));
                float c = hash21(i + float2(0, 1));
                float d = hash21(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float fbm (float2 p)
            {
                float s = 0.0, a = 0.5;
                for (int i = 0; i < 4; i++)
                {
                    s += a * vnoise(p);
                    p *= 2.03;
                    a *= 0.5;
                }
                return s;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float3 dir = normalize(i.dir);
                float3 sunDir = normalize(_SunDir.xyz);
                float y = dir.y;

                // ① 三层天光渐变：地平线最暖，往上迅速转向灰紫，再转向深蓝
                float3 sky = _HorizonColor.rgb;
                sky = lerp(sky, _MidColor.rgb,    smoothstep(0.00, 0.30, y));
                sky = lerp(sky, _ZenithColor.rgb, smoothstep(0.20, 0.92, y));

                // 地平线以下压暗成一块中性底，避免出现「天空翻下去」的镜像感
                sky = lerp(sky, _GroundColor.rgb, smoothstep(0.02, -0.10, y));

                // ② 太阳：圆盘 + 两级辉光（贴地平线时辉光拉长成一条烧起来的带）
                float sd = dot(dir, sunDir);
                float disc  = smoothstep(0.9992, 0.9998, sd);
                float glow1 = pow(saturate(sd), 8.0)  * 0.55;
                float glow2 = pow(saturate(sd), 90.0) * 0.90;
                float lowSun = 1.0 - smoothstep(0.10, 0.55, sunDir.y);   // 太阳越低，辉光越铺开
                float3 sunTerm = _SunColor.rgb * (disc * 3.0 + glow2 + glow1 * (0.6 + lowSun * 1.4));
                sky += sunTerm;

                // ③ 贴着地平线的一层暖雾，朝向太阳那一侧更浓
                float2 d2 = normalize(float2(dir.x, dir.z) + 1e-5);
                float2 s2 = normalize(float2(sunDir.x, sunDir.z) + 1e-5);
                float side = saturate(dot(d2, s2) * 0.5 + 0.5);
                float haze = exp(-abs(y) * 6.5) * (0.25 + 0.75 * pow(side, 2.0));
                sky = lerp(sky, _HazeColor.rgb, saturate(haze * 0.45 * _HorizonGlow));

                // ④ 薄云：把方向投影到水平面算 fbm，靠近天顶自然收敛；朝阳侧被染成暖色
                float up = max(y, 0.10);
                float2 cuv = dir.xz / up * 0.55;
                cuv += float2(_Time.y * 0.004, _Time.y * 0.0016);
                float c = fbm(cuv * 1.6) * 0.68 + fbm(cuv * 4.3) * 0.32;
                float mask = smoothstep(0.04, 0.22, y) * (1.0 - smoothstep(0.55, 1.0, y) * 0.45);
                float cl = smoothstep(0.54, 0.80, c) * mask * _CloudAmount;
                float warmth = pow(saturate(sd * 0.5 + 0.5), 4.0);
                float3 cloudCol = lerp(_CloudDark.rgb, _CloudWarm.rgb, warmth * 0.9);
                sky = lerp(sky, cloudCol, cl * 0.80);

                return fixed4(sky * _SkyLift, 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
