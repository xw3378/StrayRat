// @role 录四种「机制」的实景 GIF（第二版机位）：
//         shelf  = 超市货架迷宫
//         dark   = 熄灯肉店（只看得见脚下的气味线）
//         levers = 双拉杆铁笼（A → 六秒内跑到 B → 笼门开）
//         cat    = 猫听见脚步时扩散的雷达环
//        机位用「绳式跟随」：相机踩在老鼠**刚走过的**路径上后退 1.2–1.6 m，
//        所以永远待在空地里，不会被货架 / 柜台 / 墙切成一片黑。
//        SR_MECH_PROBE=clip 只拍 4 个时刻 × 3 个候选机位做对比，不录整段。
// @calls SRStore SRStorePuzzle SRGame SRRole SRMover SRRat SRCatBot SRCat SRCheese
// @usedby SR_MECH=shelf,levers Tuanjie -batchmode -projectPath <copy> -executeMethod StrayRat.EditorTools.SRGifMech2.Run
using System;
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
    public static class SRGifMech2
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
            string c = Environment.GetEnvironmentVariable("SR_MECH2");
            if (string.IsNullOrEmpty(c)) return;
            string probe = Environment.GetEnvironmentVariable("SR_MECH_PROBE");
            Debug.Log("[M2] autoboot clip=" + c + " probe=" + (probe ?? "-"));
            var r = new GameObject("SRGifMech2").AddComponent<SRGifMech2Runner>();
            r.clips = c;
            r.probe = !string.IsNullOrEmpty(probe);
        }
    }

    public sealed class SRGifMech2Runner : MonoBehaviour
    {
        public string clips = "shelf";
        public bool probe;

        private const int W = 720;
        private const int H = 405;

        private Camera cam;
        private RenderTexture rt;
        private Texture2D tex;
        private SRRole rat;
        private SRMover mover;
        private SRRat ratComp;
        private SRStore store;
        private SRStorePuzzle puzzle;
        private int frame;
        private bool recording;
        private string outDir;

        // 绳式机位：相机在老鼠走过的路径上倒退 back 米、抬 h 米，看向 lookUp。
        private float _h = 1.25f, _back = 1.30f, _fov = 62f, _lookUp = 0.14f, _lead = 0.25f;
        private readonly List<Vector3> _trail = new List<Vector3>();

        // 候选机位（探针用）
        private static readonly float[][] Cands =
        {
            new[] { 1.15f, 1.25f, 62f, 0.12f },
            new[] { 1.80f, 1.55f, 56f, 0.10f },
            new[] { 2.60f, 1.05f, 52f, 0.06f },
        };

        private static readonly float[][] CatCands =
        {
            new[] { 1.30f, 1.75f, 60f },
            new[] { 2.10f, 1.20f, 55f },
            new[] { 0.95f, 2.30f, 52f },
        };

        private bool _catCam;
        private bool _useFixed;
        private Vector3 _fixedPos, _fixedLook;

        private int[] _marks = { 30, 70, 110, 150 };

        private IEnumerator Start()
        {
            Time.captureFramerate = 20;
            yield return new WaitForSeconds(0.8f);

            SRGame.SinglePlayerRequested = true;
            NetBootstrap boot = FindObjectOfType<NetBootstrap>();
            if (boot != null) boot.StartServer();
            yield return new WaitForSeconds(1.5f);

            float dl = Time.realtimeSinceStartup + 30f;
            while (rat == null)
            {
                foreach (SRRole r in FindObjectsOfType<SRRole>())
                    if (r.IsRat && r.IsOwner) { rat = r; break; }
                if (Time.realtimeSinceStartup > dl)
                {
                    Debug.Log("[M2] no rat - abort");
                    EditorApplication.Exit(1);
                    yield break;
                }
                yield return null;
            }
            mover = rat.GetComponent<SRMover>();
            ratComp = rat.GetComponent<SRRat>();
            yield return new WaitForSeconds(2f);

            // 猫的 SkinnedMeshRenderer 在 batchmode 里 bounds 是 0×0×0（动画还没跑过一次蒙皮），
            // 于是 isVisible=false、整只猫被视锥剔除 —— 探针里绕它拍一圈全是空地就是这个原因。
            foreach (SkinnedMeshRenderer smr in FindObjectsOfType<SkinnedMeshRenderer>(true))
                smr.updateWhenOffscreen = true;

            MakeCamera();
            SRGifDrive.Active = true;

            foreach (string c in clips.Split(','))
            {
                string clip = c.Trim();
                if (clip.Length == 0) continue;
                if (clip == "shelf") yield return ClipShelf();
                else if (clip == "dark") yield return ClipDark();
                else if (clip == "levers") yield return ClipLevers();
                else if (clip == "cat") yield return ClipCat();
            }

            recording = false;
            SRGifDrive.Active = false;
            Debug.Log("[M2] done");
            yield return new WaitForSeconds(0.2f);
            EditorApplication.Exit(0);
        }

        private void MakeCamera()
        {
            var go = new GameObject("Mech2Cam");
            cam = go.AddComponent<Camera>();
            cam.fieldOfView = _fov;
            cam.nearClipPlane = 0.02f;
            cam.farClipPlane = 200f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.03f, 0.04f, 0.05f);
            cam.depth = 50f;
            cam.allowHDR = true;
            cam.gameObject.AddComponent<SRGrade>();   // 游戏里的黄昏调色，不然录出来比玩家看到的暗一档

            rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 4;
            rt.Create();
            cam.targetTexture = rt;
            tex = new Texture2D(W, H, TextureFormat.RGB24, false);
        }

        private void ShowBody()
        {
            if (rat == null) return;
            bool isCat = rat.IsCat;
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
        }

        private void Shot(string name)
        {
            cam.Render();
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply(false);
            RenderTexture.active = null;
            File.WriteAllBytes(Path.Combine(outDir, name + ".png"), tex.EncodeToPNG());
        }

        private void LateUpdate()
        {
            if (!recording || cam == null) return;
            ShowBody();
            RatPos();
            frame++;

            if (probe)
            {
                if (Array.IndexOf(_marks, frame) < 0) return;
                for (int i = 0; i < Cands.Length; i++)
                {
                    if (_catCam)
                    {
                        _catH = CatCands[i][0]; _catBack = CatCands[i][1]; _catFov = CatCands[i][2];
                        cam.fieldOfView = _catFov;
                        CatCam();
                    }
                    else
                    {
                        _h = Cands[i][0]; _back = Cands[i][1]; _fov = Cands[i][2]; _lookUp = Cands[i][3];
                        cam.fieldOfView = _fov;
                        RopeCam();
                    }
                    Shot("c" + i + "_" + frame.ToString("D4"));
                }
                return;
            }

            if (_useFixed)
            {
                cam.transform.position = _fixedPos;
                cam.transform.rotation = Quaternion.LookRotation(_fixedLook - _fixedPos);
            }
            else if (_catCam) CatCam();
            else RopeCam();
            Grab();
        }

        private void RatPos()
        {
            if (rat == null) return;
            Vector3 p = rat.transform.position;
            if (_trail.Count == 0 || Vector3.Distance(p, _trail[_trail.Count - 1]) > 0.04f)
                _trail.Add(p);
        }

        /// <summary>沿走过的路径往回数 back 米 —— 那个点必定是空地。</summary>
        private Vector3 RopePoint(float back)
        {
            if (_trail.Count == 0) return rat.transform.position;
            float acc = 0f;
            Vector3 prev = _trail[_trail.Count - 1];
            for (int i = _trail.Count - 2; i >= 0; i--)
            {
                Vector3 cur = _trail[i];
                float d = Vector3.Distance(prev, cur);
                if (acc + d >= back)
                {
                    float t = d > 0.0001f ? (back - acc) / d : 0f;
                    return Vector3.Lerp(prev, cur, t);
                }
                acc += d;
                prev = cur;
            }
            return _trail[0];
        }

        private void RopeCam()
        {
            if (rat == null) return;
            Vector3 fwd = rat.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            fwd.Normalize();

            Vector3 baseP = RopePoint(_back);
            Vector3 eye = baseP + Vector3.up * _h;
            Vector3 look = rat.transform.position + fwd * _lead + Vector3.up * _lookUp;
            cam.transform.position = eye;
            cam.transform.rotation = Quaternion.LookRotation(look - eye);
        }

        // ── 场景准备 ───────────────────────────────────────────────

        private IEnumerator EnsureStore(SRStore s)
        {
            if (s == null) { Debug.Log("[M2] no store"); EditorApplication.Exit(1); yield break; }
            store = s;

            var applyMode = typeof(SRStore).GetMethod("ApplyMode", BindingFlags.Instance | BindingFlags.NonPublic);
            applyMode?.Invoke(store, new object[] { SRStore.Mode.Cheese, true });
            yield return null;

            foreach (Transform t in store.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("Puzzle_")) Destroy(t.gameObject);
            yield return null;
        }

        private IEnumerator BuildPuzzle(SRStorePuzzle.Kind kind, int seed)
        {
            var go = new GameObject("Puzzle_" + kind);
            go.transform.SetParent(store.transform, false);
            puzzle = go.AddComponent<SRStorePuzzle>();
            puzzle.Build(store, kind, seed);
            Physics.SyncTransforms();
            yield return null;
        }

        private void ParkCatBots()
        {
            foreach (SRCatBot b in FindObjectsOfType<SRCatBot>())
                if (b != null) b.enabled = false;
        }

        private void PlaceRat(Vector3 pos, float yaw)
        {
            SRGifDrive.Yaw = yaw;
            SRGifDrive.MoveX = 0f;
            SRGifDrive.MoveY = 0f;
            SRGifDrive.Sprint = false;
            mover.TeleportLocal(pos, Quaternion.Euler(0f, yaw, 0f));
            _trail.Clear();
            // 起点先铺一小段「身后」的路径：第一帧相机就不会贴在老鼠身上 /
            // 正对着鼻子前的货架端头（探针里前三帧各有一大块墙，就是这里造成的）。
            Vector3 back = -(Quaternion.Euler(0f, yaw, 0f) * Vector3.forward);
            _trail.Add(pos + back * 1.6f);
            _trail.Add(pos + back * 0.8f);
            _trail.Add(pos);
        }

        private static float YawTo(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            return Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        }

        // ── 格子 A* （同第一版） ───────────────────────────────────

        private List<Vector3> PlanPath(Bounds b, Vector3 from, Vector3 to, float cell)
        {
            Vector2 f = store.ToUV(from), t = store.ToUV(to);
            float u0 = store.UMin + cell * 0.6f, u1 = store.UMax - cell * 0.6f;
            float v0 = Mathf.Max(store.ZoneV0, Mathf.Min(f.y, t.y) - 0.6f);
            float v1 = Mathf.Min(store.ZoneV1, Mathf.Max(f.y, t.y) + 0.6f);

            int cols = Mathf.Max(2, Mathf.FloorToInt((u1 - u0) / cell) + 1);
            int rows = Mathf.Max(2, Mathf.FloorToInt((v1 - v0) / cell) + 1);

            float du = cols > 1 ? (u1 - u0) / (cols - 1) : 0f;
            float dv = rows > 1 ? (v1 - v0) / (rows - 1) : 0f;

            var blocked = new bool[cols, rows];
            for (int c = 0; c < cols; c++)
            for (int r = 0; r < rows; r++)
                blocked[c, r] = Occupied(store.ToWorld(u0 + du * c, 0.40f, v0 + dv * r), cell);

            int sc = Mathf.Clamp(Mathf.RoundToInt((f.x - u0) / Mathf.Max(0.001f, du)), 0, cols - 1);
            int sr = Mathf.Clamp(Mathf.RoundToInt((f.y - v0) / Mathf.Max(0.001f, dv)), 0, rows - 1);
            int gc = Mathf.Clamp(Mathf.RoundToInt((t.x - u0) / Mathf.Max(0.001f, du)), 0, cols - 1);
            int gr = Mathf.Clamp(Mathf.RoundToInt((t.y - v0) / Mathf.Max(0.001f, dv)), 0, rows - 1);
            blocked[sc, sr] = false;
            blocked[gc, gr] = false;

            int n = cols * rows;
            var prev = new int[n];
            for (int i = 0; i < n; i++) prev[i] = -2;
            var q = new Queue<int>();
            int start = sr * cols + sc;
            prev[start] = -1;
            q.Enqueue(start);

            int goalIdx = gr * cols + gc;
            bool found = false;
            while (q.Count > 0)
            {
                int cur = q.Dequeue();
                if (cur == goalIdx) { found = true; break; }
                int cc = cur % cols, rr = cur / cols;
                for (int k = 0; k < 4; k++)
                {
                    int nc = cc + (k == 0 ? 1 : k == 1 ? -1 : 0);
                    int nr = rr + (k == 2 ? 1 : k == 3 ? -1 : 0);
                    if (nc < 0 || nc >= cols || nr < 0 || nr >= rows) continue;
                    if (blocked[nc, nr]) continue;
                    int ni = nr * cols + nc;
                    if (prev[ni] != -2) continue;
                    prev[ni] = cur;
                    q.Enqueue(ni);
                }
            }

            var pts = new List<Vector3>();
            if (!found)
            {
                Debug.Log("[M2] no path, straight line");
                pts.Add(to);
                return pts;
            }

            var cells = new List<int>();
            for (int i = goalIdx; i >= 0 && i < n; i = prev[i])
            {
                cells.Add(i);
                if (prev[i] < 0) break;
            }
            cells.Reverse();

            for (int i = 0; i < cells.Count; i++)
            {
                if (i % 2 == 1 && i != cells.Count - 1) continue;
                int c = cells[i] % cols, r = cells[i] / cols;
                pts.Add(store.ToWorld(u0 + du * c, 0.02f, v0 + dv * r));
            }
            pts[pts.Count - 1] = new Vector3(to.x, store.transform.position.y + 0.02f, to.z);
            return pts;
        }

        private static bool Occupied(Vector3 p, float cell)
        {
            Vector3 half = new Vector3(cell * 0.34f, 0.26f, cell * 0.34f);
            Collider[] hits = Physics.OverlapBox(p, half, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            foreach (Collider h in hits)
            {
                if (h == null) continue;
                if (h.transform.root.GetComponentInChildren<SRRole>() != null) continue;
                if (h.GetComponentInParent<SRCheese>() != null) continue;
                if (h.GetComponentInParent<SRCatBot>() != null) continue;
                if (h.isTrigger) continue;
                Bounds cb = h.bounds;
                if (cb.max.y < p.y - 0.16f) continue;
                return true;
            }
            return false;
        }

        // ── 走位 ──────────────────────────────────────────────────

        private IEnumerator FollowPath(List<Vector3> pts, bool sprint, int maxFrames)
        {
            int idx = 0;
            int stuck = 0;
            Vector3 last = rat.transform.position;

            for (int i = 0; i < maxFrames && idx < pts.Count; i++)
            {
                Vector3 to = pts[idx] - rat.transform.position;
                to.y = 0f;
                if (to.magnitude < 0.45f) { idx++; continue; }

                float want = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
                if (stuck > 8) want += 60f * ((stuck / 8) % 2 == 0 ? 1f : -1f);

                SRGifDrive.Yaw = Mathf.LerpAngle(SRGifDrive.Yaw, want, 0.30f);
                SRGifDrive.MoveY = 1f;
                SRGifDrive.MoveX = 0f;
                SRGifDrive.Sprint = sprint;
                yield return null;

                if (i % 5 == 0)
                {
                    float moved = Vector3.Distance(rat.transform.position, last);
                    stuck = moved < 0.05f ? stuck + 5 : 0;
                    last = rat.transform.position;
                }
            }

            SRGifDrive.MoveY = 0f;
            SRGifDrive.Sprint = false;
        }

        private IEnumerator Idle(int frames)
        {
            SRGifDrive.MoveY = 0f;
            for (int i = 0; i < frames; i++) yield return null;
        }

        private void Begin(string dir)
        {
            // 气味线是上一段（熄灯店）留下的 UI 痕迹：不关掉，它会跟着出现在之后的每一段里
            // —— 拉杆 A 那段左下角那条黄线就是它。每段开拍前统一收掉。
            FieldInfo scent = typeof(SRRat).GetField("_scent", BindingFlags.Instance | BindingFlags.NonPublic);
            LineRenderer line = scent?.GetValue(ratComp) as LineRenderer;
            if (line != null) line.gameObject.SetActive(false);

            outDir = dir;
            Directory.CreateDirectory(outDir);
            frame = 0;
            recording = true;
        }

        private IEnumerator End()
        {
            recording = false;
            yield return new WaitForSeconds(0.2f);
        }

        // ── 片段 1：超市货架迷宫 ────────────────────────────────────

        private IEnumerator ClipShelf()
        {
            SRStore market = null;
            foreach (SRStore s in FindObjectsOfType<SRStore>())
                if (s != null && s.IsAuto && s.IsMarket) { market = s; break; }
            if (market == null) { Debug.Log("[M2] no market"); yield break; }

            yield return EnsureStore(market);
            yield return BuildPuzzle(SRStorePuzzle.Kind.Maze, 4241);
            ParkCatBots();

            Vector3 goal = puzzle.GoalWorld;
            Bounds b = PuzzleBounds(puzzle.transform);

            _h = 1.80f; _back = 1.55f; _fov = 58f; _lookUp = 0.10f;
            cam.fieldOfView = _fov;
            _marks = new[] { 32, 72, 110, 145 };

            Vector2 g = market.ToUV(goal);
            Vector3 start = market.ToWorld(Mathf.Clamp(g.x, market.UMin + 1.2f, market.UMax - 1.2f),
                                           0.02f, market.ZoneV0 + 0.55f);
            start.y = market.transform.position.y + 0.02f;

            var path = PlanPath(b, start, goal, 0.30f);
            Debug.Log("[M2] shelf path pts=" + path.Count + " start=" + start.ToString("F2") + " goal=" + goal.ToString("F2"));

            PlaceRat(start, YawTo(start, path.Count > 0 ? path[0] : goal));
            yield return new WaitForSeconds(0.25f);

            Begin("/tmp/gif/m2_" + (probe ? "probe_shelf" : "shelf") + (probe ? "" : ""));

            yield return Idle(8);
            yield return FollowPath(path, false, 200);
            yield return Idle(12);

            yield return End();
            Debug.Log("[M2] shelf frames=" + frame);
        }

        // ── 片段 2：熄灯肉店 ────────────────────────────────────────

        private IEnumerator ClipDark()
        {
            SRStore butcher = null;
            foreach (SRStore s in FindObjectsOfType<SRStore>())
                if (s != null && s.IsAuto && !s.IsMarket) { butcher = s; break; }
            if (butcher == null) { Debug.Log("[M2] no butcher"); yield break; }

            yield return EnsureStore(butcher);
            yield return BuildPuzzle(SRStorePuzzle.Kind.Dark, 5113);
            ParkCatBots();

            Vector3 goal = puzzle.GoalWorld;
            Bounds b = PuzzleBounds(puzzle.transform);

            SRCheese nearest = null;
            float bd = float.MaxValue;
            foreach (SRCheese c in FindObjectsOfType<SRCheese>())
            {
                if (c == null) continue;
                float d = Vector3.Distance(c.transform.position, goal);
                if (d < bd) { bd = d; nearest = c; }
            }
            if (nearest != null)
            {
                nearest.transform.position = new Vector3(goal.x, butcher.transform.position.y + 0.05f, goal.z);
                Physics.SyncTransforms();
            }
            yield return null;

            _h = 1.50f; _back = 1.50f; _fov = 60f; _lookUp = 0.10f;
            cam.fieldOfView = _fov;
            _marks = new[] { 30, 70, 100, 130 };

            Vector3 start = butcher.ToWorld(0f, 0.02f, 1.05f);
            start.y = butcher.transform.position.y + 0.02f;

            var path = PlanPath(b, start, goal, 0.32f);
            if (path.Count > 1)
            {
                Vector3 toStart = start - goal;
                toStart.y = 0f;
                if (toStart.sqrMagnitude > 0.01f)
                    path[path.Count - 1] = goal + toStart.normalized * 1.2f;
            }
            Debug.Log("[M2] dark path pts=" + path.Count);

            PlaceRat(start, YawTo(start, path.Count > 0 ? path[0] : goal));
            yield return new WaitForSeconds(0.25f);

            Begin("/tmp/gif/m2_" + (probe ? "probe_dark" : "dark"));

            yield return Idle(4);
            // 一开拍就按 R：探针里前 1.5 秒只有柜台的射灯、没有那条线，观众看不出「靠气味走」。
            StartCoroutine(SmellLoop());
            Debug.Log("[M2] dark smell loop start");
            yield return FollowPath(path, false, 30);
            yield return FollowPath(path, false, 110);
            yield return Idle(10);

            yield return End();
            Debug.Log("[M2] dark frames=" + frame);
        }

        // ── 片段 3：双拉杆铁笼（一条连续镜头） ──────────────────────

        private IEnumerator ClipLevers()
        {
            SRStore pick = null;
            foreach (SRStore s in FindObjectsOfType<SRStore>())
            {
                if (s == null || s.IsAuto || !s.PuzzleCapable) continue;
                pick = s; break;
            }
            if (pick == null) { Debug.Log("[M2] no store for levers"); yield break; }

            yield return EnsureStore(pick);
            yield return BuildPuzzle(SRStorePuzzle.Kind.Levers, 6271);
            ParkCatBots();

            Vector3 goal = puzzle.GoalWorld;
            Bounds b = PuzzleBounds(puzzle.transform);
            Vector3[] levers = LeversOf(puzzle);
            if (levers == null || levers.Length < 2) { Debug.Log("[M2] no levers"); yield break; }

            Debug.Log("[M2] levers A=" + levers[0].ToString("F2")
                      + " B=" + levers[1].ToString("F2") + " goal=" + goal.ToString("F2")
                      + " store=#" + pick.StoreId);

            _fov = 52f;
            cam.fieldOfView = _fov;

            // 两根杆贴在同一面墙上、相距 6.35 m，一个镜头装不下 ——
            // 拆成「A / B / 笼门」三段，每段用同一个公式取景：
            //   机位站在老鼠的接近轴上、比起点再后退 1.0 m、抬高 1.2 m（高过 1 m 的柜台），
            //   视线压在杆上。老鼠沿轴线跑过来，全程留在画面中央，不会再跑出画外。
            Vector3 inward = -pick.transform.right;
            string root = "/tmp/gif/m2_" + (probe ? "probe_levers" : "levers");

            Vector3 startA = levers[0] + inward * 2.4f;
            startA.y = pick.transform.position.y + 0.02f;
            yield return LeverShot(b, root, "a", startA, levers[0], false, 0, 76, Vector3.zero);
            Debug.Log("[M2] lever A pulled frames=" + frame);

            Vector3 startB = levers[1] + inward * 2.4f;
            startB.y = pick.transform.position.y + 0.02f;
            // B 杆旁边那块 S 形货架正好卡在机位左边缘，把画面左边三分之一糊成一块灰板；
            // 往店内横移 0.85 m（老鼠走过来时脚下那一侧，确定是空的）把它让到画外。
            yield return LeverShot(b, root, "b", startB, levers[1], true, 1, 84, inward * 0.85f);
            Debug.Log("[M2] lever B pulled frames=" + frame);

            // 段 3：笼门升起。侧向机位就是实景图里最清楚的那个角度，
            // 老鼠从画面左边跑进来，栅栏升起来后才进得去。
            Vector3 side = pick.transform.right;
            _useFixed = true;
            _fixedPos = goal + side * 2.8f + Vector3.up * 1.15f;
            _fixedLook = goal + Vector3.up * 0.45f;
            cam.fieldOfView = 54f;
            yield return new WaitForSeconds(0.28f);

            Begin(root + "/c");
            yield return Idle(4);
            yield return FollowPath(PlanPath(b, rat.transform.position, goal, 0.30f), false, 80);
            yield return Idle(18);
            yield return End();

            _useFixed = false;
            Debug.Log("[M2] levers frames=" + frame);
        }

        /// <summary>一段固定机位：老鼠沿「起点 → 目标」的轴线跑过去，到位后拉杆。</summary>
        private IEnumerator LeverShot(Bounds b, string root, string name,
                                     Vector3 from, Vector3 aim, bool sprint, int lever, int maxF,
                                     Vector3 lateral)
        {
            PlaceRat(from, YawTo(from, aim));
            Vector3 axis = from - aim;
            axis.y = 0f;
            axis.Normalize();

            _useFixed = true;
            _fixedPos = aim + axis * 2.05f + lateral + Vector3.up * 1.18f;
            _fixedLook = aim + lateral * 0.5f + Vector3.up * 0.24f;
            cam.fieldOfView = 40f;
            yield return new WaitForSeconds(0.28f);

            Begin(root + "/" + name);
            yield return Idle(4);
            yield return FollowPath(PlanPath(b, from, aim, 0.30f), sprint, maxF);
            yield return Idle(3);
            PullLever(lever);
            yield return Idle(20);
            yield return End();
        }

        // ── 片段 4：猫的雷达环 ──────────────────────────────────────

        private SRCatBot _cat;
        private float _catH = 1.30f, _catBack = 1.75f, _catFov = 60f;

        private IEnumerator ClipCat()
        {
            SRCatBot bot = null;
            foreach (SRCatBot b in FindObjectsOfType<SRCatBot>())
                if (b != null && b.gameObject.activeInHierarchy) { bot = b; break; }
            if (bot == null) { Debug.Log("[M2] no catbot"); yield break; }
            _cat = bot;
            ParkCatBots();
            // 猫本体不拍：batchmode 里它的 SkinnedMeshRenderer bounds 是 0×0×0，
            // 再 updateWhenOffscreen 也不出图（探针里绕它一圈全是空地，只有两块白板）。
            // 改成跟着老鼠拍 —— 画面上那些环和猫玩家屏幕上看到的是同一套（同样的 1.1 s / 2.6 m / 颜色）。
            _catCam = false;
            _h = 1.45f; _back = 1.15f; _fov = 60f; _lookUp = 0.10f;
            cam.fieldOfView = _fov;
            _marks = new[] { 12, 34, 56, 78 };

            Vector3 fwd = bot.transform.forward; fwd.y = 0f; fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 start = bot.transform.position + fwd * 1.9f - right * 1.9f;
            start.y = bot.transform.position.y + 0.02f;
            Vector3 cross = start + right * 4.2f;
            _catCross = cross;

            PlaceRat(start, YawTo(start, cross));
            yield return new WaitForSeconds(0.25f);

            if (probe)
            {
                // 绕猫一圈六个方位各拍一张：确认猫本体在哪、哪边有光、哪边是墙。
                int rc = bot.GetComponentsInChildren<Renderer>(true).Length;
                Debug.Log("[M2] cat renderers=" + rc + " bot=" + bot.transform.position.ToString("F2")
                          + " children=" + bot.transform.childCount
                          + " rat=" + rat.transform.position.ToString("F2"));
                foreach (Renderer r in bot.GetComponentsInChildren<Renderer>(true))
                    Debug.Log("[M2] rnd " + r.name + " type=" + r.GetType().Name
                              + " enabled=" + r.enabled + " visible=" + r.isVisible
                              + " bounds=" + r.bounds.center.ToString("F2") + "/" + r.bounds.size.ToString("F2")
                              + " mat=" + (r.sharedMaterial != null ? r.sharedMaterial.name : "null")
                              + " lossy=" + r.transform.lossyScale.ToString("F3"));
                foreach (Transform t in bot.GetComponentsInChildren<Transform>(true))
                    Debug.Log("[M2] cat child " + t.name + " active=" + t.gameObject.activeSelf
                              + " pos=" + t.position.ToString("F2"));
                Begin("/tmp/gif/m2_probe_cat");

                // 给猫和老鼠各插一个大色块（只在探针里用）：俯视图里就能直接看出
                // 它们在不在画面里、猫到底离镜头多远。红=猫，绿=老鼠。
                Marker(bot.transform.position + Vector3.up * 0.55f, Color.red);
                Marker(rat.transform.position + Vector3.up * 0.45f, Color.green);

                Vector3 c = bot.transform.position;
                // ① 正上方俯视
                cam.transform.position = c + Vector3.up * 7.0f;
                cam.transform.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
                cam.fieldOfView = 60f;
                Shot("top");
                // ② 四十五度宽景（从老鼠跑来的那一侧）
                Vector3 eye45 = c - right * 5.0f + Vector3.up * 3.2f;
                cam.transform.position = eye45;
                cam.transform.rotation = Quaternion.LookRotation(
                    Vector3.Lerp(c, rat.transform.position, 0.5f) + Vector3.up * 0.2f - eye45);
                cam.fieldOfView = 55f;
                Shot("wide");
                // ③ 猫的低位近景：猫站在画面中间，环从它脚边扩散出去
                Vector3 eyeLow = c - right * 1.9f + fwd * 0.6f + Vector3.up * 0.75f;
                cam.transform.position = eyeLow;
                cam.transform.rotation = Quaternion.LookRotation(
                    Vector3.Lerp(c, rat.transform.position, 0.5f) + Vector3.up * 0.25f - eyeLow);
                cam.fieldOfView = 60f;
                Shot("low");
                yield break;
            }

            Begin("/tmp/gif/m2_" + (probe ? "probe_cat" : "cat"));

            yield return Idle(6);

            for (int i = 0; i < 78; i++)
            {
                Vector3 to = cross - rat.transform.position;
                to.y = 0f;
                if (to.magnitude > 0.35f)
                {
                    SRGifDrive.Yaw = Mathf.LerpAngle(SRGifDrive.Yaw, YawTo(rat.transform.position, cross), 0.35f);
                    SRGifDrive.MoveY = 1f;
                    SRGifDrive.Sprint = true;
                }
                if (i % 7 == 3) StartCoroutine(Ripple(rat.transform.position, 0.9f));
                yield return null;
            }

            SRGifDrive.MoveY = 0f;
            SRGifDrive.Sprint = false;
            yield return Idle(14);

            yield return End();
            Debug.Log("[M2] cat frames=" + frame);
        }

        private Vector3 _catCross;

        /// <summary>探针用：往场景里插一个不发光的大球当定位标记。</summary>
        private static void Marker(Vector3 p, Color c)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.transform.position = p;
            go.transform.localScale = Vector3.one * 0.30f;
            Destroy(go.GetComponent<Collider>());
            var mr = go.GetComponent<MeshRenderer>();
            var mat = new Material(Shader.Find("Unlit/Color"));
            mat.color = c;
            mr.material = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // ── 工具 ──────────────────────────────────────────────────

        private void CatCam()
        {
            if (_cat == null || rat == null) return;
            Vector3 fwd = _cat.transform.forward; fwd.y = 0f; fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);

            // 侧向机位：从老鼠跑过来的那一侧横移出去（_catH = 横移距离、_catBack = 机位高度）。
            // 探针里用的「从猫背后退 1.75 m」在街边会退进墙里 —— 画面右半边只好是一堵暗墙。
            // 街道的横断面是空着的，从马路一侧看过去：猫在中间，老鼠从左边穿过来，环在两者之间的地上扩散。
            Vector3 eye = _cat.transform.position - right * _catH + Vector3.up * _catBack;
            Vector3 look = Vector3.Lerp(_cat.transform.position, rat.transform.position, 0.55f)
                           + Vector3.up * 0.10f;
            cam.transform.position = eye;
            cam.transform.rotation = Quaternion.LookRotation(look - eye);
        }

        private void PullLever(int index)
        {
            MethodInfo mi = typeof(SRStorePuzzle).GetMethod("ServerPullLever", BindingFlags.Instance | BindingFlags.Public);
            if (mi == null) { Debug.Log("[M2] no ServerPullLever"); return; }
            mi.Invoke(puzzle, new object[] { SRGame.Instance, index, rat });
        }

        private static Vector3[] LeversOf(SRStorePuzzle p)
        {
            FieldInfo fi = typeof(SRStorePuzzle).GetField("_levers", BindingFlags.Instance | BindingFlags.NonPublic);
            return fi != null ? fi.GetValue(p) as Vector3[] : null;
        }

        private static void Call(object target, string method)
        {
            if (target == null) return;
            MethodInfo mi = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic);
            if (mi != null) mi.Invoke(target, null);
            else Debug.Log("[M2] method not found: " + method);
        }

        private IEnumerator SmellLoop()
        {
            FieldInfo cd = typeof(SRRat).GetField("_readyAtSmell", BindingFlags.Instance | BindingFlags.NonPublic);
            while (recording)
            {
                cd?.SetValue(ratComp, 0f);
                Call(ratComp, "TrySmell");
                for (int i = 0; i < 24 && recording; i++) yield return null;
            }
        }

        /// <summary>逐行复刻 SRCat.Ripple（1.1 s / 2.6 m / 同一个 Sprites/Default）。</summary>
        private IEnumerator Ripple(Vector3 position, float loudness)
        {
            var go = new GameObject("SoundPing");
            go.transform.position = position + Vector3.up * 0.06f;

            var line = go.AddComponent<LineRenderer>();
            line.material = new Material(Shader.Find("Sprites/Default"));
            line.useWorldSpace = false;
            line.loop = true;
            line.widthMultiplier = 0.05f;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.positionCount = 32;

            for (int i = 0; i < line.positionCount; i++)
            {
                float a = i / (float)line.positionCount * Mathf.PI * 2f;
                line.SetPosition(i, new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)));
            }

            Color pingColor = new Color(0.85f, 0.95f, 1f, 0.85f);
            float radius = Mathf.Lerp(2.6f * 0.6f, 2.6f, loudness);
            float pingSeconds = 1.1f;

            float t = 0f;
            while (t < pingSeconds)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / pingSeconds);
                go.transform.localScale = Vector3.one * Mathf.Lerp(0.12f, radius, k);
                float alpha = Mathf.Lerp(pingColor.a, 0f, k);
                line.startColor = new Color(pingColor.r, pingColor.g, pingColor.b, alpha);
                line.endColor = line.startColor;
                yield return null;
            }

            Destroy(go);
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
