// @role 拥有者本地的移动与视角：WASD 走、按住右键转视角、Shift 申请冲刺（服务器批不批看耐力）、重力。
// @calls SRRole SRCat SRRat SRHud
// @tune RatSpeed:float:2-8:老鼠移速（米/秒）
// @tune CatSpeed:float:2-9:猫移速（米/秒），略高于老鼠才有追逐压力
// @tune SprintMultiplier:float:1-2.5:冲刺倍率，乘在基础移速上
// @tune GhostSpeedMultiplier:float:0.5-2:被抓住后幽灵状态的移速倍率
// @tune LookSensitivity:float:0.5-6:按住右键时的转视角灵敏度（度/像素）
// @tune Gravity:float:-40--5:重力加速度（米/秒²）

using Unity.Netcode;
using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 玩家移动。只在拥有者机器上读输入、算位移，位置由 SyncedTransform（Owner 授权）
    /// 同步给其他人 —— 也就是作业表里「Move: No server check，只校验位置」的那一行。
    ///
    /// 冲刺是唯一的例外：客户端只能「申请」，速度提升来自服务器算出来的
    /// <see cref="SRRole.Sprinting"/>，所以按住 Shift 本身不会让任何人变快。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterController))]
    public sealed class SRMover : NetworkBehaviour
    {
        [Header("Stray Rat")]
        [Tooltip("老鼠基础移速（米/秒）。")]
        [SerializeField] private float ratSpeed = 2.6f;

        [Tooltip("猫基础移速（米/秒）。比老鼠快一点，但冲刺耐力相同。")]
        [SerializeField] private float catSpeed = 3.1f;

        [Tooltip("冲刺倍率。")]
        [SerializeField] private float sprintMultiplier = 1.5f;

        [Tooltip("幽灵状态移速倍率。")]
        [SerializeField] private float ghostSpeedMultiplier = 1.1f;

        [Tooltip("叼着奶酪时的移速倍率。比平时慢，猫才有机会在去下水道的路上截住这只老鼠。")]
        [SerializeField] private float carrySpeedMultiplier = 0.82f;

        [Tooltip("按住右键转视角的灵敏度（度/像素）。")]
        [SerializeField] private float lookSensitivity = 2.6f;

        [Tooltip("重力加速度。")]
        [SerializeField] private float gravity = -22f;

        [Tooltip("拥有者的相机。只在自己的机器上启用，其他人不会看到多个视角。")]
        [SerializeField] private Camera playerCamera;

        [Tooltip("拥有者的眼位（相机的父节点）。相机每帧被摆在平滑后的眼高上。")]
        [SerializeField] private Transform eye;

        [Tooltip("老鼠的眼高（米）。贴地 —— 路缘石都比它膝盖高。")]
        [SerializeField] private float ratEyeHeight = 0.24f;

        [Tooltip("猫的眼高（米）。只比老鼠高一点。")]
        [SerializeField] private float catEyeHeight = 0.31f;

        [Tooltip("上台阶时眼位的跟随速度。太小会像电梯，太大就等于没平滑。")]
        [SerializeField] private float eyeFollowSharpness = 16f;

        private CharacterController _controller;
        private SRRole _role;
        private float _yaw;
        private float _verticalSpeed;
        private bool _lastSprint;
        private float _eyeHeight;
        private float _eyeY;
        private bool _eyeReady;

        public float CurrentSpeed
        {
            get
            {
                float speed = _role != null && _role.IsCat ? catSpeed : ratSpeed;
                if (_role != null && _role.Sprinting) speed *= sprintMultiplier;
                if (_role != null && _role.Carrying) speed *= carrySpeedMultiplier;
                if (_role != null && _role.Caught) speed *= ghostSpeedMultiplier;

                // 偷吃的那一秒多站住不动：食物给的是耐力，代价是这一秒的机动性。
                if (_role != null && _role.Eating) speed = 0f;
                return speed;
            }
        }

        public Camera PlayerCamera => playerCamera;

        private void Awake()
        {
            _controller = GetComponent<CharacterController>();
            _role = GetComponent<SRRole>();
            _eyeHeight = ratEyeHeight;
        }

        /// <summary>
        /// 分角色之后改眼高：猫比老鼠略高，但两个都在膝盖以下。
        /// 由 SRRole 调用（它才知道自己现在是猫还是老鼠）。
        /// </summary>
        public void SetRoleEyeHeight(bool isCat)
        {
            _eyeHeight = isCat ? catEyeHeight : ratEyeHeight;
        }

        public override void OnNetworkSpawn()
        {
            if (playerCamera != null) playerCamera.enabled = IsOwner;

            // 三个玩家各带一个 AudioListener 时 Unity 只会用其中一个，非拥有者一律关掉。
            foreach (AudioListener listener in GetComponentsInChildren<AudioListener>(true))
            {
                if (listener != null) listener.enabled = IsOwner;
            }

            // 远端副本不需要 CharacterController 参与物理，关掉免得和位置同步打架。
            if (_controller != null) _controller.enabled = IsOwner;

            if (IsOwner)
            {
                _yaw = transform.eulerAngles.y;
                _verticalSpeed = 0f;
            }
        }

        private void Update()
        {
            if (!IsOwner) return;

            float h = Input.GetAxisRaw("Horizontal");
            float v = Input.GetAxisRaw("Vertical");

            Vector3 move = transform.right * h + transform.forward * v;
            if (move.sqrMagnitude > 1f) move.Normalize();

            float speed = CurrentSpeed;
            if (_controller != null && _controller.enabled)
            {
                _verticalSpeed += gravity * Time.deltaTime;
                if (_controller.isGrounded && _verticalSpeed < 0f) _verticalSpeed = -2f;

                Vector3 velocity = move * speed + Vector3.up * _verticalSpeed;
                _controller.Move(velocity * Time.deltaTime);
            }
            else
            {
                transform.position += move * (speed * Time.deltaTime);
            }

            if (Input.GetMouseButton(1))
            {
                _yaw += Input.GetAxis("Mouse X") * lookSensitivity;
                transform.rotation = Quaternion.Euler(0f, _yaw, 0f);
            }

            // 冲刺：只上报「想不想」，真正的判定在 SRRole 的服务器分支里。
            bool wantSprint = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (wantSprint != _lastSprint)
            {
                _lastSprint = wantSprint;
                if (_role != null) _role.SetSprintWanted(wantSprint);
            }
        }

        /// <summary>
        /// 眼位跟随时的高度平滑。
        ///
        /// 为什么要它：角色只有 34 公分高，而人行道比马路高 16 公分 —— 一步迈上路缘，
        /// 相机在一帧里原地拔高 2/3 个身高。不插值的话每上一个路缘都像被人扇了一下。
        /// 只平滑 Y：XZ 必须跟死的，否则转头时视点会飘。
        /// </summary>
        private void LateUpdate()
        {
            if (!IsOwner || eye == null) return;

            float targetY = transform.position.y + _eyeHeight;
            if (!_eyeReady)
            {
                _eyeY = targetY;
                _eyeReady = true;
            }
            else
            {
                // 指数收敛，和帧率无关：sharpness=16 时大约 60ms 走完 62% 的落差。
                float k = 1f - Mathf.Exp(-eyeFollowSharpness * Time.deltaTime);
                _eyeY = Mathf.Lerp(_eyeY, targetY, k);
            }

            eye.localPosition = new Vector3(0f, _eyeY - transform.position.y, 0f);
        }

        /// <summary>服务器用：把某个玩家瞬移回出生点。由 SRGame 通过 ClientRpc 调到拥有者机器上。</summary>
        public void TeleportLocal(Vector3 position, Quaternion rotation)
        {
            if (_controller != null && _controller.enabled) _controller.enabled = false;
            transform.position = position;
            transform.rotation = rotation;
            _yaw = rotation.eulerAngles.y;
            _verticalSpeed = 0f;
            // 瞬移后眼位要跟着「落地」而不是从旧位置缓缓飘过来。
            _eyeReady = false;
            if (_controller != null && IsOwner) _controller.enabled = true;
        }
    }
}
