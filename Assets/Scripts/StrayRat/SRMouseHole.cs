// @role 街区第 3 关的出口：后巷东头墙上的老鼠洞。平时是个黑洞；第 3 关收齐奶酪后亮起来，老鼠走进去就进冰箱。洞前有一道要两根拉杆才开的闸门（CoopDoor）。
// @calls SRLevelDirector
// @tune EnterRadius:float:0.2-2:老鼠离洞口多近算「钻进去」（米）

using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 只负责「亮 / 不亮」和「洞口在哪」。钻进去之后做什么由 SRLevelDirector 决定。
    /// 闸门和拉杆是普通的 CoopDoor + Interactable（和储物间一样），不在这里。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SRMouseHole : MonoBehaviour
    {
        private static readonly int EmissionColorId = UnityEngine.Shader.PropertyToID("_EmissionColor");

        [Tooltip("洞口边框（亮起时发光）。")]
        [SerializeField] private Renderer rim;

        [Tooltip("洞口里的暖光（亮起时打开）。")]
        [SerializeField] private Light glow;

        [Tooltip("亮起时边框的发光颜色。")]
        [SerializeField] private Color litColor = new Color(1.0f, 0.62f, 0.18f);

        [Tooltip("老鼠离洞口多近算钻进去（米）。")]
        [SerializeField] private float enterRadius = 0.7f;

        private Material _mat;

        public bool Lit { get; private set; }
        public Vector3 EnterPoint => transform.position;
        public float EnterRadius => enterRadius;

        private void Awake() => SetLit(false);

        public void SetLit(bool lit)
        {
            Lit = lit;
            if (glow != null) glow.enabled = lit;

            if (rim == null) return;
            if (_mat == null) _mat = rim.material;
            _mat.EnableKeyword("_EMISSION");
            _mat.SetColor(EmissionColorId, lit ? litColor : Color.black);
        }
    }
}
