// @role 老鼠：E 收奶酪（申请 → 服务器校验距离与是否已被收），近处有拉杆时 E 改为拉拉杆；R 排出一条黄色气味线（地面上→最近奶酪，奶酪在店里时绕进店门；下水道里→奶酪窝）；左键吱一声（所有人屏幕上弹出小地图：吱的那只老鼠的实时位置 + 看图的人自己）；R 的气味线：叼着奶酪→窝，没叼→最近能捡的奶酪，目标在另一层时先引到井盖 / 梯子；跑动时上报脚步声。
//       死了变成鬼魂后：收不了奶酪，但仍然能 R 嗅、能 Q 报点、能聊天，猫也抓不到它。
// @calls SRRole SRMover SRGame SRCheese SRCat SRHud SRManhole SRSewerAtmosphere SRSpill SRStore SRStorePuzzle
// @tune PickupRange:float:0.5-4:收奶酪判定距离（米）
// @tune InteractRange:float:0.5-5:拉杆判定距离（米）
// @tune SoundInterval:float:0.2-2:脚步声上报间隔（秒），越小猫听得越勤
// @tune SoundHearRange:float:5-40:猫能听见冲刺 / 叼奶酪脚步的范围（米），超出服务器不转发
// @tune WalkHearFraction:float:0.1-1:普通走路的脚步只在 SoundHearRange × 这个比例内被猫听到（0.5 = 一半距离），潜行比冲刺安全
// @tune SmellCooldown:float:2-20:嗅觉冷却（秒）
// @tune SmellSeconds:float:0.5-3:气味线显示时间（秒）
// @tune TrailScreenHeight:float:0.05-0.5:气味线起点在屏幕上的高度（0 底 1 顶），起点贴地在脚前
// @tune SqueakCooldown:float:1-20:吱一声（左键雷达）的冷却（秒）

