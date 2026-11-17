// @role 猫的跑动动画：Cat.obj 是静态网格（没有骨骼），这里驱动 SRBuild 生成的 4 根腿骨做对角步态。
// @calls (none)
// @tune ReferenceSpeed:float:0.5-6:步频按 1 倍速对应的移动速度（米/秒）
// @tune MaxPlaybackRate:float:0.5-4:步频最快几倍
// @tune StopSpeed:float:0-0.5:低于这个速度算站住（米/秒）
// @tune StrideDegrees:float:5-45:单腿前后摆动的最大角度（度）

using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 挂在 CatBody 上。腿骨由 SRBuild 在生成预制体时建好并 Bind 进来。
    ///
    /// 步态用「对角同相」：前左 + 后右一起向前，前右 + 后左一起向前 —— 四足动物走路就是这样，
    /// 比四条腿同相更像在走。速度仍从位移算，所以别人屏幕上的猫也对得上。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SRCatAnim : MonoBehaviour
    {
        [Tooltip("步频按 1 倍速播放时对应的移动速度（米/秒）。")]
        [SerializeField] private float referenceSpeed = 2.6f;

        [Tooltip("步频最快几倍速。")]
        [SerializeField] private float maxPlaybackRate = 2.2f;

        [Tooltip("低于这个速度算站住（米/秒）。")]
        [SerializeField] private float stopSpeed = 0.08f;

        [Tooltip("单腿前后摆动的最大角度（度）。")]
        [SerializeField] private float strideDegrees = 24f;

        [Header("Bones (由 SRBuild 填写)")]
        [SerializeField] private Transform[] legs = new Transform[0];

        private Vector3 _lastPos;
        private float _phase;
        private float _speed;

        /// <summary>SRBuild 生成预制体时调用，顺序固定：前左、前右、后左、后右。</summary>
        public void Bind(Transform[] fourLegs)
        {
            legs = fourLegs ?? new Transform[0];
        }

        private void OnEnable()
        {
            _lastPos = transform.position;
            _phase = 0f;
            _speed = 0f;
        }

        private void LateUpdate()
        {
            if (legs == null || legs.Length == 0) return;

            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            Vector3 delta = transform.position - _lastPos;
            _lastPos = transform.position;
            delta.y = 0f;

            // 瞬移（重生 / 换关）那一帧的位移不算速度。
            float raw = delta.magnitude / dt;
            if (raw > 12f) raw = 0f;

            _speed = Mathf.Lerp(_speed, raw, 1f - Mathf.Exp(-10f * dt));

            float gait = _speed < stopSpeed
                ? 0f
                : Mathf.Clamp(_speed / Mathf.Max(0.1f, referenceSpeed), 0.25f, maxPlaybackRate);

            // 相位连续性：站住时 gait=0，相位不再前进，腿保持在上次的角度上，
            // 所以再补一个回正，免得停在半空中。
            _phase += gait * Mathf.PI * 2f * 1.6f * dt;
            if (_phase > Mathf.PI * 2f) _phase -= Mathf.PI * 2f;

            float amp = strideDegrees * Mathf.SmoothStep(0f, 1f, gait);
            if (gait <= 0f)
            {
                // 停下来把腿收回中立位，别僵在半空。
                for (int i = 0; i < legs.Length; i++)
                {
                    if (legs[i] == null) continue;
                    legs[i].localRotation = Quaternion.Slerp(
                        legs[i].localRotation, Quaternion.identity, 1f - Mathf.Exp(-8f * dt));
                }
                return;
            }

            for (int i = 0; i < legs.Length; i++)
            {
                if (legs[i] == null) continue;

                // 0=前左 1=前右 2=后左 3=后右：对角同相。
                float offset = (i == 0 || i == 3) ? 0f : Mathf.PI;
                float angle = Mathf.Sin(_phase + offset) * amp;
                legs[i].localRotation = Quaternion.Euler(angle, 0f, 0f);
            }
        }
    }
}
