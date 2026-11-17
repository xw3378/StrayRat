// @role 老鼠模型的跑动动画：按这只老鼠实际移动的速度播放 RAT.fbx 自带的那段循环（站住就停在第一帧）。只看位移，所以本机和别人屏幕上的老鼠都对。
// @calls (none)
// @tune ReferenceSpeed:float:0.5-6:动画按 1 倍速播放时对应的移动速度（米/秒）
// @tune MaxPlaybackRate:float:0.5-4:动画最快放几倍速
// @tune StopSpeed:float:0-0.5:低于这个速度算站住（米/秒）

using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 挂在 RatBody 上。RAT.fbx 是以 Generic 方式导入的（它的 clip 不是 legacy，
    /// 塞不进 Animation 组件），所以这里优先用 Animator 的 speed 调速；
    /// 万一以后换成 legacy 模型，仍能退回 Animation 那条分支。
    /// 速度从位移算，不读 SRMover —— 别的玩家的老鼠在本机只有同步过来的 transform。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SRRatAnim : MonoBehaviour
    {
        private static readonly int RunHash = Animator.StringToHash("Run");
        [Tooltip("动画按 1 倍速播放时对应的移动速度（米/秒）。老鼠走路 2.6。")]
        [SerializeField] private float referenceSpeed = 2.6f;

        [Tooltip("动画最快放几倍速（冲刺 3.9 ≈ 1.5 倍）。")]
        [SerializeField] private float maxPlaybackRate = 2.2f;

        [Tooltip("低于这个速度算站住（米/秒）。")]
        [SerializeField] private float stopSpeed = 0.08f;

        private Animation _anim;
        private AnimationState _state;
        private Animator _animator;
        private bool _wasMoving;
        private Vector3 _lastPos;
        private float _speed;

        private void OnEnable()
        {
            _anim = GetComponentInChildren<Animation>(true);
            _state = null;
            _animator = null;

            if (_anim != null && _anim.clip != null)
            {
                _state = _anim[_anim.clip.name];
                if (_state != null)
                {
                    _state.wrapMode = WrapMode.Loop;
                    _anim.Play(_anim.clip.name);
                    _state.speed = 0f;
                }
            }
            else
            {
                _animator = GetComponentInChildren<Animator>(true);
                if (_animator != null && _animator.runtimeAnimatorController != null)
                {
                    // 用 "Run" 这个名字去找状态：控制器是 SRBuild 生成的，只有一个状态。
                    _animator.speed = 0f;
                    _animator.Play(RunHash, 0, 0f);
                }
                else
                {
                    _animator = null;
                }
            }

            _wasMoving = false;
            _lastPos = transform.position;
            _speed = 0f;
        }

        private void LateUpdate()
        {
            if (_state == null && _animator == null) return;

            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            Vector3 delta = transform.position - _lastPos;
            _lastPos = transform.position;
            delta.y = 0f;

            // 瞬移（重生 / 换关）那一帧的位移不算速度。
            float raw = delta.magnitude / dt;
            if (raw > 12f) raw = 0f;

            // 平滑一下：同步过来的位置是一跳一跳的，不平滑的话腿会抽筋。
            _speed = Mathf.Lerp(_speed, raw, 1f - Mathf.Exp(-10f * dt));

            if (_speed < stopSpeed)
            {
                if (_wasMoving)
                {
                    // 停下来回到第一帧的站姿；每帧都 Play 会把过渡打断，所以只在切换时做一次。
                    _wasMoving = false;
                    if (_animator != null) _animator.Play(RunHash, 0, 0f);
                }

                if (_state != null)
                {
                    _state.speed = 0f;
                    _state.time = Mathf.Lerp(_state.time, 0f, 1f - Mathf.Exp(-8f * dt));
                }
                if (_animator != null) _animator.speed = 0f;
                return;
            }

            _wasMoving = true;
            float rate = Mathf.Clamp(_speed / Mathf.Max(0.1f, referenceSpeed), 0.3f, maxPlaybackRate);

            if (_state != null) _state.speed = rate;
            if (_animator != null) _animator.speed = rate;
        }
    }
}