using MPBlocks.Gameplay;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 老鼠的行为：收奶酪、排列气味、制造脚步声。
    ///
    /// 三件事的权威各不相同，正好对应作业里的三张表：
    /// - 收奶酪 = Request（客户端申请，服务器校验距离与 collected 状态后才改）
    /// - 脚步声 = Event（本机上报 → 服务器筛选距离 → 只发给猫）
    /// - 气味线 = 纯本地表现（不进网络，别人看不到，所以也不占带宽）
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SRRat : NetworkBehaviour
    {
        [Header("Stray Rat")]
        [Tooltip("收奶酪的判定距离（米）。服务器还会用自己的坐标再算一次。")]
        [SerializeField] private float pickupRange = 1.4f;

        [Tooltip("拉杆的判定距离（米）。幽灵也能拉杆，这是它「帮队友开门」的方式。")]
        [SerializeField] private float interactRange = 1.8f;

        [Tooltip("跑动时多久上报一次脚步声（秒）。")]
        [SerializeField] private float soundInterval = 0.45f;

        [Tooltip("猫能听见的范围（米）。服务器用双方真实坐标判定，客户端说了不算。")]
        [SerializeField] private float soundHearRange = 18f;

        [Tooltip("普通走路时，猫只在 soundHearRange × 这个比例内听得到（冲刺 / 叼着奶酪用整个 soundHearRange）。")]
        [Range(0.1f, 1f)]
        [SerializeField] private float walkHearFraction = 0.5f;

        [Tooltip("嗅觉冷却（秒）。")]
        [SerializeField] private float smellCooldown = 6f;

        [Tooltip("气味线停留时间（秒）。")]
        [SerializeField] private float smellSeconds = 1.4f;

        [Tooltip("气味线颜色。")]
        [SerializeField] private Color scentColor = new Color(1f, 0.92f, 0.35f, 0.9f);

        [Tooltip("气味线起点在屏幕上的高度（0 = 最底，1 = 最顶）。起点贴地，在脚前。")]
        [SerializeField] private float trailScreenHeight = 0.2f;

        [Tooltip("吱一声（左键）的冷却（秒）。每吱一次，所有人的屏幕上都会弹出老鼠位置的小地图。")]
        [SerializeField] private float squeakCooldown = 5f;

        private SRRole _role;

        private float _soundTimer;
        private Vector3 _lastFramePosition;
        private float _readyAtSmell;

        private LineRenderer _scent;
        private float _readyAtSqueak;
        private SRMover _mover;
        private float _scentStart;
        private float _scentEnd;

        public float SmellCooldownRemaining => Mathf.Max(0f, _readyAtSmell - Time.time);
        public float SmellCooldownSeconds => smellCooldown;
        public float SqueakCooldownRemaining => Mathf.Max(0f, _readyAtSqueak - Time.time);
        public float PickupRange => pickupRange;

        private void Awake()
        {
            _role = GetComponent<SRRole>();
        }

        public override void OnNetworkSpawn()
        {
            _lastFramePosition = transform.position;
        }

        public override void OnNetworkDespawn()
        {
            if (_scent != null) Destroy(_scent.gameObject);
            _scent = null;
        }

        private void Update()
        {
            if (!IsOwner) return;
            if (_role == null || !_role.IsRat) return;

            // 鬼魂正在打字：字母键是在打字，不是 E 拉杆 / R 嗅 / F 倒黏液 / Q 报点。
            SRHud typingHud = SRHud.Instance;
            if (typingHud != null && typingHud.BlocksGameInput)
            {
                ReportFootsteps();
                UpdateScent();
                return;
            }

            if (Input.GetKeyDown(KeyCode.E)) TryContext();
            if (Input.GetKeyDown(KeyCode.R))
            {
                SRHud.MarkTaught(SRHud.TutSniff);   // 屏幕中间「按 R 嗅」的教学提示从此不再出现（直到关掉游戏）
                TrySmell();
            }
            if (Input.GetMouseButtonDown(0)) TrySqueak();

            // F：倒绿黏液。手里有才发请求；活着、当鬼魂都能倒。
            if (Input.GetKeyDown(KeyCode.F) && _role.HasSpill)
            {
                SRHud.MarkTaught(SRHud.TutSpill);
                RequestPourSpillServerRpc();
            }

            // 鬼魂专属：把最近的奶酪位置报给还活着的那只老鼠（服务器负责找、负责转发）。
            // 活着的老鼠按 Q 没有任何效果 —— 侦察是死掉才换来的能力。
            if (_role.IsGhost && Input.GetKeyDown(KeyCode.Q) && IsSpawned) RequestMarkServerRpc();

            ReportFootsteps();
            UpdateScent();
        }

        // ── E：近处有拉杆就拉拉杆，否则收奶酪 ────────────────────────────
        private void TryContext()
        {
            // 手里已经有一块：E 只做一件事 —— 放进下水道的窝里。
            if (_role.Carrying)
            {
                SRCheeseStash stash = SRCheeseStash.Active;
                if (stash != null &&
                    Vector3.Distance(stash.transform.position, transform.position) <= stash.StoreRadius)
                {
                    RequestStoreServerRpc();
                    return;
                }

                // 叼着奶酪也得能下井 —— 窝在下水道里。原来这里直接 return，联机时奶酪根本送不下去。
                SRManhole carryHole = SRManhole.Nearest(transform.position, interactRange);
                if (carryHole != null)
                {
                    RequestTravelServerRpc(carryHole.Id);
                    return;
                }

                SRHud hud = SRHud.Instance;
                if (hud != null) hud.Toast("TAKE IT TO THE SEWER STASH");
                return;
            }

            Interactable nearestLever = null;
            float leverDistance = interactRange;
            foreach (Interactable candidate in FindObjectsOfType<Interactable>())
            {
                float d = Vector3.Distance(candidate.transform.position, transform.position);
                if (d <= leverDistance)
                {
                    leverDistance = d;
                    nearestLever = candidate;
                }
            }

            SRCheese nearestCheese = FindNearestCheese(out float cheeseDistance);

            // 店里的拉杆（双拉杆铁笼）：比奶酪近就先拉它
            if (!_role.Caught &&
                SRStorePuzzle.NearestLever(transform.position, 1.2f, out SRStorePuzzle storeLever, out int leverIndex, out float storeLeverDist) &&
                (nearestCheese == null || storeLeverDist < cheeseDistance))
            {
                SRHud.MarkTaught(SRHud.TutLever);
                RequestStoreLeverServerRpc(storeLever.Store.StoreId, leverIndex);
                return;
            }

            SRManhole manhole = SRManhole.Nearest(transform.position, interactRange);
            float manholeDistance = manhole != null
                ? Vector3.Distance(manhole.transform.position, transform.position)
                : float.MaxValue;

            // 井盖让给更近的奶酪：否则站在井盖上就永远捡不到脚边那块。
            if (manhole != null && manholeDistance <= leverDistance &&
                (nearestCheese == null || manholeDistance < cheeseDistance))
            {
                RequestTravelServerRpc(manhole.Id);
                return;
            }

            // 拉杆更近就先拉拉杆：门后的奶酪要靠两个人一起开门才拿得到。
            if (nearestLever != null && (nearestCheese == null || leverDistance < cheeseDistance))
            {
                SRHud.MarkTaught(SRHud.TutLever);
                nearestLever.Request();
                return;
            }

            if (nearestCheese == null || cheeseDistance > pickupRange)
            {
                // 附近没有奶酪，才轮到店里的食物：站在肉店柜台前按 E，就是啃一口。
                SRFood food = SRFood.Nearest(transform.position, interactRange);
                if (food != null && Vector3.Distance(food.transform.position, transform.position) <= food.EatRange)
                {
                    RequestEatServerRpc(food.NetworkObjectId);
                }

                return;
            }

            if (_role.Caught) return;

            RequestCheeseServerRpc(nearestCheese.NetworkObjectId);
        }

        [ServerRpc]
        private void RequestStoreLeverServerRpc(int storeId, int index, ServerRpcParams rpcParams = default)
        {
            if (!IsServer || _role == null) return;
            SRGame game = SRGame.Instance;
            if (game != null) game.ServerPullStoreLever(storeId, index, _role);
        }

        // ── 食物：在店里偷吃一口 ───────────────────────────────────────
        [ServerRpc]
        private void RequestEatServerRpc(ulong foodObjectId, ServerRpcParams rpcParams = default)
        {
            if (!IsServer) return;
            if (_role == null || !_role.IsRat || _role.Caught || _role.Eating) return;

            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null || manager.SpawnManager == null) return;
            if (!manager.SpawnManager.SpawnedObjects.TryGetValue(foodObjectId, out NetworkObject obj)) return;
            if (obj == null) return;

            SRFood food = obj.GetComponent<SRFood>();
            if (food == null) return;

            food.ServerEat(_role);
        }

        // ── 井盖：申请下去 / 上来 ───────────────────────────────────────
        [ServerRpc]
        private void RequestTravelServerRpc(int manholeId, ServerRpcParams rpcParams = default)
        {
            if (!IsServer) return;
            if (_role == null || !_role.IsRat) return;

            SRManhole manhole = SRManhole.ById(manholeId);
            if (manhole == null) return;

            // 猫钻不过井盖 —— 这一条是「下水道能躲猫」的全部实现。
            if (manhole.RatsOnly && !_role.IsRat) return;

            // 距离用服务器的坐标复算：客户端改本地位置也钻不进来。
            if (Vector3.Distance(manhole.transform.position, transform.position) > manhole.Radius + 0.9f) return;

            SRGame game = SRGame.Instance;
            if (game == null) return;

            // 往下钻（不是从下水道爬出来）：窸窸窣窣一声，所有人都听得到（自己 2D，别人在井盖那里 3D）。
            if (!manhole.IsExit) ScurryClientRpc(manhole.transform.position);

            game.ServerTeleport(_role, manhole.TargetPosition, manhole.TargetYaw);
            Debug.Log("[SR] " + _role.RoleLabel + " 走 " + manhole.Label + " → " + manhole.TargetPosition);
        }

        [ClientRpc]
        private void ScurryClientRpc(Vector3 manholePosition)
        {
            SRAudio.PlayAt("RatScurry", manholePosition + Vector3.up * 0.1f, SRAudio.ScurryVolume, 16f, IsOwner);
        }

        // ── 储物窝：把嘴里的奶酪放下 ───────────────────────────────────
        [ServerRpc]
        private void RequestStoreServerRpc(ServerRpcParams rpcParams = default)
        {
            if (!IsServer) return;
            if (_role == null || !_role.IsRat || _role.Caught || !_role.Carrying) return;

            SRGame game = SRGame.Instance;
            if (game == null) return;

            game.ServerCheeseStored(_role);
        }

        private SRCheese FindNearestCheese(out float distance)
        {
            SRCheese best = null;
            distance = float.MaxValue;

            foreach (SRCheese cheese in FindObjectsOfType<SRCheese>())
            {
                if (cheese.Collected) continue;
                float d = Vector3.Distance(cheese.transform.position, transform.position);
                if (d >= distance) continue;
                distance = d;
                best = cheese;
            }

            return best;
        }

        [ServerRpc]
        private void RequestCheeseServerRpc(ulong cheeseObjectId, ServerRpcParams rpcParams = default)
        {
            if (!IsServer) return;
            if (!_role.IsRat || _role.Caught) return;

            if (!NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(cheeseObjectId, out var networkObject))
            {
                Debug.LogWarning("[SR] 收奶酪失败：找不到 objectId=" + cheeseObjectId);
                return;
            }

            SRCheese cheese = networkObject.GetComponent<SRCheese>();
            if (cheese == null || cheese.Collected) return;

            // 服务器用自己的坐标复算距离，客户端只是「提出申请」。
            float distance = Vector3.Distance(cheese.transform.position, transform.position);
            if (distance > pickupRange * 1.5f)
            {
                Debug.Log("[SR] 收奶酪被拒：距离 " + distance.ToString("F2") + "m 超出判定");
                return;
            }

            // 店里的奶酪（谜题终点）：隔着货架 / 箱子 / 台子边沿够不着，得真的走到跟前
            if (SRStore.Containing(cheese.transform.position) != null &&
                !SRStorePuzzle.ClearLine(transform.position + Vector3.up * 0.2f, cheese.transform.position + Vector3.up * 0.08f,
                                         transform, cheese.transform))
            {
                Debug.Log("[SR] 收奶酪被拒：中间有东西挡着");
                return;
            }

            SRGame game = SRGame.Instance;
            if (game == null) return;

            // 单人关卡：碰到就算收走（关卡流程只关心「还剩几块」）。
            // 联机：先叼起来，送到下水道的窝里才算 —— 中间那段路是可以被猫截住的。
            if (game.SinglePlayer) game.ServerCheeseCollected(cheese, rpcParams.Receive.SenderClientId);
            else game.ServerCheesePickedUp(cheese, rpcParams.Receive.SenderClientId);
        }

        // ── 脚步声：本机上报，服务器决定猫听不听得到 ────────────────────
        private void ReportFootsteps()
        {
            if (_role.Caught) return;

            // 下水道里没有「地板传声」：在管道里跑，地面上的猫听不见。
            // 这是「老鼠能躲进下水道」的另一半 —— 猫不但进不来，也听不到。
            if (transform.position.y < -1f) return;

            // 用「这一帧真的移动了多远」判速度，而不是 SRMover.CurrentSpeed ——
            // 后者是配置出来的基础移速（恒等于 4.2），拿它做判断会让站着不动也一直出声。
            float step = Vector3.Distance(transform.position, _lastFramePosition);
            _lastFramePosition = transform.position;

            if (step > 3f) return; // 被瞬移回出生点，不算脚步

            float actualSpeed = Time.deltaTime > 0.00001f ? step / Time.deltaTime : 0f;
            if (actualSpeed < 0.6f) return;

            _soundTimer += Time.deltaTime;
            if (_soundTimer < soundInterval) return;
            _soundTimer = 0f;

            // 冲刺时发出更响的一声：快，但把自己暴露得更明显。
            // 叼着奶酪也一样 —— 这就是「跑这一趟有风险」的代价。
            float loudness = _role.Sprinting || _role.Carrying ? 1f : 0.55f;
            ReportSoundServerRpc(loudness);
        }

        [ServerRpc]
        private void ReportSoundServerRpc(float loudness, ServerRpcParams rpcParams = default)
        {
            if (!IsServer) return;
            if (!_role.IsRat || _role.Caught) return;

            SRCat cat = SRCat.FindCat();
            if (cat == null) return;

            // 位置用服务器的副本，客户端传什么都没用。
            Vector3 position = transform.position;
            // 冲刺 / 叼着奶酪（loudness 1）整段范围都听得到；普通走路只有一半的距离 —— 慢慢走才是真的潜行。
            float range = loudness >= 0.99f ? soundHearRange : soundHearRange * walkHearFraction;
            if (Vector3.Distance(cat.transform.position, position) > range) return;

            cat.NotifySound(position, Mathf.Clamp01(loudness));
        }

        [ServerRpc]
        private void RequestPourSpillServerRpc()
        {
            SRSpill spill = SRSpill.Instance;
            if (spill != null) spill.ServerPour(_role);
        }

        // ── 左键：吱一声 = 雷达 ─────────────────────────────────────────
        // 吱声本身是一次 Event：本机申请 → 服务器校验冷却 → 广播给所有人（猫也听得到、也看得到地图）。
        // 所以它是一把双刃剑：队友知道你在哪，猫也知道。
        private void TrySqueak()
        {
            if (Time.time < _readyAtSqueak) return;

            SRHud hud = SRHud.Instance;
            if (hud != null && hud.BlocksGameInput) return;   // 打字 / 看说明页 / 等 READY 时点一下不算吱

            // 回合已经结束就不吱（结算面板上左键是 CONTINUE）。找不到 SRGame 也照样发，让服务器去判。
            SRGame game = SRGame.Instance;
            if (game != null && game.IsSpawned && game.Ended) return;
            if (!IsSpawned) return;

            _readyAtSqueak = Time.time + squeakCooldown;
            SRHud.MarkTaught(SRHud.TutSqueak);
            RequestSqueakServerRpc();
        }

        // 走自己（玩家对象）的 ServerRpc：主机上直接执行，客户端发给服务器。
        [ServerRpc]
        private void RequestSqueakServerRpc(ServerRpcParams rpcParams = default)
        {
            if (!IsServer || _role == null || !_role.IsRat) return;
            SRGame game = SRGame.Instance;
            if (game == null)
            {
                Debug.LogWarning("[SR] 吱声：服务器上找不到 SRGame");
                return;
            }
            game.ServerSqueak(OwnerClientId);
        }

        public float SqueakCooldownSeconds => squeakCooldown;

        // ── 鬼魂：聊天（T）和报点（Q） ───────────────────────────────────
        // 和吱声一样走自己（玩家对象）的 ServerRpc，不借 SRGame 场景对象：加入的客户端那边它没就绪时消息会丢。

        /// <summary>本机鬼魂发一句话（HUD 的输入框按 Enter 时调用）。</summary>
        public void SendGhostMessage(string text)
        {
            if (!IsOwner || !IsSpawned || string.IsNullOrEmpty(text)) return;
            text = text.Trim();
            if (text.Length == 0) return;
            if (text.Length > 90) text = text.Substring(0, 90);
            RequestGhostMessageServerRpc(text);
        }

        [ServerRpc]
        private void RequestGhostMessageServerRpc(string text, ServerRpcParams rpcParams = default)
        {
            SRGame game = SRGame.Instance;
            if (game == null) { Debug.LogWarning("[SR] 鬼魂聊天：服务器上找不到 SRGame"); return; }
            game.ServerGhostMessage(OwnerClientId, text);
        }

        [ServerRpc]
        private void RequestMarkServerRpc(ServerRpcParams rpcParams = default)
        {
            SRGame game = SRGame.Instance;
            if (game == null) { Debug.LogWarning("[SR] 鬼魂报点：服务器上找不到 SRGame"); return; }
            game.ServerMarkNearestCheese(OwnerClientId);
        }

        // ── R：气味线，只在自己屏幕上 ───────────────────────────────────
        // 叼着奶酪：黄色指向奶酪窝；没叼：指向最近一块能捡的奶酪。
        // 目标在另一层（地面上要去窝 / 下水道里要去奶酪）时，先引到路程最短的那个井盖 / 梯子，
        // 下去 / 上来之后再按 R，线就接着指向目标本身。
        private void TrySmell()
        {
            if (Time.time < _readyAtSmell) return;
            if (!ScentTarget(out _)) return;

            _readyAtSmell = Time.time + smellCooldown;
            _scentStart = Time.time;
            _scentEnd = Time.time + smellSeconds;

            if (_scent == null) _scent = MakeTrail("ScentTrail");
            _scent.gameObject.SetActive(true);
        }

        /// <summary>这一刻气味线该指向哪（见上面的规则）。</summary>
        private bool ScentTarget(out Vector3 target)
        {
            bool underground = SRSewerAtmosphere.LocalInside;
            Vector3 goal;
            bool goalUnderground;

            if (_role != null && _role.Carrying)
            {
                SRCheeseStash stash = SRCheeseStash.Active;
                if (stash == null) { target = Vector3.zero; return false; }
                goal = stash.transform.position;
                goalUnderground = true;
            }
            else
            {
                SRCheese cheese = FindNearestCheese(out _);
                if (cheese == null) { target = Vector3.zero; return false; }
                goal = cheese.transform.position;
                goalUnderground = goal.y < -1f;   // 被抓时掉在下水道里的奶酪
            }

            // 目标在另一层：先引到路程最短的井盖（地面上）/ 梯子（下水道里）。
            if (underground != goalUnderground)
            {
                SRManhole hole = SRManhole.BestRoute(transform.position, goal, isExit: underground);
                if (hole != null)
                {
                    target = hole.transform.position + Vector3.up * 0.08f;
                    return true;
                }
            }

            target = goal + Vector3.up * 0.12f;
            return true;
        }

        private static LineRenderer MakeTrail(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(null);
            var line = go.AddComponent<LineRenderer>();
            line.material = new Material(Shader.Find("Sprites/Default"));
            line.widthMultiplier = 0.10f;
            line.numCapVertices = 4;
            line.useWorldSpace = true;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.positionCount = 32;
            line.gameObject.SetActive(false);
            return line;
        }

        private void UpdateScent()
        {
            if (_scent == null || !_scent.gameObject.activeSelf) return;

            float life = Mathf.InverseLerp(_scentStart, _scentEnd, Time.time);
            if (life >= 1f)
            {
                _scent.gameObject.SetActive(false);
                return;
            }

            // 每帧重新找目标：刚钻进下水道 / 刚爬上来时，线跟着换到窝 / 奶酪。
            Vector3? to = ScentTarget(out Vector3 target) ? target : (Vector3?)null;
            DrawTrail(_scent, to, scentColor, life, 0f);
        }

        /// <summary>
        /// 气味线的起点：贴地、在自己脚前，并且落在屏幕下方约 20% 的位置。
        /// 做法是从相机穿过视口 (0.5, 0.2) 打一条射线，和脚底那一层水平面求交。
        /// 抬头看天时射线碰不到地面，就退回到脚前 0.4 米。
        /// </summary>
        private Vector3 TrailStart()
        {
            float groundY = transform.position.y + 0.02f;
            Vector3 flatForward = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            Vector3 fallback = transform.position + flatForward * 0.4f;
            fallback.y = groundY;

            if (_mover == null) _mover = GetComponent<SRMover>();
            Camera cam = _mover != null && _mover.PlayerCamera != null ? _mover.PlayerCamera : Camera.main;
            if (cam == null) return fallback;

            Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, trailScreenHeight, 0f));
            var ground = new Plane(Vector3.up, new Vector3(0f, groundY, 0f));
            if (!ground.Raycast(ray, out float enter)) return fallback;

            Vector3 hit = ray.GetPoint(enter);
            Vector3 offset = Vector3.ProjectOnPlane(hit - transform.position, Vector3.up);
            // 太近会钻进自己身体里，太远（几乎平视时）就不算「脚边」了。
            if (offset.magnitude < 0.15f || offset.magnitude > 2.5f) return fallback;

            return hit;
        }

        private readonly List<Vector3> _trailPts = new List<Vector3>(4);

        /// <summary>沿折线按长度取点（t = 0..1）。</summary>
        private static Vector3 AlongPolyline(List<Vector3> pts, float total, float t)
        {
            if (pts.Count == 1 || total < 1e-4f) return pts[0];
            float want = t * total;
            for (int i = 1; i < pts.Count; i++)
            {
                float seg = Vector3.Distance(pts[i - 1], pts[i]);
                if (want <= seg || i == pts.Count - 1)
                    return Vector3.Lerp(pts[i - 1], pts[i], seg < 1e-4f ? 1f : Mathf.Clamp01(want / seg));
                want -= seg;
            }
            return pts[pts.Count - 1];
        }

        /// <summary>画一条从鼻子前方飘向目标的气味线；phase 让两条线的摆动错开，不至于叠成一条。</summary>
        private void DrawTrail(LineRenderer line, Vector3? target, Color color, float life, float phase)
        {
            Vector3 from = TrailStart();
            Vector3 to = target ?? from + transform.forward * 3f;

            // 目标在某间店里、而老鼠还在店外：气味不穿墙，先飘到门外、穿过门洞，再进店找到奶酪。
            _trailPts.Clear();
            _trailPts.Add(from);
            SRStore store = target.HasValue ? SRStore.Containing(to) : null;
            if (store != null && !store.Contains(transform.position, 0.2f))
            {
                _trailPts.Add(store.DoorOutside);
                _trailPts.Add(store.DoorInside);
            }
            _trailPts.Add(to);

            float total = 0f;
            for (int i = 1; i < _trailPts.Count; i++) total += Vector3.Distance(_trailPts[i - 1], _trailPts[i]);
            bool routed = _trailPts.Count > 2;

            int count = line.positionCount;
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)(count - 1);
                Vector3 p = AlongPolyline(_trailPts, total, t);
                // 绕门走时拱得低一点：门洞只有两米多高，而且贴地才看得出是「从门缝飘出来的」
                p.y += Mathf.Sin(t * Mathf.PI) * (routed ? 0.12f : 0.25f);
                p.x += Mathf.Sin(t * 7f + Time.time * 3f + phase) * 0.06f;
                line.SetPosition(i, p);
            }

            float alpha = Mathf.Lerp(color.a, 0f, life);
            line.startColor = new Color(color.r, color.g, color.b, alpha);
            line.endColor = new Color(color.r, color.g, color.b, alpha * 0.15f);
            line.widthMultiplier = Mathf.Lerp(0.10f, 0.02f, life);
        }
    }
}
