// @role 一间临街铺子的门：关着 / 奶酪店（门虚掩一条只有老鼠钻得过的缝）/ 黏液店（门看着是关的，只有门扇最下面那块玻璃碎了）。每关由 SRGame 抽 3 间（2 奶酪 + 1 黏液），所有屏幕按同一个编号开门，并在店里摆这一关的谜题（SRStorePuzzle）。猫（玩家或 bot）一律进不去。
// @calls SRRole SRAutoDoor SRStorePuzzle
// @tune AjarAngle:float:10-45:奶酪店的门虚掩多少度（32° ≈ 老鼠能过、猫过不去）
// @tune CrackHeight:float:0.36-0.6:黏液店门扇底下那道缺口有多高（米），老鼠 0.30 高、猫 0.50 高
// @tune JamWidth:float:0.2-0.6:超市 / 肉店被抽中时自动门只开多宽（米）

using System.Collections.Generic;
using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 场景里每间临街铺子（含超市 / 肉店）都有一个 SRStore，由 SRBuild 生成并连好引用。
    ///
    /// 「这一关开哪几间」是一个整数（<see cref="Encode"/>），由 SRGame 的 NetworkVariable 同步，
    /// 每台机器收到后调 <see cref="ApplyLayout"/> 自己摆门 —— 门本身不是网络对象。
    ///
    /// 猫进不来的做法：门口一道 BoxCollider（catBar）。猫和老鼠用的是同一个玩家预制体、同样大小的
    /// CharacterController，所以不能靠「洞太小」；改成每台机器上给老鼠的控制器对 catBar 调
    /// <see cref="Physics.IgnoreCollision(Collider, Collider, bool)"/>。猫 bot 没有碰撞体，
    /// 它的避墙探针会撞到 catBar，另外 SRCatBot 每步都问一次 <see cref="CatBlocked"/>。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SRStore : MonoBehaviour
    {
        public enum Mode { Closed = 0, Cheese = 1, Spill = 2 }

        [Header("Identity")]
        [Tooltip("店的编号：0..N-1，SRBuild 按生成顺序写。布局编码里存的就是这个号。")]
        [SerializeField] private int storeId;

        [Header("Glass door (street shops)")]
        [Tooltip("门轴。门扇是它的子物体，绕本地 Y 轴转。")]
        [SerializeField] private Transform hinge;
        [Tooltip("门扇最下面那块踢脚板。黏液店把它和下层玻璃藏掉，露出一道缺口。")]
        [SerializeField] private GameObject kick;
        [SerializeField] private GameObject lowerGlass;
        [Tooltip("黏液店门里地上的几片碎玻璃。")]
        [SerializeField] private GameObject shards;
        [Tooltip("门扇的碰撞体（门扇的子物体，跟着门转）。")]
        [SerializeField] private BoxCollider leafCollider;

        [Header("Sliding door (market / butcher)")]
        [SerializeField] private SRAutoDoor autoDoor;
        [Tooltip("整个门洞的挡板：店没被抽中时自动门锁死，靠它挡人。")]
        [SerializeField] private BoxCollider autoBlock;
        [Tooltip("被抽中时自动门只开一条缝，缝两边的门扇位置由这两块挡着。")]
        [SerializeField] private BoxCollider autoJamL;
        [SerializeField] private BoxCollider autoJamR;

        [Header("Shared")]
        [Tooltip("只挡猫的空气墙（门外 20 公分）。老鼠的控制器对它 IgnoreCollision。")]
        [SerializeField] private BoxCollider catBar;
        [SerializeField] private float doorWidth = 1.2f;
        [SerializeField] private float doorHeight = 2.1f;
        [Tooltip("店堂地面中点（世界坐标）：奶酪 / 黏液瓶放这里。")]
        [SerializeField] private Vector3 center;
        [Tooltip("店堂包围盒（世界坐标）：用来判断「在不在店里」。")]
        [SerializeField] private Vector3 roomMin;
        [SerializeField] private Vector3 roomMax;

        [Header("Tuning")]
        [SerializeField] private float ajarAngle = 32f;
        [SerializeField] private float crackHeight = 0.42f;
        [SerializeField] private float jamWidth = 0.30f;

        // ── 全局登记 ───────────────────────────────────────────────────
        private static readonly List<SRStore> Registry = new List<SRStore>();
        private static readonly List<SRRole> RoleCache = new List<SRRole>();
        private static float _rolesAt = -99f;
        private static int _rolesFrame = -1;

        /// <summary>当前生效的布局编码（0 = 全部关门）。</summary>
        public static int LayoutCode { get; private set; }

        public static IReadOnlyList<SRStore> All => Registry;

        public int StoreId => storeId;
        public Mode Current { get; private set; } = Mode.Closed;
        public bool IsOpen => Current != Mode.Closed;
        public Vector3 Center => center;
        public float DoorWidth => doorWidth;
        public float DoorHeight => doorHeight;

        /// <summary>门外 / 门里各一个点（离地 0.15 米）：气味线从这两个点之间穿过门洞。</summary>
        public Vector3 DoorOutside => transform.position + transform.forward * 0.9f + Vector3.up * 0.15f;
        public Vector3 DoorInside => transform.position - transform.forward * 0.9f + Vector3.up * 0.15f;

        private float _angle;
        private float _targetAngle;
        private int _builtFor = -1;           // 这间店的谜题是按哪个布局编码搭的
        private SRStorePuzzle _puzzle;

        /// <summary>这一关店里的谜题（没开门 / 太小的店为 null）。</summary>
        public SRStorePuzzle Puzzle => _puzzle;

        /// <summary>奶酪 / 黏液瓶放哪：有谜题就放谜题的终点，否则店堂中间。</summary>
        public Vector3 GoalPoint => _puzzle != null ? _puzzle.GoalWorld : center;

        // ── 店内坐标系：u = 沿立面（transform.right），v = 从门扇平面往店里（-forward）──
        public float UMin { get; private set; }
        public float UMax { get; private set; }
        public float VMin { get; private set; }
        public float VMax { get; private set; }

        /// <summary>谜题区：柜台之后、后墙货架之前，整个店宽。</summary>
        public float ZoneV0 => 2.2f;
        public float ZoneV1 => VMax - 1.25f;

        /// <summary>摆得下谜题吗（超市 / 肉店店里已经是满的货架；太窄太浅的铺子也不要）。</summary>
        public bool PuzzleCapable => autoDoor == null && hinge != null
                                     && UMax - UMin >= 4.2f && ZoneV1 - ZoneV0 >= 5.0f;

        /// <summary>超市 / 肉店（自动门）。它们不进普通抽签：街区 1 的货架迷宫固定在超市，街区 2 的熄灯店固定在肉店。</summary>
        public bool IsAuto => autoDoor != null;

        /// <summary>两间自动门店里宽的那间是超市（8.5 米），窄的是肉店（6.5 米）。</summary>
        public bool IsMarket
        {
            get
            {
                if (!IsAuto) return false;
                foreach (SRStore s in Registry)
                {
                    if (s != null && s != this && s.IsAuto && s.UMax - s.UMin > UMax - UMin) return false;
                }
                return true;
            }
        }

        private static SRStore AutoStore(bool market)
        {
            foreach (SRStore s in Registry)
            {
                if (s != null && s.IsAuto && s.IsMarket == market) return s;
            }
            return null;
        }

        /// <summary>店内坐标 → 世界坐标（y 从店内地坪算起）。</summary>
        public Vector3 ToWorld(float u, float y, float v)
        {
            return transform.position + transform.right * u + Vector3.up * y - transform.forward * v;
        }

        public Vector2 ToUV(Vector3 world)
        {
            Vector3 d = world - transform.position;
            return new Vector2(Vector3.Dot(d, transform.right), -Vector3.Dot(d, transform.forward));
        }

        private void ComputeFrame()
        {
            float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                var c = new Vector3((i & 1) == 0 ? roomMin.x : roomMax.x, 0f, (i & 2) == 0 ? roomMin.z : roomMax.z);
                Vector2 uv = ToUV(c);
                u0 = Mathf.Min(u0, uv.x); u1 = Mathf.Max(u1, uv.x);
                v0 = Mathf.Min(v0, uv.y); v1 = Mathf.Max(v1, uv.y);
            }
            UMin = u0; UMax = u1; VMin = v0; VMax = v1;
        }

        private void OnEnable()
        {
            ComputeFrame();
            if (!Registry.Contains(this)) Registry.Add(this);
            Registry.Sort((a, b) => a.storeId.CompareTo(b.storeId));
            ApplyMode(ModeFor(LayoutCode, storeId), true);
        }

        private void OnDisable()
        {
            Registry.Remove(this);
        }

        // ── 布局编码：三个店号各占 8 位（存 id + 1，0 表示没有），第 24~27 位 = 谜题组（1..3）──
        public static int Encode(int cheeseA, int cheeseB, int spill, int puzzleSet)
        {
            return ((cheeseA + 1) & 0xFF) | (((cheeseB + 1) & 0xFF) << 8) | (((spill + 1) & 0xFF) << 16)
                   | (((puzzleSet + 1) & 0xF) << 24);
        }

        private static void Decode(int code, out int cheeseA, out int cheeseB, out int spill)
        {
            cheeseA = (code & 0xFF) - 1;
            cheeseB = ((code >> 8) & 0xFF) - 1;
            spill = ((code >> 16) & 0xFF) - 1;
        }

        /// <summary>编码里的谜题组：0 = 街区 1，1 = 街区 2，2 = 街区 3（联机也用这一组）。</summary>
        public static int PuzzleSetOf(int code) => ((code >> 24) & 0xF) - 1;

        /// <summary>这间店在编码里是第几个（0 / 1 = 奶酪店，2 = 黏液店，-1 = 没抽中）。</summary>
        private static int SlotFor(int code, int id)
        {
            if (code == 0) return -1;
            Decode(code, out int a, out int b, out int s);
            if (id == a) return 0;
            if (id == b) return 1;
            if (id == s) return 2;
            return -1;
        }

        private static Mode ModeFor(int code, int id)
        {
            int slot = SlotFor(code, id);
            if (slot < 0) return Mode.Closed;
            return slot == 2 ? Mode.Spill : Mode.Cheese;
        }

        /// <summary>所有机器：按编码摆门。重复调用无副作用。</summary>
        public static void ApplyLayout(int code)
        {
            LayoutCode = code;
            foreach (SRStore store in Registry)
            {
                if (store == null) continue;
                store.ApplyMode(ModeFor(code, store.storeId), false);
                store.RebuildPuzzle(code);
            }
            // 新搭的谜题碰撞体要马上能被射线 / 角色碰到（服务器紧接着就要往上面放奶酪）
            Physics.SyncTransforms();
            _rolesAt = -99f;   // 下一帧立刻重新给老鼠开「穿过猫挡」
        }

        /// <summary>
        /// 服务器：抽一组新的 3 间店。和上一组（previous）一间都不重复；
        /// 三间的门之间尽量隔开 14 米以上，免得挤在同一段街上。
        /// </summary>
        public static int PickLayout(int previous, System.Random rng, int puzzleSet)
        {
            Decode(previous, out int pa, out int pb, out int ps);
            var pool = new List<SRStore>();
            foreach (SRStore s in Registry)
            {
                if (s == null || !s.PuzzleCapable) continue;
                if (s.storeId == pa || s.storeId == pb || s.storeId == ps) continue;
                pool.Add(s);
            }
            if (pool.Count < 3)
            {
                pool.Clear();
                foreach (SRStore s in Registry) if (s != null && s.PuzzleCapable) pool.Add(s);
            }
            if (pool.Count < 3) return 0;

            // 有的谜题只摆在超市 / 肉店里（用它们原有的货架当骨架）：那一格固定给它，另外两间照常抽
            SRStore fixedA = null;
            if (SRStorePuzzle.KindFor(puzzleSet, 0) == SRStorePuzzle.Kind.Maze) fixedA = AutoStore(true);
            else if (SRStorePuzzle.KindFor(puzzleSet, 0) == SRStorePuzzle.Kind.Dark) fixedA = AutoStore(false);
            if (fixedA != null)
            {
                foreach (float minGap in new[] { 14f, 8f, 0f })
                {
                    for (int attempt = 0; attempt < 200; attempt++)
                    {
                        SRStore b = pool[rng.Next(pool.Count)];
                        SRStore c = pool[rng.Next(pool.Count)];
                        if (b == c) continue;
                        if (FlatDist(fixedA.transform.position, b.transform.position) < minGap) continue;
                        if (FlatDist(fixedA.transform.position, c.transform.position) < minGap) continue;
                        if (FlatDist(b.transform.position, c.transform.position) < minGap) continue;
                        return Encode(fixedA.storeId, b.storeId, c.storeId, puzzleSet);
                    }
                }
                return Encode(fixedA.storeId, pool[0].storeId, pool[1].storeId, puzzleSet);
            }

            float[] spacing = { 14f, 8f, 0f };
            foreach (float minGap in spacing)
            {
                for (int attempt = 0; attempt < 200; attempt++)
                {
                    SRStore a = pool[rng.Next(pool.Count)];
                    SRStore b = pool[rng.Next(pool.Count)];
                    SRStore c = pool[rng.Next(pool.Count)];
                    if (a == b || b == c || a == c) continue;
                    if (FlatDist(a.transform.position, b.transform.position) < minGap) continue;
                    if (FlatDist(a.transform.position, c.transform.position) < minGap) continue;
                    if (FlatDist(b.transform.position, c.transform.position) < minGap) continue;
                    return Encode(a.storeId, b.storeId, c.storeId, puzzleSet);
                }
            }

            return Encode(pool[0].storeId, pool[1].storeId, pool[2].storeId, puzzleSet);
        }

        /// <summary>这一关的两间奶酪店（编码里的前两个）。没开店时返回 false。</summary>
        public static bool TryGetCheeseStores(out SRStore first, out SRStore second)
        {
            Decode(LayoutCode, out int a, out int b, out _);
            first = ById(a);
            second = ById(b);
            return LayoutCode != 0 && first != null && second != null;
        }

        /// <summary>这一关的黏液店。</summary>
        public static bool TryGetSpillStore(out SRStore store)
        {
            Decode(LayoutCode, out _, out _, out int s);
            store = LayoutCode != 0 ? ById(s) : null;
            return store != null;
        }

        public static SRStore ById(int id)
        {
            if (id < 0) return null;
            foreach (SRStore s in Registry)
            {
                if (s != null && s.storeId == id) return s;
            }
            return null;
        }

        /// <summary>这个点在哪间店的店堂里（不管开没开）。</summary>
        public static SRStore Containing(Vector3 p)
        {
            foreach (SRStore s in Registry)
            {
                if (s != null && s.Contains(p, 0f)) return s;
            }
            return null;
        }

        /// <summary>
        /// 猫 bot 用：往 next 走一步会不会进到某间店里（门口那一截也算）。
        /// 已经在店里（不该发生，比如被瞬移进去）就不拦，让它自己走出来。
        /// </summary>
        public static bool CatBlocked(Vector3 from, Vector3 next)
        {
            foreach (SRStore s in Registry)
            {
                if (s == null) continue;
                if (s.Contains(next, 0.45f) && !s.Contains(from, 0.45f)) return true;
            }
            return false;
        }

        public bool Contains(Vector3 p, float margin)
        {
            return p.x > roomMin.x - margin && p.x < roomMax.x + margin
                && p.z > roomMin.z - margin && p.z < roomMax.z + margin
                && p.y > roomMin.y - 0.5f && p.y < roomMax.y;
        }

        // ── 摆门 ───────────────────────────────────────────────────────
        private void ApplyMode(Mode mode, bool snap)
        {
            Current = mode;

            if (hinge != null)
            {
                _targetAngle = mode == Mode.Cheese ? ajarAngle : 0f;
                if (snap) _angle = _targetAngle;
                hinge.localRotation = Quaternion.Euler(0f, _angle, 0f);

                bool cracked = mode == Mode.Spill;
                if (kick != null) kick.SetActive(!cracked);
                if (lowerGlass != null) lowerGlass.SetActive(!cracked);
                if (shards != null) shards.SetActive(cracked);

                if (leafCollider != null)
                {
                    // 门扇碰撞：黏液店只挡缺口以上，老鼠从底下钻；其余两种挡整扇（虚掩时缝在门边上）。
                    float bottom = cracked ? crackHeight : 0f;
                    float h = Mathf.Max(0.1f, doorHeight - bottom);
                    leafCollider.center = new Vector3(doorWidth * 0.5f, bottom + h * 0.5f, 0f);
                    leafCollider.size = new Vector3(doorWidth, h, 0.06f);
                }
            }

            if (autoDoor != null)
            {
                bool open = mode != Mode.Closed;
                autoDoor.locked = !open;
                autoDoor.ratsOnly = true;
                autoDoor.maxTravel = jamWidth * 0.5f;
                // 黏液店：贴到门口才动一下，远远看不出来这扇门能开
                autoDoor.senseScale = mode == Mode.Spill ? 0.3f : 1f;
                if (autoBlock != null) autoBlock.enabled = !open;

                // 门只开 jamWidth 宽：缝两边各一块挡板，正好压在门扇停住的位置
                float g = Mathf.Clamp(jamWidth, 0.25f, doorWidth - 0.2f);
                float half = (doorWidth - g) * 0.5f;
                float cx = (doorWidth + g) * 0.25f;
                SetJam(autoJamL, -cx, half, open);
                SetJam(autoJamR, cx, half, open);
            }

        }

        private static void SetJam(BoxCollider jam, float x, float width, bool on)
        {
            if (jam == null) return;
            Vector3 c = jam.center;
            Vector3 s = jam.size;
            jam.center = new Vector3(x, c.y, c.z);
            jam.size = new Vector3(width, s.y, s.z);
            jam.enabled = on;
        }

        private void Update()
        {
            if (hinge != null && !Mathf.Approximately(_angle, _targetAngle))
            {
                _angle = Mathf.MoveTowards(_angle, _targetAngle, 60f * Time.deltaTime);
                hinge.localRotation = Quaternion.Euler(0f, _angle, 0f);
            }

            // 每台机器只做一次的事：挑第一间店当「管家」。
            if (Registry.Count > 0 && Registry[0] == this) TickShared();
        }

        /// <summary>老鼠穿过猫挡、猫被猫挡拦住。0.3 秒刷一次（角色可能刚分配 / 换人）。</summary>
        private static void TickShared()
        {
            if (Time.time - _rolesAt < 0.3f) return;
            _rolesAt = Time.time;
            RefreshRoles();

            foreach (SRRole role in RoleCache)
            {
                if (role == null) continue;
                var cc = role.GetComponent<CharacterController>();
                if (cc == null || !cc.enabled || !cc.gameObject.activeInHierarchy) continue;
                bool pass = role.IsRat;
                foreach (SRStore s in Registry)
                {
                    if (s == null || s.catBar == null || !s.catBar.enabled) continue;
                    Physics.IgnoreCollision(cc, s.catBar, pass);
                }
            }
        }

        private static void RefreshRoles()
        {
            if (_rolesFrame == Time.frameCount) return;
            _rolesFrame = Time.frameCount;
            RoleCache.Clear();
            RoleCache.AddRange(FindObjectsOfType<SRRole>());
        }

        /// <summary>这台机器上的玩家是不是猫（没有角色 / 观战 = 否）。</summary>
        public static bool LocalIsCat()
        {
            SRRole me = LocalRole();
            return me != null && me.IsCat;
        }

        public static SRRole LocalRole()
        {
            RefreshRoles();
            foreach (SRRole r in RoleCache)
            {
                if (r != null && r.IsSpawned && r.IsOwner) return r;
            }
            return null;
        }

        /// <summary>按布局编码搭 / 拆这间店里的谜题。同一个编码重复调用不重搭。</summary>
        private void RebuildPuzzle(int code)
        {
            if (code == _builtFor) return;
            _builtFor = code;

            if (_puzzle != null) Destroy(_puzzle.gameObject);
            _puzzle = null;

            int slot = SlotFor(code, storeId);
            int set = PuzzleSetOf(code);
            if (slot < 0 || set < 0 || (!PuzzleCapable && !IsAuto)) return;

            SRStorePuzzle.Kind kind = SRStorePuzzle.KindFor(set, slot);
            if (kind == SRStorePuzzle.Kind.None) return;

            var go = new GameObject("Puzzle_" + kind);
            go.transform.SetParent(transform, false);
            _puzzle = go.AddComponent<SRStorePuzzle>();
            _puzzle.Build(this, kind, code ^ (storeId * 7919));
        }

        private static float FlatDist(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }
}
