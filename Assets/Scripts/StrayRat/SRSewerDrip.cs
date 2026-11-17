// @role 下水道的滴水声：每隔几秒在管廊里随机一个位置响一声，比循环水声更能听出「这地方很深」。
// @calls SRBuild(编辑器生成时挂载)

using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 下水道的滴水。
    ///
    /// 只有一个 AudioSource：每次响之前把它移到管廊里随机一点，再放一声 ——
    /// 十几米长的管子里放十几个常驻音源是浪费，一声一滴反而更真。
    /// 只在本地玩家真的在下面时才响，免得站在街上也听见地底下滴水。
    /// </summary>
    public sealed class SRSewerDrip : MonoBehaviour
    {
        [SerializeField] private float minGap = 2.4f;
        [SerializeField] private float maxGap = 6.2f;
        [SerializeField] private float insideY = -1f;
        [SerializeField] private float xMin = 5f;
        [SerializeField] private float xMax = 77f;

        private AudioSource _source;
        private float _next;

        /// <summary>由场景生成器调用：把已经配好 3D 参数的音源交进来。</summary>
        public void Configure(AudioSource source)
        {
            _source = source;
            _next = Time.time + 1.5f;
        }

        private void Awake()
        {
            if (_source == null) _source = GetComponent<AudioSource>();
        }

        private void Update()
        {
            if (_source == null || _source.clip == null) return;
            if (Time.time < _next) return;

            _next = Time.time + Random.Range(minGap, maxGap);

            if (!LocalInside()) return;

            _source.transform.position = new Vector3(Random.Range(xMin + 4f, xMax - 4f),
                Random.Range(-2.2f, -1.2f), Random.Range(-1.6f, 1.6f));
            _source.pitch = Random.Range(0.86f, 1.16f);
            _source.PlayOneShot(_source.clip, Random.Range(0.55f, 1f));
        }

        private bool LocalInside()
        {
            // 每几秒才问一次，直接扫一遍角色就够了 —— 没必要为了这点判断常驻一个注册表。
            foreach (SRRole role in FindObjectsOfType<SRRole>())
            {
                if (role == null || !role.IsOwner) continue;
                return role.transform.position.y < insideY;
            }

            return false;
        }
    }
}
