// @role 店里的谜题：每关抽中的 3 间店各摆一个（街区 1：货架迷宫〔超市〕/ 杀虫剂喷雾 / 木箱台阶；街区 2：熄灯店〔肉店〕/ 更难的喷雾 / 更难的迷宫；街区 3：最难的喷雾 / 易拉罐地面 / 双拉杆铁笼）。易拉罐一响，街对面生成一只看门猫，过马路到店门口踱步 10 秒。所有机器按同一个种子搭出一模一样的场景；喷雾、拉杆、易拉罐的判定只在服务器上做。
// @calls SRStore SRGame SRRole SRCheese SRCatBot SRCat SRLevelDirector SRHud
// @tune SprayGap:float:3-10:喷雾两次之间隔多少秒（三档：7 / 5.5 / 4.5）
// @tune SprayWarn:float:1-4:喷之前预警多少秒（三档：2.5 / 2 / 1.5）
// @tune SprayLeadIn:float:0-2:喷雾声比真正喷出提前多少秒开始（秒）
// @tune SprayTail:float:0-2:喷完之后喷雾声再持续多少秒（秒）
// @tune AlarmVolume:float:0-1:喷雾预警（红灯闪）时警报声的音量
// @tune LeverWindow:float:2-12:两根拉杆要在多少秒内都拉下（秒）
// @tune ClatterCooldown:float:0.5-6:易拉罐响一次之后多久才会再响（秒）
// @tune GuardPaceSeconds:float:2-30:看门猫在店门口来回踱多久（秒）

