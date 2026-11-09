// @role 把场景调成黄昏：天空盒材质、太阳角度/色温、环境光三层、雾、相机 Clear Flags，并落盘。
// @calls Assets/Resources/StrayRat/DuskSky.shader
// @tune SunElevation:float:2-40:太阳仰角（度）
// @tune SunAzimuth:float:-180-180:太阳方位角（度，0=+Z）
// @tune SunIntensity:float:0-3:主光强度
// @tune FogDensity:float:0-0.05:雾浓度（指数平方）
//
// 为什么要在编辑器里落盘而不是全靠运行时：编辑状态下打开场景就该是黄昏，
// 不然「改完看不见变化」，等于没改。运行时 SRDusk 只兜相机与新 spawn 的玩家机位。
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace StrayRat.EditorTools
{
    public static class SRDuskSetup
    {
        private const string ScenePath = "Assets/Scenes/StrayRat.unity";
        private const string MatDir = "Assets/Art/Skybox";
        private const string MatPath = MatDir + "/DuskSky.mat";
        private const string SkyShader = "StrayRat/DuskSky";

        // ── 调色板／太阳位置：改这几个数就够了 ─────────────────────────
        // 仰角不能太低：玩法区被两三层楼夹着，太阳压到 10° 以下时光只落在楼顶，人站着的地方全在阴影里。
        // 方位角 8°：光从 -Z 侧（南边）斜着打过来，正好照亮北排店面的立面；
        // 菜单机位也在南边往北看，于是「看到的那一面」是亮的。168° 会把北排全打成剪影。
        private const float SunElevation = 16f;
        private const float SunAzimuth = 8f;
        private const float SunIntensity = 1.15f;
        private static readonly Color SunColor = new Color(1.00f, 0.68f, 0.44f);

        // 天光要比夜间亮一档：黄昏的阴影不是黑的，是被天光照亮的暖灰。
        private static readonly Color AmbientSky = new Color(0.42f, 0.39f, 0.52f);
        private static readonly Color AmbientEquator = new Color(0.54f, 0.42f, 0.38f);
        private static readonly Color AmbientGround = new Color(0.30f, 0.26f, 0.26f);
        private const float AmbientIntensity = 1.35f;

        private static readonly Color FogColor = new Color(0.54f, 0.41f, 0.38f);
        private const float FogDensity = 0.0060f;

        // 地平线以下那块天空的颜色：地面铺到 600 米，再远看到的就是它。
        // 必须和雾色同值，否则地平线上会出现一条「雾色地面 / 灰天空」的硬边。
        private static readonly Color SkyBelowHorizon = FogColor;

        // 地面：原来是 0.16 的近黑沥青 + 1 倍平铺，260 米一整张图 ⇒ 看成一片黑。
        private static readonly Color GroundTint = new Color(0.26f, 0.25f, 0.24f);
        private const float GroundTiling = 120f;
        private const float GroundSize = 60f;        // Plane 默认 10 米，×60 = 600 米

        [MenuItem("Stray Rat/Apply Dusk Lighting", false, 3)]
        public static void ApplyMenu()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Apply(true);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("[SR] 黄昏光照已应用到 " + ScenePath);
        }

        /// <summary>对当前已打开的场景套用黄昏设置；saveScene=true 会顺手存盘。</summary>
        public static void Apply(bool saveScene)
        {
            // ① 天空盒材质（没有就建，有就复用 —— 重复执行不会堆出一堆 .mat）
            Material sky = LoadOrCreateSkyMaterial();
            Vector3 sunDir = SunDirection();

            if (sky != null)
            {
                sky.SetVector("_SunDir", new Vector4(sunDir.x, sunDir.y, sunDir.z, 0f));
                sky.SetColor("_GroundColor", SkyBelowHorizon);
                EditorUtility.SetDirty(sky);
                RenderSettings.skybox = sky;
            }

            // ② 环境光：三层渐变而不是 Flat —— 天顶的冷蓝和地平线的暖橙要分开落在物体的上下面
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = AmbientSky;
            RenderSettings.ambientEquatorColor = AmbientEquator;
            RenderSettings.ambientGroundColor = AmbientGround;
            RenderSettings.ambientIntensity = AmbientIntensity;

            // ③ 雾：指数平方。远处楼体一点点化进地平线那层暖雾里，这是「有纵深」的主要来源
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = FogColor;
            RenderSettings.fogDensity = FogDensity;

            // ④ 反射：Standard 材质在没有反射探针时吃天空盒，窗玻璃能映出夕阳
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 1f;

            // ⑤ 主光
            Light sun = FindOrCreateSun();
            if (sun != null)
            {
                sun.type = LightType.Directional;
                sun.color = SunColor;
                sun.intensity = SunIntensity;
                sun.shadows = LightShadows.Soft;
                sun.shadowStrength = 0.82f;
                sun.transform.rotation = Quaternion.LookRotation(-sunDir, Vector3.up);
                EditorUtility.SetDirty(sun);
            }

            // ⑥ 相机：清屏色一律改成天空盒，否则永远看不到天；菜单机位顺手抬高视线
            foreach (Camera cam in Object.FindObjectsOfType<Camera>(true))
            {
                if (cam.clearFlags == CameraClearFlags.SolidColor)
                {
                    cam.clearFlags = CameraClearFlags.Skybox;
                    EditorUtility.SetDirty(cam);
                }

                if (cam.gameObject.name == "MenuCamera")
                {
                    Vector3 p = cam.transform.position;
                    cam.transform.rotation = Quaternion.LookRotation((SRBuild.MenuLook - p).normalized, Vector3.up);
                    EditorUtility.SetDirty(cam);
                }
            }

            // ⑦ 地面
            TuneGround();

            AssetDatabase.SaveAssets();

            if (saveScene)
            {
                EditorSceneManager.MarkAllScenesDirty();
            }
        }

        /// <summary>地面：提亮 + 平铺贴图 + 放大到雾里。</summary>
        public static void TuneGround()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Ground.mat");
            if (mat != null)
            {
                mat.color = GroundTint;
                if (mat.mainTexture != null) mat.mainTextureScale = new Vector2(GroundTiling, GroundTiling);
                EditorUtility.SetDirty(mat);
            }

            GameObject ground = GameObject.Find("Ground");
            if (ground != null)
            {
                ground.transform.localScale = new Vector3(GroundSize, 1f, GroundSize);
            }
        }

        private static Vector3 SunDirection()
        {
            float el = SunElevation * Mathf.Deg2Rad;
            float az = SunAzimuth * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(az) * Mathf.Cos(el), Mathf.Sin(el), Mathf.Cos(az) * Mathf.Cos(el)).normalized;
        }

        private static Material LoadOrCreateSkyMaterial()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            if (mat != null) return mat;

            Shader shader = Shader.Find(SkyShader);
            if (shader == null)
            {
                Debug.LogError("[SR] 找不到天空盒 shader：" + SkyShader);
                return null;
            }

            if (!AssetDatabase.IsValidFolder(MatDir))
            {
                AssetDatabase.CreateFolder("Assets/Art", "Skybox");
            }

            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, MatPath);
            Debug.Log("[SR] 生成天空盒材质：" + MatPath);
            return mat;
        }

        private static Light FindOrCreateSun()
        {
            foreach (Light l in Object.FindObjectsOfType<Light>(true))
            {
                if (l.type == LightType.Directional) return l;
            }

            var go = new GameObject("DuskSun");
            return go.AddComponent<Light>();
        }
    }
}
