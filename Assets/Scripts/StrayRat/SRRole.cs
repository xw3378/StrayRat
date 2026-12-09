// @role 玩家角色状态：谁是猫、谁是鼠、有没有被抓、是否正在冲刺、还剩多少耐力。全部由服务器写、所有人读。
//       鬼魂老鼠在别人屏幕上：半透明白身体 + 脚下一圈往上飘的淡蓝白光点。联机开局前的 READY 也从这里发给服务器。
// @calls SRMover SRRat SRCat SRGame SRHud SRMoveAudio SRCatSense
// @tune SprintMaxSeconds:float:1-10:猫一次冲刺最长持续时间（秒）
// @tune RatStaminaMultiplier:float:0.3-1.5:老鼠耐力上限 = 猫的 × 这个值（0.7 = 少 30%）
// @tune StaminaPerSnack:int:0-100:每吃一份补耐力的食物，耐力上限多加几点（界面上满格是 100 点），每回合清零
// @tune GhostAlpha:float:0.05-0.8:别人看到的鬼魂老鼠有多不透明（越小越透明）
// @tune SprintRegenPerSecond:float:0.1-5:耐力每秒恢复量（秒/秒），越小越难连续冲刺

using Unity.Netcode;
using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 一个玩家身上的「身份 + 状态」区块。
    ///
    /// 这张表对应作业里的 States：role / isCaught / sprinting / stamina 都是
    /// 「服务器写、所有人读」的持久状态，所以后加入的玩家一落地就能看到谁是被抓的老鼠，
    /// 而不需要重放任何事件。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SRRole : NetworkBehaviour
    {
        public const int RoleNone = 0;
        public const int RoleRatA = 1;
        public const int RoleRatB = 2;
        public const int RoleCat = 3;

        [Header("Stray Rat")]
        [Tooltip("老鼠的身体（胶囊）。未指定时不显示。")]
        [SerializeField] private GameObject ratBody;

        [Tooltip("猫的身体（Cat.obj 的实例）。未指定时不显示。")]
        [SerializeField] private GameObject catBody;

        [Tooltip("叼在嘴边的奶酪。只显示在别人的屏幕上 —— 自己第一人称看不到自己，改由 HUD 提示。")]
        [SerializeField] private GameObject carryVisual;

        [Tooltip("猫冲刺最长持续时间（秒）。设为 0 等于关闭冲刺。")]
        [SerializeField] private float sprintMaxSeconds = 3.5f;

        [Tooltip("老鼠耐力上限 = 猫的 × 这个值。0.7 = 比猫少 30%：老鼠冲得快，但冲不久。")]
        [SerializeField] private float ratStaminaMultiplier = 0.7f;

        [Tooltip("每吃一份食物，耐力上限多加几点（界面满格 100 点）。不封顶，新回合清零。")]
        [SerializeField] private int staminaPerSnack = 20;

        [Tooltip("耐力每秒恢复量（秒/秒）。低于 1 时猫鼠都需要等一会儿才能再冲刺。")]
        [SerializeField] private float sprintRegenPerSecond = 0.7f;

        [Tooltip("被抓住（幽灵）时身体的颜色。透明度由 ghostAlpha 控制。")]
        [SerializeField] private Color ghostColor = new Color(0.92f, 0.96f, 1f, 1f);

        [Tooltip("鬼魂老鼠的不透明度：越小越透明。")]
        [SerializeField] private float ghostAlpha = 0.22f;

        private readonly NetworkVariable<int> _role = new NetworkVariable<int>(
            RoleNone, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<bool> _caught = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<bool> _sprinting = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<float> _stamina = new NetworkVariable<float>(
            0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        // 吃东西攒下的耐力上限加成（点数，100 点 = 原来的满格）。服务器写；HUD 读它显示 "87/120"。
        private readonly NetworkVariable<int> _staminaBonus = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        // 手上有没有奶酪。数量最多一块，所以是 bool 而不是 id：
        // 别人只需要「他叼着东西」这个事实，具体是哪一块只有服务器关心。
        private readonly NetworkVariable<bool> _carrying = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        // 正在偷吃：嚼的这一秒多站住不动。猫在这时扑过来是最划算的。
        private readonly NetworkVariable<bool> _eating = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        // 绿黏液：这只老鼠手里有没有一瓶（被抓了也留着，鬼魂照样能倒）。
        private readonly NetworkVariable<bool> _hasSpill = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        // 猫踩进了绿黏液：这几秒走不了、抓不了。服务器写，猫的拥有者据此把移速压成 0。
        private readonly NetworkVariable<bool> _stuck = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private float _stuckUntilServer;

        // 服务器专用：手里到底拿着哪一块。客户端读了也没用。
        private SRCheese _serverCarried;

        private float _staminaServer;
        private float _pushTimer;
        private bool _sprintWanted;
        private Renderer _bodyRenderer;
        private Renderer[] _bodyRenderers;
        private Material[][] _normalMaterials;
        private Material[][] _ghostMaterials;
        private UnityEngine.Rendering.ShadowCastingMode[] _normalShadows;
        private SRMover _mover;
        private Color _baseColor = Color.white;

        public int Role => _role.Value;
        public bool IsCat => _role.Value == RoleCat;
        public bool IsRat => _role.Value == RoleRatA || _role.Value == RoleRatB;
        public bool HasRole => _role.Value != RoleNone;
        /// <summary>被抓（= 正在当鬼魂）。鬼魂收不了奶酪，但猫也抓不到它。</summary>
        public bool Caught => _caught.Value;

        /// <summary>「死掉的老鼠」。只有它能开聊天框、只有它能在阵亡期间报点。</summary>
        public bool IsGhost => IsRat && _caught.Value;
        public bool Sprinting => _sprinting.Value;
        public float Stamina => _stamina.Value;

        /// <summary>手上是否叼着一块奶酪（要送去下水道）。</summary>
        public bool Carrying => _carrying.Value;

        /// <summary>正在偷吃：此时不能移动，HUD 会显示进度提示。</summary>
        public bool Eating => _eating.Value;

        /// <summary>手里有一瓶绿黏液（按 F 倒）。</summary>
        public bool HasSpill => _hasSpill.Value;

        /// <summary>猫被绿黏液黏住：不能走、不能抓。</summary>
        public bool Stuck => _stuck.Value;

        /// <summary>服务器专用：手上那块奶酪。客户端拿到的是 null。</summary>
        public SRCheese ServerCarried => _serverCarried;
        /// <summary>这个角色的耐力上限（秒）。老鼠 = 猫 × ratStaminaMultiplier。</summary>
        public float SprintMaxSeconds => BaseSprintMaxSeconds * (1f + _staminaBonus.Value / 100f);

        /// <summary>没吃任何东西时的耐力上限（秒）= 界面上的 100 点。</summary>
        public float BaseSprintMaxSeconds => IsRat ? sprintMaxSeconds * ratStaminaMultiplier : sprintMaxSeconds;

        /// <summary>耐力上限（点）：100 + 吃东西攒的加成。</summary>
        public int StaminaMaxPoints => 100 + _staminaBonus.Value;

        /// <summary>当前耐力（点），和 StaminaMaxPoints 同一个刻度。</summary>
        public int StaminaPoints => BaseSprintMaxSeconds <= 0f ? 0 : Mathf.RoundToInt(_stamina.Value / BaseSprintMaxSeconds * 100f);

        /// <summary>耐力百分比 0…1，HUD 用。</summary>
        public float Stamina01 => SprintMaxSeconds <= 0f ? 0f : Mathf.Clamp01(_stamina.Value / SprintMaxSeconds);

        /// <summary>给 HUD / 播报用的角色名。</summary>
        public string RoleLabel
        {
            get
            {
                switch (_role.Value)
                {
                    case RoleRatA: return "Rat A";
                    case RoleRatB: return "Rat B";
                    case RoleCat: return "Cat";
                    default: return "—";
                }
            }
        }

        public override void OnNetworkSpawn()
        {
            // 脚步 / 跑步 / 趟水声（每台机器各自放，按这个角色的网络状态和位置判断）。
            if (GetComponent<SRMoveAudio>() == null) gameObject.AddComponent<SRMoveAudio>();
            // 老鼠的「蜘蛛感应」：猫进 10 米内屏幕闪一下 + 四周光晕（只在本机活着的老鼠屏幕上画）。
            if (GetComponent<SRCatSense>() == null) gameObject.AddComponent<SRCatSense>();

            _role.OnValueChanged += HandleRoleChanged;
            _caught.OnValueChanged += HandleCaughtChanged;
            _carrying.OnValueChanged += HandleCarryingChanged;

            _staminaServer = SprintMaxSeconds;
            if (IsServer) _stamina.Value = _staminaServer;

            ApplyRole();
            ApplyCaught();
            ApplyCarry();
        }

        public override void OnNetworkDespawn()
        {
            _role.OnValueChanged -= HandleRoleChanged;
            _caught.OnValueChanged -= HandleCaughtChanged;
            _carrying.OnValueChanged -= HandleCarryingChanged;

            // 人掉线了，嘴里的奶酪不能跟着一起消失 —— 掉在他最后站的地方，别人还能去捡。
            if (IsServer && _serverCarried != null)
            {
                SRCheese dropped = _serverCarried;
                _serverCarried = null;
                // 奶酪根节点就是它的底面：抬 1 公分就够了，抬多了会悬在半空。
                dropped.SetServerDropped(transform.position + Vector3.up * 0.01f);
            }
        }

        /// <summary>服务器：把一块奶酪塞进他嘴里（传 null = 放下）。</summary>
        public void ServerSetCarried(SRCheese cheese)
        {
            if (!IsServer) return;

            _serverCarried = cheese;
            bool carrying = cheese != null;
            if (_carrying.Value != carrying) _carrying.Value = carrying;

            ApplyCarry();
        }

        /// <summary>服务器：分配角色。0 表示还没分配。</summary>
        public void SetServerRole(int role)
        {
            if (!IsServer) return;
            _role.Value = role;
            ApplyRole();
        }

        /// <summary>服务器：把这只老鼠标记为被抓（true）或已重生（false）。</summary>
        public void SetServerCaught(bool caught)
        {
            if (!IsServer) return;
            if (_caught.Value == caught) return;
            _caught.Value = caught;
            if (caught)
            {
                _sprintWanted = false;
                _sprinting.Value = false;
            }

            ApplyCaught();
        }

        /// <summary>
        /// 客户端：把「我按着 Shift」告诉服务器。真正的判定在服务器 Update 里。
        ///
        /// 这里必须是 RPC。远端客户端身上这份 _sprintWanted 只有它自己读得到，
        /// 而读它的 Update 只在服务器跑 —— 不转发的话，除了房主谁按 Shift 都无效。
        /// </summary>
        public void SetSprintWanted(bool wanted)
        {
            if (IsServer)
            {
                _sprintWanted = wanted;
                return;
            }

            if (!IsOwner || !IsSpawned) return;
            RequestSprintServerRpc(wanted);
        }

        [ServerRpc]
        private void RequestSprintServerRpc(bool wanted) => _sprintWanted = wanted;

        // ── 开局前的 READY（猫和老鼠都用，所以放在 SRRole 而不是 SRRat） ──
        /// <summary>本机玩家在操作说明页上点了 READY / 取消。</summary>
        public void SetReady(bool ready)
        {
            if (!IsOwner || !IsSpawned) return;
            SetReadyServerRpc(ready);
        }

        [ServerRpc]
        private void SetReadyServerRpc(bool ready)
        {
            SRGame game = SRGame.Instance;
            if (game != null) game.ServerSetReady(this, ready);
        }

        // ── 开局前自己挑角色 ──────────────────────────────────────────
        // 以前是「谁先进来谁当老鼠 A、第二个当老鼠 B、第三个当猫」，想当猫的人没得选。
        // 现在加进来先挑，服务器只在回合开始前接受，而且目标角色空着才给。
        // _pickedRole 是本地回显（按钮高亮用），真正的分配在 SRGame.ServerPickRole。
        private int _pickedRole = RoleNone;

        /// <summary>本机玩家点过的角色（0 = 还没表态）。</summary>
        public int PickedRole => _pickedRole;

        /// <summary>
        /// 客户端：申请担任某个角色（老鼠 A / 老鼠 B / 猫）。
        /// 服务器在回合开始前接受；目标角色被别人占了就不给。
        /// </summary>
        public void RequestRole(int role)
        {
            if (!IsOwner || !IsSpawned) return;
            if (role != RoleRatA && role != RoleRatB && role != RoleCat) return;

            _pickedRole = role;
            RequestRoleServerRpc(role);
        }

        [ServerRpc]
        private void RequestRoleServerRpc(int role)
        {
            SRGame game = SRGame.Instance;
            if (game != null) game.ServerPickRole(this, role);
        }

        /// <summary>服务器：开始 / 结束偷吃。</summary>
        public void ServerSetEating(bool eating)
        {
            if (!IsServer) return;
            if (_eating.Value == eating) return;

            _eating.Value = eating;
            if (eating) _sprinting.Value = false;
        }

        /// <summary>服务器：回一段耐力（吃东西）。fraction 是冲刺条上限的比例。</summary>
        public void ServerRefillStamina(float fraction)
        {
            if (!IsServer) return;

            // 每吃一份：上限先长 staminaPerSnack 点（不封顶），再照原来的比例回一段。
            _staminaBonus.Value += Mathf.Max(0, staminaPerSnack);

            float max = SprintMaxSeconds;
            _staminaServer = Mathf.Clamp(
                _staminaServer + max * Mathf.Clamp01(fraction), 0f, max);
            _stamina.Value = _staminaServer;
        }

        /// <summary>服务器：给 / 收走这只老鼠手里的绿黏液。</summary>
        public void ServerSetHasSpill(bool has)
        {
            if (!IsServer) return;
            _hasSpill.Value = has;
        }

        /// <summary>服务器：黏住这只猫若干秒。</summary>
        public void ServerStick(float seconds)
        {
            if (!IsServer) return;
            _stuckUntilServer = Time.time + Mathf.Max(0f, seconds);
            _stuck.Value = true;
            _sprinting.Value = false;
        }

        public void ServerUnstick()
        {
            if (!IsServer) return;
            _stuck.Value = false;
        }

        /// <summary>服务器：新回合 / 新关卡 / 新角色 —— 吃东西攒的上限加成清零。</summary>
        public void ServerClearStaminaBonus()
        {
            if (!IsServer) return;
            _staminaBonus.Value = 0;
            _staminaServer = Mathf.Min(_staminaServer, SprintMaxSeconds);
            _stamina.Value = _staminaServer;
        }

        /// <summary>服务器：回合开始时把耐力回满。</summary>
        public void ServerResetStamina()
        {
            if (!IsServer) return;
            _staminaServer = SprintMaxSeconds;
            _stamina.Value = _staminaServer;
            _sprinting.Value = false;
        }

        private void Update()
        {
            if (!IsServer) return;

            if (_stuck.Value && Time.time >= _stuckUntilServer) _stuck.Value = false;

            // 冲刺是「申请 → 服务器算耐力 → 客户端读结果」，
            // 所以客户端即使按住 Shift 也没有权力自己变快。
            bool canSprint = _sprintWanted
                             && !_caught.Value
                             && !_carrying.Value      // 叼着奶酪冲刺不了（SRMover 里还要再慢 25%）
                             && !_eating.Value
                             && !_stuck.Value
                             && HasRole
                             && SprintMaxSeconds > 0f
                             && _staminaServer > 0.02f;

            float dt = Time.deltaTime;
            float maxStamina = SprintMaxSeconds;
            if (canSprint) _staminaServer = Mathf.Max(0f, _staminaServer - dt);
            else _staminaServer = Mathf.Min(maxStamina, _staminaServer + sprintRegenPerSecond * dt);

            _sprinting.Value = canSprint;

            // 耐力按 6.6 Hz 推送，不必每帧占一条网络变量。
            _pushTimer += dt;
            if (_pushTimer < 0.15f) return;
            _pushTimer = 0f;
            _stamina.Value = _staminaServer;
        }

        private void HandleRoleChanged(int previous, int current)
        {
            // 角色定了以后就别再让选角色的按钮说自己选的是另一个了。
            _pickedRole = current;

            // 换了角色，耐力上限也跟着变（老鼠比猫少）：服务器直接回满到新上限。
            if (IsServer)
            {
                _staminaServer = SprintMaxSeconds;
                _stamina.Value = _staminaServer;
            }

            ApplyRole();
        }
        private void HandleCaughtChanged(bool previous, bool current) => ApplyCaught();
        private void HandleCarryingChanged(bool previous, bool current) => ApplyCarry();

        private Vector3 _ratBaseScale = Vector3.zero;
        private Vector3 _catBaseScale = Vector3.zero;

        private static void ScaleBody(GameObject body, ref Vector3 baseScale, float k)
        {
            if (body == null) return;
            if (baseScale == Vector3.zero) baseScale = body.transform.localScale;
            body.transform.localScale = baseScale * k;
        }

        private void ApplyRole()
        {
            bool isCat = IsCat;
            bool isRat = IsRat;

            // 眼高先跟上：猫比老鼠略高，但两个都在膝盖以下。
            // 放在 IsOwner 分支之前 —— 拥有者会提前 return，而相机只属于拥有者。
            if (_mover == null) _mover = GetComponent<SRMover>();
            if (_mover != null) _mover.SetRoleEyeHeight(isCat);

            if (ratBody != null) ratBody.SetActive(isRat);
            if (catBody != null) catBody.SetActive(isCat);

            // 外观跟着碰撞体：老鼠小一号（0.9），猫大一号（1.12）
            ScaleBody(ratBody, ref _ratBaseScale, 0.9f);
            ScaleBody(catBody, ref _catBaseScale, 1.12f);

            // 第一人称：自己的身体只能在别人的屏幕上出现，否则相机会卡在模型里。
            if (IsOwner)
            {
                if (ratBody != null) ratBody.SetActive(false);
                if (catBody != null) catBody.SetActive(false);
                ApplyCarry();
                return;
            }

            GameObject body = isCat ? catBody : ratBody;
            RestoreNormalMaterials();
            _bodyRenderer = body != null ? body.GetComponentInChildren<Renderer>() : null;
            if (_bodyRenderer != null)
            {
                bool textured = _bodyRenderer.sharedMaterial != null && _bodyRenderer.sharedMaterial.mainTexture != null;
                if (isCat)
                    // 带贴图的猫（cat-walking）本身就是深灰猫配琥珀色眼睛：不再乘一层近黑色，
                    // 否则在黄昏的街上几乎看不见（反馈：猫太不显眼）。没贴图时仍是深色。
                    _baseColor = textured ? Color.white : new Color(0.16f, 0.14f, 0.13f, 1f);
                else if (textured)
                    // 带贴图的老鼠模型：颜色是乘在贴图上的，只轻轻区分 A / B，别把毛色压黑。
                    _baseColor = Role == RoleRatA ? new Color(1.00f, 0.92f, 0.82f, 1f) : new Color(0.82f, 0.85f, 0.95f, 1f);
                else
                    _baseColor = Role == RoleRatA ? new Color(0.55f, 0.42f, 0.30f, 1f) : new Color(0.62f, 0.62f, 0.66f, 1f);
                _bodyRenderer.material.color = _baseColor;
            }

            // 在上过 A/B 底色之后再记「正常材质」，鬼魂结束时才能恢复成带底色的样子。
            CacheBodyRenderers(body);
            ApplyCaught();
        }

        private void ApplyCaught()
        {
            // 幽灵：整只变成半透明的白色，让「我现在碰不到奶酪、猫也抓不到我」在屏幕上一眼看得出。
            // 自己（第一人称）看不到自己的身体，所以自己这一侧由 HUD 盖一层白雾。
            // 只换材质、不动位置，避免破坏预制体里身体的高度。
            // 脚下的光点只给别人看：自己是第一人称，HUD 有白色暗角。
            SetGhostFx(!IsOwner && IsGhost);
            if (_bodyRenderer == null || IsOwner) return;

            if (_caught.Value)
            {
                ApplyGhostMaterials();
            }
            else
            {
                RestoreNormalMaterials();
                _bodyRenderer.material.color = _baseColor;
            }
        }

        // ── 鬼魂脚下的光点 ───────────────────────────────────────────────
        private ParticleSystem _ghostFx;
        private static Material _ghostFxMat;

        private void SetGhostFx(bool on)
        {
            if (on && _ghostFx == null) _ghostFx = CreateGhostFx();
            if (_ghostFx == null) return;

            if (on)
            {
                if (!_ghostFx.isPlaying) _ghostFx.Play(true);
            }
            else if (_ghostFx.isPlaying)
            {
                _ghostFx.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }
        }

        /// <summary>
        /// 一圈贴地的淡蓝白光点，慢慢往上飘、变小、淡掉。世界坐标模拟：鬼魂走动时身后会留下一小串。
        /// 材质用 Sprites/Default（不受光、带透明，打包时一定在）+ 运行时画的一张圆形柔边贴图。
        /// </summary>
        private ParticleSystem CreateGhostFx()
        {
            var go = new GameObject("GhostFeetFx");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 0.02f, 0f);
            go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);   // 锥形默认朝 +Z，转成朝上

            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.7f, 1.3f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.04f, 0.14f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.06f);
            main.startColor = new Color(0.86f, 0.94f, 1f, 0.9f);
            main.gravityModifier = -0.03f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 80;

            var emission = ps.emission;
            emission.rateOverTime = 24f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 12f;
            shape.radius = 0.15f;

            var fade = ps.colorOverLifetime;
            fade.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.75f, 0.88f, 1f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.9f, 0.15f), new GradientAlphaKey(0f, 1f) });
            fade.color = new ParticleSystem.MinMaxGradient(g);

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.35f));

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sharedMaterial = GhostFxMaterial();
            return ps;
        }

        private static Material GhostFxMaterial()
        {
            if (_ghostFxMat != null) return _ghostFxMat;
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null) return null;

            const int n = 32;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "GhostDot" };
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
            }
            tex.Apply();

            _ghostFxMat = new Material(shader) { name = "GhostFeetFx", mainTexture = tex, renderQueue = 3110 };
            return _ghostFxMat;
        }

        private void CacheBodyRenderers(GameObject body)
        {
            _bodyRenderers = body != null ? body.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
            _normalMaterials = new Material[_bodyRenderers.Length][];
            _normalShadows = new UnityEngine.Rendering.ShadowCastingMode[_bodyRenderers.Length];
            _ghostMaterials = null;
            for (int i = 0; i < _bodyRenderers.Length; i++)
            {
                _normalMaterials[i] = _bodyRenderers[i].sharedMaterials;
                _normalShadows[i] = _bodyRenderers[i].shadowCastingMode;
            }
        }

        /// <summary>
        /// 鬼魂材质：Sprites/Default 是不受光、带透明度的着色器（气味线也用它），
        /// 沿用原来的贴图让轮廓和毛色细节隐约还在，再整体压成很淡的白色。
        /// </summary>
        private void ApplyGhostMaterials()
        {
            if (_bodyRenderers == null) return;

            if (_ghostMaterials == null)
            {
                Shader shader = Shader.Find("Sprites/Default");
                if (shader == null) return;

                var tint = new Color(ghostColor.r, ghostColor.g, ghostColor.b, Mathf.Clamp01(ghostAlpha));
                _ghostMaterials = new Material[_bodyRenderers.Length][];
                for (int i = 0; i < _bodyRenderers.Length; i++)
                {
                    Material[] source = _normalMaterials[i];
                    var ghosts = new Material[source.Length];
                    for (int j = 0; j < source.Length; j++)
                    {
                        var m = new Material(shader) { name = "Ghost" };
                        if (source[j] != null && source[j].mainTexture != null) m.mainTexture = source[j].mainTexture;
                        m.color = tint;
                        m.renderQueue = 3100;
                        ghosts[j] = m;
                    }
                    _ghostMaterials[i] = ghosts;
                }
            }

            for (int i = 0; i < _bodyRenderers.Length; i++)
            {
                if (_bodyRenderers[i] == null) continue;
                _bodyRenderers[i].sharedMaterials = _ghostMaterials[i];
                _bodyRenderers[i].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        private void RestoreNormalMaterials()
        {
            if (_bodyRenderers == null || _normalMaterials == null) return;

            for (int i = 0; i < _bodyRenderers.Length; i++)
            {
                if (_bodyRenderers[i] == null) continue;
                _bodyRenderers[i].sharedMaterials = _normalMaterials[i];
                _bodyRenderers[i].shadowCastingMode = _normalShadows[i];
            }
        }

        private void ApplyCarry()
        {
            if (carryVisual == null) return;

            // 只给「别人」看：自己的第一人称看不到自己的身体，奶酪也没必要挂在镜头前挡视线。
            carryVisual.SetActive(_carrying.Value && !IsOwner);
        }
    }
}
