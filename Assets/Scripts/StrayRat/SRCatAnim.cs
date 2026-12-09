// @role 猫的走路动画：cat-walking/anda.fbx 自带一段原地走路循环（CAT 骨骼），这里按这只猫实际移动的速度调播放速度；站住时把骨骼平滑地混回模型本身的站姿（绑定姿势）。只看位移，所以本机、别人屏幕上的猫和猫 bot 都对。
// @calls (none)
// @tune ReferenceSpeed:float:0.5-6:动画按 1 倍速播放时对应的移动速度（米/秒）
// @tune MaxPlaybackRate:float:0.5-4:动画最快放几倍速（冲刺时）
// @tune StopSpeed:float:0-0.5:低于这个速度算站住（米/秒）
// @tune IdleBlendSpeed:float:1-30:走姿和站姿之间切换有多快（越大越快）

using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 挂在 CatBody（玩家）或 CatBot 根物体上。Animator 由 SRBuild 接好，控制器里只有一个 "Walk" 状态。
    /// 速度从位移算，不读 SRMover —— 别人的猫在本机只有同步过来的 transform，猫 bot 由 SRCatBot 直接挪。
    ///
    /// 万一模型没导进来（没有 Animator），仍保留旧的「4 根程序化腿骨」分支，由 Bind 传入。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SRCatAnim : MonoBehaviour
    {
        private static readonly int WalkHash = Animator.StringToHash("Walk");

        [Tooltip("动画按 1 倍速播放时对应的移动速度（米/秒）。猫走 3.1 ≈ 1.6 倍，冲刺 4.65 ≈ 2.4 倍。")]
        [SerializeField] private float referenceSpeed = 1.9f;

        [Tooltip("动画最快放几倍速。")]
        [SerializeField] private float maxPlaybackRate = 2.6f;

        [Tooltip("低于这个速度算站住（米/秒）。")]
        [SerializeField] private float stopSpeed = 0.08f;

        [Tooltip("走姿和站姿之间切换有多快（越大越快）。")]
        [SerializeField] private float idleBlendSpeed = 10f;

        [Header("旧版程序化腿骨（只在没有 Animator 时使用）")]
        [SerializeField] private Transform[] legs = new Transform[0];

        private Animator _animator;
        private Transform[] _bones;
        private Vector3[] _restPos;
        private Quaternion[] _restRot;
        private float _idleWeight = 1f;
        private Vector3 _lastPos;
        private float _speed;
        private float _phase;

        /// <summary>旧接口：程序化腿骨，顺序固定：前左、前右、后左、后右。</summary>
        public void Bind(Transform[] fourLegs)
        {
            legs = fourLegs ?? new Transform[0];
        }

        private void Awake()
        {
            CaptureRestPose();
        }

        /// <summary>
        /// 从 SkinnedMeshRenderer 的 bindposes 反推每根骨骼的「站姿」本地变换（做法同 SRRatAnim）。
        /// 走路循环里没有 idle 片段；绑定姿势就是模型站着的样子。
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
            _animator = GetComponentInChildren<Animator>(true);
            if (_animator != null && _animator.runtimeAnimatorController != null)
            {
                _animator.speed = 0f;
                _animator.Play(WalkHash, 0, 0f);
            }
            else
            {
                _animator = null;
            }

            _lastPos = transform.position;
            _speed = 0f;
            _phase = 0f;
            _idleWeight = 1f;
        }

        private void LateUpdate()
        {
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            Vector3 delta = transform.position - _lastPos;
            _lastPos = transform.position;
            delta.y = 0f;

            // 瞬移（重生 / 换关）那一帧的位移不算速度。
            float raw = delta.magnitude / dt;
            if (raw > 12f) raw = 0f;

            // 平滑一下：同步过来的位置是一跳一跳的，不平滑的话腿会抽筋。
            _speed = Mathf.Lerp(_speed, raw, 1f - Mathf.Exp(-10f * dt));
            bool idle = _speed < stopSpeed;

            if (_animator != null)
            {
                _animator.speed = idle
                    ? 0f
                    : Mathf.Clamp(_speed / Mathf.Max(0.1f, referenceSpeed), 0.3f, maxPlaybackRate);

                if (_bones == null) return;

                // 站姿权重：站住时 → 1，走起来 → 0。Animator 在 LateUpdate 之前已经写好了走姿，
                // 这里按权重往站姿上拉，切换时不会一下子跳过去。
                _idleWeight = Mathf.MoveTowards(_idleWeight, idle ? 1f : 0f, idleBlendSpeed * dt);
                if (_idleWeight <= 0.001f) return;

                for (int i = 0; i < _bones.Length; i++)
                {
                    Transform b = _bones[i];
                    if (b == null) continue;
                    b.localPosition = Vector3.Lerp(b.localPosition, _restPos[i], _idleWeight);
                    b.localRotation = Quaternion.Slerp(b.localRotation, _restRot[i], _idleWeight);
                }
                return;
            }

            LegsFallback(dt, idle);
        }

        /// <summary>没有 Animator 时：4 根程序化腿骨做对角步态（旧 Cat.obj 的做法）。</summary>
        private void LegsFallback(float dt, bool idle)
        {
            if (legs == null || legs.Length == 0) return;

            if (idle)
            {
                for (int i = 0; i < legs.Length; i++)
                {
                    if (legs[i] == null) continue;
                    legs[i].localRotation = Quaternion.Slerp(
                        legs[i].localRotation, Quaternion.identity, 1f - Mathf.Exp(-8f * dt));
                }
                return;
            }

            float gait = Mathf.Clamp(_speed / Mathf.Max(0.1f, referenceSpeed), 0.25f, maxPlaybackRate);
            _phase = Mathf.Repeat(_phase + gait * Mathf.PI * 2f * 1.6f * dt, Mathf.PI * 2f);
            for (int i = 0; i < legs.Length; i++)
            {
                if (legs[i] == null) continue;
                float offset = (i == 0 || i == 3) ? 0f : Mathf.PI;
                legs[i].localRotation = Quaternion.Euler(Mathf.Sin(_phase + offset) * 24f, 0f, 0f);
            }
        }
    }
}