using System.Collections.Generic;
using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 坐标一律用 SRStore 的店内坐标：u = 沿立面，v = 从门往店里，y = 离店内地面。
    /// 谜题区是「柜台之后、后墙货架之前」那一块（SRStore.ZoneV0..ZoneV1），整个店宽。
    ///
    /// 网络：谜题本身不是网络对象。几何体靠同一个种子在每台机器上各搭一份；
    /// 需要同步的只有三样 —— 拉杆 / 铁笼状态（SRGame.PuzzleBits），以及喷雾 / 易拉罐 / 拉杆的「事件」
    /// （SRGame.ServerStorePuzzleEvent → ClientRpc → <see cref="ClientEvent"/>），用来播画面和提示。
    /// </summary>
    public sealed class SRStorePuzzle : MonoBehaviour
    {
        public enum Kind { None, Maze, MazeHard, Staircase, Spray1, Spray2, Spray3, Dark, Levers, NoisyHard }

        // 第一维 = 谜题组（街区 1 / 2 / 3），第二维 = 店的位置（奶酪店 A、奶酪店 B、黏液店）
        private static readonly Kind[,] Sets =
        {
            { Kind.Maze,   Kind.Spray1,    Kind.Staircase },
            { Kind.Dark,   Kind.Spray2,    Kind.MazeHard  },
            { Kind.Spray3, Kind.NoisyHard, Kind.Levers    },
        };

        public static Kind KindFor(int set, int slot)
        {
            if (set < 0 || set >= Sets.GetLength(0) || slot < 0 || slot >= Sets.GetLength(1)) return Kind.None;
            return Sets[set, slot];
        }

        // 事件编号（SRGame 的 ClientRpc 带过来）
        public const int EvSprayWarn = 1;
        public const int EvSprayFire = 2;
        public const int EvSprayHit = 3;
        public const int EvClatter = 4;
        public const int EvLeverDown = 5;
        public const int EvLeverReset = 6;
        public const int EvGateOpen = 7;

        // SRGame.PuzzleBits 的位
        public const int BitLeverA = 1;
        public const int BitLeverB = 2;
        public const int BitGateOpen = 4;

        [SerializeField] private float leverWindow = 6f;
        [Tooltip("喷雾声比真正喷出提前多少秒开始（秒）。")]
        [SerializeField] private float sprayLeadIn = 0.65f;
        [Tooltip("喷完之后喷雾声再持续多少秒（秒）。")]
        [SerializeField] private float sprayTail = 0.4f;
        [Tooltip("喷雾预警（红灯闪）时警报声的音量。")]
        [SerializeField] private float alarmVolume = 0.55f;
        [SerializeField] private float clatterCooldown = 2f;
        [SerializeField] private float guardPaceSeconds = 10f;

        private static readonly List<SRStorePuzzle> ActiveList = new List<SRStorePuzzle>();

        public Kind PuzzleKind { get; private set; }
        public SRStore Store { get; private set; }
        public Vector3 GoalWorld { get; private set; }

        private Transform _root;
        private Rng _rng;
        private float _u0, _u1, _v0, _v1;

        private void OnEnable() { if (!ActiveList.Contains(this)) ActiveList.Add(this); }

        private void OnDisable() => ActiveList.Remove(this);

        private void OnDestroy()
        {
            ActiveList.Remove(this);
            foreach (SRCheese c in _dimmed)
            {
                if (c != null) c.GlowSuppressed = false;
            }
            _dimmed.Clear();
            foreach (Puff p in _puffs)
            {
                if (p.Go != null) Destroy(p.Go);
            }
            foreach (Light l in _killedLights)
            {
                if (l != null) l.enabled = true;
            }
            _killedLights.Clear();
            if (_guardCat != null) Destroy(_guardCat.gameObject);
        }

        // ═══════════════════════════════════════════════════════ 搭建
        public void Build(SRStore store, Kind kind, int seed)
        {
            Store = store;
            PuzzleKind = kind;
            _root = transform;
            _rng = new Rng(seed);
            _u0 = store.UMin;
            _u1 = store.UMax;
            _v0 = store.ZoneV0;
            _v1 = store.ZoneV1;
            GoalWorld = store.Center;

            // 超市 / 肉店：用店里原有的货架当骨架，只补几块货架
            if (store.IsAuto)
            {
                if (kind == Kind.Maze) BuildMarketMaze();
                else if (kind == Kind.Dark) BuildButcherDark();
                HideShelvesInsideShop();
                return;
            }

            BuildKind(kind);
            HideShelvesInsideShop();
        }

        private void BuildKind(Kind kind)
        {
            switch (kind)
            {
                case Kind.Maze: BuildMaze(false); break;
                case Kind.MazeHard: BuildMaze(true); break;
                case Kind.Staircase: BuildStaircase(); break;
                case Kind.Spray1: BuildSpray(0); break;
                case Kind.Spray2: BuildSpray(1); break;
                case Kind.Spray3: BuildSpray(2); break;
                case Kind.Dark: BuildDark(); break;
                case Kind.Levers: BuildLevers(); break;
                case Kind.NoisyHard: BuildNoisy(); break;
            }
        }

        // ── 防闪烁：插进店里原有墙 / 货架里的那几块灰货架，只留碰撞、不画 ──
        private static readonly HashSet<string> ShelfParts = new HashSet<string>
        {
            "Shelf", "Kick", "Lip", "Post", "Crawl", "DarkShelf",
        };

        private static readonly Collider[] OverlapBuf = new Collider[16];

        /// <summary>
        /// 谜题的灰货架是照着「店内净空」摆的，可店里本来就有侧墙、后墙、靠墙货架、柜台。
        /// 两块几何体叠在一起时，叠住的那几个面离得只有几毫米甚至共面 —— GPU 每帧随机挑一个画，就是那种闪。
        /// 这里把和店里原有碰撞体（墙 / 货架 / 柜台…）重叠的灰货架件的渲染关掉：碰撞照旧（还是挡人），
        /// 看到的是店里原来那面墙 / 那排货架，不会再闪。没叠住的货架照常画，迷宫照样看得见。
        /// </summary>
        private void HideShelvesInsideShop()
        {
            Physics.SyncTransforms();
            int hidden = 0;
            foreach (Renderer r in _root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || !ShelfParts.Contains(r.gameObject.name)) continue;

                Bounds b = r.bounds;
                // 往里收 1 厘米：只是「贴着」地板 / 墙面不算，要真的插进去才算。
                Vector3 half = Vector3.Max(b.extents - Vector3.one * 0.01f, Vector3.one * 0.001f);
                int n = Physics.OverlapBoxNonAlloc(b.center, half, OverlapBuf, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
                float vol = Mathf.Max(1e-6f, b.size.x * b.size.y * b.size.z);
                for (int i = 0; i < n; i++)
                {
                    if (!IsShopGeometry(OverlapBuf[i])) continue;

                    // 只有大半截插进去才藏：一排货架只是「一头顶着墙」时（超市迷宫里补的那几块）照常画，
                    // 不然走道中间会多出一堵看不见的墙。贴墙摆、一半埋在墙里的那种才是闪的元凶。
                    Bounds o = OverlapBuf[i].bounds;
                    Vector3 lo = Vector3.Max(b.min, o.min), hi = Vector3.Min(b.max, o.max);
                    Vector3 d = Vector3.Max(hi - lo, Vector3.zero);
                    if (d.x * d.y * d.z / vol < 0.35f) continue;

                    r.enabled = false;
                    hidden++;
                    break;
                }
            }

            if (hidden > 0) Debug.Log("[SR] 谜题 " + PuzzleKind + "（店 #" + Store.StoreId + "）：" + hidden + " 块灰货架和店里原有几何重叠，只留碰撞不画");
        }

        /// <summary>店里原有的静态几何（墙 / 货架 / 柜台…）：不是谜题自己的、不是地板、不是玩家 / 奶酪 / 食物这类网络对象。</summary>
        private bool IsShopGeometry(Collider c)
        {
            if (c == null || c.transform.IsChildOf(_root)) return false;
            if (c is CharacterController || c.attachedRigidbody != null) return false;
            if (c.GetComponentInParent<Unity.Netcode.NetworkObject>() != null) return false;
            string n = c.gameObject.name;
            return n != "Floor" && n != "Walk" && n != "Threshold";
        }

        private Vector3 W(float u, float y, float v) => Store.ToWorld(u, y, v);

        // ── 1 / 1+：货架迷宫 ───────────────────────────────────────────
        // 0.9 米高的货架墙：老鼠眼高 0.24，看不过去。通道有两种：敞开的，和「从货架底下钻过去」的
        // （货架离地 0.38 米，老鼠 0.30 高）。难的那版每一条通道都是钻底下的 —— 远看是一整片墙，
        // 只能低头找底下的缝；格子也更密。R 的气味线是直线穿墙的，得自己判断怎么绕。
        private void BuildMaze(bool hard)
        {
            float cell = hard ? 0.85f : 1.2f;
            float width = _u1 - _u0, depth = _v1 - _v0;
            int cols = Mathf.Clamp(Mathf.FloorToInt(width / cell), 3, 9);
            int rows = Mathf.Clamp(Mathf.FloorToInt(depth / cell), 3, 9);
            float cw = width / cols;           // 横向拉满整个店宽：两侧贴墙，没有绕过去的缝
            float cd = cell;

            var open = new bool[cols, rows, 4];        // 0 = -v（前）1 = +u 2 = +v（后）3 = -u
            int entry = Mathf.Clamp(Mathf.FloorToInt((0f - _u0) / cw), 0, cols - 1);
            CarveMaze(cols, rows, entry, 0, open);
            int[,] dist = MazeDistances(cols, rows, entry, 0, open);
            int gc = entry, gr = 0, best = -1;
            for (int c = 0; c < cols; c++)
            for (int r = 0; r < rows; r++)
            {
                if (dist[c, r] > best) { best = dist[c, r]; gc = c; gr = r; }
            }

            Material shelf = Mat("MazeShelf", new Color(0.46f, 0.50f, 0.55f), 0.35f, 0.4f);
            Material kick = Mat("MazeKick", new Color(0.10f, 0.10f, 0.11f), 0f, 0.1f);
            Material lip = Mat("MazeLip", new Color(0.85f, 0.46f, 0.16f), 0f, 0.3f);
            // 钻底下的口子离地 0.45：老鼠 0.30 高，留足余量（0.38 时玩家反馈钻不过去）
            const float h = 0.9f, t = 0.12f, crawl = 0.45f;

            void Wall(float ua, float va, float ub, float vb, bool passage)
            {
                bool alongU = Mathf.Abs(vb - va) < 0.001f;
                float len = alongU ? Mathf.Abs(ub - ua) : Mathf.Abs(vb - va);
                float uc = (ua + ub) * 0.5f, vc = (va + vb) * 0.5f;
                float su = alongU ? len : t, sv = alongU ? t : len;
                if (passage)
                {
                    bool crawlUnder = hard || _rng.Value() < 0.3f;
                    if (!crawlUnder) return;
                    Box("Crawl", uc, (crawl + h) * 0.5f, vc, su, h - crawl, sv, shelf, true);
                    Box("Lip", uc, h + 0.015f, vc, su + 0.01f, 0.03f, sv + 0.01f, lip, false);
                    return;
                }
                Box("Shelf", uc, h * 0.5f, vc, su, h, sv, shelf, true);
                Box("Kick", uc, 0.06f, vc, su + 0.006f, 0.12f, sv + 0.006f, kick, false);
                Box("Lip", uc, h + 0.015f, vc, su + 0.01f, 0.03f, sv + 0.01f, lip, false);
            }

            float U(int c) => _u0 + cw * c;
            float V(int r) => _v0 + cd * r;

            for (int c = 0; c < cols; c++)
            for (int r = 0; r < rows; r++)
            {
                // 前沿（只画第 0 行的，其余由上一行的「后沿」负责）
                if (r == 0) Wall(U(c), V(0), U(c + 1), V(0), c == entry);
                Wall(U(c), V(r + 1), U(c + 1), V(r + 1), r < rows - 1 && open[c, r, 2]);
                if (c == 0) Wall(U(0), V(r), U(0), V(r + 1), false);
                Wall(U(c + 1), V(r), U(c + 1), V(r + 1), c < cols - 1 && open[c, r, 1]);
            }

            // 每个格点一根立柱：墙段之间不留缝
            for (int c = 0; c <= cols; c++)
            for (int r = 0; r <= rows; r++)
                Box("Post", U(c), h * 0.5f, V(r), t + 0.02f, h, t + 0.02f, shelf, true);

            GoalWorld = W(U(gc) + cw * 0.5f, 0.003f, V(gr) + cd * 0.5f);
        }

        // ── 2：木箱台阶 ────────────────────────────────────────────────
        // 1 米高的平台，上面是黏液瓶；前面一片 4×3 的木箱，高度各不相同。
        // 老鼠一步最多迈 0.20 米：只有一条「每格高 0.18」的路能一路爬上去，其余的箱子要么太高，要么断头。
        private void BuildStaircase()
        {
            const float cell = 0.6f, step = 0.18f, top = 1.0f;
            const int cols = 4, rows = 3;
            float pc = Mathf.Lerp(_u0 + 1.4f, _u1 - 1.4f, _rng.Value());
            float platV0 = _v1 - 1.2f;
            float gridV0 = platV0 - rows * cell;
            float gridU0 = pc - cols * cell * 0.5f;

            Material wood = Mat("CrateWood", new Color(0.50f, 0.36f, 0.20f), 0f, 0.25f);
            Material woodDark = Mat("CrateWoodDark", new Color(0.34f, 0.24f, 0.13f), 0f, 0.2f);
            Material plat = Mat("Platform", new Color(0.32f, 0.34f, 0.38f), 0.4f, 0.4f);

            // 平台（就是一张 1 米高的铁皮工作台，四面封死）
            Box("Platform", pc, top * 0.5f, platV0 + 0.6f, 1.6f, top, 1.2f, plat, true);

            // 找一条从第 0 行走到最后一行（中间两列，挨着平台）、正好 5 格的路
            var paths = new List<int[]>();
            var cur = new List<int>();
            var used = new bool[cols, rows];
            void Dfs(int c, int r)
            {
                cur.Add(c + r * cols);
                used[c, r] = true;
                if (cur.Count == 5)
                {
                    if (r == rows - 1 && (c == 1 || c == 2)) paths.Add(cur.ToArray());
                }
                else
                {
                    int[] dc = { 1, -1, 0, 0 }, dr = { 0, 0, 1, -1 };
                    for (int k = 0; k < 4; k++)
                    {
                        int nc = c + dc[k], nr = r + dr[k];
                        if (nc < 0 || nr < 0 || nc >= cols || nr >= rows || used[nc, nr]) continue;
                        Dfs(nc, nr);
                    }
                }
                used[c, r] = false;
                cur.RemoveAt(cur.Count - 1);
            }
            for (int c = 0; c < cols; c++) Dfs(c, 0);

            int[] path = paths[_rng.Range(paths.Count)];
            var height = new float[cols * rows];
            for (int i = 0; i < height.Length; i++) height[i] = -1f;
            for (int i = 0; i < path.Length; i++) height[path[i]] = step * (i + 1);
            // 其余的箱子：高一截（0.54 以上随机）或者很矮，但都不和路上的格子「刚好差一步」接成捷径以外的东西也无妨
            for (int i = 0; i < height.Length; i++)
            {
                if (height[i] > 0f) continue;
                int k = _rng.Range(5);
                height[i] = k == 0 ? step : step * (3 + k);   // 0.18 / 0.72 / 0.90 / 1.08 / 1.26
            }

            for (int c = 0; c < cols; c++)
            for (int r = 0; r < rows; r++)
            {
                float hgt = height[c + r * cols];
                float u = gridU0 + cell * (c + 0.5f), v = gridV0 + cell * (r + 0.5f);
                Box("Crate", u, hgt * 0.5f, v, cell, hgt, cell, (c + r) % 2 == 0 ? wood : woodDark, true);
                // 箱面上一圈深色木条：一格一格分得清
                Box("CrateRim", u, hgt + 0.004f, v, cell - 0.04f, 0.008f, cell - 0.04f, woodDark, false);
            }

            GoalWorld = W(pc, top + 0.003f, platV0 + 0.7f);
        }

        // ── 4 / 4+ / 4++：杀虫剂喷雾 ───────────────────────────────────
        // 冰箱门那一套搬过来：每 gap 秒喷一次，最后 warn 秒喷嘴上的红灯闪；喷的那一刻只判一次 ——
        // 喷嘴到老鼠之间没东西挡 ⇒ 扣血（联机：被喷出店外）。区里散着几排矮箱子当掩体。
        private static readonly float[] SprayGaps = { 7f, 5.5f, 4.5f };
        private static readonly float[] SprayWarns = { 2.5f, 2f, 1.5f };
        private static readonly int[] SprayNozzles = { 1, 2, 3 };
        private static readonly float[] SprayCoverW = { 1.3f, 1.05f, 0.9f };
        private static readonly float[] SprayRowGap = { 1.6f, 1.9f, 2.2f };

        private int _tier;
        private float _sprayT;
        private bool _warned;
        private float _warnStart = -99f, _fireAt = -99f;
        private readonly List<Vector3> _nozzlePos = new List<Vector3>();
        private readonly List<Light> _nozzleLights = new List<Light>();
        private Vector3 _sprayDir;

        private void BuildSpray(int tier)
        {
            _tier = tier;
            Material can = Mat("SprayCan", new Color(0.82f, 0.80f, 0.20f), 0.5f, 0.6f);
            Material dark = Mat("SprayDark", new Color(0.12f, 0.12f, 0.12f), 0.3f, 0.4f);
            Material cover = Mat("SprayCover", new Color(0.44f, 0.33f, 0.20f), 0f, 0.25f);
            Material sign = Mat("SpraySign", new Color(0.90f, 0.82f, 0.10f), 0f, 0.3f, new Color(0.25f, 0.2f, 0f));

            // 喷嘴：挂在区的最里头，朝门的方向
            int n = SprayNozzles[tier];
            float nv = _v1 - 0.05f;
            _sprayDir = (W(0f, 0f, 0f) - W(0f, 0f, 1f)).normalized;      // 朝门（-v）
            for (int i = 0; i < n; i++)
            {
                float u = n == 1 ? (_u0 + _u1) * 0.5f
                        : i == 0 ? _u0 + 0.45f
                        : i == 1 ? _u1 - 0.45f
                        : (_u0 + _u1) * 0.5f;
                Box("Canister", u, 0.35f, nv + 0.12f, 0.20f, 0.70f, 0.20f, can, true);
                Box("Band", u, 0.55f, nv + 0.12f, 0.21f, 0.06f, 0.21f, dark, false);
                Box("Nozzle", u, 0.55f, nv - 0.04f, 0.06f, 0.06f, 0.14f, dark, false);
                Box("Sign", u, 0.85f, nv + 0.12f, 0.24f, 0.18f, 0.02f, sign, false);
                Vector3 tip = W(u, 0.55f, nv - 0.14f);
                _nozzlePos.Add(tip);

                var lg = new GameObject("WarnLight");
                lg.transform.SetParent(_root, false);
                lg.transform.position = W(u, 0.75f, nv - 0.05f);
                var l = lg.AddComponent<Light>();
                l.type = LightType.Point;
                l.color = new Color(1f, 0.15f, 0.1f);
                l.range = 2.6f;
                l.intensity = 0f;
                l.shadows = LightShadows.None;
                _nozzleLights.Add(l);
            }

            // 掩体：几排矮木箱（0.6 米高，比喷嘴低 —— 贴着箱子背面蹲才安全）
            float rowGap = SprayRowGap[tier];
            float bw = SprayCoverW[tier];
            int row = 0;
            for (float v = _v0 + 0.8f; v < _v1 - 1.4f; v += rowGap, row++)
            {
                int k = Mathf.Max(2, Mathf.FloorToInt((_u1 - _u0) / 2.6f));
                float span = (_u1 - _u0) / k;
                for (int j = 0; j < k; j++)
                {
                    float jitter = (_rng.Value() - 0.5f) * span * 0.35f;
                    float u = _u0 + span * (j + ((row & 1) == 0 ? 0.35f : 0.65f)) + jitter;
                    u = Mathf.Clamp(u, _u0 + bw * 0.5f + 0.25f, _u1 - bw * 0.5f - 0.25f);
                    Box("Cover", u, 0.30f, v, bw, 0.60f, 0.45f, cover, true);
                }
            }

            // 奶酪放在喷嘴跟前（偏一点，别正好压在罐子底下）
            float gu = Mathf.Lerp(_u0 + 0.9f, _u1 - 0.9f, 0.25f + 0.5f * _rng.Value());
            GoalWorld = W(gu, 0.003f, _v1 - 0.55f);
            _sprayT = _rng.Value() * 2f;      // 几间店不要同一拍喷
        }

        private void ServerTickSpray(SRGame game)
        {
            float gap = SprayGaps[_tier], warn = SprayWarns[_tier];
            _sprayT += Time.deltaTime;

            if (!_warned && _sprayT >= gap - warn)
            {
                _warned = true;
                game.ServerStorePuzzleEvent(Store.StoreId, EvSprayWarn, Mathf.RoundToInt(warn * 10f), ulong.MaxValue);
            }

            if (_sprayT < gap) return;
            _sprayT = 0f;
            _warned = false;
            game.ServerStorePuzzleEvent(Store.StoreId, EvSprayFire, 0, ulong.MaxValue);

            SRLevelDirector director = SRLevelDirector.Instance;
            foreach (SRRole rat in Rats())
            {
                if (!Store.Contains(rat.transform.position, 0f) || !SprayHits(rat)) continue;

                if (game.SinglePlayer && director != null)
                {
                    director.ServerHazard("THE PESTICIDE GOT YOU");
                }
                else
                {
                    // 联机没有血量：被喷出店门外。嘴里叼着奶酪的话，奶酪被喷掉、落在被喷中的地方。
                    bool dropped = false;
                    if (rat.Carrying)
                    {
                        SRCheese cheese = rat.ServerCarried;
                        rat.ServerSetCarried(null);
                        if (cheese != null)
                        {
                            cheese.SetServerDropped(rat.transform.position + Vector3.up * 0.01f);
                            dropped = true;
                        }
                    }

                    // 落在门外、脸朝着店门（Store.transform.forward 朝街，反过来就是朝店里）。
                    Vector3 o = Store.DoorOutside;
                    float yaw = Quaternion.LookRotation(-Store.transform.forward).eulerAngles.y;
                    game.ServerTeleport(rat, new Vector3(o.x, 0.2f, o.z), yaw);
                    game.ServerStorePuzzleEvent(Store.StoreId, EvSprayHit, dropped ? 1 : 0, rat.OwnerClientId);
                    Debug.Log("[SR] 喷雾把 " + rat.RoleLabel + " 喷出店 #" + Store.StoreId + (dropped ? "（奶酪掉在店里）" : ""));
                }
            }
        }

        private bool SprayHits(SRRole rat)
        {
            Vector3 to = rat.transform.position + Vector3.up * 0.24f;
            foreach (Vector3 from in _nozzlePos)
            {
                Vector3 d = to - from;
                if (Vector3.Dot(d.normalized, _sprayDir) < 0.1f) continue;   // 喷嘴背后
                if (ClearLine(from, to, rat.transform, null)) return true;
            }
            return false;
        }

        // ── 6：熄灯店 ──────────────────────────────────────────────────
        // 窗户用牛皮纸糊上、天花吊一层黑板盖住灯带、墙和地面也蒙黑；奶酪的光点关掉。
        // 里面是一片随机摆的黑木箱，只有按 R 那一下的气味线能告诉你奶酪大概在哪。
        private readonly List<SRCheese> _dimmed = new List<SRCheese>();
        private float _dimAt;

        private void BuildDark()
        {
            Blackout(3.45f);
            Material crate = Mat("DarkCrate", new Color(0.10f, 0.09f, 0.08f), 0f, 0.15f);

            // 黑箱子阵：0.9 米一格，四成格子摆箱子；保证从入口走得到终点，而且终点够远
            const float cell = 0.9f;
            int cols = Mathf.Max(3, Mathf.FloorToInt((_u1 - _u0) / cell));
            int rows = Mathf.Max(3, Mathf.FloorToInt((_v1 - _v0) / cell));
            float cw = (_u1 - _u0) / cols;
            int entry = Mathf.Clamp(Mathf.FloorToInt((0f - _u0) / cw), 0, cols - 1);
            bool[,] block = null;
            int gc = entry, gr = rows - 1;
            for (int attempt = 0; attempt < 40; attempt++)
            {
                block = new bool[cols, rows];
                for (int c = 0; c < cols; c++)
                for (int r = 0; r < rows; r++)
                    block[c, r] = _rng.Value() < 0.40f;
                block[entry, 0] = false;

                int[,] d = GridDistances(cols, rows, entry, 0, block);
                int best = -1;
                for (int c = 0; c < cols; c++)
                for (int r = 0; r < rows; r++)
                {
                    if (d[c, r] > best) { best = d[c, r]; gc = c; gr = r; }
                }
                if (best >= rows + cols / 2 && gr >= rows / 2) break;
            }

            for (int c = 0; c < cols; c++)
            for (int r = 0; r < rows; r++)
            {
                if (!block[c, r]) continue;
                Box("Crate", _u0 + cw * (c + 0.5f), 0.35f, _v0 + cell * (r + 0.5f), cw - 0.02f, 0.70f, cell - 0.02f, crate, true);
            }

            GoalWorld = W(_u0 + cw * (gc + 0.5f), 0.003f, _v0 + cell * (gr + 0.5f));
        }

        /// <summary>
        /// 熄灯：天花下吊一层黑板盖住灯带 / 吊灯，墙和地面蒙黑，窗户里面糊牛皮纸（门洞那一截留空）；
        /// 店里的实时灯（肉店有几盏点光）全部关掉，拆谜题时再打开。
        /// </summary>
        private void Blackout(float ceil)
        {
            Material black = Mat("Blackout", new Color(0.015f, 0.015f, 0.018f), 0f, 0.05f);
            Material paper = Mat("Paper", new Color(0.33f, 0.24f, 0.14f), 0f, 0.1f);

            float um = Store.UMin, ux = Store.UMax, vm = Store.VMin, vx = Store.VMax;
            Box("Ceiling", (um + ux) * 0.5f, ceil, (vm + vx) * 0.5f, ux - um, 0.02f, vx - vm, black, false);
            Box("Floor", (um + ux) * 0.5f, 0.002f, (vm + vx) * 0.5f, ux - um, 0.004f, vx - vm, black, false);
            Box("WallL", um + 0.01f, ceil * 0.5f, (vm + vx) * 0.5f, 0.02f, ceil, vx - vm, black, false);
            Box("WallR", ux - 0.01f, ceil * 0.5f, (vm + vx) * 0.5f, 0.02f, ceil, vx - vm, black, false);
            Box("WallB", (um + ux) * 0.5f, ceil * 0.5f, vx - 0.01f, ux - um, ceil, 0.02f, black, false);

            float half = Store.DoorWidth * 0.5f + 0.05f;
            float pv = Mathf.Max(0.30f, vm + 0.01f);
            if (-half - um > 0.05f) Box("PaperL", (um - half) * 0.5f, ceil * 0.5f, pv, -half - um, ceil, 0.02f, paper, false);
            if (ux - half > 0.05f) Box("PaperR", (half + ux) * 0.5f, ceil * 0.5f, pv, ux - half, ceil, 0.02f, paper, false);
            float dt = Mathf.Min(Store.DoorHeight + 0.1f, ceil - 0.05f);
            Box("PaperTop", 0f, (dt + ceil) * 0.5f, pv, half * 2f, ceil - dt, 0.02f, paper, false);

            foreach (Light l in FindObjectsOfType<Light>())
            {
                if (l == null || !l.enabled || l.transform.IsChildOf(_root)) continue;
                // 奶酪 / 黏液瓶自己的光点不归这里管（奶酪走 GlowSuppressed）
                if (l.GetComponentInParent<SRCheese>() != null || l.transform.root.name == "GreenSpillBottle") continue;
                if (!Store.Contains(l.transform.position, 0f)) continue;
                l.enabled = false;
                _killedLights.Add(l);
            }
        }

        private readonly List<Light> _killedLights = new List<Light>();

        // ── 1（超市版）：货架迷宫 ──────────────────────────────────────
        // 超市原本就是三排 1.46 米高的双面货架 + 两条侧过道。补两块 0.9 米的实心货架，把它变成一条 S 形路线：
        //   · 左侧过道在第一排货架那一层封死（前厅不能直接从左边上去）；
        //   · 右侧过道在第二排那一层封死。
        // 路线：前厅 → 右侧过道 → 第一条过道往左走到底 → 左侧过道往上 → 第二条过道往右 → 奶酪。
        // 左侧过道靠门那一截、右侧过道最里头都是死胡同。（原来的「钻货架底下」的口子已拿掉。）
        private void BuildMarketMaze()
        {
            Material shelf = Mat("MazeShelf", new Color(0.46f, 0.50f, 0.55f), 0.35f, 0.4f);
            Material kick = Mat("MazeKick", new Color(0.10f, 0.10f, 0.11f), 0f, 0.1f);
            Material lip = Mat("MazeLip", new Color(0.85f, 0.46f, 0.16f), 0f, 0.3f);

            // 尺寸来自 SRBlock.BuildMarket：货架从 x0+1.35 到 x1-1.35（店内地坪坐标里是 dx 1.05..W-1.05），
            // 三排的进深是 4.0 / 5.7 / 7.4（±0.43），从店内墙面（inFront）往里量。
            float wIn = RoomWidth();
            ShopWall(0f, 4.0f, 1.10f, 4.0f, false, shelf, kick, lip);                 // 左侧过道 · 第一排那层（封死）
            ShopWall(wIn - 1.10f, 5.7f, wIn, 5.7f, false, shelf, kick, lip);          // 右侧过道 · 第二排那层（封死）

            GoalWorld = ShopPoint(wIn - 1.2f, 0.003f, 6.55f);
        }

        // ── 6（肉店版）：熄灯店 ────────────────────────────────────────
        // 肉店本来就有柜台、托盘台、剁肉墩和一筐货；熄灯以后再补几块黑货架：
        // 进门那一排挡住左边、中间一块竖着隔出死胡同、最里面一排只在最左边留口，奶酪在最里面靠右。
        private void BuildButcherDark()
        {
            Blackout(2.3f);      // 肉店的吊灯挂得低，黑板也压低一点，把灯罩整个盖住
            Material shelf = Mat("DarkShelf", new Color(0.09f, 0.085f, 0.08f), 0f, 0.15f);
            float wIn = RoomWidth();
            float depth = RoomDepth();

            DarkShelf(0f, 3.4f, 3.0f, 3.4f, shelf);                         // 进门那一排：只能从右边（托盘台旁）绕过去
            DarkShelf(1.0f, 3.46f, 1.0f, 5.6f, shelf);                       // 左边隔出一条死胡同
            DarkShelf(3.3f, 5.3f, 3.3f, 6.84f, shelf);                       // 柜台后面隔出另一条死胡同
            DarkShelf(0.9f, 6.9f, wIn, 6.9f, shelf);                         // 最里面一排：只在最左边留口

            GoalWorld = ShopPoint(wIn - 0.7f, 0.003f, Mathf.Min(7.6f, depth - 0.5f));
        }

        // 超市 / 肉店用的「店内地坪坐标」：dx 从店内左墙（世界 x 小的那边）量，m 从店内前墙往里量。
        private float RoomWidth() => Store.UMax - Store.UMin;
        private float RoomDepth() => Store.VMax - Store.VMin;

        private Vector3 ShopPoint(float dx, float y, float m)
        {
            Vector3 c = Store.transform.position;
            float x = RoomMinX() + dx;
            float z = Store.transform.forward.z < 0f ? RoomFrontZ() + m : RoomFrontZ() - m;
            return new Vector3(x, c.y + y, z);
        }

        private float RoomMinX()
        {
            Vector3 a = Store.ToWorld(Store.UMin, 0f, Store.VMin), b = Store.ToWorld(Store.UMax, 0f, Store.VMin);
            return Mathf.Min(a.x, b.x);
        }

        private float RoomFrontZ() => Store.ToWorld(0f, 0f, Store.VMin).z;

        private void ShopWall(float dxa, float ma, float dxb, float mb, bool crawlUnder, Material shelf, Material kick, Material lip)
        {
            const float h = 0.9f, t = 0.12f, crawl = 0.38f;
            Vector3 a = ShopPoint(dxa, 0f, ma), b = ShopPoint(dxb, 0f, mb);
            Vector3 c = (a + b) * 0.5f;
            float sx = Mathf.Max(t, Mathf.Abs(b.x - a.x)), sz = Mathf.Max(t, Mathf.Abs(b.z - a.z));
            if (crawlUnder)
            {
                WorldBox("Crawl", c + Vector3.up * ((crawl + h) * 0.5f), new Vector3(sx, h - crawl, sz), shelf, true);
            }
            else
            {
                WorldBox("Shelf", c + Vector3.up * (h * 0.5f), new Vector3(sx, h, sz), shelf, true);
                WorldBox("Kick", c + Vector3.up * 0.06f, new Vector3(sx + 0.006f, 0.12f, sz + 0.006f), kick, false);
            }
            WorldBox("Lip", c + Vector3.up * (h + 0.015f), new Vector3(sx + 0.01f, 0.03f, sz + 0.01f), lip, false);
        }

        private void DarkShelf(float dxa, float ma, float dxb, float mb, Material mat)
        {
            const float h = 0.9f, t = 0.14f;
            Vector3 a = ShopPoint(dxa, 0f, ma), b = ShopPoint(dxb, 0f, mb);
            Vector3 c = (a + b) * 0.5f;
            float sx = Mathf.Max(t, Mathf.Abs(b.x - a.x)), sz = Mathf.Max(t, Mathf.Abs(b.z - a.z));
            WorldBox("DarkShelf", c + Vector3.up * (h * 0.5f), new Vector3(sx, h, sz), mat, true);
        }

        /// <summary>世界坐标 + 世界轴向尺寸的盒子（超市 / 肉店的谜题是照着 SRBlock 的世界坐标布的）。</summary>
        private GameObject WorldBox(string name, Vector3 center, Vector3 size, Material mat, bool collider)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(_root, false);
            go.transform.SetPositionAndRotation(center, Quaternion.identity);
            go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            if (!collider) DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        private void UpdateDark()
        {
            if (Time.time - _dimAt < 0.5f) return;
            _dimAt = Time.time;
            foreach (SRCheese c in FindObjectsOfType<SRCheese>())
            {
                if (c == null) continue;
                bool inside = Store.Contains(c.transform.position, 0.1f);
                if (inside && !_dimmed.Contains(c)) { _dimmed.Add(c); c.GlowSuppressed = true; }
                else if (!inside && _dimmed.Contains(c)) { _dimmed.Remove(c); c.GlowSuppressed = false; }
            }
        }

        // ── 5：双拉杆铁笼 ──────────────────────────────────────────────
        // 黏液瓶锁在最里头的铁笼里。两根拉杆一前一后，中间隔着几排 S 形货架；
        // 拉下第一根后 leverWindow 秒内拉下第二根，笼门就升起来（单人是冲刺赛跑，联机两只老鼠各拉一根）。
        private Vector3[] _levers = new Vector3[0];
        private Transform[] _leverHandles = new Transform[0];
        private Renderer[] _leverLamps = new Renderer[0];
        private Transform _gate;
        private BoxCollider _gateCol;
        private float _gateLift;
        private readonly float[] _leverDownAt = { -99f, -99f };
        private Material _lampOn, _lampOff;

        private void BuildLevers()
        {
            Material bars = Mat("CageBars", new Color(0.22f, 0.23f, 0.25f), 0.7f, 0.5f);
            Material shelf = Mat("LeverShelf", new Color(0.46f, 0.50f, 0.55f), 0.35f, 0.4f);
            Material post = Mat("LeverPost", new Color(0.18f, 0.18f, 0.20f), 0.5f, 0.4f);
            Material handle = Mat("LeverHandle", new Color(0.85f, 0.15f, 0.12f), 0.2f, 0.5f);
            _lampOff = Mat("LampOff", new Color(0.5f, 0.05f, 0.05f), 0f, 0.5f, new Color(0.5f, 0.02f, 0.02f));
            _lampOn = Mat("LampOn", new Color(0.1f, 0.8f, 0.2f), 0f, 0.5f, new Color(0.1f, 0.9f, 0.2f));

            // 铁笼
            const float cageW = 1.8f, cageD = 1.5f, ch = 0.9f, gateW = 0.8f;
            float cu = Mathf.Lerp(_u0 + 1.3f, _u1 - 1.3f, _rng.Value());
            float cv0 = _v1 - cageD, cv1 = _v1;
            CagePanel(cu - cageW * 0.5f, cv0, cu - cageW * 0.5f, cv1, ch, bars, _root);
            CagePanel(cu + cageW * 0.5f, cv0, cu + cageW * 0.5f, cv1, ch, bars, _root);
            CagePanel(cu - cageW * 0.5f, cv1, cu + cageW * 0.5f, cv1, ch, bars, _root);
            CagePanel(cu - cageW * 0.5f, cv0, cu - gateW * 0.5f, cv0, ch, bars, _root);
            CagePanel(cu + gateW * 0.5f, cv0, cu + cageW * 0.5f, cv0, ch, bars, _root);

            var gate = new GameObject("Gate");
            gate.transform.SetParent(_root, false);
            _gate = gate.transform;
            _gateCol = CagePanel(cu - gateW * 0.5f, cv0, cu + gateW * 0.5f, cv0, ch, bars, _gate);

            // S 形货架：几排横跨整个店宽，每排在一头留 0.9 米的口，两排的口一左一右
            float rowV0 = _v0 + 1.3f, rowV1 = cv0 - 0.9f;
            int rowsN = Mathf.Clamp(Mathf.FloorToInt((rowV1 - rowV0) / 1.4f) + 1, 1, 3);
            float lastGapLeft = 0f;
            for (int i = 0; i < rowsN; i++)
            {
                float v = rowsN == 1 ? (rowV0 + rowV1) * 0.5f : Mathf.Lerp(rowV0, rowV1, i / (float)(rowsN - 1));
                bool gapLeft = (i & 1) == 0;
                lastGapLeft = gapLeft ? 1f : 0f;
                float a = gapLeft ? _u0 + 0.9f : _u0, b = gapLeft ? _u1 : _u1 - 0.9f;
                Box("Shelf", (a + b) * 0.5f, 0.45f, v, b - a, 0.9f, 0.14f, shelf, true);
            }

            // 拉杆 A：区的最前面、和第一排口相反的那一头；拉杆 B：最后一排之后、和最后一个口相反的那一头
            bool firstGapLeft = true;
            float au = firstGapLeft ? _u1 - 0.5f : _u0 + 0.5f;
            float bu = lastGapLeft > 0.5f ? _u1 - 0.5f : _u0 + 0.5f;
            if (Mathf.Abs(bu - cu) < cageW * 0.5f + 0.4f) bu = bu > cu ? cu + cageW * 0.5f + 0.45f : cu - cageW * 0.5f - 0.45f;
            bu = Mathf.Clamp(bu, _u0 + 0.35f, _u1 - 0.35f);
            float[] lu = { au, bu };
            float[] lv = { _v0 + 0.45f, cv0 - 0.4f };
            _levers = new Vector3[2];
            _leverHandles = new Transform[2];
            _leverLamps = new Renderer[2];
            for (int i = 0; i < 2; i++)
            {
                Box("LeverBase", lu[i], 0.04f, lv[i], 0.22f, 0.08f, 0.22f, post, true);
                Box("LeverPost", lu[i], 0.30f, lv[i], 0.07f, 0.50f, 0.07f, post, true);
                var pivot = new GameObject("LeverPivot");
                pivot.transform.SetParent(_root, false);
                pivot.transform.localPosition = new Vector3(lu[i], 0.52f, -lv[i]);
                GameObject hnd = Box("Handle", 0f, 0f, 0f, 0.04f, 0.04f, 0.34f, handle, false);
                hnd.transform.SetParent(pivot.transform, false);
                hnd.transform.localPosition = new Vector3(0f, 0f, 0.15f);
                _leverHandles[i] = pivot.transform;
                GameObject lamp = Box("Lamp", lu[i], 0.62f, lv[i], 0.07f, 0.07f, 0.07f, _lampOff, false);
                _leverLamps[i] = lamp.GetComponent<Renderer>();
                var lg = new GameObject("LeverGlow");
                lg.transform.SetParent(_root, false);
                lg.transform.position = W(lu[i], 0.7f, lv[i]);
                var l = lg.AddComponent<Light>();
                l.type = LightType.Point;
                l.color = new Color(1f, 0.8f, 0.4f);
                l.range = 1.4f;
                l.intensity = 0.7f;
                l.shadows = LightShadows.None;
                _levers[i] = W(lu[i], 0f, lv[i]);
            }

            GoalWorld = W(cu, 0.003f, cv0 + cageD * 0.5f);
        }

        /// <summary>一面铁笼：一块有碰撞的薄板（看不见）+ 一排细竖杆 + 上下横杆。</summary>
        private BoxCollider CagePanel(float ua, float va, float ub, float vb, float h, Material bars, Transform parent)
        {
            bool alongU = Mathf.Abs(vb - va) < 0.001f;
            float len = alongU ? Mathf.Abs(ub - ua) : Mathf.Abs(vb - va);
            float uc = (ua + ub) * 0.5f, vc = (va + vb) * 0.5f;

            var colGo = new GameObject("CageWall");
            colGo.transform.SetParent(parent, false);
            colGo.transform.localPosition = new Vector3(uc, h * 0.5f, -vc);
            var col = colGo.AddComponent<BoxCollider>();
            col.size = alongU ? new Vector3(len, h, 0.06f) : new Vector3(0.06f, h, len);

            GameObject Rail(float y) => Box("Rail", uc, y, vc, alongU ? len : 0.03f, 0.03f, alongU ? 0.03f : len, bars, false, parent);
            Rail(0.03f);
            Rail(h - 0.015f);
            int n = Mathf.Max(2, Mathf.RoundToInt(len / 0.1f));
            for (int i = 0; i <= n; i++)
            {
                float t = i / (float)n;
                float u = alongU ? Mathf.Lerp(ua, ub, t) : uc;
                float v = alongU ? vc : Mathf.Lerp(va, vb, t);
                Box("Bar", u, h * 0.5f, v, 0.018f, h, 0.018f, bars, false, parent);
            }
            return col;
        }

        /// <summary>离 pos 最近（range 以内）的店内拉杆。</summary>
        public static bool NearestLever(Vector3 pos, float range, out SRStorePuzzle puzzle, out int index, out float distance)
        {
            puzzle = null;
            index = -1;
            distance = range;
            foreach (SRStorePuzzle p in ActiveList)
            {
                if (p == null || p.PuzzleKind != Kind.Levers) continue;
                for (int i = 0; i < p._levers.Length; i++)
                {
                    float d = FlatDist(p._levers[i], pos);
                    if (d > distance || Mathf.Abs(p._levers[i].y - pos.y) > 1f) continue;
                    distance = d;
                    puzzle = p;
                    index = i;
                }
            }
            return puzzle != null;
        }

        /// <summary>服务器：某只老鼠拉了 index 号拉杆（SRGame 已经核过它是活老鼠）。</summary>
        public void ServerPullLever(SRGame game, int index, SRRole rat)
        {
            if (PuzzleKind != Kind.Levers || index < 0 || index >= _levers.Length) return;
            if (FlatDist(_levers[index], rat.transform.position) > 1.8f) return;

            int bits = game.PuzzleBits;
            if ((bits & BitGateOpen) != 0) return;
            int bit = index == 0 ? BitLeverA : BitLeverB;
            if ((bits & bit) != 0) return;

            bits |= bit;
            _leverDownAt[index] = Time.time;
            if ((bits & (BitLeverA | BitLeverB)) == (BitLeverA | BitLeverB))
            {
                bits |= BitGateOpen;
                game.ServerSetPuzzleBits(bits);
                game.ServerStorePuzzleEvent(Store.StoreId, EvGateOpen, 0, ulong.MaxValue);
                return;
            }

            game.ServerSetPuzzleBits(bits);
            game.ServerStorePuzzleEvent(Store.StoreId, EvLeverDown, index, ulong.MaxValue);
        }

        private void ServerTickLevers(SRGame game)
        {
            int bits = game.PuzzleBits;
            if ((bits & BitGateOpen) != 0) return;
            bool changed = false;
            for (int i = 0; i < 2; i++)
            {
                int bit = i == 0 ? BitLeverA : BitLeverB;
                if ((bits & bit) == 0 || Time.time - _leverDownAt[i] < leverWindow) continue;
                bits &= ~bit;
                changed = true;
            }
            if (!changed) return;
            game.ServerSetPuzzleBits(bits);
            game.ServerStorePuzzleEvent(Store.StoreId, EvLeverReset, 0, ulong.MaxValue);
        }

        private void UpdateLeverView()
        {
            SRGame game = SRGame.Instance;
            int bits = game != null ? game.PuzzleBits : 0;
            for (int i = 0; i < _leverHandles.Length; i++)
            {
                bool down = (bits & (i == 0 ? BitLeverA : BitLeverB)) != 0 || (bits & BitGateOpen) != 0;
                Quaternion want = Quaternion.Euler(down ? 55f : -40f, 0f, 0f);
                _leverHandles[i].localRotation = Quaternion.Slerp(_leverHandles[i].localRotation, want, 10f * Time.deltaTime);
                if (_leverLamps[i] != null) _leverLamps[i].sharedMaterial = down ? _lampOn : _lampOff;
            }

            bool open = (bits & BitGateOpen) != 0;
            _gateLift = Mathf.MoveTowards(_gateLift, open ? 0.95f : 0f, Time.deltaTime * 1.2f);
            if (_gate != null) _gate.localPosition = new Vector3(0f, _gateLift, 0f);
            if (_gateCol != null) _gateCol.enabled = !open;
        }

        // ── 3+：易拉罐地面 ─────────────────────────────────────────────
        // 整片地上铺满空罐子和锡纸，只有一条弯弯曲曲的「空地」能安静地走过去。
        // 难的这一版：踩上罐子就响（不用跑），一响附近的猫就跑到店门口守着 —— 拿到奶酪还得想好怎么出去。
        private int _nCols, _nRows;
        private float _nCell, _nCw;
        private bool[,] _quiet;
        private Transform[,] _tiles;
        private float[,] _tileKick;
        private float _lastClatter = -99f;
        private readonly Dictionary<ulong, Vector3> _lastPos = new Dictionary<ulong, Vector3>();

        private void BuildNoisy()
        {
            _nCell = 0.6f;
            _nCols = Mathf.Clamp(Mathf.FloorToInt((_u1 - _u0) / _nCell), 4, 16);
            _nRows = Mathf.Clamp(Mathf.FloorToInt((_v1 - _v0) / _nCell), 4, 14);
            _nCw = (_u1 - _u0) / _nCols;
            int entry = Mathf.Clamp(Mathf.FloorToInt((0f - _u0) / _nCw), 0, _nCols - 1);

            // 用迷宫的生成树找一条弯路：从入口到最后一行里离得最远的那一格
            var open = new bool[_nCols, _nRows, 4];
            CarveMaze(_nCols, _nRows, entry, 0, open);
            int[,] dist = MazeDistances(_nCols, _nRows, entry, 0, open);
            // 终点（奶酪放这儿）：靠后几行里路最远的那一格，但不能贴墙 ——
            // 网格横向拉满整个店宽，最外两列的格子中心离墙面只有半格（约 0.3 米），
            // 奶酪会一半埋进白墙 / 靠墙货架里。所以两侧的列不要，并且这一格的地面上方不能和店里原有的
            // 墙 / 货架 / 柜台碰撞体重叠（同 HideShelvesInsideShop 的判断）。几何体每台机器都一样，结果也一样。
            Physics.SyncTransforms();
            int gc = -1, gr = _nRows - 1, best = -1;
            for (int r = _nRows - 1; r >= Mathf.Max(0, _nRows - 3) && gc < 0; r--)
            {
                for (int c = 1; c < _nCols - 1; c++)
                {
                    if (dist[c, r] <= best || !NoisyGoalClear(c, r)) continue;
                    best = dist[c, r]; gc = c; gr = r;
                }
            }
            if (gc < 0)
            {
                // 实在找不到（很窄的店）：退回中间那一列的最后一格，至少离两面墙都最远。
                gc = _nCols / 2; gr = _nRows - 1;
                Debug.LogWarning("[SR] 易拉罐店 #" + Store.StoreId + "：靠后几行没有不贴墙的格子，奶酪放在中间列");
            }

            _quiet = new bool[_nCols, _nRows];
            int pc = gc, pr = gr;
            _quiet[pc, pr] = true;
            while (dist[pc, pr] > 0)
            {
                int[] dc = { 0, 1, 0, -1 }, dr = { -1, 0, 1, 0 };
                for (int k = 0; k < 4; k++)
                {
                    if (!open[pc, pr, k]) continue;
                    int nc = pc + dc[k], nr = pr + dr[k];
                    if (dist[nc, nr] != dist[pc, pr] - 1) continue;
                    pc = nc; pr = nr;
                    break;
                }
                _quiet[pc, pr] = true;
            }

            Material tin = Mat("Tin", new Color(0.78f, 0.80f, 0.82f), 0.85f, 0.75f);
            Material tinRed = Mat("TinRed", new Color(0.70f, 0.12f, 0.10f), 0.6f, 0.6f);
            Material foil = Mat("Foil", new Color(0.70f, 0.72f, 0.75f), 0.9f, 0.85f);
            _tiles = new Transform[_nCols, _nRows];
            _tileKick = new float[_nCols, _nRows];
            for (int c = 0; c < _nCols; c++)
            for (int r = 0; r < _nRows; r++)
            {
                if (_quiet[c, r]) continue;
                var tile = new GameObject("Noisy");
                tile.transform.SetParent(_root, false);
                float u = _u0 + _nCw * (c + 0.5f), v = _v0 + _nCell * (r + 0.5f);
                tile.transform.localPosition = new Vector3(u, 0f, -v);
                _tiles[c, r] = tile.transform;
                Box("Foil", 0f, 0.003f, 0f, _nCw - 0.04f, 0.006f, _nCell - 0.04f, foil, false, tile.transform);
                for (int k = 0; k < 2; k++)
                {
                    GameObject canGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    DestroyImmediate(canGo.GetComponent<Collider>());
                    canGo.name = "Can";
                    canGo.transform.SetParent(tile.transform, false);
                    canGo.transform.localScale = new Vector3(0.07f, 0.06f, 0.07f);
                    canGo.transform.localPosition = new Vector3((_rng.Value() - 0.5f) * _nCw * 0.6f, 0.036f,
                                                                (_rng.Value() - 0.5f) * _nCell * 0.6f);
                    canGo.transform.localRotation = Quaternion.Euler(90f, _rng.Value() * 360f, 0f);
                    var rend = canGo.GetComponent<Renderer>();
                    rend.sharedMaterial = k == 0 ? tin : tinRed;
                    rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }

            GoalWorld = W(_u0 + _nCw * (gc + 0.5f), 0.003f, _v0 + _nCell * (gr + 0.5f));
        }

        /// <summary>
        /// 这一格能放奶酪吗：格子中间一块 0.6×0.35×0.6 米（比奶酪大一圈）的空间里，没有店里原有的墙 / 货架 / 柜台。
        /// </summary>
        private bool NoisyGoalClear(int c, int r)
        {
            Vector3 center = W(_u0 + _nCw * (c + 0.5f), 0.22f, _v0 + _nCell * (r + 0.5f));
            var half = new Vector3(0.30f, 0.17f, 0.30f);
            int n = Physics.OverlapBoxNonAlloc(center, half, OverlapBuf, Store.transform.rotation, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                if (IsShopGeometry(OverlapBuf[i])) return false;
            }
            return true;
        }

        private bool NoisyCell(Vector3 world, out int c, out int r)
        {
            Vector2 uv = Store.ToUV(world);
            c = Mathf.FloorToInt((uv.x - _u0) / _nCw);
            r = Mathf.FloorToInt((uv.y - _v0) / _nCell);
            if (c < 0 || r < 0 || c >= _nCols || r >= _nRows) return false;
            return !_quiet[c, r];
        }

        // 每只老鼠上一次「响」在哪一格、什么时候 —— 每踩进一格新的罐子格就响一声；
        // 叫猫（看门猫 / 提醒玩家猫）另外按 clatterCooldown 限频。
        private readonly Dictionary<ulong, int> _lastNoisyCell = new Dictionary<ulong, int>();
        private readonly Dictionary<ulong, float> _lastNoisyAt = new Dictionary<ulong, float>();
        private const int AlertFlag = 1 << 20;

        private void ServerTickNoisy(SRGame game)
        {
            foreach (SRRole rat in Rats())
            {
                ulong id = rat.NetworkObjectId;
                Vector3 p = rat.transform.position;
                bool had = _lastPos.TryGetValue(id, out Vector3 last);
                _lastPos[id] = p;
                if (!had || Time.deltaTime <= 0f) continue;
                if (Mathf.Abs(p.y - Store.transform.position.y) > 1f) continue;   // 下水道里的不算
                if (!NoisyCell(p, out int c, out int r))
                {
                    _lastNoisyCell[id] = -1;
                    continue;
                }
                float speed = FlatDist(p, last) / Time.deltaTime;
                if (speed < 0.4f || speed > 30f) continue;          // 站着不动 / 被瞬移

                int cell = c + r * _nCols;
                _lastNoisyCell.TryGetValue(id, out int prevCell);
                _lastNoisyAt.TryGetValue(id, out float prevAt);
                // 新的一格 → 响；一直在同一格里走动 → 每 0.45 秒再响一声
                bool newCell = !_lastNoisyCell.ContainsKey(id) || prevCell != cell;
                if (!newCell && Time.time - prevAt < 0.45f) continue;
                _lastNoisyCell[id] = cell;
                _lastNoisyAt[id] = Time.time;

                bool alert = Time.time - _lastClatter >= clatterCooldown;
                if (alert) _lastClatter = Time.time;
                // 带上是哪只老鼠踩的：猫的屏幕上要把它画到小地图上。
                game.ServerStorePuzzleEvent(Store.StoreId, EvClatter, cell | (alert ? AlertFlag : 0), rat.OwnerClientId);
                if (!alert) continue;

                AlertCats(Store.DoorOutside);
                Debug.Log("[SR] 易拉罐响了：店 #" + Store.StoreId + "，" + rat.RoleLabel);
            }
        }

        // ── 罐子的声音（Resources/StrayRat/CanClank，所有机器在那一格的位置放一声）──
        private static AudioClip _clank;
        private static bool _clankLoaded;

        private void PlayClank(int c, int r, bool loud)
        {
            if (!_clankLoaded)
            {
                _clankLoaded = true;
                _clank = Resources.Load<AudioClip>("StrayRat/CanClank");
                if (_clank == null) Debug.LogWarning("[SR] 找不到 Resources/StrayRat/CanClank");
            }
            if (_clank == null) return;

            Vector3 at = W(_u0 + _nCw * (c + 0.5f), 0.05f, _v0 + _nCell * (r + 0.5f));
            var go = new GameObject("CanClank");
            go.transform.position = at;
            var src = go.AddComponent<AudioSource>();
            src.clip = _clank;
            src.spatialBlend = 1f;               // 3D：离得越近越响，猫在街上也隐约听得见
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = 1.5f;
            src.maxDistance = 22f;
            src.volume = loud ? 1f : 0.75f;
            src.pitch = Random.Range(0.88f, 1.12f);   // 每一声音高略不同，不至于像同一段录音在循环
            src.Play();
            Destroy(go, _clank.length / Mathf.Max(0.5f, src.pitch) + 0.1f);
        }

        private SRCatBot _guardCat;

        /// <summary>
        /// 服务器：易拉罐响了。单人：在街对面生成一只看门猫，过马路走到店门口，
        /// 在门前来回踱 guardPaceSeconds 秒再走回去消失（已经有一只就把时间重新计满）。
        /// bot 没有寻路，所以不让巡逻的猫自己找过来 —— 隔着楼它根本走不到。
        /// 联机：玩家猫收到一声「听见」。
        /// </summary>
        private void AlertCats(Vector3 door)
        {
            SRCat cat = SRCat.FindCat();
            if (cat != null) cat.NotifySound(door, 1f);

            SRGame game = SRGame.Instance;
            if (game == null || !game.SinglePlayer) return;

            if (_guardCat != null)
            {
                _guardCat.ExtendGuard();
                return;
            }

            SRCatBot template = null;
            foreach (SRCatBot b in FindObjectsOfType<SRCatBot>(true))
            {
                if (b != null && !b.IsGuard) { template = b; break; }
            }
            if (template == null) return;

            Vector3 doorPlane = Store.transform.position;
            Vector3 outward = Store.transform.forward;
            Vector3 side = Store.transform.right;
            // 街对面那条人行道的中间（主街路面 ±3，人行道 3.6 宽 ⇒ 中线在 ∓4.8）
            var spawn = new Vector3(doorPlane.x, 0.2f, -Mathf.Sign(doorPlane.z) * 4.8f);
            Vector3 front = doorPlane + outward * 1.5f;
            Vector3 pa = front + side * 1.8f;
            Vector3 pb = front - side * 1.8f;

            GameObject clone = Instantiate(template.gameObject);
            clone.name = "GuardCat_Store" + Store.StoreId;
            clone.SetActive(true);
            _guardCat = clone.GetComponent<SRCatBot>();
            _guardCat.BeginGuard(spawn, pa, pb, guardPaceSeconds);
            Debug.Log("[SR] 看门猫出动：店 #" + Store.StoreId);
        }

        // ═══════════════════════════════════════════════════════ 每帧
        private void Update()
        {
            if (Store == null) return;

            SRGame game = SRGame.Instance;
            if (game != null && game.IsServer && game.IsSpawned && ServerLive(game))
            {
                switch (PuzzleKind)
                {
                    case Kind.Spray1:
                    case Kind.Spray2:
                    case Kind.Spray3: ServerTickSpray(game); break;
                    case Kind.Levers: ServerTickLevers(game); break;
                    case Kind.NoisyHard: ServerTickNoisy(game); break;
                }
            }

            if (PuzzleKind == Kind.Dark) UpdateDark();
            if (PuzzleKind == Kind.Levers) UpdateLeverView();
            UpdateSprayView();
            UpdateTiles();
        }

        private static bool ServerLive(SRGame game)
        {
            if (game.Ended) return false;
            SRLevelDirector director = SRLevelDirector.Instance;
            return director == null || !director.Active || director.ThreatsLive;
        }

        // ═══════════════════════════════════════════════════════ 事件（所有机器）
        public void ClientEvent(int evt, int arg, ulong ratClientId)
        {
            SRHud hud = SRHud.Instance;
            SRRole me = SRStore.LocalRole();
            bool meRat = me != null && me.IsRat;
            bool meInside = meRat && Store.Contains(me.transform.position, 0.3f);

            switch (evt)
            {
                case EvSprayWarn:
                    _warnStart = Time.time;
                    _fireAt = Time.time + arg / 10f;
                    StartAlarm();   // 红灯一闪就响警报，喷出那一刻停
                    if (meInside && hud != null) hud.Toast("PESTICIDE SPRAY  ·  GET BEHIND SOMETHING", SRHud.AlertKind.Danger, arg / 10f + 0.5f);
                    break;
                case EvSprayFire:
                    _fireAt = -99f;
                    foreach (Vector3 n in _nozzlePos) SpawnMist(n);
                    // 声音：正常情况下预警时已经提前 sprayLeadIn 秒开始放了，这里只定「再响 sprayTail 秒就停」。
                    // 中途加入、没收到预警的机器，从这一刻补放。
                    if (_spraySrc == null || !_spraySrc.isPlaying) StartSpraySound();
                    _sprayStopAt = Time.time + sprayTail;
                    break;
                case EvSprayHit:
                    if (me != null && me.OwnerClientId == ratClientId && hud != null)
                        hud.Toast(arg == 1 ? "SPRAYED OUT OF THE SHOP  ·  YOU DROPPED THE CHEESE"
                                           : "SPRAYED  ·  KNOCKED OUT OF THE SHOP", SRHud.AlertKind.Danger);
                    break;
                case EvClatter:
                {
                    bool alert = (arg & AlertFlag) != 0;
                    int cell = arg & (AlertFlag - 1);
                    if (_tiles != null && _nCols > 0)
                    {
                        int c = cell % _nCols, r = cell / _nCols;
                        PlayClank(c, r, alert);
                        for (int dc = -1; dc <= 1; dc++)
                        for (int dr = -1; dr <= 1; dr++)
                        {
                            int nc = c + dc, nr = r + dr;
                            if (nc < 0 || nr < 0 || nc >= _nCols || nr >= _nRows) continue;
                            _tileKick[nc, nr] = dc == 0 && dr == 0 ? 1f : 0.5f;
                        }
                    }
                    // 猫 + 踩响罐子的那只老鼠自己：小地图上出现这只老鼠（每响一声刷新一次），
                    // 和吱一声 / 惊飞鸽子同一张图 —— 老鼠自己看得见「我暴露了」。
                    bool stepper = me != null && me.IsRat && me.OwnerClientId == ratClientId;
                    if (hud != null && me != null && (me.IsCat || stepper)) hud.OnCanClatter(ratClientId);

                    if (alert && hud != null)
                    {
                        if (stepper) hud.Toast("CLATTER!  ·  THE CAT SAW WHERE YOU ARE", SRHud.AlertKind.Danger);
                        else if (meInside) hud.Toast("CLATTER!  ·  THE CAT HEARD THAT", SRHud.AlertKind.Danger);
                        else if (me != null && me.IsCat) hud.Toast("YOU HEARD CANS  ·  A SHOP ON THE MAIN STREET", SRHud.AlertKind.Info);
                    }
                    break;
                }
                case EvLeverDown:
                    if (meRat && hud != null)
                        hud.Toast("LEVER " + (arg + 1) + " OF 2 DOWN  ·  PULL THE OTHER ONE IN " + Mathf.RoundToInt(leverWindow) + " S", SRHud.AlertKind.Info, leverWindow);
                    break;
                case EvLeverReset:
                    if (meRat && hud != null) hud.Toast("TOO SLOW  ·  THE LEVER SPRANG BACK", SRHud.AlertKind.Danger);
                    break;
                case EvGateOpen:
                    if (meRat && hud != null) hud.Toast("THE CAGE IS OPEN", SRHud.AlertKind.Good);
                    break;
            }
        }

        // ── 喷雾的画面：红灯闪 + 一团团往外扩的白绿色雾 ────────────────
        private struct Puff
        {
            public GameObject Go;
            public Material Mat;
            public Vector3 From, Vel;
            public float Born;
        }

        private readonly List<Puff> _puffs = new List<Puff>();
        private static Material _mistTemplate;

        private void SpawnMist(Vector3 nozzle)
        {
            if (_mistTemplate == null)
            {
                Shader sh = Shader.Find("Sprites/Default");
                _mistTemplate = new Material(sh != null ? sh : Shader.Find("Standard"));
            }
            for (int i = 0; i < 7; i++)
            {
                GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                DestroyImmediate(go.GetComponent<Collider>());
                go.name = "Mist";
                go.transform.SetParent(_root, true);
                var mat = new Material(_mistTemplate) { color = new Color(0.82f, 1f, 0.70f, 0.35f) };
                var rend = go.GetComponent<Renderer>();
                rend.sharedMaterial = mat;
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                Vector3 spread = Quaternion.Euler(Random.Range(-12f, 12f), Random.Range(-35f, 35f), 0f) * Vector3.forward;
                Vector3 dir = Quaternion.LookRotation(_sprayDir) * spread;
                _puffs.Add(new Puff { Go = go, Mat = mat, From = nozzle, Vel = dir * Random.Range(3.5f, 6f), Born = Time.time });
            }
        }

        // ── 喷雾的声音（Resources/StrayRat/PesticideSpray）：喷前 sprayLeadIn 秒起、喷后 sprayTail 秒止 ──
        private static AudioClip _sprayClip;
        private static bool _sprayClipLoaded;
        private AudioSource _spraySrc;
        private float _sprayStopAt = -1f;

        private void StartSpraySound()
        {
            if (!_sprayClipLoaded)
            {
                _sprayClipLoaded = true;
                _sprayClip = Resources.Load<AudioClip>("StrayRat/PesticideSpray");
                if (_sprayClip == null) Debug.LogWarning("[SR] 找不到 Resources/StrayRat/PesticideSpray");
            }
            if (_sprayClip == null || _nozzlePos.Count == 0) return;

            if (_spraySrc == null)
            {
                var go = new GameObject("SpraySound");
                go.transform.SetParent(_root, true);
                Vector3 mid = Vector3.zero;
                foreach (Vector3 n in _nozzlePos) mid += n;
                go.transform.position = mid / _nozzlePos.Count;
                _spraySrc = go.AddComponent<AudioSource>();
                _spraySrc.clip = _sprayClip;
                _spraySrc.playOnAwake = false;
                _spraySrc.loop = false;
                _spraySrc.spatialBlend = 1f;      // 3D：店里听得清，街上隐约听得见
                _spraySrc.rolloffMode = AudioRolloffMode.Linear;
                _spraySrc.minDistance = 2f;
                _spraySrc.maxDistance = 20f;
            }

            _spraySrc.volume = 1f;
            _spraySrc.time = 0f;
            _spraySrc.Play();
            // 万一喷的事件没到（掉线 / 回合结束），最多响到预定喷出时刻之后 sprayTail 秒。
            _sprayStopAt = (_fireAt > Time.time ? _fireAt : Time.time) + sprayTail;
        }

        // ── 预警警报（Resources/StrayRat/SprayAlarm）：红灯开始闪时响，喷出那一刻淡出 ──
        private static AudioClip _alarmClip;
        private static bool _alarmClipLoaded;
        private AudioSource _alarmSrc;

        private void StartAlarm()
        {
            if (!_alarmClipLoaded)
            {
                _alarmClipLoaded = true;
                _alarmClip = Resources.Load<AudioClip>("StrayRat/SprayAlarm");
                if (_alarmClip == null) Debug.LogWarning("[SR] 找不到 Resources/StrayRat/SprayAlarm");
            }
            if (_alarmClip == null || _nozzlePos.Count == 0) return;

            if (_alarmSrc == null)
            {
                var go = new GameObject("SprayAlarm");
                go.transform.SetParent(_root, true);
                Vector3 mid = Vector3.zero;
                foreach (Vector3 n in _nozzlePos) mid += n;
                go.transform.position = mid / _nozzlePos.Count + Vector3.up * 0.2f;
                _alarmSrc = go.AddComponent<AudioSource>();
                _alarmSrc.clip = _alarmClip;
                _alarmSrc.playOnAwake = false;
                _alarmSrc.loop = true;            // 预警比这段声音长时接着响
                _alarmSrc.spatialBlend = 1f;
                _alarmSrc.rolloffMode = AudioRolloffMode.Linear;
                _alarmSrc.minDistance = 2f;
                _alarmSrc.maxDistance = 22f;
            }

            _alarmSrc.volume = alarmVolume;
            _alarmSrc.time = 0f;
            _alarmSrc.Play();
        }

        private void UpdateAlarm()
        {
            if (_alarmSrc == null || !_alarmSrc.isPlaying) return;
            if (_fireAt > Time.time) return;   // 还在预警：红灯在闪

            // 已经喷了（或者预警被打断）：0.1 秒淡出再停，硬切会「咔」一声。
            _alarmSrc.volume = Mathf.MoveTowards(_alarmSrc.volume, 0f, Time.deltaTime * alarmVolume / 0.1f);
            if (_alarmSrc.volume <= 0.001f)
            {
                _alarmSrc.Stop();
                _alarmSrc.volume = alarmVolume;
            }
        }

        private void UpdateSpraySound()
        {
            UpdateAlarm();
            // 预警期间，到了「喷出前 sprayLeadIn 秒」那一刻开始放。
            if (_fireAt > Time.time && Time.time >= _fireAt - sprayLeadIn &&
                (_spraySrc == null || !_spraySrc.isPlaying))
            {
                StartSpraySound();
            }

            if (_spraySrc == null || !_spraySrc.isPlaying || _sprayStopAt < 0f) return;

            // 到点后用 0.08 秒淡出，硬切会「咔」一声。
            float left = _sprayStopAt - Time.time;
            if (left <= 0f)
            {
                _spraySrc.Stop();
                _spraySrc.volume = 1f;
                _sprayStopAt = -1f;
            }
            else if (left < 0.08f)
            {
                _spraySrc.volume = left / 0.08f;
            }
        }

        private void UpdateSprayView()
        {
            if (_nozzlePos.Count > 0) UpdateSpraySound();

            if (_nozzleLights.Count > 0)
            {
                bool warning = _fireAt > Time.time;
                float k = warning ? (Mathf.Repeat((Time.time - _warnStart) * 5f, 1f) < 0.5f ? 3.2f : 0.3f) : 0.25f;
                foreach (Light l in _nozzleLights) if (l != null) l.intensity = k;
            }

            for (int i = _puffs.Count - 1; i >= 0; i--)
            {
                Puff p = _puffs[i];
                float age = Time.time - p.Born;
                if (age > 0.9f || p.Go == null)
                {
                    if (p.Go != null) Destroy(p.Go);
                    if (p.Mat != null) Destroy(p.Mat);
                    _puffs.RemoveAt(i);
                    continue;
                }
                float t = age / 0.9f;
                p.Go.transform.position = p.From + p.Vel * (age * (1f - t * 0.5f));
                p.Go.transform.localScale = Vector3.one * Mathf.Lerp(0.15f, 1.3f, t);
                p.Mat.color = new Color(0.82f, 1f, 0.70f, 0.35f * (1f - t));
            }
        }

        private void UpdateTiles()
        {
            if (_tiles == null) return;
            for (int c = 0; c < _nCols; c++)
            for (int r = 0; r < _nRows; r++)
            {
                Transform tile = _tiles[c, r];
                if (tile == null || _tileKick[c, r] <= 0f) continue;
                _tileKick[c, r] = Mathf.Max(0f, _tileKick[c, r] - Time.deltaTime * 2f);
                float k = _tileKick[c, r];
                foreach (Transform can in tile)
                {
                    if (can.name != "Can") continue;
                    Vector3 lp = can.localPosition;
                    lp.y = 0.036f + Mathf.Abs(Mathf.Sin(Time.time * 30f + c * 3.1f)) * 0.05f * k;
                    can.localPosition = lp;
                }
            }
        }

        // ═══════════════════════════════════════════════════════ 工具
        private IEnumerable<SRRole> Rats()
        {
            foreach (SRRole r in FindObjectsOfType<SRRole>())
            {
                if (r != null && r.IsSpawned && r.IsRat && !r.Caught) yield return r;
            }
        }

        /// <summary>a → b 之间除了 ignoreA / ignoreB 自己的碰撞体以外，什么都没挡着。</summary>
        public static bool ClearLine(Vector3 a, Vector3 b, Transform ignoreA, Transform ignoreB)
        {
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 1e-4f) return true;
            RaycastHit[] hits = Physics.RaycastAll(a, d / len, len, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            foreach (RaycastHit h in hits)
            {
                if (h.collider == null) continue;
                Transform t = h.collider.transform;
                if (ignoreA != null && t.IsChildOf(ignoreA.root)) continue;
                if (ignoreB != null && t.IsChildOf(ignoreB.root)) continue;
                if (h.collider.GetComponentInParent<SRRole>() != null) continue;   // 别的老鼠不算挡
                return false;
            }
            return true;
        }

        private GameObject Box(string name, float u, float y, float v, float su, float sy, float sv,
                               Material mat, bool collider, Transform parent = null)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent != null ? parent : _root, false);
            go.transform.localPosition = new Vector3(u, y, -v);
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = new Vector3(su, sy, sv);
            go.GetComponent<Renderer>().sharedMaterial = mat;
            if (!collider) DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        private static readonly Dictionary<string, Material> MatCache = new Dictionary<string, Material>();

        private static Material Mat(string key, Color color, float metallic, float smooth, Color? emission = null)
        {
            if (MatCache.TryGetValue(key, out Material m) && m != null) return m;
            Shader sh = Shader.Find("Standard");
            if (sh == null) sh = Shader.Find("Legacy Shaders/Diffuse");
            m = new Material(sh) { name = "Puzzle_" + key, color = color };
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
            if (emission.HasValue && m.HasProperty("_EmissionColor"))
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission.Value);
            }
            MatCache[key] = m;
            return m;
        }

        // 迷宫：递归回溯（用自己的随机数，保证每台机器搭出来一样）
        private void CarveMaze(int cols, int rows, int sc, int sr, bool[,,] open)
        {
            var seen = new bool[cols, rows];
            var stack = new Stack<Vector2Int>();
            stack.Push(new Vector2Int(sc, sr));
            seen[sc, sr] = true;
            int[] dc = { 0, 1, 0, -1 }, dr = { -1, 0, 1, 0 };
            var options = new List<int>(4);
            while (stack.Count > 0)
            {
                Vector2Int p = stack.Peek();
                options.Clear();
                for (int k = 0; k < 4; k++)
                {
                    int nc = p.x + dc[k], nr = p.y + dr[k];
                    if (nc < 0 || nr < 0 || nc >= cols || nr >= rows || seen[nc, nr]) continue;
                    options.Add(k);
                }
                if (options.Count == 0) { stack.Pop(); continue; }
                int dir = options[_rng.Range(options.Count)];
                int qc = p.x + dc[dir], qr = p.y + dr[dir];
                open[p.x, p.y, dir] = true;
                open[qc, qr, (dir + 2) % 4] = true;
                seen[qc, qr] = true;
                stack.Push(new Vector2Int(qc, qr));
            }
        }

        private static int[,] MazeDistances(int cols, int rows, int sc, int sr, bool[,,] open)
        {
            var d = new int[cols, rows];
            for (int c = 0; c < cols; c++) for (int r = 0; r < rows; r++) d[c, r] = -1;
            var q = new Queue<Vector2Int>();
            q.Enqueue(new Vector2Int(sc, sr));
            d[sc, sr] = 0;
            int[] dc = { 0, 1, 0, -1 }, dr = { -1, 0, 1, 0 };
            while (q.Count > 0)
            {
                Vector2Int p = q.Dequeue();
                for (int k = 0; k < 4; k++)
                {
                    if (!open[p.x, p.y, k]) continue;
                    int nc = p.x + dc[k], nr = p.y + dr[k];
                    if (nc < 0 || nr < 0 || nc >= cols || nr >= rows || d[nc, nr] >= 0) continue;
                    d[nc, nr] = d[p.x, p.y] + 1;
                    q.Enqueue(new Vector2Int(nc, nr));
                }
            }
            return d;
        }

        private static int[,] GridDistances(int cols, int rows, int sc, int sr, bool[,] blocked)
        {
            var d = new int[cols, rows];
            for (int c = 0; c < cols; c++) for (int r = 0; r < rows; r++) d[c, r] = -1;
            var q = new Queue<Vector2Int>();
            q.Enqueue(new Vector2Int(sc, sr));
            d[sc, sr] = 0;
            int[] dc = { 0, 1, 0, -1 }, dr = { -1, 0, 1, 0 };
            while (q.Count > 0)
            {
                Vector2Int p = q.Dequeue();
                for (int k = 0; k < 4; k++)
                {
                    int nc = p.x + dc[k], nr = p.y + dr[k];
                    if (nc < 0 || nr < 0 || nc >= cols || nr >= rows || blocked[nc, nr] || d[nc, nr] >= 0) continue;
                    d[nc, nr] = d[p.x, p.y] + 1;
                    q.Enqueue(new Vector2Int(nc, nr));
                }
            }
            return d;
        }

        private static float FlatDist(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>xorshift32：不用 System.Random，保证各平台（桌面 / 网页）同一个种子出同一串数。</summary>
        private sealed class Rng
        {
            private uint _s;

            public Rng(int seed)
            {
                _s = (uint)seed ^ 0x9E3779B9u;
                if (_s == 0) _s = 1;
                for (int i = 0; i < 4; i++) Next();
            }

            public uint Next()
            {
                _s ^= _s << 13;
                _s ^= _s >> 17;
                _s ^= _s << 5;
                return _s;
            }

            public int Range(int n) => n <= 0 ? 0 : (int)(Next() % (uint)n);

            public float Value() => (Next() & 0xFFFFFF) / 16777216f;
        }
    }
}
