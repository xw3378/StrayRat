// @role 老鼠模型的跑动动画：按这只老鼠实际移动的速度播放 RAT.fbx 自带的那段循环；站住时把骨骼平滑地混回模型本身的站姿（绑定姿势）。只看位移，所以本机和别人屏幕上的老鼠都对。
// @calls (none)
// @tune ReferenceSpeed:float:0.5-6:动画按 1 倍速播放时对应的移动速度（米/秒）
// @tune MaxPlaybackRate:float:0.5-4:动画最快放几倍速
// @tune StopSpeed:float:0-0.5:低于这个速度算站住（米/秒）
// @tune IdleBlendSpeed:float:1-30:跑姿和站姿之间切换有多快（越大越快）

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

        [Tooltip("动画最快放几倍速（老鼠冲刺约 6 米/秒 ≈ 2.3 倍）。")]
        [SerializeField] private float maxPlaybackRate = 2.6f;

        [Tooltip("低于这个速度算站住（米/秒）。")]
        [SerializeField] private float stopSpeed = 0.08f;

        [Tooltip("站住时用模型本身的站姿（绑定姿势）。关掉则退回旧做法：停在跑步循环的第一帧。")]
        [SerializeField] private bool standWhenIdle = true;

        [Tooltip("跑姿和站姿之间切换有多快（越大越快）。")]
        [SerializeField] private float idleBlendSpeed = 10f;

        // 站姿：每根骨骼在绑定姿势下的本地位置 / 旋转。
        // RAT.fbx 只有一段跑步循环，没有 idle 片段；但蒙皮网格本身是按站着的样子建模的，
        // 它的 bindposes 就是那个站姿，所以站住时把骨骼混回去即可。
        private Transform[] _bones;
        private Vector3[] _restPos;
        private Quaternion[] _restRot;
        private float _idleWeight = 1f;

        private Animation _anim;
        private AnimationState _state;
        private Animator _animator;
        private bool _wasMoving;
        private Vector3 _lastPos;
        private float _speed;

        private void Awake()
        {
            CaptureRestPose();
        }

        /// <summary>
        /// 从 SkinnedMeshRenderer 的 bindposes 反推每根骨骼的「站姿」本地变换。
        /// bindpose[i] = 骨骼 i 的世界→本地矩阵 × 网格的本地→世界矩阵（绑定那一刻），
        /// 所以绑定时骨骼的世界矩阵 = 网格当前的 localToWorld × bindpose[i] 的逆。
        /// </summary>
        private void CaptureRestPose()
        {
            var skin = GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (skin == null || skin.sharedMesh == null) return;

            Transform[] bones = skin.bones;
            Matrix4x4[] binds = skin.sharedMesh.bindposes;
            if (bones == null || binds == null || bones.Length == 0 || bones.Length != binds.Length) return;

            Matrix4x4 meshToWorld = skin.transform.localToWorldMatrix;
            var bindWorld = new Matrix4x4[bones.Length];
            var index = new System.Collections.Generic.Dictionary<Transform, int>();
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null) return;
                bindWorld[i] = meshToWorld * binds[i].inverse;
                index[bones[i]] = i;
            }

            _bones = bones;
            _restPos = new Vector3[bones.Length];
            _restRot = new Quaternion[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                Transform parent = bones[i].parent;
                Matrix4x4 parentWorld = parent == null
                    ? Matrix4x4.identity
                    : index.TryGetValue(parent, out int pi) ? bindWorld[pi] : parent.localToWorldMatrix;

                Matrix4x4 local = parentWorld.inverse * bindWorld[i];
                _restPos[i] = local.GetColumn(3);
                _restRot[i] = Quaternion.LookRotation(local.GetColumn(2), local.GetColumn(1));
            }
        }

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

            bool useRest = standWhenIdle && _bones != null;
            bool idle = _speed < stopSpeed;

            if (idle)
            {
                if (_wasMoving)
                {
                    _wasMoving = false;
                    // 没有站姿可用时，退回旧做法：回到跑步循环第一帧。
                    if (!useRest && _animator != null) _animator.Play(RunHash, 0, 0f);
                }

                if (_state != null)
                {
                    _state.speed = 0f;
                    if (!useRest) _state.time = Mathf.Lerp(_state.time, 0f, 1f - Mathf.Exp(-8f * dt));
                }
                if (_animator != null) _animator.speed = 0f;
            }
            else
            {
                _wasMoving = true;
                float rate = Mathf.Clamp(_speed / Mathf.Max(0.1f, referenceSpeed), 0.3f, maxPlaybackRate);

                if (_state != null) _state.speed = rate;
                if (_animator != null) _animator.speed = rate;
            }

            if (!useRest) return;

            // 站姿权重：站住时 → 1，跑起来 → 0。动画系统在 LateUpdate 之前已经写好了跑姿，
            // 这里再按权重往站姿上拉，切换时就不会一下子跳过去。
            float target = idle ? 1f : 0f;
            _idleWeight = Mathf.MoveTowards(_idleWeight, target, idleBlendSpeed * dt);
            if (_idleWeight <= 0.001f) return;

            for (int i = 0; i < _bones.Length; i++)
            {
                Transform b = _bones[i];
                if (b == null) continue;
                b.localPosition = Vector3.Lerp(b.localPosition, _restPos[i], _idleWeight);
                b.localRotation = Quaternion.Slerp(b.localRotation, _restRot[i], _idleWeight);
            }
        }
    }
}
