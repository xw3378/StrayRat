// @role 街上的鸽子群：几群鸽子在人行道 / 庭院 / 后巷啄食走动。老鼠冲刺经过（或走路贴得很近）会把整群惊飞 —— 扑棱声所有人都听得见，单人时附近看得见那里的猫 bot 会过来查看，所有人（含这只老鼠自己）的小地图上都闪出这只老鼠，和吱一声一样。猫走过去也会惊飞鸽子，但不报信。飞走的鸽子过一阵会飞回来。服务器判定惊飞，所有屏幕各自画鸽子。
// @calls SRGame SRRole SRCatBot SRCat SRHud SRLevelDirector
// @tune WalkRadius:float:0.2-2:走路时离鸽群边缘多近会惊飞（米）
// @tune SprintRadius:float:0.5-4:冲刺时离鸽群边缘多近会惊飞（米）
// @tune ReturnSeconds:float:5-60:惊飞之后多久飞回来（秒）
// @tune CooSeconds:float:0.5-8:惊飞时咕咕叫放多久（秒，PigeonCoo 原片 8 秒）
// @tune BotHearRange:float:3-40:单人时多远以内的猫 bot 会过来查看（米，还要视线畅通）
// @tune ModelHeight:float:0.1-0.5:鸽子模型站着时有多高（米；老鼠 0.30）

