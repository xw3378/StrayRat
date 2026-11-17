// @role 离线出图：把场景按黄昏设置渲染成 PNG，用来在不开编辑器窗口的情况下核对画面。
// @calls SRDuskSetup.Apply
// @usedby 命令行：Tuanjie -batchmode -executeMethod StrayRat.EditorTools.SRDuskPreview.Batch
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace StrayRat.EditorTools
{
    public static class SRDuskPreview
    {
        private const string ScenePath = "Assets/Scenes/StrayRat.unity";
        private static string OutDir =>
            System.Environment.GetEnvironmentVariable("SR_OUT") ?? "/tmp/sr_dusk";

        [MenuItem("Stray Rat/Render Dusk Preview (batch)", false, 20)]
        public static void Batch()
        {
            Directory.CreateDirectory(OutDir);

            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            SRDuskSetup.Apply(false);

            // 场景体检：洋红 / 丢脚本 是「几何没导进来」最早的两个信号
            int renderers = 0, nullMat = 0, missingScript = 0;
            foreach (Renderer r in Object.FindObjectsOfType<Renderer>(true))
            {
                renderers++;
                if (r.sharedMaterial == null) nullMat++;
            }
            foreach (GameObject go in Object.FindObjectsOfType<GameObject>(true))
            {
                foreach (MonoBehaviour mb in go.GetComponents<MonoBehaviour>())
                {
                    if (mb == null) missingScript++;
                }
            }

            // 天空盒 → 环境探针：不刷新的话第一帧吃的是上一份 SH
            DynamicGI.UpdateEnvironment();

            Debug.Log($"[SR] 体检：renderer {renderers}，空材质 {nullMat}，missing script {missingScript}，" +
                      $"skybox {(RenderSettings.skybox != null ? RenderSettings.skybox.name : "null")}");

            // 01 与场景里的 MenuCamera 同机位同参数
            Shot("01_menu", new Vector3(30f, 26f, -58f), SRBuild.MenuLook, 55f);
            // 玩家站在主街西端沿街看 —— 机位就是老鼠眼高（24 公分），这几张是「玩家真正看到的画面」
            Shot("02_street", new Vector3(-6f, SRBuild.RatEyeHeight, -1.5f), new Vector3(45f, 0.85f, -1f), 72f);
            // 店面前：招牌、雨棚、窗
            Shot("03_facade", new Vector3(6f, SRBuild.RatEyeHeight, -2.5f), new Vector3(24f, 2.2f, 9f), 72f);
            // 屋顶之上顺街看纵深（原来 11 米高正好落在楼体里，拍出来是墙内视角）
            Shot("04_skyline", new Vector3(8f, 19f, -2f), new Vector3(78f, 4f, 0f), 58f);
            // 俯视检查街区布局
            Shot("05_top", new Vector3(47f, 78f, -14f), new Vector3(47f, 0f, -5f), 60f);
            // 出生点视角
            Shot("06_spawn", new Vector3(-8f, SRBuild.RatEyeHeight, -1.5f), new Vector3(30f, 0.75f, 2f), 72f);
            // 店面正视（机位在人行道上，地面已抬高 16 公分）
            Shot("07_storefront", new Vector3(18f, SRBlock.CurbHeight + SRBuild.RatEyeHeight, -7f),
                 new Vector3(19f, 1.5f, 9f), 72f);
            // 后巷：储物间的门、垃圾箱、背立面
            Shot("08_alley", new Vector3(40f, SRBuild.RatEyeHeight, -21f), new Vector3(14f, 0.6f, -23f), 72f);
            // 奶酪近景：看它是不是平躺的、有没有贴地、有多大。机位同样是鼠眼高。
            // （原来的机位正对着一棵行道树的树干，整张图被树占满，奶酪在画外 —— 换到侧后方斜看。）
            Shot("10_cheese", new Vector3(13.15f, SRBlock.CurbHeight + SRBuild.RatEyeHeight, -6.75f),
                 new Vector3(12f, 0.19f, -5.4f), 62f);
            // 街道尽头的灭点：远景天际线有没有把「空天」填住
            Shot("12_horizon", new Vector3(96f, 1.9f, -1.2f), new Vector3(220f, 9f, 4f), 72f);

            ShotShops();
            ShotCheese();

            // 两位主角的实际尺寸：老鼠 30 公分、猫 42 公分，站在人行道上做参照
            ShotCharacters();

            // 诊断用：把剔除方向翻过来再拍一张。
            // 某面墙在正常图里没有、在这张里出现 ⇒ 这面墙的绕序反了（单面几何的通病）。
            GL.invertCulling = true;
            Shot("09_inv", new Vector3(-6f, SRBuild.RatEyeHeight, -1.5f), new Vector3(45f, 0.85f, -1f), 72f);
            GL.invertCulling = false;

            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[SR] 预览已输出到 " + OutDir);
        }

        /// <summary>
        /// 把玩家预制体摆两个人上去（一直老鼠、一只猫），拍一张尺寸对照图。
        ///
        /// 为什么需要它：角色只在自己的屏幕上「亲身」出现，编辑器里的场景是空的 ——
        /// 「猫是不是只比老鼠高一点」这件事没有任何其它可核对的地方。
        /// </summary>
        private static void ShotCharacters()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/CMPlayer.prefab");
            if (prefab == null)
            {
                Debug.LogWarning("[SR] 找不到 CMPlayer.prefab，跳过角色对照图");
                return;
            }

            var rat = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            rat.transform.position = new Vector3(20.0f, SRBlock.CurbHeight, -6.2f);
            rat.transform.rotation = Quaternion.Euler(0f, 205f, 0f);
            rat.transform.Find("RatBody").gameObject.SetActive(true);
            rat.transform.Find("CatBody").gameObject.SetActive(false);

            var cat = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            cat.transform.position = new Vector3(21.1f, SRBlock.CurbHeight, -6.9f);
            cat.transform.rotation = Quaternion.Euler(0f, 160f, 0f);
            cat.transform.Find("RatBody").gameObject.SetActive(false);
            cat.transform.Find("CatBody").gameObject.SetActive(true);

            Shot("11_characters", new Vector3(20.35f, 0.42f, -4.25f), new Vector3(20.6f, 0.20f, -6.6f), 62f);

            Object.DestroyImmediate(rat);
            Object.DestroyImmediate(cat);
        }

        /// <summary>
        /// 两间可进入的店：街上正视、店里看向里、店里回头看门口。
        /// 这三张是「门到底通不通」和「货架上的东西像不像」的唯一判据 ——
        /// 光看代码里有没有 Box 是分辨不出「门被堵住」的。
        /// </summary>
        private static void ShotShops()
        {
            float mx = (SRBlock.Market.x + SRBlock.Market.y) * 0.5f;
            float bx = (SRBlock.Butcher.x + SRBlock.Butcher.y) * 0.5f;
            float eye = SRBlock.CurbHeight + SRBuild.RatEyeHeight;

            Shot("20_market_street", new Vector3(mx, eye, 1.6f), new Vector3(mx, 1.35f, 6.6f), 72f);
            Shot("21_market_door", new Vector3(mx, eye, 4.0f), new Vector3(mx, 1.25f, 6.6f), 72f);
            Shot("22_market_in", new Vector3(mx, 1.35f, 8.1f), new Vector3(mx, 1.05f, 14.6f), 72f);
            Shot("23_market_out", new Vector3(mx, 1.35f, 12.4f), new Vector3(mx, 1.20f, 6.2f), 72f);

            // 自动门：关着 / 开着各一张。站位就是玩家走到门口的位置。
            var doors = Object.FindObjectsOfType<SRAutoDoor>();
            if (doors.Length > 0)
            {
                foreach (var d in doors) d.ForceOpen(false);
                Shot("27_door_closed", new Vector3(mx, eye, 3.9f), new Vector3(mx, 1.10f, 6.6f), 72f);
                foreach (var d in doors) d.ForceOpen(true);
                Shot("28_door_open", new Vector3(mx, eye, 3.9f), new Vector3(mx, 1.10f, 6.6f), 72f);
                Shot("29_door_open_in", new Vector3(mx + 1.1f, eye + 0.6f, 5.2f), new Vector3(mx, 1.10f, 6.6f), 72f);
                foreach (var d in doors) d.ForceOpen(false);
            }
            else
            {
                Debug.LogWarning("[SR] 场景里没有 SRAutoDoor，自动门没生成？");
            }

            Shot("24_butcher_street", new Vector3(bx, eye, 1.6f), new Vector3(bx, 1.35f, 6.6f), 72f);
            Shot("25_butcher_in", new Vector3(bx, 1.35f, 8.1f), new Vector3(bx, 1.15f, 14.6f), 72f);
            Shot("26_butcher_counter", new Vector3(bx - 1.7f, 0.85f, 9.6f), new Vector3(bx + 1.3f, 1.00f, 10.8f), 62f);

            // 普通街边铺面：整条街底层都该是透明玻璃门，但只有超市和肉店能进去。
            // 这几张就是判据 —— 玻璃后面看得见货架，门上有把手和门槛石，撞上去却进不了。
            Shot("30_shops_row", new Vector3(2.5f, eye, 2.2f), new Vector3(14f, 1.45f, 9f), 74f);
            Shot("31_shops_close", new Vector3(6.5f, eye, 2.3f), new Vector3(6.5f, 1.55f, 9f), 48f);
            Shot("32_shops_south", new Vector3(47f, eye + 0.15f, 0.6f), new Vector3(26f, 1.55f, 7.4f), 66f);
        }

        /// <summary>
        /// 奶酪落位：一只老鼠走过来看到的近景 + 一张贴着地面斜拍的放大图。
        /// 第二张是关键 —— 只有把镜头压到地面高度，「浮在半空」和「啃进石板」才会露出差别。
        /// </summary>
        private static void ShotCheese()
        {
            var cheese = GameObject.Find("Cheese_1");
            if (cheese == null)
            {
                Debug.LogWarning("[SR] 场景里没有 Cheese_1，跳过奶酪近景");
                return;
            }

            Vector3 c = cheese.transform.position;

            // 鼠眼高度、从街心走过来看
            Shot("33_cheese_near", c + new Vector3(0.95f, 0.24f, -1.25f), c + new Vector3(0f, 0.02f, 0f), 62f);

            // 贴地斜拍：镜头只比奶酪底高 12 公分，影子 / 缝隙一眼就看出来
            Shot("34_cheese_ground", c + new Vector3(0.62f, 0.12f, -0.72f), c + new Vector3(0f, 0.04f, 0f), 55f);

            // 俯视：看底面贴不贴地
            Shot("35_cheese_top", c + new Vector3(0.35f, 0.62f, -0.42f), c + new Vector3(0f, 0.05f, 0f), 50f);
        }

        /// <summary>
        /// 诊断：把自动门那棵树的每个节点（局部位置 / 局部缩放 / 世界包围盒）打出来。
        /// 「门扇大得离谱」这种问题在图上只能看到一根柱子，看不出是哪一层缩放错了。
        /// </summary>
        [MenuItem("Stray Rat/Probe Auto Doors (batch)", false, 21)]
        public static void Probe()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var doors = Object.FindObjectsOfType<SRAutoDoor>();
            Debug.Log("[PROBE] 自动门 " + doors.Length + " 樘");
            foreach (var d in doors)
            {
                Debug.Log("[PROBE] door at " + d.transform.position.ToString("F3")
                          + " travel=" + d.travel + " hw=" + d.halfWidth);
                foreach (Transform t in d.GetComponentsInChildren<Transform>(true))
                {
                    var r = t.GetComponent<Renderer>();
                    string b = "-";
                    if (r != null)
                    {
                        Bounds wb = r.bounds;
                        b = "wb=" + wb.min.ToString("F2") + ".." + wb.max.ToString("F2");
                    }
                    Debug.Log("[PROBE]   " + t.name
                              + " localPos=" + t.localPosition.ToString("F3")
                              + " localScale=" + t.localScale.ToString("F3")
                              + " lossy=" + t.lossyScale.ToString("F3")
                              + " " + b);
                }
            }

            // 画面上那根柱子到底是什么：沿视线打一条射线，按距离列出所有命中
            var origin = new Vector3(24.25f, 0.40f, 5.9f);
            var dir = (new Vector3(24.25f, 1.10f, 9f) - origin).normalized;
            foreach (RaycastHit h in Physics.RaycastAll(origin, dir, 12f))
            {
                Debug.Log("[PROBE] hit " + h.collider.name + " @ " + h.distance.ToString("F2")
                          + " point=" + h.point.ToString("F2"));
            }
            EditorApplication.Exit(0);
        }

        /// <summary>
        /// 诊断：每块奶酪的「根节点高度 / 视觉包围盒底面 / 脚下地面高度」三个数一起打出来。
        /// 「奶酪看着像埋进地里」在图上分不清是根节点太低、还是模型轴心没对齐，
        /// 只有把这三个数并排放，才知道该修哪一个。
        /// </summary>
        [MenuItem("Stray Rat/Probe Cheese (batch)", false, 22)]
        public static void ProbeCheese()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var cheeses = Object.FindObjectsOfType<SRCheese>();
            Debug.Log("[PROBE] 奶酪 " + cheeses.Length + " 块");
            foreach (var c in cheeses)
            {
                Physics.SyncTransforms();
                Vector3 root = c.transform.position;

                float minY = float.MaxValue, maxY = float.MinValue;
                foreach (Renderer r in c.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null || !r.enabled) continue;
                    minY = Mathf.Min(minY, r.bounds.min.y);
                    maxY = Mathf.Max(maxY, r.bounds.max.y);
                }

                float ground = float.NaN;
                float best = float.NegativeInfinity;
                foreach (RaycastHit h in Physics.RaycastAll(root + Vector3.up * 0.6f, Vector3.down, 3f))
                {
                    if (h.normal.y < 0.7f) continue;
                    // 跳过奶酪自己身上的碰撞体，否则量到的是它自己的顶面
                    if (h.collider.transform.IsChildOf(c.transform)) continue;
                    // 和 SnapToSurface 一致：取脚下最高的那个水平面（人行道 vs 车行道会同时命中）
                    if (h.point.y > best) { best = h.point.y; ground = h.point.y; }
                }

                Debug.Log("[PROBE] " + c.name
                          + " rootY=" + root.y.ToString("F3")
                          + " visualMinY=" + minY.ToString("F3")
                          + " visualMaxY=" + maxY.ToString("F3")
                          + " groundY=" + ground.ToString("F3")
                          + " bottomGap=" + (minY - ground).ToString("F3"));
            }
            EditorApplication.Exit(0);
        }

        private static void Shot(string name, Vector3 pos, Vector3 look, float fov)
        {
            const int w = 1600, h = 900;

            var go = new GameObject("PreviewCam");
            var cam = go.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.fieldOfView = fov;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 600f;
            go.transform.position = pos;
            go.transform.rotation = Quaternion.LookRotation((look - pos).normalized, Vector3.up);

            // 和运行时保持一致：同一套全屏调色
            go.AddComponent<SRGrade>();

            var rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;

            // 渲染两次：第一帧的天空盒反射/环境探针还没就绪
            cam.Render();
            cam.Render();

            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;

            string path = Path.Combine(OutDir, name + ".png");
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Debug.Log("[SR] 出图 " + path);

            cam.targetTexture = null;
            RenderTexture.ReleaseTemporary(rt);
            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(go);
        }
    }
}
