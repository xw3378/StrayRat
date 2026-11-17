// @role 下水道的水面：贴图顺着水流方向缓慢滚动 + 水面轻微起伏。纯表现，不参与任何判定。
// @tune ScrollX:float:0-0.5:贴图每秒沿 X 滚动的比例
// @tune BobHeight:float:0-0.05:水面上下起伏幅度（米）

using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 水面只有 6 厘米深，玩家是踩在水里走的（判定仍走地面碰撞体）。
    /// 让水「像在流」只靠两件事：贴图偏移一直朝 +X 走，外加极小的垂直起伏。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SRSewerWater : MonoBehaviour
    {
        [SerializeField] private float scrollX = 0.055f;
        [SerializeField] private float scrollY = 0.008f;
        [SerializeField] private float bobHeight = 0.008f;
        [SerializeField] private float bobSpeed = 0.75f;

        private Material _material;
        private Vector3 _basePosition;
        private float _phase;

        private void Awake()
        {
            var renderer = GetComponent<Renderer>();
            if (renderer != null) _material = renderer.material;

            _basePosition = transform.position;
            _phase = Random.Range(0f, Mathf.PI * 2f);
        }

        private void Update()
        {
            if (_material != null)
            {
                Vector2 offset = _material.mainTextureOffset;
                offset.x += scrollX * Time.deltaTime;
                offset.y += scrollY * Time.deltaTime;
                _material.mainTextureOffset = offset;
            }

            if (bobHeight > 0f)
            {
                float y = Mathf.Sin(Time.time * bobSpeed + _phase) * bobHeight;
                transform.position = _basePosition + Vector3.up * y;
            }
        }

        private void OnDestroy()
        {
            // 运行时 new 出来的材质实例必须自己回收，否则切场景会一直堆在显存里。
            if (_material != null) Destroy(_material);
        }
    }
}
