// @role 录「老鼠在店内谜题里真的走动」的实景 GIF：Play 模式下把谜题搭进指定店铺、
//        把老鼠送进去，用俯视跟随机位抓帧。走的是真碰撞、真 CharacterController。
// @calls SRStore SRStorePuzzle SRGame SRRole SRMover
// @usedby SR_PZ_KIND=maze Tuanjie -batchmode -executeMethod StrayRat.EditorTools.SRGifPuzzle.Run
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using MPBlocks.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StrayRat.EditorTools
{
    public static class SRGifPuzzle
    {
        public static void Run()
        {
            Directory.CreateDirectory("/tmp/gif");
            EditorSceneManager.OpenScene("Assets/Scenes/StrayRat.unity");
            EditorApplication.EnterPlaymode();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            string k = System.Environment.GetEnvironmentVariable("SR_PZ_KIND");
            if (string.IsNullOrEmpty(k)) return;
            Debug.Log("[PZ] autoboot kind=" + k);
            new GameObject("SRGifPuzzle").AddComponent<SRGifPuzzleRunner>().kinds = k;
        }
    }

    public sealed class SRGifPuzzleRunner : MonoBehaviour
    {
        public string kinds = "maze";

        private const int W = 720;
        private const int H = 405;
        private const int FPS = 25;

        private Camera cam;
        private RenderTexture rt;
        private Texture2D tex;
        private SRRole rat;
        private SRMover mover;
        private int frame;
        private bool recording;
        private string outDir;
        private Vector3 _fixedPos;
        private Vector3 _fixedLook;
        private Vector3 _goalPoint;
        private float _lookBlend;

        private IEnumerator Start()
        {
            yield return new WaitForSeconds(0.8f);

            SRGame.SinglePlayerRequested = true;
            NetBootstrap boot = FindObjectOfType<NetBootstrap>();
            if (boot != null) boot.StartServer();
            yield return new WaitForSeconds(1.5f);

            float dl = Time.realtimeSinceStartup + 25f;
            while (rat == null)
            {
                foreach (SRRole r in FindObjectsOfType<SRRole>())
                    if (r.IsRat && r.IsOwner) { rat = r; break; }
                if (Time.realtimeSinceStartup > dl)
                {
                    Debug.Log("[PZ] no rat - abort");
                    EditorApplication.Exit(1);
                    yield break;
                }
                yield return null;
            }
            mover = rat.GetComponent<SRMover>();
            yield return new WaitForSeconds(2f);

            MakeCamera();
            SRGifDrive.Active = true;

            foreach (string k in kinds.Split(','))
            {
                string kind = k.Trim();
                if (kind.Length == 0) continue;
                yield return RunOne(kind);
            }

            recording = false;
            Debug.Log("[PZ] done");
            yield return new WaitForSeconds(0.2f);
            EditorApplication.Exit(0);
        }

        private void MakeCamera()
        {
            var go = new GameObject("PzCam");
            cam = go.AddComponent<Camera>();
            cam.fieldOfView = 55f;
            cam.nearClipPlane = 0.02f;
            cam.farClipPlane = 200f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.04f, 0.05f, 0.07f);
            cam.depth = 50f;

            rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 4;
            rt.Create();
            cam.targetTexture = rt;
            tex = new Texture2D(W, H, TextureFormat.RGB24, false);
        }

        private void ShowBody()
        {
            bool isCat = rat != null && rat.IsCat;
            foreach (Transform t in rat.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "RatBody") t.gameObject.SetActive(!isCat);
                else if (t.name == "CatBody") t.gameObject.SetActive(isCat);
            }
        }

        private void Grab()
        {
            cam.Render();
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply(false);
            RenderTexture.active = null;
            File.WriteAllBytes(Path.Combine(outDir, "f" + frame.ToString("D4") + ".png"), tex.EncodeToPNG());
            frame++;
        }

        private void LateUpdate()
        {
            if (!recording || cam == null || rat == null) return;
            ShowBody();

            // 低机位后侧跟拍。_lookBlend 把视线往谜题终点拉一点：
            // 台阶只要跟住老鼠就够，拉杆 / 易拉罐 / 喷雾得让镜头里同时出现"题目本身"。
            Vector3 fwd = rat.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);

            Vector3 eye = rat.transform.position + Vector3.up * 1.05f - fwd * 1.45f + right * 0.35f;
            Vector3 aim = Vector3.Lerp(rat.transform.position + fwd * 0.6f, _goalPoint, _lookBlend);
            Vector3 look = aim + Vector3.up * 0.08f;
            cam.transform.position = eye;
            cam.transform.rotation = Quaternion.LookRotation(look - eye);

            if (frame % 10 == 0)
            {
                Vector3 vp = cam.WorldToViewportPoint(rat.transform.position);
                Debug.Log("[PZ] f" + frame + " rat=" + rat.transform.position.ToString("F2") + " vp=" + vp.ToString("F2"));
            }

            Grab();
        }

        private static void Call(object target, string method)
        {
            MethodInfo mi = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic);
            if (mi != null) mi.Invoke(target, null);
        }

        private IEnumerator RunOne(string kindName)
        {
            SRStorePuzzle.Kind kind = ParseKind(kindName);
            SRStore store = PickStore();
            if (store == null) { Debug.Log("[PZ] no store for " + kindName); yield break; }

            // 开门：老鼠才钻得进去
            var applyMode = typeof(SRStore).GetMethod("ApplyMode", BindingFlags.Instance | BindingFlags.NonPublic);
            applyMode?.Invoke(store, new object[] { SRStore.Mode.Cheese, true });

            // 清掉这家店原有的谜题，再按指定种类重建
            foreach (Transform t in store.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("Puzzle_")) Destroy(t.gameObject);
            yield return null;

            var go = new GameObject("Puzzle_" + kind);
            go.transform.SetParent(store.transform, false);
            var puzzle = go.AddComponent<SRStorePuzzle>();
            puzzle.Build(store, kind, 7919 * (store.StoreId + 1));
            Physics.SyncTransforms();
            yield return null;

            Bounds b = PuzzleBounds(puzzle.transform);
            Vector3 goal = puzzle.GoalWorld;

            // 台阶只跟老鼠；其余三种把视线往终点拉，让"题目"进画面。
            _goalPoint = goal;
            _lookBlend = 0f;   // 视线只跟老鼠：谜题本体靠"走近"进入画面，比强行扭镜头更自然

            // 起点：谜题区前沿中央（柜台之后），正对谜题走进去（这一段"走近题目"的过程本身就有戏）。
            Vector2 cuvb = store.ToUV(b.center);
            float startU = Mathf.Clamp(cuvb.x, store.UMin + 0.7f, store.UMax - 0.7f);
            Vector3 start = store.ToWorld(startU, 0.02f, store.ZoneV0 + 0.7f);
            start.y = store.transform.position.y + 0.02f;

            Vector3 toGoal = goal - start;
            toGoal.y = 0f;
            if (toGoal.sqrMagnitude < 0.01f) toGoal = store.transform.forward;
            float yaw = Mathf.Atan2(toGoal.x, toGoal.z) * Mathf.Rad2Deg;

            SRGifDrive.Yaw = yaw;
            mover.TeleportLocal(start, Quaternion.Euler(0f, yaw, 0f));
            SRGifDrive.MoveX = 0f;
            SRGifDrive.MoveY = 0f;
            SRGifDrive.Sprint = false;
            yield return new WaitForSeconds(0.25f);

            Debug.Log("[PZ] " + kind + " store=#" + store.StoreId
                      + " start=" + start.ToString("F2") + " goal=" + goal.ToString("F2")
                      + " bounds=" + b.center.ToString("F2") + "/" + b.size.ToString("F2"));

            outDir = "/tmp/gif/pz_" + kindName;
            Directory.CreateDirectory(outDir);
            frame = 0;
            recording = true;

            yield return Walk(puzzle, goal, 96);

            SRGifDrive.MoveX = 0f;
            SRGifDrive.MoveY = 0f;
            SRGifDrive.Sprint = false;
            for (int i = 0; i < 8; i++) yield return null;
            recording = false;
            yield return new WaitForSeconds(0.3f);
        }

        /// <summary>朝目标走；被货架顶住就横着挪一下再试（第一次进迷宫的摸索感）。</summary>
        private IEnumerator Walk(SRStorePuzzle puzzle, Vector3 goal, int maxFrames)
        {
            Vector3 last = rat.transform.position;
            int stuck = 0;
            int side = 1;

            for (int i = 0; i < maxFrames; i++)
            {
                Vector3 to = goal - rat.transform.position;
                to.y = 0f;
                if (to.magnitude < 0.5f) break;

                float want = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
                if (stuck > 12)
                {
                    // 顶住太久：偏 ±55° 试试侧门 / 过道
                    want += 55f * side;
                    if (i % 20 == 0) side = -side;
                }

                SRGifDrive.Yaw = Mathf.LerpAngle(SRGifDrive.Yaw, want, 0.25f);
                SRGifDrive.MoveY = 1f;
                SRGifDrive.MoveX = 0f;
                yield return null;

                if (i % 6 == 0)
                {
                    float moved = Vector3.Distance(rat.transform.position, last);
                    stuck = moved < 0.05f ? stuck + 6 : 0;
                    last = rat.transform.position;
                }
            }

            SRGifDrive.MoveY = 0f;
        }

        private static SRStorePuzzle.Kind ParseKind(string s)
        {
            switch (s)
            {
                case "maze": return SRStorePuzzle.Kind.Maze;
                case "mazehard": return SRStorePuzzle.Kind.MazeHard;
                case "stair": case "staircase": return SRStorePuzzle.Kind.Staircase;
                case "spray": return SRStorePuzzle.Kind.Spray1;
                case "spray2": return SRStorePuzzle.Kind.Spray2;
                case "spray3": return SRStorePuzzle.Kind.Spray3;
                case "dark": return SRStorePuzzle.Kind.Dark;
                case "cans": return SRStorePuzzle.Kind.NoisyHard;
                case "levers": return SRStorePuzzle.Kind.Levers;
                default: return SRStorePuzzle.Kind.Maze;
            }
        }

        private SRStore PickStore()
        {
            string want = System.Environment.GetEnvironmentVariable("SR_PZ_STORE");
            foreach (SRStore s in FindObjectsOfType<SRStore>())
            {
                if (s == null || s.IsAuto || !s.PuzzleCapable) continue;
                if (!string.IsNullOrEmpty(want) && s.StoreId.ToString() != want) continue;
                return s;
            }
            return null;
        }

        private static Bounds PuzzleBounds(Transform root)
        {
            var rs = root.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(root.position, Vector3.one);
            Bounds b = rs[0].bounds;
            foreach (Renderer r in rs) b.Encapsulate(r.bounds);
            return b;
        }
    }
}
