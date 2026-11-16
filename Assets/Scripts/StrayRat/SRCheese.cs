// @role 一块奶酪：collected 是服务器拥有的持久状态 —— 被收走后所有屏幕都隐藏它，后加入的玩家一落地看到的就是正确结果。
// @calls SRRat SRGame
// @tune BobHeight:float:0-0.5:上下浮动幅度（米），纯本地表现
// @tune SpinDegreesPerSecond:float:0-180:自转速度（度/秒），让奶酪在暗处更显眼

using Unity.Netcode;
using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 一块奶酪。状态只有一格：<c>collected</c>。
    ///
    /// 为什么不是「事件」：如果有人中途加入，他必须看到「这块已经没了」，
    /// 所以它必须是状态（NetworkVariable），而不是一次性事件。
    /// </summary>
    public sealed class SRCheese : NetworkBehaviour
    {
        [Header("Stray Rat")]
        [Tooltip("上下浮动幅度（米）。只影响本机表现，不参与判定。")]
        [SerializeField] private float bobHeight = 0.06f;

        [Tooltip("自转速度（度/秒）。")]
        [SerializeField] private float spinDegreesPerSecond = 55f;

        [Tooltip("这块奶酪在哪些局里上场：第 i 位 = 单人第 i 关（0..5），第 6 位（64）= 联机。0 当作联机。")]
        [SerializeField] private int levelMask;

        public int LevelMask => levelMask;

        private readonly NetworkVariable<bool> _collected = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private Renderer[] _renderers;
        private float _phase;
        private float _baseY;

        public bool Collected => _collected.Value;

        public override void OnNetworkSpawn()
        {
            _renderers = GetComponentsInChildren<Renderer>(true);
            _phase = Random.Range(0f, Mathf.PI * 2f);
            _baseY = transform.localPosition.y;

            _collected.OnValueChanged += HandleCollectedChanged;
            ApplyCollected(_collected.Value);
        }

        public override void OnNetworkDespawn()
        {
            _collected.OnValueChanged -= HandleCollectedChanged;
        }

        /// <summary>服务器：把这块奶酪标记为已被收走。</summary>
        public void SetServerCollected(bool collected)
        {
            if (!IsServer) return;
            _collected.Value = collected;
            ApplyCollected(collected);
        }

        private void HandleCollectedChanged(bool previous, bool current) => ApplyCollected(current);

        private void ApplyCollected(bool collected)
        {
            if (_renderers != null)
            {
                foreach (Renderer r in _renderers)
                {
                    if (r != null) r.enabled = !collected;
                }
            }

            foreach (Collider c in GetComponentsInChildren<Collider>(true))
            {
                if (c != null) c.enabled = !collected;
            }

            // 光点也要跟着灭：不上场的奶酪不该在地上留一团亮斑。
            foreach (Light l in GetComponentsInChildren<Light>(true))
            {
                if (l != null) l.enabled = !collected;
            }
        }

        private void Update()
        {
            if (_collected.Value) return;

            // 纯本地表现：转一点、浮一点，暗街区里才看得见。
            transform.Rotate(Vector3.up, spinDegreesPerSecond * Time.deltaTime, Space.World);

            if (bobHeight <= 0f) return;
            Vector3 p = transform.localPosition;
            p.y = _baseY + Mathf.Sin(Time.time * 2.2f + _phase) * bobHeight;
            transform.localPosition = p;
        }
    }
}
