// @role 商店里（以及两道双拉杆门后面）的食物：老鼠按 E 偷吃，回一段耐力；吃完过一会儿原地重新上货。
// @calls SRRole SRRat SRGame SRHud SRBuild(编辑器摆点)

using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 一块能偷吃的食物（蔬果 / 生肉）。
    ///
    /// 为什么要有"吃"这个动作：奶酪是目标，但老鼠的耐力是有限的 ——
    /// 没有补给，被猫追两轮就只能走。商店里的食物给了第二条路：
    /// 钻进店里站着啃一秒多，耐力回满，代价是这一秒多不能动，猫正好堵门口。
    ///
    /// 状态只有一个 <c>_taken</c>，吃完一段时间自己回来，所以一局里可以反复来。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SRFood : NetworkBehaviour
    {
        public const int KindProduce = 1;
        public const int KindMeat = 2;
        /// <summary>双拉杆门后面（储物间 / 老鼠洞闸门）的那份零食。模型和超市里的果菜一样，只是播报不同。</summary>
        public const int KindSnack = 3;

        private static readonly List<SRFood> All = new List<SRFood>();

        [Tooltip("1 = 蔬果，2 = 生肉，3 = 门后的零食。只影响播报文案。")]
        [SerializeField] private int kind = KindProduce;

        [Tooltip("老鼠站在多近能下口（米）。")]
        [SerializeField] private float eatRange = 1.5f;

        [Tooltip("吃掉之后多少秒重新上货。")]
        [SerializeField] private float respawnSeconds = 16f;

        [Tooltip("一口回多少耐力（0…1，按冲刺条上限的比例）。另外每吃一份，耐力上限 +20 点（见 SRRole.staminaPerSnack）。")]
        [SerializeField] private float staminaRefill = 0.8f;

        [Tooltip("食物的模型：吃掉时藏起来。")]
        [SerializeField] private GameObject visual;

        private readonly NetworkVariable<bool> _taken = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private float _respawnAt;

        public int Kind => kind;
        public float EatRange => eatRange;
        public bool Taken => _taken.Value;

        /// <summary>最近的一块还没被吃掉的食物。</summary>
        public static SRFood Nearest(Vector3 position, float maxDistance)
        {
            SRFood best = null;
            float bestDistance = maxDistance;

            foreach (SRFood food in All)
            {
                if (food == null || food.Taken) continue;

                float d = Vector3.Distance(food.transform.position, position);
                if (d > bestDistance) continue;

                bestDistance = d;
                best = food;
            }

            return best;
        }

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            _taken.OnValueChanged += HandleTaken;
            Apply(_taken.Value);

            Debug.Log("[SR] 食物上线 " + name + " 位置 " + transform.position
                      + " kind=" + kind + " 已注册=" + All.Count);
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            _taken.OnValueChanged -= HandleTaken;
        }

        private void HandleTaken(bool previous, bool current) => Apply(current);

        private void Apply(bool taken)
        {
            if (visual != null) visual.SetActive(!taken);
        }

        /// <summary>服务器：这只老鼠开始偷吃。</summary>
        public void ServerEat(SRRole rat)
        {
            if (!IsServer || _taken.Value || rat == null) return;
            if (!rat.IsRat || rat.Caught) return;
            if (Vector3.Distance(rat.transform.position, transform.position) > eatRange + 0.8f) return;

            StartCoroutine(EatRoutine(rat));
        }

        private IEnumerator EatRoutine(SRRole rat)
        {
            // 嚼的这一秒多不能动 —— 这就是"偷吃"的风险：猫正好路过就完了。
            rat.ServerSetEating(true);
            yield return new WaitForSeconds(1.15f);
            rat.ServerSetEating(false);

            if (_taken.Value || rat == null || rat.Caught) yield break;

            _taken.Value = true;
            _respawnAt = Time.time + respawnSeconds;
            rat.ServerRefillStamina(staminaRefill);

            SRGame game = SRGame.Instance;
            if (game != null) game.ShowFoodEaten(rat.RoleLabel, kind);
        }

        private void Update()
        {
            if (!IsServer || !_taken.Value) return;
            if (Time.time < _respawnAt) return;

            _taken.Value = false;
        }
    }
}
