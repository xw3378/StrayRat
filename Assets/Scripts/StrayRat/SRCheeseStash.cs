// @role 下水道的储物窝：服务器记录这一局存进来几块奶酪，所有屏幕按数量点亮窝里的奶酪堆。
// @calls SRGame SRCheese
// @tune StoreRadius:float:1-4:老鼠站在多近能把奶酪放下（米）

using Unity.Netcode;
using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 下水道尽头的储物窝。
    ///
    /// 它是「存了几块」的唯一权威：数量是 <see cref="NetworkVariable{T}"/>，
    /// 后加入的玩家一落地就能看到正确堆头，不用重放任何事件。
    /// 奶酪堆的模型在编辑期就摆好了（6 块），运行时只按数量开关 —— 这样不用网络同步模型。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SRCheeseStash : NetworkBehaviour
    {
        public static SRCheeseStash Active { get; private set; }

        [Tooltip("老鼠站在多近能把奶酪放下（米）。服务器用自己的坐标复算。")]
        [SerializeField] private float storeRadius = 2.2f;

        [Tooltip("奶酪堆的父节点：子物体按顺序在存到第 N 块时点亮。")]
        [SerializeField] private Transform pileRoot;

        [Tooltip("窝里的灯。存得越多越亮。")]
        [SerializeField] private Light glow;

        private readonly NetworkVariable<int> _stored = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private Transform[] _wedges = new Transform[0];
        private float _baseIntensity = 1.6f;

        public int Stored => _stored.Value;
        public float StoreRadius => storeRadius;

        public override void OnNetworkSpawn()
        {
            Active = this;

            if (pileRoot != null)
            {
                _wedges = new Transform[pileRoot.childCount];
                for (int i = 0; i < _wedges.Length; i++) _wedges[i] = pileRoot.GetChild(i);
            }

            if (glow != null) _baseIntensity = glow.intensity;

            Debug.Log("[SR] 储物窝就位：" + transform.position.ToString("F2")
                      + " pile=" + (pileRoot != null)
                      + " children=" + (pileRoot != null ? pileRoot.childCount : -1));

            _stored.OnValueChanged += HandleStoredChanged;
            Apply(_stored.Value);
        }

        public override void OnNetworkDespawn()
        {
            if (Active == this) Active = null;
            _stored.OnValueChanged -= HandleStoredChanged;
        }

        /// <summary>服务器：多存了一块。</summary>
        public void ServerAdd(int amount = 1)
        {
            if (!IsServer) return;
            _stored.Value = Mathf.Max(0, _stored.Value + amount);
            Apply(_stored.Value);
        }

        /// <summary>服务器：回合重开，窝清空。</summary>
        public void ServerReset()
        {
            if (!IsServer) return;
            _stored.Value = 0;
            Apply(0);
        }

        private void HandleStoredChanged(int previous, int current) => Apply(current);

        private void Apply(int count)
        {
            for (int i = 0; i < _wedges.Length; i++)
            {
                if (_wedges[i] != null) _wedges[i].gameObject.SetActive(i < count);
            }

            string first = _wedges.Length > 0 && _wedges[0] != null
                ? _wedges[0].name + " active=" + _wedges[0].gameObject.activeInHierarchy
                  + " pos=" + _wedges[0].position.ToString("F2")
                : "none";

            Debug.Log("[SR] 储物窝 apply=" + count + " wedges=" + _wedges.Length + " first=" + first);

            if (glow != null)
            {
                // 越堆越亮一点：远远看见窝在发光，就知道奶酪还在。
                glow.intensity = _baseIntensity + count * 0.35f;
            }
        }
    }
}
