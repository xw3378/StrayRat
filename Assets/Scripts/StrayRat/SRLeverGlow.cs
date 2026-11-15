// @role 拉杆的微光：拉杆「关」的时候灯头微微发亮，提示「这里可以拉」；拉上之后熄掉。纯本地表现，读 SyncedBool，不进网络。
// @calls SyncedBool
// @tune GlowColor:Color::关闭状态的发光颜色（亮度越高越显眼）

using MPBlocks.Sync;
using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 只负责「关 = 发光、开 = 不发光」。颜色本身（亮橙 / 暗橙）由 InteractToggle 换。
    /// 每帧比一次 state.Value，不依赖谁先 spawn，后加入的玩家看到的也是对的。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SRLeverGlow : MonoBehaviour
    {
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        [Tooltip("拉杆的开关状态（和 InteractToggle 用的是同一个 SyncedBool）。")]
        [SerializeField] private SyncedBool state;

        [Tooltip("要发光的拉杆把手。")]
        [SerializeField] private Renderer targetRenderer;

        [Tooltip("关闭状态的发光颜色。")]
        [SerializeField] private Color glowColor = new Color(1.00f, 0.48f, 0.06f);

        private Material _mat;
        private int _applied = -1;   // -1 = 还没上过色，0 = 开（不发光），1 = 关（发光）

        private void Update()
        {
            if (state == null || targetRenderer == null) return;

            int want = state.Value ? 0 : 1;
            if (want == _applied) return;

            // renderer.material 和 InteractToggle 拿到的是同一个材质实例
            if (_mat == null) _mat = targetRenderer.material;
            _mat.EnableKeyword("_EMISSION");
            _mat.SetColor(EmissionColorId, want == 1 ? glowColor : Color.black);
            _applied = want;
        }
    }
}