using System.Collections.Generic;
using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 和 SRSpill 一样不是网络对象：挂在 SRGame 身上，借它的 ClientRpc 广播「第几群被谁惊飞了」。
    /// 每只鸽子怎么走、怎么啄、往哪飞，都是各台机器自己随机的纯表现 —— 只有「这群现在在不在」是服务器说了算。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SRPigeons : MonoBehaviour
    {
        [SerializeField] private float walkRadius = 0.6f;
        [SerializeField] private float sprintRadius = 1.9f;
        [SerializeField] private float returnSeconds = 18f;
        [SerializeField] private float botHearRange = 18f;
        [SerializeField] private float investigateLinger = 4f;
        [Tooltip("惊飞时咕咕叫放多久（秒）。PigeonCoo 原片 8 秒、五声咕咕，默认只放前两声，最后 0.3 秒淡出。")]
        [SerializeField] private float cooSeconds = 2.6f;
        [SerializeField] private float cooVolume = 0.75f;

        // 鸽群的位置（xz；y 运行时贴地）。故意放了几群在奶酪点旁边：冲过去捡最快，但会惊飞鸽子。
        // 离三个出生点都留了 4 米以上。
        private static readonly Vector3[] Spots =
        {
            new Vector3(-3f, 0f, 4.4f),       // 主街北侧西段（Cheese_4 旁）
            new Vector3(14f, 0f, -4.4f),      // 主街南侧（Cheese_1 旁）
            new Vector3(37f, 0f, 4.4f),       // 主街北侧中段
            new Vector3(70f, 0f, -4.4f),      // 主街南侧东段
            new Vector3(92f, 0f, 4.4f),       // 主街北侧东段（Cheese_7 旁）
            new Vector3(51f, 0f, 16f),        // 横街北段路面
            new Vector3(28f, 0f, -9.5f),      // 庭院（离第 3 个出生点 4.6 米）
            new Vector3(18f, 0f, -23.5f),     // 后巷西段
            new Vector3(80f, 0f, -23.5f),     // 后巷东段
        };

        private const float FlockRadius = 1.7f;     // 鸽子散开站（原来 0.9 太挤）

        public static SRPigeons Instance { get; private set; }

        private SRGame _game;

        [Tooltip("鸽子模型（Resources/StrayRat/Pigeon/Pigeon）站着时的高度（米）。找不到模型就用方块拼的鸽子。")]
        [SerializeField] private float modelHeight = 0.26f;

        private sealed class Bird
        {
            public Animation Anim;          // 用真模型时：Legacy 动画（Walk / Peck / Idle / Fly / Glide）
            public string Clip;
            public Transform Root;
            public Transform Head;
            public Transform WingL, WingR;
            public Vector3 Target;
            public float NextPick;
            public float PeckUntil;
            public Vector3 Vel;
            public float Phase;
        }

        private sealed class Flock
        {
            public Vector3 Center;
            public bool Grounded = true;
            public float AwayUntil;          // 服务器：这之前不会再惊飞
            public float FlyStart;           // 表现：开始飞走的时间
            public float ReturnAt;           // 表现：什么时候飞回来
            public float LandStart = -99f;   // 表现：开始降落的时间
            public readonly List<Bird> Birds = new List<Bird>();
        }

        private readonly List<Flock> _flocks = new List<Flock>();
        private bool _built;
        private static AudioClip _flapClip;
        private static Material _grey, _dark, _neck, _beak, _feet;

        private void Awake()
        {
            Instance = this;
            _game = GetComponent<SRGame>();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            foreach (Flock f in _flocks)
                foreach (Bird b in f.Birds)
                    if (b.Root != null) Destroy(b.Root.gameObject);
        }

        private void Start() => Build();

        // ═══════════════════════════════════════════════════════ 搭建（所有机器）
        private void Build()
        {
            if (_built) return;
            _built = true;
            EnsureMaterials();

            var rng = new System.Random(20261130);
            for (int i = 0; i < Spots.Length; i++)
            {
                var flock = new Flock { Center = Ground(Spots[i]) };
                int n = 4 + rng.Next(3);
                for (int k = 0; k < n; k++)
                {
                    float a = (float)rng.NextDouble() * Mathf.PI * 2f;
                    float r = Mathf.Sqrt((float)rng.NextDouble()) * FlockRadius;
                    Vector3 p = flock.Center + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                    Bird b = MakeBird(p, (float)rng.NextDouble() * 360f, k);
                    b.Target = p;
                    b.Phase = (float)rng.NextDouble() * 10f;
                    flock.Birds.Add(b);
                }
                _flocks.Add(flock);
            }
        }

        /// <summary>一只鸽子（灰身、深色翅尖、颈部一圈绿紫、橙喙粉脚）。比老鼠还高一点 —— 鼠眼里就是一只大鸟。</summary>
        // ── 真模型：第一次用到时量一下朝向 / 大小 / 脚底高度，之后每只都照这个摆 ──
        private static GameObject _modelPrefab;
        private static bool _modelChecked;
        private static Quaternion _modelYawFix = Quaternion.identity;
        private static float _modelScale = 1f;
        private static float _modelFootLift;
        private static Material _modelMat;

        /// <summary>
        /// 鸽子的材质：优先用编辑器生成的 PigeonMat（SRPigeonImport）；没有就拿两张贴图现场拼一个。
        /// FBX 自带的材质在这个工程里贴图会丢，所以不用它。
        /// </summary>
        private static Material PigeonMaterial()
        {
            if (_modelMat != null) return _modelMat;
            _modelMat = Resources.Load<Material>("StrayRat/Pigeon/PigeonMat");
            if (_modelMat != null) return _modelMat;

            var diffuse = Resources.Load<Texture2D>("StrayRat/Pigeon/PigeonDiffuse");
            if (diffuse == null) return null;
            Shader sh = Shader.Find("Standard");
            if (sh == null) sh = Shader.Find("Legacy Shaders/Diffuse");
            _modelMat = new Material(sh) { name = "PigeonMat (runtime)", mainTexture = diffuse, color = Color.white };
            var normal = Resources.Load<Texture2D>("StrayRat/Pigeon/PigeonNormal");
            if (normal != null && _modelMat.HasProperty("_BumpMap"))
            {
                _modelMat.SetTexture("_BumpMap", normal);
                _modelMat.EnableKeyword("_NORMALMAP");
            }
            if (_modelMat.HasProperty("_Glossiness")) _modelMat.SetFloat("_Glossiness", 0.18f);
            Debug.LogWarning("[SR] 没找到 PigeonMat，鸽子材质改用运行时拼的（打包后法线贴图可能不生效；在编辑器里点 Stray Rat/Rebuild Pigeon Material）");
            return _modelMat;
        }

        private bool TryLoadModel()
        {
            if (_modelChecked) return _modelPrefab != null;
            _modelChecked = true;
            _modelPrefab = Resources.Load<GameObject>("StrayRat/Pigeon/Pigeon");
            if (_modelPrefab == null)
            {
                Debug.Log("[SR] 没找到 Resources/StrayRat/Pigeon/Pigeon，用方块鸽子");
                return false;
            }

            // 量：摆一只在原点、播「发呆」第一帧，看头在哪个方向、脚多低、头多高
            var pivot = new GameObject("PigeonProbe").transform;
            GameObject probe = Instantiate(_modelPrefab, pivot, false);
            var anim = probe.GetComponentInChildren<Animation>();
            if (anim != null && anim.GetClip("Idle") != null)
            {
                anim.Play("Idle");
                anim["Idle"].time = 0f;
                anim.Sample();
            }
            Transform head = FindDeep(probe.transform, "head1_09");
            Transform hip = FindDeep(probe.transform, "hip_01");
            Transform footL = FindDeep(probe.transform, "L_foot_079");
            Transform footR = FindDeep(probe.transform, "R_foot_099");
            if (head != null && hip != null)
            {
                Vector3 fwd = head.position - hip.position;
                fwd.y = 0f;
                if (fwd.sqrMagnitude > 1e-6f) _modelYawFix = Quaternion.Inverse(Quaternion.LookRotation(fwd.normalized));
                float footY = Mathf.Min(footL != null ? footL.position.y : hip.position.y - 0.06f,
                                        footR != null ? footR.position.y : hip.position.y - 0.06f) - 0.01f;
                float h = head.position.y + 0.035f - footY;
                _modelScale = h > 0.01f ? modelHeight / h : 1f;
                _modelFootLift = -footY * _modelScale;
            }
            else
            {
                Debug.LogWarning("[SR] 鸽子模型里找不到 head1_09 / hip_01 骨骼，朝向 / 大小按原样");
            }
            Destroy(pivot.gameObject);
            Debug.Log("[SR] 鸽子模型就位：缩放 " + _modelScale.ToString("F2"));
            return true;
        }

        private static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t)
            {
                Transform r = FindDeep(c, name);
                if (r != null) return r;
            }
            return null;
        }

        private Bird MakeBird(Vector3 pos, float yaw, int index)
        {
            var root = new GameObject("Pigeon").transform;
            root.position = pos;
            root.rotation = Quaternion.Euler(0f, yaw, 0f);

            if (TryLoadModel())
            {
                var holder = new GameObject("Model").transform;
                holder.SetParent(root, false);
                holder.localPosition = Vector3.up * _modelFootLift;
                holder.localRotation = _modelYawFix;
                holder.localScale = Vector3.one * _modelScale;
                GameObject model = Instantiate(_modelPrefab, holder, false);
                Material mat = PigeonMaterial();
                foreach (Renderer r in model.GetComponentsInChildren<Renderer>())
                {
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    if (mat == null) continue;
                    var mats = r.sharedMaterials;
                    for (int m = 0; m < mats.Length; m++) mats[m] = mat;
                    r.sharedMaterials = mats;
                }
                var anim = model.GetComponentInChildren<Animation>();
                if (anim != null)
                {
                    anim.cullingType = AnimationCullingType.BasedOnRenderers;
                    anim.playAutomatically = false;
                }
                var bird = new Bird { Root = root, Anim = anim };
                PlayClip(bird, (index & 1) == 0 ? "Peck" : "Idle", 0f, true);
                return bird;
            }

            Part(PrimitiveType.Sphere, root, new Vector3(0f, 0.17f, 0f), new Vector3(0.17f, 0.15f, 0.27f), _grey);
            Part(PrimitiveType.Cube, root, new Vector3(0f, 0.18f, -0.17f), new Vector3(0.09f, 0.02f, 0.13f), _dark).localRotation = Quaternion.Euler(-15f, 0f, 0f);
            Part(PrimitiveType.Cylinder, root, new Vector3(-0.03f, 0.05f, 0.01f), new Vector3(0.012f, 0.05f, 0.012f), _feet);
            Part(PrimitiveType.Cylinder, root, new Vector3(0.03f, 0.05f, 0.01f), new Vector3(0.012f, 0.05f, 0.012f), _feet);

            var head = new GameObject("Head").transform;
            head.SetParent(root, false);
            head.localPosition = new Vector3(0f, 0.25f, 0.11f);
            Part(PrimitiveType.Sphere, head, new Vector3(0f, -0.03f, 0f), new Vector3(0.09f, 0.08f, 0.09f), _neck);
            Part(PrimitiveType.Sphere, head, new Vector3(0f, 0.02f, 0.02f), new Vector3(0.08f, 0.075f, 0.09f), _grey);
            Part(PrimitiveType.Cube, head, new Vector3(0f, 0.015f, 0.075f), new Vector3(0.018f, 0.016f, 0.045f), _beak);

            Transform WingPivot(float side)
            {
                var pivot = new GameObject(side < 0 ? "WingL" : "WingR").transform;
                pivot.SetParent(root, false);
                pivot.localPosition = new Vector3(side * 0.07f, 0.2f, -0.01f);
                Part(PrimitiveType.Cube, pivot, new Vector3(side * 0.07f, 0f, -0.02f), new Vector3(0.14f, 0.015f, 0.2f), index % 3 == 0 ? _dark : _grey);
                return pivot;
            }

            return new Bird { Root = root, Head = head, WingL = WingPivot(-1f), WingR = WingPivot(1f) };
        }

        private static Transform Part(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            var rend = go.GetComponent<Renderer>();
            rend.sharedMaterial = mat;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go.transform;
        }

        private static void EnsureMaterials()
        {
            if (_grey != null) return;
            _grey = M(new Color(0.50f, 0.53f, 0.58f), 0.25f);
            _dark = M(new Color(0.22f, 0.23f, 0.27f), 0.2f);
            _neck = M(new Color(0.25f, 0.45f, 0.40f), 0.6f);
            _beak = M(new Color(0.85f, 0.55f, 0.25f), 0.3f);
            _feet = M(new Color(0.85f, 0.40f, 0.45f), 0.2f);
        }

        private static Material M(Color c, float smooth)
        {
            Shader sh = Shader.Find("Standard");
            if (sh == null) sh = Shader.Find("Legacy Shaders/Diffuse");
            var m = new Material(sh) { color = c };
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
            return m;
        }

        private static Vector3 Ground(Vector3 p)
        {
            RaycastHit[] hits = Physics.RaycastAll(new Vector3(p.x, 1.2f, p.z), Vector3.down, 3f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.NegativeInfinity;
            foreach (RaycastHit h in hits)
            {
                if (h.collider == null || h.normal.y < 0.7f) continue;
                if (h.collider.GetComponentInParent<SRRole>() != null) continue;
                if (h.point.y > best) best = h.point.y;
            }
            return new Vector3(p.x, float.IsNegativeInfinity(best) ? 0.16f : best, p.z);
        }

        // ═══════════════════════════════════════════════════════ 服务器
        private void Update()
        {
            if (_game != null && _game.IsServer && _game.IsSpawned) ServerTick();
            UpdateBirds();
        }

        private void ServerTick()
        {
            if (_game.Ended || _game.WaitingReady) return;
            SRLevelDirector director = SRLevelDirector.Instance;
            if (director != null && director.Active && !director.ThreatsLive) return;

            SRRole[] roles = FindObjectsOfType<SRRole>();
            SRCatBot[] bots = FindObjectsOfType<SRCatBot>();
            var moving = new HashSet<SRRole>();
            foreach (SRRole role in roles)
            {
                if (role != null && role.IsSpawned && Moving(role)) moving.Add(role);
            }

            for (int i = 0; i < _flocks.Count; i++)
            {
                Flock f = _flocks[i];
                if (Time.time < f.AwayUntil) continue;

                // 老鼠：冲刺离得远也会惊飞，走路要贴到跟前（站着不动不会）
                foreach (SRRole role in roles)
                {
                    if (role == null || !role.IsSpawned || !role.HasRole || role.Caught) continue;
                    float d = Flat(role.transform.position, f.Center) - FlockRadius;
                    if (Mathf.Abs(role.transform.position.y - f.Center.y) > 1.2f) continue;   // 下水道里的不算
                    float reach = role.IsRat && role.Sprinting ? sprintRadius : walkRadius;
                    if (d > reach) continue;
                    if (!moving.Contains(role)) continue;

                    ServerScatter(i, role.transform.position, role.IsRat, role.IsRat ? role.OwnerClientId : ulong.MaxValue, role.RoleLabel);
                    break;
                }
                if (Time.time < f.AwayUntil) continue;

                // 猫 bot 走过去也会惊飞（不报信）
                foreach (SRCatBot bot in bots)
                {
                    if (bot == null || !bot.isActiveAndEnabled) continue;
                    if (Flat(bot.transform.position, f.Center) - FlockRadius > walkRadius) continue;
                    ServerScatter(i, bot.transform.position, false, ulong.MaxValue, "Cat");
                    break;
                }
            }
        }

        private readonly Dictionary<ulong, Vector3> _lastPos = new Dictionary<ulong, Vector3>();

        private bool Moving(SRRole role)
        {
            ulong id = role.NetworkObjectId;
            Vector3 p = role.transform.position;
            bool had = _lastPos.TryGetValue(id, out Vector3 last);
            _lastPos[id] = p;
            if (!had || Time.deltaTime <= 0f) return false;
            float speed = Flat(p, last) / Time.deltaTime;
            return speed > 0.5f && speed < 30f;
        }

        private void ServerScatter(int index, Vector3 from, bool byRat, ulong ratClientId, string who)
        {
            Flock f = _flocks[index];
            f.AwayUntil = Time.time + returnSeconds;

            bool alerted = false;
            if (byRat)
            {
                // 单人：附近、视线畅通的猫 bot 过来看看（没有寻路，所以只叫看得见那里的）
                SRCatBot best = null;
                float bestD = botHearRange;
                foreach (SRCatBot bot in FindObjectsOfType<SRCatBot>())
                {
                    if (bot == null || !bot.isActiveAndEnabled || bot.Chasing) continue;
                    float d = Flat(bot.transform.position, f.Center);
                    if (d > bestD) continue;
                    if (Physics.Linecast(bot.transform.position + Vector3.up * 0.3f, f.Center + Vector3.up * 0.3f,
                                         Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                    bestD = d;
                    best = bot;
                }
                if (best != null)
                {
                    best.Investigate(f.Center, investigateLinger);
                    alerted = true;
                }

                // 联机：猫玩家听见
                SRCat cat = SRCat.FindCat();
                if (cat != null)
                {
                    cat.NotifySound(f.Center, 1f);
                    alerted = true;
                }
            }

            _game.ServerPigeonScatter(index, from, ratClientId, alerted);
            Debug.Log("[SR] 鸽子群 #" + index + " 被 " + who + " 惊飞" + (alerted ? "（猫听见了）" : ""));
        }

        /// <summary>服务器：换关 / 新回合，所有鸽子落回原地。</summary>
        public void ServerResetAll()
        {
            foreach (Flock f in _flocks) f.AwayUntil = 0f;
            if (_game != null) _game.ServerPigeonReset();
        }

        // ═══════════════════════════════════════════════════════ 所有机器
        public void ClientScatter(int index, Vector3 from, ulong ratClientId, bool alerted)
        {
            Build();
            if (index < 0 || index >= _flocks.Count) return;
            Flock f = _flocks[index];
            f.Grounded = false;
            f.FlyStart = Time.time;
            f.ReturnAt = Time.time + returnSeconds;
            f.LandStart = -99f;

            foreach (Bird b in f.Birds)
            {
                Vector3 away = b.Root.position - from;
                away.y = 0f;
                if (away.sqrMagnitude < 0.01f) away = Random.insideUnitSphere;
                away.y = 0f;
                away = away.normalized;
                away = Quaternion.Euler(0f, Random.Range(-35f, 35f), 0f) * away;
                b.Vel = away * Random.Range(2.5f, 4.5f) + Vector3.up * Random.Range(2.6f, 3.8f);
                b.Phase = Random.Range(0f, 1f);
            }

            PlayFlap(f.Center);
            PlayCoo(f.Center);

            SRHud hud = SRHud.Instance;
            if (hud == null || ratClientId == ulong.MaxValue) return;

            // 和吱一声一样：所有人（包括惊飞鸽子的这只老鼠自己）的小地图上都闪出它的位置，
            // 让「我刚才暴露了」这件事一眼看得见。
            hud.OnCanClatter(ratClientId, "PIGEONS");

            SRRole me = LocalRole();
            if (me == null) return;
            if (me.IsRat && me.OwnerClientId == ratClientId)
                hud.Toast("PIGEONS SCATTERED  ·  EVERYONE SAW WHERE YOU ARE", SRHud.AlertKind.Danger);
            else if (me.IsCat)
                hud.Toast("PIGEONS SCATTERED  ·  A RAT IS NEARBY", SRHud.AlertKind.Info);
        }

        public void ClientReset()
        {
            Build();
            foreach (Flock f in _flocks)
            {
                f.Grounded = true;
                f.LandStart = -99f;
                foreach (Bird b in f.Birds)
                {
                    b.Root.gameObject.SetActive(true);
                    b.Root.position = new Vector3(b.Target.x, f.Center.y, b.Target.z);
                }
            }
        }

        private void UpdateBirds()
        {
            if (!_built) return;
            float t = Time.time;
            foreach (Flock f in _flocks)
            {
                if (!f.Grounded && f.LandStart < 0f && t >= f.ReturnAt) BeginLanding(f);

                foreach (Bird b in f.Birds)
                {
                    if (b.Root == null) continue;
                    if (f.Grounded) Wander(f, b, t);
                    else if (f.LandStart >= 0f) Land(f, b, t);
                    else Fly(f, b, t);
                }

                if (f.LandStart >= 0f && t - f.LandStart > 1.6f)
                {
                    f.Grounded = true;
                    f.LandStart = -99f;
                }
            }
        }

        // 地上：慢慢踱到圈里随机一点，停下啄几下
        private void Wander(Flock f, Bird b, float t)
        {
            SetWings(b, 0f);
            if (t >= b.NextPick)
            {
                Vector2 r = Random.insideUnitCircle * FlockRadius;
                b.Target = f.Center + new Vector3(r.x, 0f, r.y);
                b.NextPick = t + Random.Range(2.5f, 6f);
                b.PeckUntil = t + Random.Range(0.8f, 2.2f);
            }

            Vector3 p = b.Root.position;
            Vector3 to = b.Target - p;
            to.y = 0f;
            bool pecking = t < b.PeckUntil;
            if (b.Anim != null)
            {
                // 真模型：走路就播 Walk，停下来啄食 / 发呆（每只鸽子自己决定）
                bool walking = !pecking && to.sqrMagnitude > 0.004f;
                if (walking)
                {
                    Vector3 mv = to.normalized * Mathf.Min(to.magnitude, 0.32f * Time.deltaTime);
                    b.Root.position = new Vector3(p.x + mv.x, f.Center.y, p.z + mv.z);
                    b.Root.rotation = Quaternion.Slerp(b.Root.rotation, Quaternion.LookRotation(to.normalized), 6f * Time.deltaTime);
                    PlayClip(b, "Walk", 0.2f);
                }
                else
                {
                    PlayClip(b, pecking || (b.Phase % 1f) < 0.5f ? "Peck" : "Idle", 0.3f);
                }
                return;
            }
            if (!pecking && to.sqrMagnitude > 0.004f)
            {
                Vector3 step = to.normalized * Mathf.Min(to.magnitude, 0.32f * Time.deltaTime);
                b.Root.position = new Vector3(p.x + step.x, f.Center.y, p.z + step.z);
                b.Root.rotation = Quaternion.Slerp(b.Root.rotation, Quaternion.LookRotation(to.normalized), 6f * Time.deltaTime);
                // 鸽子走路点头
                b.Head.localPosition = new Vector3(0f, 0.25f, 0.11f + Mathf.Sin((t + b.Phase) * 14f) * 0.025f);
                b.Head.localRotation = Quaternion.identity;
            }
            else
            {
                // 啄地：头一下一下往下戳
                float peck = Mathf.Max(0f, Mathf.Sin((t + b.Phase) * 9f));
                b.Head.localPosition = new Vector3(0f, 0.25f - peck * 0.09f, 0.11f + peck * 0.05f);
                b.Head.localRotation = Quaternion.Euler(peck * 55f, 0f, 0f);
            }
        }

        // 惊飞：往远离惊扰的方向斜着冲上去，扑翅，飞高了就隐掉
        private void Fly(Flock f, Bird b, float t)
        {
            float age = t - f.FlyStart;
            if (age > 3.2f)
            {
                if (b.Root.gameObject.activeSelf) b.Root.gameObject.SetActive(false);
                return;
            }
            if (!b.Root.gameObject.activeSelf) b.Root.gameObject.SetActive(true);

            b.Vel += Vector3.up * (1.2f * Time.deltaTime);
            b.Root.position += b.Vel * Time.deltaTime;
            Vector3 flat = new Vector3(b.Vel.x, 0f, b.Vel.z);
            if (flat.sqrMagnitude > 0.01f)
                b.Root.rotation = Quaternion.LookRotation(flat.normalized) * Quaternion.Euler(-20f, 0f, 0f);
            SetWings(b, Mathf.Sin((t + b.Phase) * 38f) * 70f);
            PlayClip(b, "Fly", 0.08f, true);
            if (b.Head == null) return;
            b.Head.localPosition = new Vector3(0f, 0.25f, 0.11f);
            b.Head.localRotation = Quaternion.identity;
        }

        private void BeginLanding(Flock f)
        {
            f.LandStart = Time.time;
            foreach (Bird b in f.Birds)
            {
                Vector2 r = Random.insideUnitCircle * FlockRadius;
                b.Target = f.Center + new Vector3(r.x, 0f, r.y);
                b.Root.gameObject.SetActive(true);
                Vector3 from = Random.onUnitSphere;
                from.y = 0f;
                b.Vel = from.normalized;     // 借来存降落方向
            }
        }

        // 飞回来：从斜上方滑翔落到圈里
        private void Land(Flock f, Bird b, float t)
        {
            float k = Mathf.Clamp01((t - f.LandStart) / 1.5f);
            float e = 1f - (1f - k) * (1f - k);
            Vector3 start = b.Target + b.Vel * 6f + Vector3.up * 5f;
            b.Root.position = Vector3.Lerp(start, b.Target, e);
            Vector3 dir = b.Target - start;
            dir.y = 0f;
            if (dir.sqrMagnitude > 0.01f) b.Root.rotation = Quaternion.LookRotation(dir.normalized);
            SetWings(b, k < 0.9f ? Mathf.Sin((t + b.Phase) * 30f) * 55f * (1f - k) + 20f * (1f - k) : 0f);
            PlayClip(b, k < 0.8f ? "Glide" : "Idle", 0.2f);
            b.NextPick = t + Random.Range(1f, 3f);
            b.PeckUntil = t + Random.Range(0.5f, 1.5f);
        }

        private static void SetWings(Bird b, float angle)
        {
            if (b.WingL == null) return;
            b.WingL.localRotation = Quaternion.Euler(0f, 0f, angle);
            b.WingR.localRotation = Quaternion.Euler(0f, 0f, -angle);
        }

        /// <summary>真模型：切到某段动画（已经在播就不动）；randomStart = 从这段里随机一个时间开始，几只鸽子不会动作同步。</summary>
        private static void PlayClip(Bird b, string clip, float fade, bool randomStart = false)
        {
            if (b.Anim == null || b.Clip == clip) return;
            AnimationState st = b.Anim[clip];
            if (st == null) return;
            b.Clip = clip;
            if (randomStart) st.time = Random.Range(0f, st.length);
            st.speed = Random.Range(0.9f, 1.1f);
            if (fade <= 0f) b.Anim.Play(clip);
            else b.Anim.CrossFade(clip, fade);
        }

        // ── 扑棱声：没有素材就现场合成一段（白噪声按翅膀拍打的节奏一下一下地响，越来越弱）──
        // ── 咕咕叫：Resources/StrayRat/PigeonCoo，惊飞时和扑棱声一起放，只放开头 cooSeconds 秒 ──
        private static AudioClip _cooClip;
        private static bool _cooLoaded;

        private void PlayCoo(Vector3 at)
        {
            if (!_cooLoaded)
            {
                _cooLoaded = true;
                _cooClip = Resources.Load<AudioClip>("StrayRat/PigeonCoo");
            }
            if (_cooClip == null) return;

            var go = new GameObject("PigeonCoo");
            go.transform.position = at + Vector3.up * 0.3f;
            var src = go.AddComponent<AudioSource>();
            src.clip = _cooClip;
            src.spatialBlend = 1f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = 2f;
            src.maxDistance = 24f;
            src.volume = cooVolume;
            src.pitch = Random.Range(0.95f, 1.08f);
            src.Play();
            float len = Mathf.Min(cooSeconds, _cooClip.length) / Mathf.Max(0.5f, src.pitch);
            StartCoroutine(FadeAndKill(src, len, 0.3f));
        }

        private static System.Collections.IEnumerator FadeAndKill(AudioSource src, float playFor, float fade)
        {
            float start = src.volume;
            float t0 = Time.time;
            while (src != null && Time.time - t0 < playFor)
            {
                float left = playFor - (Time.time - t0);
                if (left < fade) src.volume = start * Mathf.Clamp01(left / fade);
                yield return null;
            }
            if (src != null) Destroy(src.gameObject);
        }

        private void PlayFlap(Vector3 at)
        {
            if (_flapClip == null) _flapClip = Resources.Load<AudioClip>("StrayRat/PigeonFlap");
            if (_flapClip == null) _flapClip = SynthFlap();

            var go = new GameObject("PigeonFlap");
            go.transform.position = at + Vector3.up * 0.4f;
            var src = go.AddComponent<AudioSource>();
            src.clip = _flapClip;
            src.spatialBlend = 1f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = 2f;
            src.maxDistance = 28f;
            src.volume = 0.9f;
            src.pitch = Random.Range(0.9f, 1.1f);
            src.Play();
            Destroy(go, _flapClip.length / Mathf.Max(0.5f, src.pitch) + 0.1f);
        }

        private static AudioClip SynthFlap()
        {
            const int rate = 22050;
            const float seconds = 1.1f;
            int n = Mathf.RoundToInt(rate * seconds);
            var data = new float[n];
            var rng = new System.Random(7);
            float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float beat = Mathf.Repeat(t * 13f + Mathf.Sin(t * 5f) * 0.3f, 1f);   // 一秒十来下
                float env = Mathf.Exp(-beat * 9f) * Mathf.Exp(-t * 2.2f);
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp += (noise - lp) * 0.35f;                                         // 去掉刺耳的高频
                data[i] = lp * env * 0.9f;
            }
            AudioClip clip = AudioClip.Create("PigeonFlapSynth", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static SRRole LocalRole()
        {
            foreach (SRRole r in FindObjectsOfType<SRRole>())
            {
                if (r != null && r.IsSpawned && r.IsOwner) return r;
            }
            return null;
        }

        private static float Flat(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }
}
