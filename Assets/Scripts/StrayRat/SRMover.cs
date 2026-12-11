// @role 拥有者本地的移动与视角：WASD 走、按住右键转视角、Shift 申请冲刺（服务器批不批看耐力）、重力。
//       鬼魂：不能冲刺，平时就是老鼠冲刺的速度；会飞（Space 上 / Shift 下）、穿墙，但穿不过地面、飞不出地图（街上最高 20 米，下水道里只在管廊里）。
// @calls SRRole SRCat SRRat SRHud
// @tune RatSpeed:float:2-8:老鼠移速（米/秒）
// @tune CatSpeed:float:2-9:猫移速（米/秒），略高于老鼠才有追逐压力
// @tune SprintMultiplier:float:1-2.5:猫的冲刺倍率，乘在猫的基础移速上
// @tune RatSprintVsCat:float:0.8-2:老鼠冲刺速度 = 猫冲刺速度 × 这个倍数（1.3 = 快 30%）
// @tune RatAcceleration:float:4-60:老鼠加速度（米/秒²），越大起步、急停、急转越利落
// @tune CatAcceleration:float:4-60:猫加速度（米/秒²），比老鼠小，急转时会被甩开
// @tune CatTurnMultiplier:float:0.3-1:猫转视角的速度倍率（老鼠为 1），越小猫转身越慢
// @tune GhostSpeedMultiplier:float:0.5-2:鬼魂的移速 = 老鼠冲刺速度 × 这个倍率（1 = 和冲刺一样快；鬼魂本身不能冲刺）
// @tune GhostVerticalSpeed:float:0.2-1.5:鬼魂上升 / 下降速度 = 鬼魂移速 × 这个比例
// @tune GhostCeiling:float:4-40:鬼魂在街上最高能飞到多高（米，地面 = 0；楼高 16）
// @tune CarrySpeedMultiplier:float:0.4-1:叼着奶酪时的移速倍率（0.75 = 慢 25%），叼着时也不能冲刺
// @tune PounceBoost:float:1-6:猫扑的时候往前冲的速度倍率（3.5 = 平时的 3.5 倍）
// @tune PounceSeconds:float:0.05-1:猫扑往前冲持续多久（秒）
// @tune LookSensitivity:float:0.5-6:按住右键时的转视角灵敏度（度/像素）
// @tune Gravity:float:-40--5:重力加速度（米/秒²）
// @tune RatRadius:float:0.05-0.2:老鼠碰撞半径（米）。比店门虚掩的缝窄，钻得进去
// @tune RatHeight:float:0.2-0.4:老鼠碰撞高度（米）。比黏液店门底下的缺口矮
// @tune CatRadius:float:0.12-0.35:猫碰撞半径（米）。比店门的缝宽，挤不进去
// @tune CatHeight:float:0.35-0.8:猫碰撞高度（米）。比黏液店门底下的缺口高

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

        [Tooltip("猫基础移速（米/秒）。平时比老鼠快；但冲刺时老鼠更快，只是老鼠耐力少 30%。")]
        [SerializeField] private float catSpeed = 3.1f;

        [Tooltip("猫的冲刺倍率（猫冲刺 = 猫基础移速 × 这个值）。")]
        [SerializeField] private float sprintMultiplier = 1.5f;

        [Tooltip("老鼠冲刺速度 = 猫冲刺速度 × 这个倍数。1.3 = 比猫快 30%。平时走路仍是猫快。")]
        [SerializeField] private float ratSprintVsCat = 1.3f;

        [Tooltip("老鼠加速度（米/秒²）。起步、急停、换方向都靠它 —— 老鼠能突然拐弯甩开猫。")]
        [SerializeField] private float ratAcceleration = 30f;

        [Tooltip("猫加速度（米/秒²）。比老鼠小：猫直线追得上，但急转弯会冲过头。")]
        [SerializeField] private float catAcceleration = 12f;

        [Tooltip("猫转视角的速度倍率（老鼠是 1）。小于 1 时猫转身比老鼠慢。")]
        [SerializeField] private float catTurnMultiplier = 0.8f;

        [Tooltip("幽灵状态移速倍率。")]
        [SerializeField] private float ghostSpeedMultiplier = 1f;

        [Tooltip("鬼魂上升 / 下降的速度 = 鬼魂移速 × 这个比例。")]
        [SerializeField] private float ghostVerticalSpeed = 0.6f;

        [Tooltip("鬼魂在街上最高能飞到多高（米）。楼高 16 米，飞得过楼顶，但不会飞出画面太远。")]
        [SerializeField] private float ghostCeiling = 20f;

        // 鬼魂能去的范围（和 SRBlock / SRBuild 的常数一致：运行时引用不到编辑器程序集）。
        private const float MapXMin = -26f, MapXMax = 120f, MapZMin = -40f, MapZMax = 30f;
        private const float SewerXMin = 5f, SewerXMax = 77f, SewerHalfZ = 2.6f;
        private const float SewerFloorY = -3.0f, SewerCeilY = -1.05f, UndergroundY = -1.2f;

        private bool _ghostFlying;

        [Tooltip("叼着奶酪时的移速倍率（0.75 = 慢 25%）。叼着的时候也冲刺不了（SRRole）。猫才有机会在去下水道的路上截住这只老鼠。")]
        [SerializeField] private float carrySpeedMultiplier = 0.75f;

        [Tooltip("猫扑：往前冲的速度 = 当前移速 × 这个倍率。3.5 × 0.12 秒：走路时冲出约 1.3 米、冲刺时约 2 米 —— 短而猛，看得出是一扑。")]
        [SerializeField] private float pounceBoost = 3.5f;

        [Tooltip("猫扑往前冲持续多久（秒）。")]
        [SerializeField] private float pounceSeconds = 0.05f;

        private float _lungeUntil;
        private float _lungeSpeed;

        /// <summary>本机的猫扑了一下：接下来 pounceSeconds 秒朝正前方以 1.5 倍移速冲出去（站着不动也冲）。</summary>
        public void Lunge()
        {
            if (!IsOwner) return;
            if (_role != null && (_role.Stuck || _role.Eating)) return;
            _lungeSpeed = CurrentSpeed * pounceBoost;
            _lungeUntil = Time.time + pounceSeconds;
        }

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

        [Header("Body (CharacterController per role)")]
        [Tooltip("老鼠碰撞半径（米）。店门虚掩的缝约 0.25~0.38 米，老鼠直径要比它小。")]
        [SerializeField] private float ratRadius = 0.08f;
        [Tooltip("老鼠碰撞高度（米）。黏液店门底下的缺口 0.42 米。")]
        [SerializeField] private float ratHeight = 0.30f;
        [Tooltip("猫碰撞半径（米）。直径 0.40 > 店门的缝，挤不进去。")]
        [SerializeField] private float catRadius = 0.20f;
        [Tooltip("猫碰撞高度（米）。高过黏液店门底下的缺口。")]
        [SerializeField] private float catHeight = 0.50f;

        private CharacterController _controller;
        private SRRole _role;
        private float _yaw;
        private float _pitch;          // 只有鬼魂能抬头 / 低头；活着的老鼠和猫只转水平方向
        private const float GhostPitchLimit = 80f;
        private float _verticalSpeed;
        private bool _lastSprint;
        private float _eyeHeight;
        private float _eyeY;
        private bool _eyeReady;
        private Vector3 _planarVelocity;

        public float CurrentSpeed
        {
            get
            {
                bool isCat = _role != null && _role.IsCat;
                float speed = isCat ? catSpeed : ratSpeed;
                if (_role != null && _role.Sprinting)
                {
                    // 冲刺速度直接按猫的冲刺速度算：猫 = 基础 × 倍率，老鼠 = 猫冲刺 × ratSprintVsCat。
                    float catSprint = catSpeed * sprintMultiplier;
                    speed = isCat ? catSprint : catSprint * ratSprintVsCat;
                }
                if (_role != null && _role.Carrying) speed *= carrySpeedMultiplier;
                // 鬼魂：不能冲刺（服务器不批），但平时就是老鼠冲刺的速度。
                if (_role != null && _role.Caught)
                {
                    float catSprint = catSpeed * sprintMultiplier;
                    speed = catSprint * ratSprintVsCat * ghostSpeedMultiplier;
                }

                // 偷吃的那一秒多站住不动：食物给的是耐力，代价是这一秒的机动性。
                if (_role != null && _role.Eating) speed = 0f;

                // 猫踩进绿黏液：这几秒原地动不了（还能转头看）。
                if (_role != null && _role.Stuck) speed = 0f;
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
            SetRoleBody(isCat);
        }

        /// <summary>
        /// 分角色之后改碰撞体：猫和老鼠用的是同一个预制体，原来碰撞也一样大（半径 0.11）——
        /// 于是「门缝只让老鼠钻」做不出来。现在老鼠瘦一圈、猫胖一圈，底面始终贴在脚下。
        /// </summary>
        public void SetRoleBody(bool isCat)
        {
            if (_controller == null) _controller = GetComponent<CharacterController>();
            if (_controller == null) return;

            float r = isCat ? catRadius : ratRadius;
            float h = Mathf.Max(isCat ? catHeight : ratHeight, r * 2f + 0.01f);
            _controller.radius = r;
            _controller.height = h;
            _controller.center = new Vector3(0f, h * 0.5f, 0f);
            _controller.skinWidth = Mathf.Min(_controller.skinWidth, r * 0.15f);
            // 台阶高度不能超过身高（Unity 的限制），老鼠 0.30 高，0.20 的台阶照旧
            _controller.stepOffset = Mathf.Min(0.20f, h - 0.02f);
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

            // 鬼魂在打字：WASD 是字母，不是走路。
            SRHud hud = SRHud.Instance;
            bool typing = hud != null && hud.BlocksGameInput;   // 打字 / 看说明页 / 开局前等 READY

            float h = typing ? 0f : Input.GetAxisRaw("Horizontal");
            float v = typing ? 0f : Input.GetAxisRaw("Vertical");

            Vector3 move = transform.right * h + transform.forward * v;
            if (move.sqrMagnitude > 1f) move.Normalize();

            float speed = CurrentSpeed;

            // 加速度：速度不再瞬间到位，而是以每秒 accel 米/秒的速度追向目标。
            // 老鼠的 accel 大，所以起步、急停、反向都比猫利落 —— 急转弯能甩开猫。
            bool isCat = _role != null && _role.IsCat;
            float accel = isCat ? catAcceleration : ratAcceleration;
            Vector3 targetVelocity = move * speed;
            if (_role != null && (_role.Eating || _role.Stuck)) _planarVelocity = Vector3.zero;
            else if (Time.time < _lungeUntil)
            {
                // 扑：这一小段时间不管 WASD，直接朝正前方冲。
                Vector3 fwd = transform.forward;
                fwd.y = 0f;
                _planarVelocity = fwd.normalized * _lungeSpeed;
            }
            else _planarVelocity = Vector3.MoveTowards(_planarVelocity, targetVelocity, accel * Time.deltaTime);

            // 鬼魂：飞，穿墙（关掉角色控制器的碰撞），但穿不过地面、飞不出地图。
            bool ghost = _role != null && _role.IsGhost;
            if (ghost)
            {
                GhostFly(typing, speed);
            }
            else if (_ghostFlying)
            {
                // 不再是鬼魂（新回合 / 重生）：恢复碰撞和重力。
                _ghostFlying = false;
                _verticalSpeed = 0f;
                if (_controller != null) _controller.enabled = true;
            }

            if (ghost) { }
            else if (_controller != null && _controller.enabled)
            {
                _verticalSpeed += gravity * Time.deltaTime;
                if (_controller.isGrounded && _verticalSpeed < 0f) _verticalSpeed = -2f;

                Vector3 velocity = _planarVelocity + Vector3.up * _verticalSpeed;
                _controller.Move(velocity * Time.deltaTime);
            }
            else
            {
                transform.position += _planarVelocity * Time.deltaTime;
            }

            if (Input.GetMouseButton(1))
            {
                float turn = isCat ? catTurnMultiplier : 1f;
                _yaw += Input.GetAxis("Mouse X") * lookSensitivity * turn;
                transform.rotation = Quaternion.Euler(0f, _yaw, 0f);

                // 鬼魂：上下也能看（身体只转水平，抬头低头只转「眼睛」那台相机）。
                if (_role != null && _role.IsGhost)
                {
                    _pitch = Mathf.Clamp(_pitch - Input.GetAxis("Mouse Y") * lookSensitivity, -GhostPitchLimit, GhostPitchLimit);
                }
            }

            // 不是鬼魂了（新回合）：视线回正。
            if ((_role == null || !_role.IsGhost) && _pitch != 0f) _pitch = 0f;
            if (eye != null) eye.localRotation = Quaternion.Euler(_pitch, 0f, 0f);

            // 冲刺：只上报「想不想」，真正的判定在 SRRole 的服务器分支里。
            bool wantSprint = !typing && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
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

        /// <summary>
        /// 鬼魂的移动：WASD 水平飞（老鼠冲刺的速度），Space 上升、Shift 下降；没有重力，墙 / 楼 / 货架都穿得过去。
        /// 限制：街上不低于地面（马路 / 人行道 / 店里地板）、不高于 ghostCeiling、不出地图边界；
        /// 下水道里只能在管廊里（地面和下水道之间仍然穿不过 —— 换层还是走井盖 E）。
        /// </summary>
        private void GhostFly(bool typing, float speed)
        {
            if (!_ghostFlying)
            {
                _ghostFlying = true;
                _verticalSpeed = 0f;
            }
            if (_controller != null && _controller.enabled) _controller.enabled = false;

            float up = 0f;
            if (!typing)
            {
                if (Input.GetKey(KeyCode.Space)) up += 1f;
                if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) up -= 1f;
            }
            _verticalSpeed = Mathf.MoveTowards(_verticalSpeed, up * speed * ghostVerticalSpeed, ratAcceleration * Time.deltaTime);

            Vector3 p = transform.position + (_planarVelocity + Vector3.up * _verticalSpeed) * Time.deltaTime;

            if (transform.position.y < UndergroundY)
            {
                // 下水道：只在管廊里，地板到顶。
                p.x = Mathf.Clamp(p.x, SewerXMin, SewerXMax);
                p.z = Mathf.Clamp(p.z, -SewerHalfZ, SewerHalfZ);
                p.y = Mathf.Clamp(p.y, SewerFloorY, SewerCeilY - _eyeHeight - 0.1f);
            }
            else
            {
                p.x = Mathf.Clamp(p.x, MapXMin, MapXMax);
                p.z = Mathf.Clamp(p.z, MapZMin, MapZMax);
                p.y = Mathf.Clamp(p.y, GhostGround(p), ghostCeiling);
            }

            transform.position = p;
        }

        /// <summary>
        /// 鬼魂脚下的地面高度：马路 0、人行道 / 店里地板约 0.16–0.18。只认低于 0.3 米的面（地面），
        /// 车顶、长椅、楼顶都不算 —— 那些是可以穿过去的东西。
        /// </summary>
        private float GhostGround(Vector3 p)
        {
            float ground = 0f;
            var from = new Vector3(p.x, 0.6f, p.z);
            RaycastHit[] hits = Physics.RaycastAll(from, Vector3.down, 1.2f, ~0, QueryTriggerInteraction.Ignore);
            foreach (RaycastHit hit in hits)
            {
                if (hit.collider == null || hit.collider.transform.IsChildOf(transform)) continue;
                if (hit.point.y < 0.3f && hit.point.y > ground) ground = hit.point.y;
            }
            return ground;
        }

        /// <summary>服务器用：把某个玩家瞬移回出生点。由 SRGame 通过 ClientRpc 调到拥有者机器上。</summary>
        public void TeleportLocal(Vector3 position, Quaternion rotation)
        {
            if (_controller != null && _controller.enabled) _controller.enabled = false;
            transform.position = position;
            transform.rotation = rotation;
            _yaw = rotation.eulerAngles.y;
            _verticalSpeed = 0f;
            _planarVelocity = Vector3.zero;
            // 瞬移后眼位要跟着「落地」而不是从旧位置缓缓飘过来。
            _eyeReady = false;
            if (_controller != null && IsOwner) _controller.enabled = true;
        }
    }
}
