// @role 店门口的感应平移门：有玩家走近就滑开，走远自动合上。
// @usedby SRBuild.BuildAutoDoors
//
// 为什么门扇是独立物体而不是并进合并网格：合并网格（SRBlock 的 Buildings）动不了。
// 静态的门框、幕墙、门机箱都在那份网格里，只有这两扇会动的必须是单独的 GameObject。
//
// 门扇本身没有碰撞体：这是有意的 —— 自动门万一没滑开（掉帧、脚本异常），
// 玩家不该被关在自己店门外。玻璃幕墙（固定部分）才有碰撞，所以「只能从门进」这件事仍然成立。

using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace StrayRat
{
    [DisallowMultipleComponent]
    public sealed class SRAutoDoor : MonoBehaviour
    {
        [Header("门扇")]
        [Tooltip("左门扇：关门位 → 沿 -X 滑开")]
        public Transform leftLeaf;
        [Tooltip("右门扇：关门位 → 沿 +X 滑开")]
        public Transform rightLeaf;

        [Header("感应")]
        [Tooltip("每扇门滑开的距离（米），一般等于一扇门的宽度")]
        public float travel = 1.15f;
        [Tooltip("纵向感应距离：玩家在这个距离内就开始开（米，沿门口的进深方向）")]
        public float openRadius = 3.2f;
        [Tooltip("横向感应半宽（米，沿门宽的左右方向）")]
        public float halfWidth = 1.7f;
        [Tooltip("开合速度：1 表示 1 秒开到底")]
        public float speed = 2.4f;
        [Tooltip("人走开后停留多久再关（秒）")]
        public float hold = 0.8f;

        private Vector3 _leftHome, _rightHome;
        private float _open;          // 0 = 关，1 = 全开
        private float _idle;
        private float _scanAt;
        private bool _homesReady;

        private static readonly List<SRRole> Roles = new List<SRRole>();

        private void Start()
        {
            RememberHomes();
        }

        private void RememberHomes()
        {
            if (_homesReady) return;
            if (leftLeaf == null || rightLeaf == null) return;
            _leftHome = leftLeaf.localPosition;
            _rightHome = rightLeaf.localPosition;
            _homesReady = true;
        }

        private void Update()
        {
            if (leftLeaf == null || rightLeaf == null) return;
            RememberHomes();

            bool near = AnyoneNear();
            if (near) _idle = 0f;
            else _idle += Time.deltaTime;

            float target = (near || _idle < hold) ? 1f : 0f;
            if (_open < target) _open = Mathf.Min(target, _open + speed * Time.deltaTime);
            else if (_open > target) _open = Mathf.Max(target, _open - speed * Time.deltaTime);

            Apply();
        }

        private void Apply()
        {
            // 缓动：起步快、到位慢，和真的感应门一样
            float e = Mathf.SmoothStep(0f, 1f, _open);
            leftLeaf.localPosition = _leftHome + Vector3.left * (travel * e);
            rightLeaf.localPosition = _rightHome + Vector3.right * (travel * e);
        }

        /// <summary>调试 / 出图用：不经过感应，直接开或关。</summary>
        public void ForceOpen(bool open)
        {
            RememberHomes();
            _open = open ? 1f : 0f;
            _idle = open ? 0f : 999f;
            if (leftLeaf != null && rightLeaf != null) Apply();
        }

        /// <summary>门口有没有玩家（含自己）。0.4 秒扫一次，别每帧 FindObjectsOfType。</summary>
        private bool AnyoneNear()
        {
            if (Time.time - _scanAt > 0.4f)
            {
                _scanAt = Time.time;
                Roles.Clear();
                Roles.AddRange(FindObjectsOfType<SRRole>());
            }

            Vector3 self = transform.position;
            for (int i = 0; i < Roles.Count; i++)
            {
                SRRole role = Roles[i];
                if (role == null || !role.IsSpawned) continue;
                if (role.IsGhost) continue;                // 幽灵不推门

                Vector3 d = role.transform.position - self;
                if (Mathf.Abs(d.x) < halfWidth && Mathf.Abs(d.z) < openRadius) return true;
            }
            return false;
        }
    }
}
