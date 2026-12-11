// @role 回合的权威：分角色、记奶酪（每回合摆好、每秒对账，保证场上奶酪数和计数一致）、处理「被抓 → 变鬼魂（默认整局不再重生）」、鬼魂聊天与报点、老鼠吱一声的雷达广播、判定胜负；回合结束后等任意一名玩家点 CONTINUE 才重开。
//       联机每回合开始前先停在「操作说明 + READY」：在线的每个人都点了 READY 才开始（不要求凑满 3 人）；等待期间不能动、不能抓、不能捡奶酪。
//       鬼魂聊天只发给两只老鼠（猫收不到）。
// @calls SRRole SRRat SRCat SRCheese SRMover SRHud SRLevelDirector SRSpill SRPigeons SRStore SRStorePuzzle
// @tune RespawnGhosts:bool::鬼魂会不会重生（默认 false：被抓后一直是鬼魂直到回合结束）
// @tune GhostSeconds:float:3-40:只在 RespawnGhosts 打开时有用：当鬼魂多久后重生（秒）
// @tune ContinueDelay:float:0-5:回合结束后多久 CONTINUE 按钮才能按（秒），防止结束那一下正在点鼠标的人误触
// @tune HostPlaysCat:bool::房主是否当猫（默认 false，房主是 Rat A，方便单人先跑通）
// @tune GateCheeseChance:float:0-1:联机每回合第三块奶酪放进某道双拉杆门后（储物间 / 老鼠洞闸门）的概率，否则放在后巷的空地上

