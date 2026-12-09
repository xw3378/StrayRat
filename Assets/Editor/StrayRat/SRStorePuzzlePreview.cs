// @role 离线出图：把店内谜题（货架迷宫 / 熄灯店 / 杀虫剂 / 木箱台阶 / 双拉杆 / 易拉罐）各搭一份，
//        每份按「街面 / 高机位 / 鼠眼」三个机位渲染成 PNG，用来核对谜题在游戏里的实际样子。
// @calls SRStore SRStorePuzzle SRAutoDoor SRDuskSetup SRGrade
// @usedby 命令行：Tuanjie -batchmode -quit -executeMethod StrayRat.EditorTools.SRStorePuzzlePreview.Batch
//
// 注意：编辑器批处理里 MonoBehaviour 的 OnEnable / Update 不会跑（不是播放模式），
// 所以 SRStore 的店内坐标系、门的开合、谜题的搭建都得在这里手动做一遍 —— 这正是 SRStore.ApplyLayout
// 在运行时替我们做的那三件事。这里只搭「这一关要拍的那一间」，不碰其它店。
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace StrayRat.EditorTools
{
    public static class SRStorePuzzlePreview
    {
        private const string ScenePath = "Assets/Scenes/StrayRat.unity";
        private static string OutDir =>
            System.Environment.GetEnvironmentVariable("SR_OUT") ?? "/tmp/sr_puzzles";

        private const int W = 1600, H = 900;

        [MenuItem("Stray Rat/Render Store Puzzles (batch)", false, 23)]
        public static void Batch()
        {
            Directory.CreateDirectory(OutDir);

            List<SRStore> all = OpenSceneAndPrep();
            var autos = new List<SRStore>();
            var small = new List<SRStore>();
            foreach (SRStore s in all)
            {
                if (s == null) continue;
                if (s.IsAuto) autos.Add(s);
                else if (s.PuzzleCapable) small.Add(s);
                Debug.Log($"[SR] 店 #{s.StoreId} auto={s.IsAuto} capable={s.PuzzleCapable} "
                          + $"店宽 {s.UMax - s.UMin:F2} 店深 {s.VMax - s.VMin:F2} zone {s.ZoneV1 - s.ZoneV0:F2}");
            }

            // 超市 / 肉店按店宽分：宽的是超市（8.5 m），窄的是肉店（6.5 m）
            autos.Sort((a, b) => (b.UMax - b.UMin).CompareTo(a.UMax - a.UMin));
            SRStore market = autos.Count > 0 ? autos[0] : null;
            SRStore butcher = autos.Count > 1 ? autos[1] : null;

            Debug.Log($"[SR] 场景里的店 {all.Count} 间；超市 {(market != null ? market.StoreId : -1)}"
                      + $"，肉店 {(butcher != null ? butcher.StoreId : -1)}，可摆谜题的临街铺 {small.Count} 间");

            if (market == null || butcher == null || small.Count < 4)
            {
                Debug.LogError("[SR] 店不够，出图中止（需要超市 + 肉店 + 至少四间临街铺）");
                EditorApplication.Exit(1);
                return;
            }

            int s0 = small[0].StoreId, s1 = small[1].StoreId, s2 = small[2].StoreId, s3 = small[3].StoreId;

            // 六种谜题各一组。谜题组：0 = 街区 1，1 = 街区 2，2 = 街区 3；slot 0/1 = 奶酪店，slot 2 = 黏液店
            Demo("01_maze", market.StoreId, 0, 0);      // 货架迷宫（超市）
            Demo("02_staircase", s2, 0, 2);            // 木箱台阶
            Demo("03_spray", s1, 0, 1);                // 杀虫剂喷雾
            Demo("04_dark", butcher.StoreId, 1, 0);    // 熄灯店（肉店）
            Demo("05_cans", s1, 2, 1);                  // 易拉罐地面
            Demo("06_levers", s3, 2, 2);               // 双拉杆铁笼

            Debug.Log("[SR] 店内谜题出图完毕：" + OutDir);
            EditorApplication.Exit(0);
        }

        /// <summary>
        /// 重开场景 → 黄昏设置 → 把每间店的店内坐标系算出来。
        /// 编辑器里 SRStore.OnEnable 不跑，roomMin/roomMax 明明有值，UMin..VMax 却是全 0，
        /// 于是一个个都判成 PuzzleCapable=false。这里直接调它自己的 ComputeFrame。
        /// </summary>
        private static List<SRStore> OpenSceneAndPrep()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            SRDuskSetup.Apply(false);
            DynamicGI.UpdateEnvironment();

            var all = new List<SRStore>(Object.FindObjectsOfType<SRStore>());
            all.Sort((a, b) => a.StoreId.CompareTo(b.StoreId));

            MethodInfo compute = typeof(SRStore).GetMethod("ComputeFrame",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (compute == null) Debug.LogError("[SR] 找不到 SRStore.ComputeFrame");
            foreach (SRStore s in all)
            {
                if (s != null) compute?.Invoke(s, null);
            }
            Physics.SyncTransforms();
            return all;
        }

        /// <summary>搭一关的谜题 → 三个机位各拍一张。</summary>
        private static void Demo(string key, int storeId, int set, int slot)
        {
            List<SRStore> all = OpenSceneAndPrep();
            SRStore store = all.FirstOrDefault(s => s != null && s.StoreId == storeId);
            if (store == null)
            {
                Debug.LogWarning("[SR] " + key + "：找不到店 #" + storeId);
                return;
            }

            SRStorePuzzle.Kind kind = SRStorePuzzle.KindFor(set, slot);
            if (kind == SRStorePuzzle.Kind.None)
            {
                Debug.LogWarning("[SR] " + key + "：set " + set + " slot " + slot + " 没有谜题");
                return;
            }

            // 1) 开门：临街铺 = 门虚掩 32°；超市 / 肉店 = 自动门只滑开一条老鼠宽的缝
            var applyMode = typeof(SRStore).GetMethod("ApplyMode",
                BindingFlags.Instance | BindingFlags.NonPublic);
            applyMode?.Invoke(store, new object[] { SRStore.Mode.Cheese, true });
            if (store.IsAuto)
            {
                SRAutoDoor door = store.GetComponentInChildren<SRAutoDoor>(true);
                if (door != null) door.ForceOpen(true);
            }

            // 2) 放谜题：和 SRStore.RebuildPuzzle 的做法一致（同一颗种子 → 每台机器一模一样）
            var go = new GameObject("Puzzle_" + kind);
            go.transform.SetParent(store.transform, false);
            var puzzle = go.AddComponent<SRStorePuzzle>();
            puzzle.Build(store, kind, 7919 * (store.StoreId + 1));
            Physics.SyncTransforms();

            Debug.Log($"[SR] {key}：店 #{store.StoreId} 谜题 {kind}，宽 {store.UMax - store.UMin:F2} m，"
                      + $"深 {store.VMax - store.VMin:F2} m，终点 {puzzle.GoalWorld}");

            // 取景用「谜题自己的包围盒」而不是店内坐标：谜题摆在店里哪一处由种子决定，
            // 硬按店宽/店深算机位，很容易把镜头顶到墙里或者对着空货架。
            Bounds b = PuzzleBounds(puzzle.transform);
            if (kind == SRStorePuzzle.Kind.Maze)
            {
                // 迷宫：找那面封住过道的矮货架本身，从它「朝街」的一侧两米外看过去
                Transform wall = null;
                foreach (Transform t in puzzle.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name != "Shelf") continue;
                    wall = t; break;
                }
                if (wall != null)
                {
                    b = new Bounds(wall.position, Vector3.one * 0.1f);
                    foreach (Renderer r in wall.GetComponentsInChildren<Renderer>(true)) b.Encapsulate(r.bounds);
                }
            }

            // 机位落在「谜题靠近门口那一侧的边缘再往前 1.6 米」，而且始终留在店内：
            // 一旦退到门外，门框和墙就会挡在镜头前面（第一版就踩了这个坑）。
            if (kind == SRStorePuzzle.Kind.Levers)
            {
                // 双拉杆：拍「铁笼」本身 —— 栅栏后面那个够不到的瓶子才是这一关的题面
                foreach (Transform t in puzzle.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name != "Gate") continue;
                    b = new Bounds(t.position, Vector3.one * 0.1f);
                    foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true)) b.Encapsulate(r.bounds);
                    break;
                }
            }

            Vector2 cuv = store.ToUV(b.center);
            float depth = Mathf.Abs(Vector3.Dot(b.size, store.transform.forward));
            float camV = Mathf.Max(0.9f, cuv.y - depth * 0.5f - 1.6f);
            float camU = Mathf.Clamp(cuv.x, store.UMin + 0.5f, store.UMax - 0.5f);
            Vector3 lookAt = b.center;

            // ② 高机位：三个高度各拍一张，最后挑一张最能看清的
            if (kind == SRStorePuzzle.Kind.Staircase)
            {
                // 木箱台阶：从侧面看，台阶的「每格高 0.18」才看得出来；正面看只是一堵木箱墙
                float sideU = Mathf.Clamp(cuv.x - b.size.x * 0.5f - 1.7f, store.UMin + 0.5f, store.UMax - 0.5f);
                Shot(key + "_side", store.ToWorld(sideU, 1.15f, cuv.y + 0.2f),
                     new Vector3(b.center.x, store.transform.position.y + 0.55f, b.center.z), 58f);
            }

            foreach (float h in new[] { 1.20f, 1.85f, 2.50f })
            {
                Shot($"{key}_layout{Mathf.RoundToInt(h * 100)}", store.ToWorld(camU, h, camV), lookAt, 64f);
            }

            // ③ 鼠眼：同一个位置压到 0.24 米 —— 玩家真正看到的画面
            Shot(key + "_eye", store.ToWorld(camU, SRBuild.RatEyeHeight, camV),
                 new Vector3(lookAt.x, Mathf.Max(store.transform.position.y + 0.3f, lookAt.y - 0.1f), lookAt.z), 74f);
        }

        /// <summary>只拍双拉杆铁笼的几个候选机位（挑一张用作插图）。</summary>
        [MenuItem("Stray Rat/Render Lever Cage Only (batch)", false, 24)]
        public static void BatchLevers()
        {
            Directory.CreateDirectory(OutDir);
            List<SRStore> all = OpenSceneAndPrep();
            var small = all.Where(s => s != null && !s.IsAuto && s.PuzzleCapable).ToList();
            if (small.Count == 0) { EditorApplication.Exit(1); return; }
            SRStore store = small[3 < small.Count ? 3 : 0];

            var applyMode = typeof(SRStore).GetMethod("ApplyMode", BindingFlags.Instance | BindingFlags.NonPublic);
            applyMode?.Invoke(store, new object[] { SRStore.Mode.Cheese, true });

            var go = new GameObject("Puzzle_Levers");
            go.transform.SetParent(store.transform, false);
            var puzzle = go.AddComponent<SRStorePuzzle>();
            puzzle.Build(store, SRStorePuzzle.Kind.Levers, 7919 * (store.StoreId + 1));
            Physics.SyncTransforms();

            Bounds cage = new Bounds(puzzle.GoalWorld, Vector3.one * 0.1f);
            foreach (Transform t in puzzle.GetComponentsInChildren<Transform>(true))
            {
                if (t.name != "Gate") continue;
                foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true)) cage.Encapsulate(r.bounds);
                break;
            }

            Vector2 cuv = store.ToUV(cage.center);
            float mu = (store.UMin + store.UMax) * 0.5f;

            // a) 高位俯看：越过 0.9 米货架看整个 S 与笼子
            Shot("lever_a_320", store.ToWorld(mu, 3.20f, 0.9f),
                 new Vector3(cage.center.x, store.transform.position.y + 0.4f, cage.center.z), 62f);
            // b) 笼子正面、压到 0.55 米：栅栏后那瓶东西才是题面
            Shot("lever_b_gate", store.ToWorld(cuv.x, 0.55f, Mathf.Max(0.9f, cuv.y - 2.4f)),
                 new Vector3(cage.center.x, store.transform.position.y + 0.35f, cage.center.z), 58f);
            // c) 从笼子背后回看：栅栏在近处，S 货架在远处
            Shot("lever_c_back", store.ToWorld(cuv.x, 1.05f, Mathf.Min(store.VMax - 0.45f, cuv.y + 1.4f)),
                 new Vector3(cage.center.x, store.transform.position.y + 0.5f, cage.center.z), 62f);
            // d) 侧面：从笼子一侧看过去
            Shot("lever_d_side", store.ToWorld(cuv.x - 2.6f, 1.15f, cuv.y + 0.3f),
                 new Vector3(cage.center.x, store.transform.position.y + 0.45f, cage.center.z), 58f);

            Debug.Log("[SR] 铁笼候选机位已输出：" + OutDir);
            EditorApplication.Exit(0);
        }

        private static Bounds PuzzleBounds(Transform root)
        {
            var rs = root.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(root.position, Vector3.one);
            Bounds b = rs[0].bounds;
            foreach (Renderer r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        private static float LayoutY(SRStorePuzzle.Kind kind)
        {
            // 熄灯店的吊顶压到 2.3 米，机位再高就穿到黑板上面去了
            if (kind == SRStorePuzzle.Kind.Dark) return 1.35f;
            if (kind == SRStorePuzzle.Kind.Levers) return 2.30f;
            if (kind == SRStorePuzzle.Kind.Staircase) return 2.10f;
            if (kind == SRStorePuzzle.Kind.Maze) return 1.25f;
            return 1.55f;
        }

        private static void Shot(string name, Vector3 pos, Vector3 look, float fov)
        {
            var go = new GameObject("PreviewCam");
            var cam = go.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.fieldOfView = fov;
            cam.nearClipPlane = 0.02f;
            cam.farClipPlane = 300f;
            go.transform.position = pos;
            go.transform.rotation = Quaternion.LookRotation((look - pos).normalized, Vector3.up);
            go.AddComponent<SRGrade>();

            var rt = RenderTexture.GetTemporary(W, H, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();
            cam.Render();

            RenderTexture.active = rt;
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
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
