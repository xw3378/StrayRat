// @role 玩家角色状态：谁是猫、谁是鼠、有没有被抓、是否正在冲刺、还剩多少耐力。全部由服务器写、所有人读。
// @calls SRMover SRRat SRCat SRGame SRHud
// @tune SprintMaxSeconds:float:1-10:一次冲刺最长持续时间（秒）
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

        [Tooltip("冲刺最长持续时间（秒）。设为 0 等于关闭冲刺。")]
        [SerializeField] private float sprintMaxSeconds = 3.5f;

        [Tooltip("耐力每秒恢复量（秒/秒）。低于 1 时猫鼠都需要等一会儿才能再冲刺。")]
        [SerializeField] private float sprintRegenPerSecond = 0.7f;

        [Tooltip("被抓住（幽灵）时身体的颜色。")]
        [SerializeField] private Color ghostColor = new Color(0.75f, 0.85f, 1f, 1f);

        private readonly NetworkVariable<int> _role = new NetworkVariable<int>(
            RoleNone, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<bool> _caught = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<bool> _sprinting = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<float> _stamina = new NetworkVariable<float>(
            0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private float _staminaServer;
        private float _pushTimer;
        private bool _sprintWanted;
        private Renderer _bodyRenderer;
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
        public float SprintMaxSeconds => sprintMaxSeconds;

        /// <summary>耐力百分比 0…1，HUD 用。</summary>
        public float Stamina01 => sprintMaxSeconds <= 0f ? 0f : Mathf.Clamp01(_stamina.Value / sprintMaxSeconds);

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
            _role.OnValueChanged += HandleRoleChanged;
            _caught.OnValueChanged += HandleCaughtChanged;

            _staminaServer = sprintMaxSeconds;
            if (IsServer) _stamina.Value = _staminaServer;

            ApplyRole();
            ApplyCaught();
        }

        public override void OnNetworkDespawn()
        {
            _role.OnValueChanged -= HandleRoleChanged;
            _caught.OnValueChanged -= HandleCaughtChanged;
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

        /// <summary>服务器：回合开始时把耐力回满。</summary>
        public void ServerResetStamina()
        {
            if (!IsServer) return;
            _staminaServer = sprintMaxSeconds;
            _stamina.Value = _staminaServer;
            _sprinting.Value = false;
        }

        private void Update()
        {
            if (!IsServer) return;

            // 冲刺是「申请 → 服务器算耐力 → 客户端读结果」，
            // 所以客户端即使按住 Shift 也没有权力自己变快。
            bool canSprint = _sprintWanted
                             && !_caught.Value
                             && HasRole
                             && sprintMaxSeconds > 0f
                             && _staminaServer > 0.02f;

            float dt = Time.deltaTime;
            if (canSprint) _staminaServer = Mathf.Max(0f, _staminaServer - dt);
            else _staminaServer = Mathf.Min(sprintMaxSeconds, _staminaServer + sprintRegenPerSecond * dt);

            _sprinting.Value = canSprint;

            // 耐力按 6.6 Hz 推送，不必每帧占一条网络变量。
            _pushTimer += dt;
            if (_pushTimer < 0.15f) return;
            _pushTimer = 0f;
            _stamina.Value = _staminaServer;
        }

        private void HandleRoleChanged(int previous, int current) => ApplyRole();
        private void HandleCaughtChanged(bool previous, bool current) => ApplyCaught();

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

            // 第一人称：自己的身体只能在别人的屏幕上出现，否则相机会卡在模型里。
            if (IsOwner)
            {
                if (ratBody != null) ratBody.SetActive(false);
                if (catBody != null) catBody.SetActive(false);
                return;
            }

            GameObject body = isCat ? catBody : ratBody;
            _bodyRenderer = body != null ? body.GetComponentInChildren<Renderer>() : null;
            if (_bodyRenderer != null)
            {
                bool textured = _bodyRenderer.sharedMaterial != null && _bodyRenderer.sharedMaterial.mainTexture != null;
                if (isCat)
                    _baseColor = new Color(0.16f, 0.14f, 0.13f, 1f);
                else if (textured)
                    // 带贴图的老鼠模型：颜色是乘在贴图上的，只轻轻区分 A / B，别把毛色压黑。
                    _baseColor = Role == RoleRatA ? new Color(1.00f, 0.92f, 0.82f, 1f) : new Color(0.82f, 0.85f, 0.95f, 1f);
                else
                    _baseColor = Role == RoleRatA ? new Color(0.55f, 0.42f, 0.30f, 1f) : new Color(0.62f, 0.62f, 0.66f, 1f);
                _bodyRenderer.material.color = _baseColor;
            }

            ApplyCaught();
        }

        private void ApplyCaught()
        {
            // 幽灵：整只变白，让「我现在碰不到奶酪、猫也抓不到我」在屏幕上看得见。
            // 只改颜色、不动位置，避免破坏预制体里身体的高度。
            if (_bodyRenderer == null || IsOwner) return;
            _bodyRenderer.material.color = _caught.Value ? ghostColor : _baseColor;
        }
    }
}
