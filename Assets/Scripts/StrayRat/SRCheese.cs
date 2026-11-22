// @role 一块奶酪的三态：地上 / 被老鼠叼着 / 已存进下水道。服务器写，所有屏幕据此显示或隐藏。位置也由服务器写（被抓掉在地上、每关被挪进抽中的奶酪店），换关时回到场景里的原位。
// @calls SRRat SRGame SRCheeseStash
// @tune BobHeight:float:0-0.5:上下浮动幅度（米），纯本地表现
// @tune SpinDegreesPerSecond:float:0-180:自转速度（度/秒），让奶酪在暗处更显眼

using Unity.Netcode;
using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 一块奶酪。状态是三选一：<c>Ground</c> / <c>Carried</c> / <c>Stored</c>。
    ///
    /// 为什么是状态而不是事件：中途加入的玩家必须看到「这块已经被人叼走了」「这块已经存进窝里」，
    /// 所以它必须是 NetworkVariable，而不是一次性事件。
    ///
    /// 被叼着的奶酪在所有屏幕上都是隐藏的（包括叼它的那只老鼠自己 —— 第一人称看不见自己），
    /// 玩家的「我手上有一块」由 HUD 负责表达。
    /// </summary>
    public sealed class SRCheese : NetworkBehaviour
    {
        public const int StateGround = 0;
        public const int StateCarried = 1;
        public const int StateStored = 2;

        [Header("Stray Rat")]
        [Tooltip("上下浮动幅度（米）。默认 0 = 老老实实放在地上；大于 0 时只会往上浮，不会陷进地面。")]
        [SerializeField] private float bobHeight = 0f;

        [Tooltip("自转速度（度/秒）。")]
        [SerializeField] private float spinDegreesPerSecond = 55f;

        [Tooltip("这块奶酪在哪些局里上场：第 i 位 = 单人第 i 关（0..5），第 6 位（64）= 联机。0 当作联机。")]
        [SerializeField] private int levelMask;

        public int LevelMask => levelMask;

        private readonly NetworkVariable<int> _state = new NetworkVariable<int>(
            StateGround, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        // 世界坐标。为什么不是 RPC：中途加入的玩家也得看到奶酪在店里 / 掉在哪，所以得是状态。
        // 初值 = 场景里的原位（服务器在 OnNetworkSpawn 写进去）。
        private readonly NetworkVariable<Vector3> _place = new NetworkVariable<Vector3>(
            Vector3.zero, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private Vector3 _home;
        private bool _homeKnown;

        private Renderer[] _renderers;
        private Collider[] _colliders;
        private Light[] _lights;
        private float _phase;
        private float _baseY;

        private bool _glowSuppressed;

        /// <summary>本地表现：熄灯店（SRStorePuzzle）里把奶酪头顶那盏光点关掉。</summary>
        public bool GlowSuppressed
        {
            get => _glowSuppressed;
            set
            {
                if (_glowSuppressed == value) return;
                _glowSuppressed = value;
                ApplyState(_state.Value);
            }
        }

        /// <summary>不在地上了（被叼着或已存好）。拾取、嗅探、报点都会跳过它。</summary>
        public bool Collected => _state.Value != StateGround;

        public int State => _state.Value;

        public override void OnNetworkSpawn()
        {
            _renderers = GetComponentsInChildren<Renderer>(true);
            _colliders = GetComponentsInChildren<Collider>(true);
            _lights = GetComponentsInChildren<Light>(true);

            _phase = Random.Range(0f, Mathf.PI * 2f);
            _baseY = transform.localPosition.y;

            if (!_homeKnown)
            {
                _home = transform.position;
                _homeKnown = true;
            }

            if (IsServer) _place.Value = transform.position;
            else if (_place.Value != Vector3.zero) MoveTo(_place.Value);

            _state.OnValueChanged += HandleStateChanged;
            _place.OnValueChanged += HandlePlaceChanged;
            ApplyState(_state.Value);
        }

        public override void OnNetworkDespawn()
        {
            _state.OnValueChanged -= HandleStateChanged;
            _place.OnValueChanged -= HandlePlaceChanged;
        }

        // ── 服务器 ─────────────────────────────────────────────────────
        /// <summary>服务器：把这块奶酪标记为已被收走。单人关卡沿用这个语义（收走 = 存好）。</summary>
        public void SetServerCollected(bool collected)
        {
            SetServerState(collected ? StateStored : StateGround);
        }

        /// <summary>服务器：被某只老鼠叼起来。</summary>
        public void SetServerCarried() => SetServerState(StateCarried);

        /// <summary>服务器：已经放进下水道的储物窝。</summary>
        public void SetServerStored() => SetServerState(StateStored);

        /// <summary>
        /// 服务器：老鼠被抓 / 掉线，奶酪掉在原地。
        /// 位置要跟着变，所以得单独走一条 RPC —— 这块奶酪没有 NetworkTransform（它平时不动）。
        /// </summary>
        public void SetServerDropped(Vector3 position)
        {
            if (!IsServer) return;

            ServerPlace(position);
            SetServerState(StateGround);
        }

        /// <summary>服务器：把奶酪摆到某处（不改三态）。例如每关挪进抽中的奶酪店。</summary>
        public void ServerPlace(Vector3 position)
        {
            if (!IsServer) return;
            MoveTo(position);
            _place.Value = position;
        }

        /// <summary>服务器：回到场景里的原位（换关 / 重开时）。</summary>
        public void ServerReturnHome()
        {
            if (!IsServer || !_homeKnown) return;
            ServerPlace(_home);
        }

        public Vector3 Home => _homeKnown ? _home : transform.position;

        public void SetServerState(int state)
        {
            if (!IsServer) return;
            _state.Value = state;
            ApplyState(state);
        }

        private void HandlePlaceChanged(Vector3 previous, Vector3 current)
        {
            if (IsServer) return;
            MoveTo(current);
        }

        private void MoveTo(Vector3 position)
        {
            transform.position = position;
            _baseY = transform.localPosition.y;
        }

        // ── 表现 ───────────────────────────────────────────────────────
        private void HandleStateChanged(int previous, int current) => ApplyState(current);

        private void ApplyState(int state)
        {
            bool onGround = state == StateGround;

            if (_renderers != null)
            {
                foreach (Renderer r in _renderers)
                {
                    if (r != null) r.enabled = onGround;
                }
            }

            if (_colliders != null)
            {
                foreach (Collider c in _colliders)
                {
                    if (c != null) c.enabled = onGround;
                }
            }

            // 光点也要跟着灭：不在场上的奶酪不该在地上留一团亮斑。
            if (_lights != null)
            {
                foreach (Light l in _lights)
                {
                    if (l != null) l.enabled = onGround && !_glowSuppressed;
                }
            }

            if (onGround) _baseY = transform.localPosition.y;
        }

        private void Update()
        {
            if (_state.Value != StateGround) return;

            // 纯本地表现：自转一点，暗街区里才看得见。
            // 根节点的 y 就是奶酪的**底面**，所以这里只转不动 —— 一旦上下浮，它就不再「放在地上」。
            transform.Rotate(Vector3.up, spinDegreesPerSecond * Time.deltaTime, Space.World);

            if (bobHeight <= 0f) return;
            // 万一有人把 bobHeight 调大：用 |sin| 让它只在基线**之上**起伏，
            // 取到 0 时正好落回地面 —— 否则半个周期会沉进石板里。
            Vector3 p = transform.localPosition;
            p.y = _baseY + Mathf.Abs(Mathf.Sin(Time.time * 2.2f + _phase)) * bobHeight;
            transform.localPosition = p;
        }
    }
}
