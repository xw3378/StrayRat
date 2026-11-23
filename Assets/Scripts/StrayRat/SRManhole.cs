// @role 井盖与下水道梯子：只标记「站在这里按 E 会被送到哪」。真正的传送由服务器校验距离与角色后执行。
// @calls SRRat SRGame SRHud
// @tune Radius:float:0.6-3:站在多近算够得着（米）

using System.Collections.Generic;
using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 一个井盖（或下水道里的梯子）：<b>没有任何状态</b>，只有落点和朝向。
    ///
    /// 为什么不做成 Interactable：Interactable 是「请求 → 服务器批准 → 广播给所有人」，
    /// 而进下水道只跟一个人有关（把人挪走），广播出去别人也没事可做。
    /// 所以这里只是一个数据点，申请走 <see cref="SRRat"/> 的 ServerRpc。
    ///
    /// 猫进不去：<see cref="ratsOnly"/> 在服务器侧校验，客户端改不动。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SRManhole : MonoBehaviour
    {
        private static readonly List<SRManhole> All = new List<SRManhole>();

        [SerializeField] private int id = -1;
        [SerializeField] private string label = "Manhole";

        [Tooltip("按 E 之后被送到的世界坐标。")]
        [SerializeField] private Vector3 targetPosition;

        [Tooltip("落地朝向（度）。")]
        [SerializeField] private float targetYaw;

        [Tooltip("站在多近算够得着（米）。")]
        [SerializeField] private float radius = 1.2f;

        [Tooltip("只有老鼠能钻 —— 猫的骨架钻不过井盖，这是下水道能当避难所的前提。")]
        [SerializeField] private bool ratsOnly = true;

        [Tooltip("这是下水道里的梯子（只影响界面提示文案）。")]
        [SerializeField] private bool isExit;

        public int Id => id;
        public string Label => label;
        public Vector3 TargetPosition => targetPosition;
        public float TargetYaw => targetYaw;
        public float Radius => radius;
        public bool RatsOnly => ratsOnly;
        public bool IsExit => isExit;

        private void OnEnable()
        {
            // 场景重新加载时静态表会留下已销毁的引用，先清一遍再登记。
            for (int i = All.Count - 1; i >= 0; i--)
            {
                if (All[i] == null || All[i] == this) All.RemoveAt(i);
            }

            All.Add(this);
        }

        private void OnDisable() => All.Remove(this);

        public static SRManhole ById(int id)
        {
            for (int i = 0; i < All.Count; i++)
            {
                if (All[i] != null && All[i].id == id) return All[i];
            }

            return null;
        }

        /// <summary>离得最近、且在 maxDistance 之内的那个（客户端用来显示提示）。</summary>
        public static SRManhole Nearest(Vector3 position, float maxDistance)
        {
            SRManhole best = null;
            float bestDistance = maxDistance;

            for (int i = 0; i < All.Count; i++)
            {
                SRManhole m = All[i];
                if (m == null) continue;

                float d = Vector3.Distance(m.transform.position, position);
                if (d > bestDistance) continue;

                bestDistance = d;
                best = m;
            }

            return best;
        }

        public static int Count => All.Count;

        /// <summary>
        /// 要去另一层的某个点（地面上 → 下水道里的窝 / 下水道里 → 地面上的奶酪）：走哪个出入口总路程最短。
        /// 路程 = 走到出入口 + 从落点走到目标。气味线（SRRat）用它决定先往哪个井盖 / 梯子飘。
        /// </summary>
        public static SRManhole BestRoute(Vector3 from, Vector3 to, bool isExit)
        {
            SRManhole best = null;
            float bestCost = float.MaxValue;

            for (int i = 0; i < All.Count; i++)
            {
                SRManhole m = All[i];
                if (m == null || m.isExit != isExit) continue;

                float cost = Vector3.Distance(from, m.transform.position) + Vector3.Distance(m.targetPosition, to);
                if (cost >= bestCost) continue;

                bestCost = cost;
                best = m;
            }

            return best;
        }

        /// <summary>
        /// 找某一类出入口（井盖 / 梯脚），不限距离 —— 提示框要能说"最近的井盖在 40 米外"。
        /// </summary>
        public static SRManhole NearestTo(Vector3 position, bool isExit)
        {
            SRManhole best = null;
            float bestDistance = float.MaxValue;

            for (int i = 0; i < All.Count; i++)
            {
                SRManhole m = All[i];
                if (m == null || m.isExit != isExit) continue;

                float d = Vector3.Distance(m.transform.position, position);
                if (d >= bestDistance) continue;

                bestDistance = d;
                best = m;
            }

            return best;
        }
    }
}