using System.Collections;
using System.Collections.Generic;
using MPBlocks.Core;
using Unity.Netcode;
using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 回合的权威。所有「谁赢、谁被抓、谁几分」都只在这里改，客户端只读。
    ///
    /// 胜负只有两条，对应设计文档的 Challenge 一栏：
    /// - <b>三块奶酪被收完 → 老鼠方赢</b>（这是两只老鼠的共享目标，谁收的最后一瓶不重要）；
    /// - <b>两只老鼠同时是鬼魂 → 猫赢</b>（猫靠「抓死老鼠」获胜，而不是靠得分）。
    ///
    /// 老鼠之间的竞争不改变胜负，只决定回合结算时「谁收得最多」——
    /// 所以 HUD 在回合结束前不显示个人分数，只显示共享的奶酪总数。
    ///
    /// 鬼魂是这套规则的核心：被抓的老鼠不是「消失 2 秒」，而是以鬼魂形态留在场上
    /// <see cref="ghostSeconds"/> 秒。它能嗅、能拉杆、能看见奶酪、能和队友说话，
    /// 但收不了奶酪、也再不会被抓 —— 于是它变成一个侦察兵，而不是一个被罚站的人。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SRGame : NetworkBehaviour
    {
        public const int WinnerNone = 0;
        public const int WinnerRats = 1;
        public const int WinnerCat = 2;

        [Header("Stray Rat")]
        [Tooltip("鬼魂会不会重生。关掉（默认）= 被抓的老鼠一直是鬼魂，直到这一回合结束。")]
        [SerializeField] private bool respawnGhosts = false;

        [Tooltip("只在 respawnGhosts 打开时有用：当鬼魂多少秒后重生。")]
        [SerializeField] private float ghostSeconds = 12f;

        [Tooltip("回合结束后多久 CONTINUE 按钮才能按（秒）：结束那一刻猫正在点左键抓、老鼠正在点左键吱，别误触。")]
        [SerializeField] private float continueDelay = 1.5f;

        private float _endedAt;

        [Tooltip("勾上则房主当猫；默认房主是 Rat A，方便一个人先跑通流程。")]
        [SerializeField] private bool hostPlaysCat;

        [Tooltip("收奶酪时播放的音效。可留空。")]
        [SerializeField] private AudioClip cheeseClip;

        [Tooltip("联机每回合第三块奶酪放进某道双拉杆门后面的概率（0..1）。没抽中就放在后巷东段的空地上。")]
        [Range(0f, 1f)]
        [SerializeField] private float gateCheeseChance = 0.5f;

        [Tooltip("双拉杆门后面能放奶酪的点（SRBuild 摆好：储物间里、老鼠洞闸门后）。")]
        [SerializeField] private Vector3[] gateCheeseSpots = new Vector3[0];

        [Header("Vault levers")]
        [Tooltip("两根拉杆。位置随模式变：单人 / 只有一只老鼠 = 门前两侧；联机且两只老鼠 = 储物间前面的两个墙角。")]
        [SerializeField] private Transform leverA;
        [SerializeField] private Transform leverB;
        [SerializeField] private Vector3 leverSoloA;
        [SerializeField] private Vector3 leverSoloB;
        [SerializeField] private Vector3 leverCoopA;
        [SerializeField] private Vector3 leverCoopB;

        [Header("Role pick")]
        [Tooltip("联机开局前留多久让人自己挑角色（秒）。到点还没挑的，按 老鼠A → 老鼠B → 猫 的顺序补空位。")]
        [SerializeField] private float rolePickSeconds = 10f;

        /// <summary>标题页按「SINGLE PLAYER」时设成 true，按 HOST / JOIN 时设回 false。只在房主机器上读。</summary>
        public static bool SinglePlayerRequested;

        // 拉杆摆法：false = 门前两侧（单人），true = 两个墙角（联机两鼠）。服务器写，所有机器按它摆。
        private readonly NetworkVariable<bool> _leversApart = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private bool _singlePlayer;
        private SRLevelDirector _director;
        private SRSpill _spill;
        private SRPigeons _pigeons;

        // 绿黏液瓶子：这一关 / 这一回合还在不在地上、在哪。服务器写，所有机器据此画瓶子。
        private readonly NetworkVariable<bool> _spillAvailable = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<Vector3> _spillPos = new NetworkVariable<Vector3>(
            Vector3.zero, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        // 这一关开哪 3 间店（SRStore.Encode 的编码，0 = 全关）。每台机器收到后自己摆门。
        private readonly NetworkVariable<int> _storeLayout = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly System.Random _storeRng = new System.Random();

        // 店里谜题的同步状态（目前只有双拉杆铁笼用：SRStorePuzzle.BitLeverA / BitLeverB / BitGateOpen）
        private readonly NetworkVariable<int> _puzzleBits = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public int PuzzleBits => _puzzleBits.Value;

        public void ServerSetPuzzleBits(int bits)
        {
            if (IsServer) _puzzleBits.Value = bits;
        }

        /// <summary>服务器 → 所有机器：店里谜题的一次事件（喷雾预警 / 喷 / 易拉罐 / 拉杆……）。</summary>
        public void ServerStorePuzzleEvent(int storeId, int evt, int arg, ulong ratClientId)
        {
            if (IsServer && IsSpawned) StorePuzzleEventClientRpc(storeId, evt, arg, ratClientId);
        }

        [ClientRpc]
        private void StorePuzzleEventClientRpc(int storeId, int evt, int arg, ulong ratClientId)
        {
            SRStore store = SRStore.ById(storeId);
            if (store != null && store.Puzzle != null) store.Puzzle.ClientEvent(evt, arg, ratClientId);
        }

        /// <summary>服务器：老鼠在店里拉了一根拉杆（SRRat 的 ServerRpc 转过来）。</summary>
        public void ServerPullStoreLever(int storeId, int index, SRRole rat)
        {
            if (!IsServer || _ended.Value || rat == null || !rat.IsRat || rat.Caught) return;
            SRStore store = SRStore.ById(storeId);
            if (store == null || store.Puzzle == null) return;
            store.Puzzle.ServerPullLever(this, index, rat);
        }

        /// <summary>
        /// 每关从这一关的奶酪里挑两块挪进两间奶酪店：总数不变（SRLevels 的表不用改），
        /// 只是其中两块从街上搬进了店里。按这个顺序挑：先挑人行道上那几块，
        /// 储物间里（要开门）和老鼠洞前那两块最后才动 —— 它们本身就是一道关卡。
        /// </summary>
        private static readonly string[] StoreCheeseOrder =
        {
            "Cheese_4", "Cheese_1", "Cheese_7", "Cheese_5", "Cheese_6", "Cheese_2", "Cheese_8", "Cheese_3",
        };

        /// <summary>SRCheese.levelMask 的这一位 = 联机那一局用的奶酪。</summary>
        public const int MultiplayerCheeseBit = 1 << 6;

        /// <summary>SRCheese.levelMask 的这一位 = 只在联机后面几回合才加进来的奶酪点（Cheese_9 起）。</summary>
        public const int MultiplayerExtraBit = 1 << 7;

        /// <summary>
        /// SRCheese.levelMask 的这一位 = 联机每回合都额外上场的两块（BonusCheese_1 / _2），
        /// 分别摆在两只老鼠的出生点旁边。它们不进「3 + 2 ×（回合 - 1）」那个按回合递增的池子，是叠在上面的。
        /// </summary>
        public const int BonusCheeseBit = 1 << 8;

        [Tooltip("联机每多一回合，场上多几块奶酪（第 1 回合 3 块）。场景里的奶酪点用完就不再加。")]
        [SerializeField] private int cheesePerRound = 2;

        // 联机第几回合（1 起）。每次 CONTINUE 重开 +1：奶酪数和店里的谜题组都跟着它走。
        private readonly NetworkVariable<int> _round = new NetworkVariable<int>(
            1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public int Round => _round.Value;
        private int _activeCheeseMask = MultiplayerCheeseBit;

        // 这一回合上场的奶酪（服务器）。对账只看它们 —— 其余的奶酪被标成 Stored 藏起来了，不能算进去。
        private readonly List<SRCheese> _activeCheeses = new List<SRCheese>();
        private float _auditAt;
        private readonly Dictionary<ulong, float> _squeakReady = new Dictionary<ulong, float>();
        private static AudioClip _squeakClip;
        private static bool _squeakClipLoaded;

        private readonly NetworkVariable<int> _scoreA = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<int> _scoreB = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<int> _cheeseLeft = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<int> _totalCheese = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<bool> _ended = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<int> _winner = new NetworkVariable<int>(
            WinnerNone, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly Dictionary<ulong, Coroutine> _ghostTimers = new Dictionary<ulong, Coroutine>();
        private PlayerSpawnPoint[] _spawns;
        private float _startedAt;

        private static SRGame _instance;
        private static float _nextLookup;

        /// <summary>
        /// 场景里那一个 SRGame。Awake 先记下；联网生成时再记一次（优先用真正 spawn 了的那个）。
        /// 万一被清空（掉线重进、换场景的先后顺序），每 0.5 秒自己找一次，HUD / 吱声不会因此整块失效。
        /// </summary>
        public static SRGame Instance
        {
            get
            {
                if (_instance != null) return _instance;
                if (Time.unscaledTime < _nextLookup) return null;
                _nextLookup = Time.unscaledTime + 0.5f;
                SRGame fallback = null;
                foreach (SRGame g in FindObjectsOfType<SRGame>())
                {
                    if (g == null) continue;
                    if (g.IsSpawned) { _instance = g; return g; }
                    if (fallback == null) fallback = g;
                }
                _instance = fallback;
                return _instance;
            }
            private set => _instance = value;
        }

        public int ScoreA => _scoreA.Value;
        public int ScoreB => _scoreB.Value;
        public int CheeseLeft => _cheeseLeft.Value;
        public int TotalCheese => _totalCheese.Value;
        public bool Ended => _ended.Value;

        // ── 开局前的 READY ──
        // 等待中 = 回合已经摆好（奶酪、店门、出生点），但还没开始：所有人看操作说明，点 READY。
        private readonly NetworkVariable<bool> _waitingReady = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        // 哪些角色点了 READY：第 (1 << 角色号) 位。只用来给大家显示，判定看 _readyClients。
        private readonly NetworkVariable<int> _readyRoles = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly HashSet<ulong> _readyClients = new HashSet<ulong>();

        // 服务器：每个 clientId 第一次带着 player object 出现的时间。用来数「挑角色的宽限时间」。
        private readonly Dictionary<ulong, float> _joinedAt = new Dictionary<ulong, float>();

        /// <summary>联机：这一回合还在等大家点 READY（期间不能动、不能抓、不能捡奶酪）。</summary>
        public bool WaitingReady => _waitingReady.Value;

        public bool IsRoleReady(int role) => (_readyRoles.Value & (1 << role)) != 0;
        public int Winner => _winner.Value;
        public float ContinueDelay => continueDelay;
        public float GhostSeconds => ghostSeconds;
        public bool SinglePlayer => _singlePlayer;
        public bool SpillPickupAvailable => _spillAvailable.Value;
        public Vector3 SpillPickupPos => _spillPos.Value;

        private void Awake()
        {
            Instance = this;
            _director = GetComponent<SRLevelDirector>();

            // 绿黏液不是网络对象，挂在 SRGame 身上借它的网络变量和 RPC（这样不用重跑 SRBuild）。
            _spill = GetComponent<SRSpill>();
            if (_spill == null) _spill = gameObject.AddComponent<SRSpill>();

            // 鸽子群：同样挂在这里借网络（不用重跑 SRBuild）
            _pigeons = GetComponent<SRPigeons>();
            if (_pigeons == null) _pigeons = gameObject.AddComponent<SRPigeons>();
        }

        public override void OnNetworkSpawn()
        {
            Instance = this;

            // 拉杆摆法每台机器都要跟：服务器判距离用它，客户端画面也用它。
            _leversApart.OnValueChanged += HandleLeversApartChanged;
            ApplyLeverLayout(_leversApart.Value);

            // 店门：中途加入的人拿到的是当前值，OnValueChanged 不会为它触发，所以这里先摆一次。
            _storeLayout.OnValueChanged += HandleStoreLayoutChanged;
            SRStore.ApplyLayout(_storeLayout.Value);

            if (!IsServer) return;

            _singlePlayer = SinglePlayerRequested && _director != null;
            Debug.Log("[SR] 开局模式：" + (_singlePlayer ? "单人（关卡）" : "联机"));

            _startedAt = Time.time;
            CacheSpawns();

            // 奶酪是场景里的网络对象，等一帧它们都 spawn 了再摆。
            StartCoroutine(BeginAfterSpawn());

            NetworkManager.OnClientDisconnectCallback += HandleClientDisconnected;
            StartCoroutine(AssignRolesLoop());
        }

        public override void OnNetworkDespawn()
        {
            if (Instance == this) Instance = null;
            _leversApart.OnValueChanged -= HandleLeversApartChanged;
            _storeLayout.OnValueChanged -= HandleStoreLayoutChanged;
            if (NetworkManager != null && NetworkManager.IsServer)
            {
                NetworkManager.OnClientDisconnectCallback -= HandleClientDisconnected;
            }
        }

        // ── 角色分配 ───────────────────────────────────────────────────
        /// <summary>
        /// 调试用：让房主直接当猫。网页版由 SRSessionBootstrap 的 <c>?hostcat=1</c> 调用，
        /// 只为在浏览器里确认猫的四条腿在动；正常玩家不会碰到。
        /// 必须在第一次 AssignMissingRoles 之前生效（场景已加载、还没开局）。
        /// </summary>
        public void DebugHostPlaysCat() => hostPlaysCat = true;

        private IEnumerator AssignRolesLoop()
        {
            while (IsSpawned)
            {
                yield return new WaitForSeconds(0.6f);
                AssignMissingRoles();
                ServerRefreshReady();
                ServerRefreshLeverLayout();
            }
        }

        private void AssignMissingRoles()
        {
            if (!IsServer) return;

            var clients = new List<ulong>(NetworkManager.ConnectedClientsIds);
            clients.Sort();

            var players = new List<SRRole>();
            foreach (ulong id in clients)
            {
                var client = NetworkManager.ConnectedClients[id];
                if (client.PlayerObject == null) continue;

                var role = client.PlayerObject.GetComponent<SRRole>();
                if (role == null) continue;

                players.Add(role);
                // 第一次见到这个人：开始计「自己挑角色」的宽限时间。
                if (!_joinedAt.ContainsKey(id)) _joinedAt[id] = Time.time;
            }

            // 掉线的人把计时也带走，免得字典越攒越大。
            if (_joinedAt.Count > players.Count)
            {
                var gone = new List<ulong>();
                foreach (ulong id in _joinedAt.Keys)
                {
                    if (!clients.Contains(id)) gone.Add(id);
                }
                foreach (ulong id in gone) _joinedAt.Remove(id);
            }

            var taken = new HashSet<int>();
            foreach (SRRole role in players)
            {
                if (role.HasRole) taken.Add(role.Role);
            }

            int[] order = hostPlaysCat
                ? new[] { SRRole.RoleCat, SRRole.RoleRatA, SRRole.RoleRatB }
                : new[] { SRRole.RoleRatA, SRRole.RoleRatB, SRRole.RoleCat };

            // ① 自己挑了的先安排：谁先表态谁先占（猫只有一个）。
            foreach (SRRole role in players)
            {
                if (role.HasRole) continue;

                int want = role.PickedRole;
                if (want == SRRole.RoleNone || taken.Contains(want)) continue;

                AssignRole(role, want, taken);
            }

            // ② 宽限时间到了还没挑的，按顺序补空位。
            //    单人模式、以及回合已经打起来之后（中途加入），都不用等。
            float grace = (_singlePlayer || !_waitingReady.Value) ? 0f : Mathf.Max(0f, rolePickSeconds);

            foreach (SRRole role in players)
            {
                if (role.HasRole) continue;

                float joined;
                if (!_joinedAt.TryGetValue(role.OwnerClientId, out joined)) joined = Time.time;
                if (Time.time - joined < grace) continue;

                int chosen = SRRole.RoleNone;
                foreach (int candidate in order)
                {
                    if (!taken.Contains(candidate))
                    {
                        chosen = candidate;
                        break;
                    }
                }

                if (chosen == SRRole.RoleNone) continue;

                AssignRole(role, chosen, taken);
            }
        }

        /// <summary>服务器：把这个人定成 chosen 这个角色，并送到对应出生点。</summary>
        private void AssignRole(SRRole role, int chosen, HashSet<int> taken)
        {
            taken.Add(chosen);
            role.SetServerRole(chosen);
            role.ServerClearStaminaBonus();
            role.ServerResetStamina();

            Debug.Log("[SR] 分配角色 clientId=" + role.OwnerClientId + " → " + role.RoleLabel);

            ServerTeleportPlayer(role, SpawnFor(chosen));
        }

        /// <summary>
        /// 服务器：某个玩家点了「我要当老鼠 / 我要当猫」。
        /// 只在回合开始前有效；目标角色还被别人占着就不给。换完要重新点 READY。
        /// </summary>
        public void ServerPickRole(SRRole role, int want)
        {
            if (!IsServer || role == null || !role.IsSpawned) return;
            if (want != SRRole.RoleRatA && want != SRRole.RoleRatB && want != SRRole.RoleCat) return;
            if (_ended.Value || !_waitingReady.Value) return;      // 打起来之后不给换
            if (role.HasRole && role.Role == want) return;

            foreach (ulong id in NetworkManager.ConnectedClientsIds)
            {
                SRRole other = RoleObjectOf(id);
                if (other == null || other == role || !other.HasRole) continue;
                if (other.Role == want)
                {
                    Debug.Log("[SR] 有人想当角色 " + want + "，但已经被 clientId=" + id + " 占了");
                    return;
                }
            }

            // 已经表态，就不用再等宽限时间。
            _joinedAt[role.OwnerClientId] = float.NegativeInfinity;

            AssignRole(role, want, new HashSet<int>());

            // 换了角色，自己那一票作废，别人的 READY 不受影响。
            _readyClients.Remove(role.OwnerClientId);
            ServerRefreshReady();
            Debug.Log("[SR] 选角色 clientId=" + role.OwnerClientId + " → " + role.RoleLabel);
        }

        // ── 收奶酪 ─────────────────────────────────────────────────────
        /// <summary>服务器：一块奶酪被收走。所有判定已完成，这里只负责记账。</summary>
        public void ServerCheeseCollected(SRCheese cheese, ulong ratClientId)
        {
            if (!IsServer || _ended.Value || cheese == null || cheese.Collected) return;

            int role = RoleOf(ratClientId);
            if (role != SRRole.RoleRatA && role != SRRole.RoleRatB) return;

            cheese.SetServerCollected(true);

            // 个人计数只在结算时公布 —— 场上只共享「还剩几块」。
            if (role == SRRole.RoleRatA) _scoreA.Value++;
            else _scoreB.Value++;

            _cheeseLeft.Value = Mathf.Max(0, _cheeseLeft.Value - 1);

            CheeseCollectedClientRpc(cheese.transform.position, ratClientId, role);
            Debug.Log("[SR] 收走奶酪 by " + role + "，剩余 " + _cheeseLeft.Value);

            // 单人：过关 / 点亮老鼠洞由关卡流程决定。
            if (_singlePlayer)
            {
                _director.ServerOnCheeseCollected(_cheeseLeft.Value);
                return;
            }

            // 三块都收完 = 老鼠方的共享目标达成，跟谁收的多无关。
            if (_cheeseLeft.Value > 0) return;
            ServerEnd(WinnerRats);
        }

        // ── 叼着奶酪去下水道（联机） ───────────────────────────────────
        /// <summary>
        /// 服务器：一块奶酪被叼起来。这时候还不算分 —— 必须送到下水道的窝里。
        /// 这一段路就是新加的紧张感：叼着奶酪跑得慢、脚步声还更响，猫有机会截下来。
        /// </summary>
        public void ServerCheesePickedUp(SRCheese cheese, ulong ratClientId)
        {
            if (!IsServer || _ended.Value || _waitingReady.Value || cheese == null || cheese.Collected) return;

            SRRole rat = RoleObjectOf(ratClientId);
            if (rat == null || !rat.IsRat || rat.Caught || rat.Carrying) return;

            // 服务器用自己的坐标复算 —— 客户端说「我捡到了」不算数。
            if (Vector3.Distance(cheese.transform.position, rat.transform.position) > 2.4f) return;

            cheese.SetServerCarried();
            rat.ServerSetCarried(cheese);

            CheesePickedClientRpc(ratClientId);
            Debug.Log("[SR] " + rat.RoleLabel + " 叼起奶酪 " + cheese.name);
        }

        /// <summary>服务器：这只老鼠把嘴里的奶酪放进了下水道的窝里 —— 到这一步才计分。</summary>
        public void ServerCheeseStored(SRRole rat)
        {
            if (!IsServer || _ended.Value || rat == null || !rat.IsSpawned) return;
            if (!rat.IsRat || rat.Caught) return;

            SRCheese cheese = rat.ServerCarried;
            if (cheese == null) return;

            SRCheeseStash stash = SRCheeseStash.Active;
            if (stash == null) return;
            if (Vector3.Distance(stash.transform.position, rat.transform.position) > stash.StoreRadius + 0.9f) return;

            rat.ServerSetCarried(null);
            cheese.SetServerStored();
            stash.ServerAdd(1);

            if (rat.Role == SRRole.RoleRatA) _scoreA.Value++;
            else _scoreB.Value++;

            _cheeseLeft.Value = Mathf.Max(0, _cheeseLeft.Value - 1);
            CheeseStoredClientRpc(rat.RoleLabel, _cheeseLeft.Value, stash.transform.position);

            Debug.Log("[SR] " + rat.RoleLabel + " 把奶酪存进下水道，剩余 " + _cheeseLeft.Value);

            if (_cheeseLeft.Value > 0) return;
            ServerEnd(WinnerRats);
        }

        // ── 抓老鼠 ─────────────────────────────────────────────────────
        /// <summary>服务器：猫抓住了这只老鼠 → 它变成鬼魂。</summary>
        public void ServerCatchRat(SRRole rat, ulong catClientId)
        {
            if (!IsServer || _ended.Value || _waitingReady.Value || rat == null || !rat.IsSpawned) return;
            if (!rat.IsRat || rat.Caught) return;

            // 单人：不变鬼魂，扣血、回起点（关卡流程处理）。
            if (_singlePlayer)
            {
                _director.ServerOnCatch(rat);
                return;
            }

            // 叼着奶酪被抓：奶酪掉在原地。猫不能靠抓人把整局进度直接抹掉。
            if (rat.Carrying)
            {
                SRCheese dropped = rat.ServerCarried;
                rat.ServerSetCarried(null);
                // 奶酪根节点就是它的底面，所以只抬 1 公分（防和石板 z-fighting），不要抬到半空。
                if (dropped != null) dropped.SetServerDropped(rat.transform.position + Vector3.up * 0.01f);
            }

            rat.SetServerCaught(true);
            // ghostFor = 0 告诉 HUD「不会回来了」。
            RatCaughtClientRpc(rat.transform.position, rat.OwnerClientId, catClientId, respawnGhosts ? ghostSeconds : 0f);
            Debug.Log("[SR] 抓住 " + rat.RoleLabel + " by cat → 鬼魂" + (respawnGhosts ? " " + ghostSeconds + "s" : "（本回合不再重生）"));

            if (_ghostTimers.TryGetValue(rat.OwnerClientId, out Coroutine running) && running != null)
            {
                StopCoroutine(running);
            }

            // 默认不重生：鬼魂一直留到回合结束（ServerRestart 会把所有人恢复成活老鼠）。
            if (respawnGhosts) _ghostTimers[rat.OwnerClientId] = StartCoroutine(GhostThenRespawn(rat));

            // 两只同时是鬼魂 = 猫把两只都抓住了。
            if (AllRatsGhost()) ServerEnd(WinnerCat);
        }

        private bool AllRatsGhost()
        {
            int rats = 0;
            int ghosts = 0;

            foreach (SRRole role in FindObjectsOfType<SRRole>())
            {
                if (role == null || !role.IsRat) continue;
                rats++;
                if (role.Caught) ghosts++;
            }

            return rats > 0 && ghosts >= rats;
        }

        private IEnumerator GhostThenRespawn(SRRole rat)
        {
            yield return new WaitForSeconds(Mathf.Max(0.5f, ghostSeconds));

            if (!IsServer || rat == null || !rat.IsSpawned || _ended.Value) yield break;

            rat.SetServerCaught(false);
            ServerTeleportPlayer(rat, SpawnFor(rat.Role));

            RatRespawnedClientRpc(rat.OwnerClientId);
            Debug.Log("[SR] " + rat.RoleLabel + " 已重生");
        }

        // ── 鬼魂的两件事：说话、报点 ───────────────────────────────────
        /// <summary>
        /// 客户端：鬼魂发一条消息。服务器会再验一次「发送者现在是不是鬼魂」——
        /// 否则活着的玩家改个客户端就能一直说话，这条规则就形同虚设。
        /// </summary>
        /// <summary>
        /// 服务器：鬼魂发来一句话（请求走鬼魂自己的 SRRat ServerRpc，见 SRRat.SendGhostMessage）。
        /// 校验是不是鬼魂、裁剪长度，再广播给所有人。
        /// </summary>
        /// <summary>鬼魂聊天发给谁。</summary>
        public const int ChatToRat = 0, ChatToCat = 1, ChatToBoth = 2;

        public static string ChatTargetLabel(int target) =>
            target == ChatToCat ? "CAT" : target == ChatToBoth ? "EVERYONE" : "RAT";

        public void ServerGhostMessage(ulong senderId, string text, int target = ChatToRat)
        {
            if (!IsServer || !IsSpawned || _ended.Value || string.IsNullOrEmpty(text)) return;

            text = text.Trim();
            if (text.Length == 0) return;
            if (text.Length > 90) text = text.Substring(0, 90);

            SRRole sender = RoleObjectOf(senderId);
            if (sender == null || !sender.IsGhost) return;   // 只有死掉的老鼠能说话

            // 鬼魂选发给谁：RAT = 另一只老鼠，CAT = 猫，BOTH = 两个都发。发消息的鬼魂自己总能看到。
            if (target < ChatToRat || target > ChatToBoth) target = ChatToRat;
            bool toRat = target != ChatToCat, toCat = target != ChatToRat;
            var to = new List<ulong> { senderId };
            foreach (SRRole role in FindObjectsOfType<SRRole>())
            {
                if (role == null || !role.IsSpawned || role.OwnerClientId == senderId || to.Contains(role.OwnerClientId)) continue;
                if ((role.IsRat && toRat) || (role.IsCat && toCat)) to.Add(role.OwnerClientId);
            }
            GhostMessageClientRpc(sender.RoleLabel, text, target,
                new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = to } });
        }

        /// <summary>客户端：鬼魂按下标记键，把自己最近的奶酪位置告诉活着的老鼠。</summary>
        /// <summary>服务器：鬼魂按 Q 报点（请求走鬼魂自己的 SRRat ServerRpc）。</summary>
        public void ServerMarkNearestCheese(ulong senderId)
        {
            if (!IsServer || !IsSpawned || _ended.Value) return;

            SRRole sender = RoleObjectOf(senderId);
            if (sender == null || !sender.IsGhost) return;

            // 服务器按自己的坐标找，客户端连「哪块奶酪」都不能指定。
            SRCheese best = null;
            float bestDistance = float.MaxValue;
            foreach (SRCheese cheese in FindObjectsOfType<SRCheese>())
            {
                if (cheese == null || cheese.Collected) continue;
                float d = Vector3.Distance(cheese.transform.position, sender.transform.position);
                if (d >= bestDistance) continue;
                bestDistance = d;
                best = cheese;
            }

            if (best == null) return;

            GhostMarkClientRpc(best.transform.position, sender.RoleLabel);
        }

        // ── 回合结束与重开 ─────────────────────────────────────────────
        private void ServerEnd(int winner)
        {
            if (!IsServer || _ended.Value || !IsSpawned) return;

            _ended.Value = true;
            _winner.Value = winner;

            _endedAt = Time.time;
            RoundEndedClientRpc(winner);
            Debug.Log("[SR] 回合结束，winner=" + winner + "（等玩家点 CONTINUE）");
        }

        /// <summary>客户端：结算面板上点了 CONTINUE。任何一名玩家点都算，所有人一起进下一回合。</summary>
        public void RequestContinue()
        {
            if (!IsSpawned) return;
            if (IsServer) ServerContinue();
            else RequestContinueServerRpc();
        }

        [ServerRpc(RequireOwnership = false)]
        private void RequestContinueServerRpc(ServerRpcParams rpcParams = default) => ServerContinue();

        private void ServerContinue()
        {
            if (!IsServer || !_ended.Value) return;
            if (Time.time - _endedAt < continueDelay) return;
            ServerRestart();
        }

        /// <summary>服务器：把整局重置回起跑线。角色不变。</summary>
        public void ServerRestart()
        {
            if (!IsServer) return;

            foreach (var running in _ghostTimers.Values)
            {
                if (running != null) StopCoroutine(running);
            }
            _ghostTimers.Clear();

            // 联机：下一回合 —— 多两块奶酪、换下一组店铺谜题
            if (!_singlePlayer) _round.Value = _round.Value + 1;

            ServerApplyCheeseSet(_activeCheeseMask);

            // 窝也清空：上一局存进去的那几块不能留着当战绩。
            SRCheeseStash stash = SRCheeseStash.Active;
            if (stash != null) stash.ServerReset();

            _winner.Value = WinnerNone;
            _ended.Value = false;
            _startedAt = Time.time;

            foreach (SRRole role in FindObjectsOfType<SRRole>())
            {
                if (role == null || !role.HasRole) continue;
                role.ServerSetCarried(null);
                role.SetServerCaught(false);
                role.ServerClearStaminaBonus();   // 吃东西攒的上限只算这一回合
                role.ServerResetStamina();
                ServerTeleportPlayer(role, SpawnFor(role.Role));
            }

            // 联机：重新摆好之后先停在 READY；单人关卡直接开始。
            if (_singlePlayer) RoundStartedClientRpc();
            else ServerBeginReadyCheck();
            Debug.Log("[SR] 回合重开");
        }

        // ── 开局 / 奶酪组 ──────────────────────────────────────────────
        private IEnumerator BeginAfterSpawn()
        {
            yield return null;
            if (_singlePlayer) _director.ServerBegin(this);
            else
            {
                _round.Value = 1;
                ServerApplyCheeseSet(MultiplayerCheeseBit);
                ServerBeginReadyCheck();
            }
        }

        // ── READY：服务器 ──────────────────────────────────────────────
        private void ServerBeginReadyCheck()
        {
            if (!IsServer) return;
            _readyClients.Clear();
            _readyRoles.Value = 0;
            _waitingReady.Value = true;
            Debug.Log("[SR] 等所有在线玩家点 READY");
        }

        /// <summary>服务器：某个玩家点了 READY / 取消（SRRole 的 ServerRpc 转过来）。</summary>
        public void ServerSetReady(SRRole role, bool ready)
        {
            if (!IsServer || !IsSpawned || !_waitingReady.Value || role == null || !role.HasRole) return;
            if (ready) _readyClients.Add(role.OwnerClientId);
            else _readyClients.Remove(role.OwnerClientId);
            ServerRefreshReady();
        }

        /// <summary>
        /// 服务器：重新数一遍。在线、有角色的人全都点了 READY → 开始；有人还没分到角色（刚连上）就先等。
        /// 也在分角色的循环里每 0.6 秒跑一次，所以有人掉线后剩下的人都 READY 了也会开始。
        /// </summary>
        private void ServerRefreshReady()
        {
            if (!IsServer || !_waitingReady.Value) return;

            var online = new HashSet<ulong>(NetworkManager.ConnectedClientsIds);
            _readyClients.RemoveWhere(id => !online.Contains(id));

            int bits = 0, players = 0;
            bool all = true;
            foreach (ulong id in online)
            {
                SRRole role = RoleObjectOf(id);
                if (role == null || !role.HasRole) { all = false; continue; }
                players++;
                if (_readyClients.Contains(id)) bits |= 1 << role.Role;
                else all = false;
            }

            if (_readyRoles.Value != bits) _readyRoles.Value = bits;
            if (all && players > 0) ServerStartRound();
        }

        private void ServerStartRound()
        {
            _waitingReady.Value = false;
            _readyClients.Clear();
            _readyRoles.Value = 0;
            _startedAt = Time.time;
            RoundStartedClientRpc();
            Debug.Log("[SR] 所有人 READY，回合开始");
        }

        /// <summary>
        /// 服务器：只让 levelMask 和 mask 有交集的奶酪上场，其余全部藏起来（标记为已收走）。
        /// 场上计数、个人分数一起清零。levelMask 为 0 的旧奶酪当作联机用。
        /// </summary>
        public void ServerApplyCheeseSet(int mask)
        {
            if (!IsServer) return;
            _activeCheeseMask = mask;

            int total = 0;
            var active = new List<SRCheese>();
            _activeCheeses.Clear();
            // 联机：按回合数挑奶酪（3 + 2 ×（回合 - 1）块），不再只看联机位
            HashSet<SRCheese> mpPick = mask == MultiplayerCheeseBit ? PickMultiplayerCheeses() : null;
            foreach (SRCheese cheese in FindObjectsOfType<SRCheese>())
            {
                if (cheese == null) continue;
                int bits = cheese.LevelMask == 0 ? MultiplayerCheeseBit : cheese.LevelMask;
                bool on = mpPick != null ? mpPick.Contains(cheese) || IsBonusCheese(cheese) : (bits & mask) != 0;
                // 先回原位：上一关被挪进店里、或者被抓时掉在路上的奶酪，都从头摆。
                cheese.ServerReturnHome();
                cheese.SetServerCollected(!on);
                if (on)
                {
                    total++;
                    active.Add(cheese);
                }
            }

            // 场景里的顺序不固定：按名字排好，后面「哪块进店、哪块进门后」才每次都一样。
            active.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            _activeCheeses.AddRange(active);

            // 换关 / 重开：重新抽 3 间开门的店，两块奶酪搬进奶酪店（黏液瓶由下面的 SRSpill 放进黏液店）。
            ServerRollStores(mask, new List<SRCheese>(active));

            // 联机：第三块奶酪随机放 —— 一半概率藏进某道双拉杆门后面（储物间 / 老鼠洞闸门，那里另外总有一份零食），
            // 否则摆在后巷东段的空地上。
            if (mask == MultiplayerCheeseBit) ServerPlaceGateCheese(active);

            if (mask == MultiplayerCheeseBit)
            {
                int want = MultiplayerCheeseTarget();
                Debug.Log("[SR] 联机第 " + _round.Value + " 回合：奶酪 " + total + " 块"
                          + (total < want ? "（想要 " + want + "，场景里的奶酪点不够了）" : ""));
            }

            _totalCheese.Value = total;
            _cheeseLeft.Value = total;
            _scoreA.Value = 0;
            _scoreB.Value = 0;

            // 换关 / 重开：绿黏液瓶子也跟着放回这一关的藏点。
            if (_spill != null) _spill.ServerResetForMask(mask);

            // 鸽子全部落回原地
            if (_pigeons != null) _pigeons.ServerResetAll();
        }

        private static bool IsBonusCheese(SRCheese c) => c != null && c.name.StartsWith("BonusCheese_");

        /// <summary>联机这一回合想要几块奶酪。</summary>
        private int MultiplayerCheeseTarget() => 3 + Mathf.Max(0, cheesePerRound) * Mathf.Max(0, _round.Value - 1);

        /// <summary>
        /// 联机：按回合挑出上场的奶酪。顺序 = 联机位那三块（Cheese_1..3）→ 单人街区关的点（Cheese_4..8）
        /// → 只给联机用的加点（Cheese_9..）。冰箱里的 Food_* 永远不上。
        /// </summary>
        private HashSet<SRCheese> PickMultiplayerCheeses()
        {
            var pool = new List<SRCheese>();
            foreach (SRCheese c in FindObjectsOfType<SRCheese>())
            {
                if (c != null && c.name.StartsWith("Cheese_")) pool.Add(c);
            }

            int Tier(SRCheese c)
            {
                int bits = c.LevelMask == 0 ? MultiplayerCheeseBit : c.LevelMask;
                if ((bits & MultiplayerCheeseBit) != 0) return 0;
                if ((bits & MultiplayerExtraBit) != 0) return 2;
                return 1;
            }

            int Num(SRCheese c) => int.TryParse(c.name.Substring("Cheese_".Length), out int n) ? n : 999;

            pool.Sort((a, b) =>
            {
                int t = Tier(a).CompareTo(Tier(b));
                return t != 0 ? t : Num(a).CompareTo(Num(b));
            });

            int want = Mathf.Min(MultiplayerCheeseTarget(), pool.Count);
            var pick = new HashSet<SRCheese>();
            for (int i = 0; i < want; i++) pick.Add(pool[i]);
            return pick;
        }

        /// <summary>
        /// 联机：储物间里那块（Cheese_3，原位就在双拉杆门后）按概率换个地方：
        /// 一半概率藏进某道双拉杆门后面，否则挪到一块被搬进店里的奶酪空出来的原位上（那里保证没有别的奶酪）。
        /// </summary>
        private void ServerPlaceGateCheese(List<SRCheese> active)
        {
            SRCheese loose = null;
            foreach (SRCheese c in active)
            {
                if (c == null || SRStore.Containing(c.transform.position) != null) continue;
                if (NearGateSpot(c.Home)) { loose = c; break; }
            }
            if (loose == null) return;

            bool toGate = gateCheeseSpots != null && gateCheeseSpots.Length > 0 && _storeRng.NextDouble() < gateCheeseChance;
            if (toGate)
            {
                int i = _storeRng.Next(gateCheeseSpots.Length);
                loose.ServerPlace(gateCheeseSpots[i]);
                Debug.Log("[SR] " + loose.name + " 藏在双拉杆门后 #" + i + " " + gateCheeseSpots[i].ToString("F2"));
                return;
            }

            // 空出来的原位：那块奶酪已经被搬进店里了。从后往前找（后巷的点排在主街的后面，优先后巷）。
            for (int k = active.Count - 1; k >= 0; k--)
            {
                SRCheese c = active[k];
                if (c == null || c == loose) continue;
                if (SRStore.Containing(c.transform.position) == null) continue;     // 还在原位 = 那里有人
                Vector3 home = c.Home;
                if (SRStore.Containing(home) != null || NearGateSpot(home)) continue;
                loose.ServerPlace(home);
                Debug.Log("[SR] " + loose.name + " 摆在空地上 " + home.ToString("F2"));
                return;
            }
        }

        private bool NearGateSpot(Vector3 p)
        {
            if (gateCheeseSpots == null) return false;
            foreach (Vector3 g in gateCheeseSpots)
            {
                if ((g - p).sqrMagnitude < 9f) return true;
            }
            // 储物间里（场景原位就在门后）
            return Mathf.Abs(p.x - 31f) < 2.6f && p.z < -21.8f && p.z > -26.8f;
        }

        // ── 对账：保证场上真的有「总数 - 已存」块奶酪 ───────────────────
        /// <summary>
        /// 服务器每秒跑一次。计数器（剩几块）和奶酪本身的三态是两份数据，任何一处漏写（掉线、被喷、换关时序）
        /// 都会让 HUD 写着 2/3、场上却一块也找不到。这里以奶酪本身为准，把计数、窝里的堆头一起改对：
        /// - 「被叼着」但没有任何一只老鼠嘴里是它 → 掉回地上（原地）；
        /// - 在地上但掉出了世界（y 太低 / 坐标坏了） → 回原位；
        /// - 剩余 = 上场总数 - 已存进窝里的；全部存完而回合还没结束 → 老鼠赢。
        /// </summary>
        private void ServerAuditCheese()
        {
            if (!IsServer || !IsSpawned || _ended.Value || _activeCheeses.Count == 0) return;

            var carried = new HashSet<SRCheese>();
            foreach (SRRole role in FindObjectsOfType<SRRole>())
            {
                if (role != null && role.ServerCarried != null) carried.Add(role.ServerCarried);
            }

            int stored = 0;
            foreach (SRCheese cheese in _activeCheeses)
            {
                if (cheese == null) continue;

                switch (cheese.State)
                {
                    case SRCheese.StateStored:
                        stored++;
                        break;
                    case SRCheese.StateCarried:
                        if (!carried.Contains(cheese))
                        {
                            Debug.LogWarning("[SR] 对账：" + cheese.name + " 标着「被叼着」但没人叼 → 掉回地上");
                            cheese.SetServerDropped(cheese.transform.position);
                        }
                        break;
                    default:
                        Vector3 p = cheese.transform.position;
                        bool broken = float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z) || p.y < -8f ||
                                      (!_singlePlayer && (p.x < -30f || p.x > 124f || p.z < -44f || p.z > 34f));
                        if (broken)
                        {
                            Debug.LogWarning("[SR] 对账：" + cheese.name + " 掉出了世界 " + p + " → 回原位");
                            cheese.ServerReturnHome();
                        }
                        break;
                }
            }

            int total = _activeCheeses.Count;
            int left = Mathf.Max(0, total - stored);
            if (_totalCheese.Value != total) _totalCheese.Value = total;
            if (_cheeseLeft.Value != left)
            {
                Debug.LogWarning("[SR] 对账：剩余计数 " + _cheeseLeft.Value + " → " + left);
                _cheeseLeft.Value = left;
            }

            if (_singlePlayer) return;

            SRCheeseStash stash = SRCheeseStash.Active;
            if (stash != null && stash.Stored != stored) stash.ServerSetCount(stored);

            if (left == 0) ServerEnd(WinnerRats);
        }

        private void Update()
        {
            if (!IsServer || !IsSpawned) return;
            if (Time.time < _auditAt) return;
            _auditAt = Time.time + 1f;
            ServerAuditCheese();
        }

        // ── 吱一声（左键）：雷达 ───────────────────────────────────────
        /// <summary>
        /// 服务器：某只老鼠吱了一声。请求走的是老鼠自己的 SRRat ServerRpc（玩家对象一定在同步），
        /// 不再借 SRGame 这个场景对象发 —— 加入的客户端（Rat B）那边它要是没就绪，吱声会悄悄丢掉。
        /// 这里校验是不是老鼠、冷却到没到，再广播给所有人。
        /// </summary>
        public void ServerSqueak(ulong senderId)
        {
            if (!IsServer || !IsSpawned || _ended.Value) return;

            SRRole sender = RoleObjectOf(senderId);
            if (sender == null || !sender.IsRat) return;

            // 服务器自己也卡一道冷却（比客户端的短一点，网络抖动时不至于误拒）：改客户端也刷不了屏。
            if (_squeakReady.TryGetValue(senderId, out float ready) && Time.time < ready) return;
            _squeakReady[senderId] = Time.time + 1.5f;

            SqueakClientRpc(senderId, sender.transform.position, sender.RoleLabel);
        }

        [ClientRpc]
        private void SqueakClientRpc(ulong ratClientId, Vector3 position, string label)
        {
            PlaySqueakSound(position);

            SRHud hud = SRHud.Instance;
            if (hud != null) hud.OnSqueak(ratClientId, position, label);
        }

        /// <summary>吱一声的声音本身（左键吱、存奶酪进窝都用）。</summary>
        private static void PlaySqueakSound(Vector3 position)
        {
            if (!_squeakClipLoaded)
            {
                _squeakClipLoaded = true;
                _squeakClip = Resources.Load<AudioClip>("StrayRat/Audio/RatSqueak");   // 按听感调过响度的版本（原 mp3 太轻）
                if (_squeakClip == null) Debug.LogWarning("[SR] 找不到 Resources/StrayRat/RatSqueak");
            }

            if (_squeakClip != null)
            {
                // 半 3D：离得近听得出方向，离得远也一定听得见。
                var go = new GameObject("RatSqueak");
                go.transform.position = position + Vector3.up * 0.15f;
                var src = go.AddComponent<AudioSource>();
                src.clip = _squeakClip;
                src.spatialBlend = 0.55f;
                SRAudio.AlertRolloff(src, 60f);
                src.volume = 1f;
                src.pitch = Random.Range(0.94f, 1.08f);
                src.Play();
                Destroy(go, _squeakClip.length / Mathf.Max(0.5f, src.pitch) + 0.1f);
            }
        }

        // ── 店门 ───────────────────────────────────────────────────────
        /// <summary>
        /// 服务器：街区关和联机回合每次都抽一组新的 3 间店（和上一组不重复）；
        /// 冰箱关老鼠不在街上，全部关门。
        /// </summary>
        private void ServerRollStores(int mask, List<SRCheese> active)
        {
            const int streetBits = (1 << 0) | (1 << 1) | (1 << 2) | MultiplayerCheeseBit;
            // 谜题组：街区 1 / 2 / 3 各一组
            // 联机：按回合轮换 —— 第 1 回合用街区 1 那组（超市迷宫 / 喷雾 / 木箱台阶），第 2 回合街区 2，第 3 回合街区 3，再从头来
            int puzzleSet = mask == MultiplayerCheeseBit ? (Mathf.Max(1, _round.Value) - 1) % 3
                          : (mask & (1 << 0)) != 0 ? 0 : (mask & (1 << 1)) != 0 ? 1 : 2;
            int code = (mask & streetBits) != 0 ? SRStore.PickLayout(_storeLayout.Value, _storeRng, puzzleSet) : 0;
            _puzzleBits.Value = 0;
            _storeLayout.Value = code;
            SRStore.ApplyLayout(code);

            if (!SRStore.TryGetCheeseStores(out SRStore first, out SRStore second)) return;

            active.Sort((a, b) => StoreCheeseRank(a).CompareTo(StoreCheeseRank(b)));
            SRStore[] targets = { first, second };
            for (int i = 0; i < targets.Length && i < active.Count; i++)
            {
                active[i].ServerPlace(targets[i].GoalPoint);
                Debug.Log("[SR] " + active[i].name + " 放进奶酪店 #" + targets[i].StoreId);
            }

            SRStore.TryGetSpillStore(out SRStore spill);
            Debug.Log("[SR] 本关开门的店：奶酪 #" + first.StoreId + " / #" + second.StoreId
                      + "，黏液 #" + (spill != null ? spill.StoreId : -1));
        }

        private static int StoreCheeseRank(SRCheese cheese)
        {
            int i = System.Array.IndexOf(StoreCheeseOrder, cheese.name);
            return i < 0 ? StoreCheeseOrder.Length : i;
        }

        private void HandleStoreLayoutChanged(int previous, int current) => SRStore.ApplyLayout(current);

        // ── 鸽子：SRPigeons 通过这两个方法广播 ─────────────────────────
        public void ServerPigeonScatter(int flock, Vector3 from, ulong ratClientId, bool alerted)
        {
            if (IsServer && IsSpawned) PigeonScatterClientRpc(flock, from, ratClientId, alerted);
        }

        public void ServerPigeonReset()
        {
            if (IsServer && IsSpawned) PigeonResetClientRpc();
        }

        [ClientRpc]
        private void PigeonScatterClientRpc(int flock, Vector3 from, ulong ratClientId, bool alerted)
        {
            if (_pigeons != null) _pigeons.ClientScatter(flock, from, ratClientId, alerted);
        }

        [ClientRpc]
        private void PigeonResetClientRpc()
        {
            if (_pigeons != null) _pigeons.ClientReset();
        }

        // ── 绿黏液：SRSpill 通过这几个方法写网络状态、发 RPC ──────────────
        public void ServerSetSpillPickup(bool available, Vector3 position)
        {
            if (!IsServer) return;
            _spillPos.Value = position;
            _spillAvailable.Value = available;
        }

        public void ServerSpillPicked(ulong ratClientId, string ratLabel)
        {
            if (IsServer && IsSpawned) SpillPickedClientRpc(ratClientId, ratLabel);
        }

        public void ServerSpillPoured(int id, Vector3 position, float radius, ulong ratClientId, string ratLabel)
        {
            if (IsServer && IsSpawned) SpillPouredClientRpc(id, position, radius, ratClientId, ratLabel);
        }

        public void ServerSpillTrapped(int id, string who, float seconds)
        {
            if (IsServer && IsSpawned) SpillTrappedClientRpc(id, who, seconds);
        }

        public void ServerSpillCleared(int id)
        {
            if (IsServer && IsSpawned) SpillClearedClientRpc(id);
        }

        [ClientRpc]
        private void SpillPickedClientRpc(ulong ratClientId, string ratLabel)
        {
            if (_spill != null) _spill.ClientPicked(ratClientId, ratLabel);
        }

        [ClientRpc]
        private void SpillPouredClientRpc(int id, Vector3 position, float radius, ulong ratClientId, string ratLabel)
        {
            if (_spill != null) _spill.ClientPoured(id, position, radius, ratClientId, ratLabel);
        }

        [ClientRpc]
        private void SpillTrappedClientRpc(int id, string who, float seconds)
        {
            if (_spill != null) _spill.ClientTrapped(id, who, seconds);
        }

        [ClientRpc]
        private void SpillClearedClientRpc(int id)
        {
            if (_spill != null) _spill.ClientCleared(id);
        }

        /// <summary>服务器：把某个玩家瞬移到指定位置和朝向。</summary>
        public void ServerTeleport(SRRole role, Vector3 position, float yaw)
        {
            if (!IsServer || role == null || !IsSpawned) return;

            var parameters = new ClientRpcParams
            {
                Send = new ClientRpcSendParams { TargetClientIds = new[] { role.OwnerClientId } },
            };

            TeleportClientRpc(position, yaw, parameters);
        }

        public Vector3 SpawnPosition(int role) => SpawnFor(role);

        // ── 储物间拉杆的摆法 ───────────────────────────────────────────
        /// <summary>服务器：联机且场上有两只老鼠 → 拉杆挪到两个墙角；否则留在门前两侧。</summary>
        private void ServerRefreshLeverLayout()
        {
            if (!IsServer) return;

            int rats = 0;
            foreach (SRRole role in FindObjectsOfType<SRRole>())
            {
                if (role != null && role.IsSpawned && role.IsRat) rats++;
            }

            bool apart = !_singlePlayer && rats >= 2;
            if (_leversApart.Value != apart) _leversApart.Value = apart;
        }

        private void HandleLeversApartChanged(bool previous, bool current) => ApplyLeverLayout(current);

        private void ApplyLeverLayout(bool apart)
        {
            if (leverA != null) leverA.position = apart ? leverCoopA : leverSoloA;
            if (leverB != null) leverB.position = apart ? leverCoopB : leverSoloB;
        }

        // ── 工具 ───────────────────────────────────────────────────────
        private int RoleOf(ulong clientId)
        {
            SRRole role = RoleObjectOf(clientId);
            return role != null ? role.Role : SRRole.RoleNone;
        }

        private SRRole RoleObjectOf(ulong clientId)
        {
            if (!NetworkManager.ConnectedClients.TryGetValue(clientId, out var client)) return null;
            if (client.PlayerObject == null) return null;
            return client.PlayerObject.GetComponent<SRRole>();
        }

        private void CacheSpawns()
        {
            _spawns = FindObjectsOfType<PlayerSpawnPoint>(true);
            if (_spawns == null || _spawns.Length == 0)
            {
                _spawns = null;
                return;
            }

            System.Array.Sort(_spawns, (a, b) => string.CompareOrdinal(a.name, b.name));
        }

        private Vector3 SpawnFor(int role)
        {
            if (_spawns == null || _spawns.Length == 0) return new Vector3(0f, 0.1f, 0f);

            int index = role == SRRole.RoleRatA ? 0 : role == SRRole.RoleRatB ? 1 : 2;
            return _spawns[index % _spawns.Length].transform.position;
        }

        private void ServerTeleportPlayer(SRRole role, Vector3 position)
        {
            if (!IsServer || role == null || !IsSpawned) return;

            var parameters = new ClientRpcParams
            {
                Send = new ClientRpcSendParams { TargetClientIds = new[] { role.OwnerClientId } },
            };

            TeleportClientRpc(position, 0f, parameters);
        }

        private void HandleClientDisconnected(ulong clientId)
        {
            if (!IsServer) return;

            // 还在等 READY：不算作废，剩下的人都 READY 了就开始。
            if (_waitingReady.Value) { ServerRefreshReady(); return; }

            // 少一个玩家，回合条件已经不成立了，直接作废重开。
            if (!_ended.Value && Time.time - _startedAt > 2f) ServerEnd(WinnerNone);
        }

        // ── 广播（事件） ───────────────────────────────────────────────
        [ClientRpc]
        private void TeleportClientRpc(Vector3 position, float yaw, ClientRpcParams rpcParams = default)
        {
            var player = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClient?.PlayerObject : null;
            if (player == null) return;

            var mover = player.GetComponent<SRMover>();
            if (mover != null) mover.TeleportLocal(position, Quaternion.Euler(0f, yaw, 0f));

            // 钻进井盖 / 重生都是一次瞬移，闪一下黑比硬切自然。
            SRHud.Fade(0.32f);
        }

        [ClientRpc]
        private void CheeseCollectedClientRpc(Vector3 position, ulong ratClientId, int role)
        {
            if (cheeseClip != null) AudioSource.PlayClipAtPoint(cheeseClip, position, 0.6f);

            // 别人收的不播报 —— 场上只共享「还剩几块」，谁收的多要到结算才知道。
            SRHud hud = SRHud.Instance;
            NetworkManager manager = NetworkManager.Singleton;
            if (hud != null && manager != null && manager.LocalClientId == ratClientId)
            {
                hud.Toast("CHEESE", SRHud.AlertKind.Good);
            }
        }

        [ClientRpc]
        private void CheesePickedClientRpc(ulong ratClientId)
        {
            NetworkManager manager = NetworkManager.Singleton;
            bool mine = manager != null && manager.LocalClientId == ratClientId;

            // 叼起奶酪：「啊呜」一口。自己听 2D，别人在那只老鼠身上听 3D（12 米内）。
            foreach (SRRole role in FindObjectsOfType<SRRole>())
            {
                if (role == null || !role.IsRat || role.OwnerClientId != ratClientId) continue;
                SRAudio.PlayAt("Nom", role.transform.position + Vector3.up * 0.15f, SRAudio.NomVolume, 12f, mine);
                break;
            }

            SRHud hud = SRHud.Instance;
            if (hud == null) return;

            // 猫也要知道「有人叼着奶酪在跑」—— 那是最好的出手时机。
            hud.Toast(mine ? "CHEESE PICKED UP  ·  TAKE IT TO THE SEWER" : "A RAT HAS THE CHEESE", SRHud.AlertKind.Good);
        }

        [ClientRpc]
        private void CheeseStoredClientRpc(string label, int left, Vector3 stashPosition)
        {
            // 存进窝里：吱一声，所有人都听得到（和左键吱一样的声音、一样远），但小地图不亮 —— 只有声音。
            PlaySqueakSound(stashPosition);

            SRHud hud = SRHud.Instance;
            if (hud != null) hud.Toast("CHEESE STORED  ·  " + left + " LEFT", SRHud.AlertKind.Good);
        }

        /// <summary>服务器 → 所有人：谁在店里偷吃了东西。猫也能看到，于是"有人进店了"就成了情报。</summary>
        public void ShowFoodEaten(string who, int kind)
        {
            if (!IsServer) return;
            FoodEatenClientRpc(who, kind);
        }

        [ClientRpc]
        private void FoodEatenClientRpc(string who, int kind)
        {
            SRHud hud = SRHud.Instance;
            if (hud == null) return;

            hud.Toast(kind == SRFood.KindMeat ? who.ToUpperInvariant() + " ATE FROM THE BUTCHER"
                    : kind == SRFood.KindSnack ? who.ToUpperInvariant() + " FOUND A SNACK BEHIND A GATE"
                    : who.ToUpperInvariant() + " ATE FROM THE MARKET");
        }

        [ClientRpc]
        private void RatCaughtClientRpc(Vector3 position, ulong ratClientId, ulong catClientId, float ghostFor)
        {
            // 被抓的那只老鼠惨叫一声：所有人都听得到（40 米内，隔着地面会小很多），比普通吱声响。
            {
                NetworkManager nm = NetworkManager.Singleton;
                bool mine = nm != null && nm.LocalClientId == ratClientId;
                SRAudio.PlayAt("RatKilled", position + Vector3.up * 0.15f, SRAudio.RatKilledVolume, 40f, mine, alert: true);
            }

            // 玩家猫每一扑都已经在 SRCat 里嚎过了；单人的猫 bot 没有「扑」这一下，抓到时在这里嚎。
            if (catClientId == SRCatBot.BotClientId)
            {
                SRAudio.PlayAt("CatYowl", position + Vector3.up * 0.3f, SRAudio.YowlVolume, 32f, false, alert: true);
            }

            SRHud hud = SRHud.Instance;
            if (hud != null) hud.OnRatCaught(ratClientId, ghostFor);
        }

        [ClientRpc]
        private void RatRespawnedClientRpc(ulong ratClientId)
        {
            SRHud hud = SRHud.Instance;
            if (hud != null) hud.OnRatRespawned(ratClientId);
        }

        [ClientRpc]
        private void GhostMessageClientRpc(string senderLabel, string text, int target, ClientRpcParams rpcParams = default)
        {
            SRHud hud = SRHud.Instance;
            if (hud != null) hud.PushChat(senderLabel, text, target);
        }

        [ClientRpc]
        private void GhostMarkClientRpc(Vector3 cheesePosition, string senderLabel)
        {
            SRHud hud = SRHud.Instance;
            if (hud != null) hud.OnGhostMark(cheesePosition, senderLabel);
        }

        [ClientRpc]
        private void RoundEndedClientRpc(int winner)
        {
            SRHud hud = SRHud.Instance;
            if (hud != null) hud.ShowRoundEnd(winner);
        }

        [ClientRpc]
        private void RoundStartedClientRpc()
        {
            SRHud hud = SRHud.Instance;
            if (hud == null) return;
            if (_singlePlayer) hud.Toast("NEW ROUND");
            else hud.Toast("ROUND " + _round.Value + "  ·  " + _totalCheese.Value + " CHEESE TO FIND");
        }
    }
}
