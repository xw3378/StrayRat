#if UNITY_WEBGL && !UNITY_EDITOR
using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace StrayRat.Web
{
    /// <summary>
    /// 只在浏览器里用的调试传送。<c>?tp=sewerA</c> 出生就送过去，<c>?tpkey=1</c> 打开 1..4 热键：
    /// 1 井底、2 奶酪窝、3 奶酪 1 旁边、4 井盖上。
    ///
    /// 存在的理由：下水道在 3 米深的管子另一头，人工从出生点走过去要一分多钟，
    /// 而这类「地面下」的东西，唯一可靠的验收方式就是真的进到里面看一眼。
    /// 正常玩家不带 URL 参数就完全碰不到它。
    /// </summary>
    public sealed class SRDebugTeleport : MonoBehaviour
    {
        private string _initial;
        private bool _keys;

        public void Configure(string initial, bool keys)
        {
            _initial = initial;
            _keys = keys;
        }

        private IEnumerator Start()
        {
            // 等分角色 + 开局那一次 TeleportClientRpc 走完，否则会被出生点覆盖。
            yield return new WaitForSeconds(3.5f);

            if (!string.IsNullOrEmpty(_initial)) Move(_initial);
            if (!_keys) yield break;

            while (true)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1)) Move("sewerA");
                if (Input.GetKeyDown(KeyCode.Alpha2)) Move("stash");
                if (Input.GetKeyDown(KeyCode.Alpha3)) Move("cheese1");
                if (Input.GetKeyDown(KeyCode.Alpha4)) Move("manholeA");
                if (Input.GetKeyDown(KeyCode.Alpha5)) Move("market");
                if (Input.GetKeyDown(KeyCode.Alpha6)) Move("butcher");
                if (Input.GetKeyDown(KeyCode.Alpha7)) Move("steam");
                yield return null;
            }
        }

        private void Move(string spot)
        {
            NetworkManager manager = NetworkManager.Singleton;
            var player = manager != null && manager.LocalClient != null ? manager.LocalClient.PlayerObject : null;
            if (player == null)
            {
                Debug.LogWarning("[SRWS] 调试传送：本机还没有玩家对象");
                return;
            }

            Vector3 position;
            float yaw;

            switch (spot)
            {
                case "sewerA":
                    position = new Vector3(16f, -2.84f, 0.2f);
                    yaw = 270f;
                    break;
                case "stash":
                    position = new Vector3(41f, -2.62f, 2.2f);
                    yaw = 0f;
                    break;
                case "cheese1":
                    position = new Vector3(12.2f, 0.12f, -6.0f);
                    yaw = 180f;
                    break;
                case "manholeA":
                    position = new Vector3(16f, 0.12f, 1.8f);
                    yaw = 270f;
                    break;
                case "market":
                    // 超市门口：门在 x≈24.25、z=6.6
                    position = new Vector3(24.25f, 0.3f, 4.2f);
                    yaw = 0f;
                    break;
                case "butcher":
                    // 肉店门口：门在 x≈62.75、z=6.6
                    position = new Vector3(62.75f, 0.3f, 4.2f);
                    yaw = 0f;
                    break;
                case "steam":
                    // 站在井盖南边看蒸汽
                    position = new Vector3(16f, 0.3f, -3.2f);
                    yaw = 0f;
                    break;
                case "steamview":
                    // 从北侧人行道斜看井盖：避开路灯杆，汽柱落在对面深色立面上
                    position = new Vector3(13.9f, 0.3f, 4.7f);
                    yaw = 144f;
                    break;
                case "marketfood":
                    // 超市门口的通道正中：能看到两座蔬果台、吊牌、三排货架
                    position = new Vector3(24.25f, 0.3f, 7.75f);
                    yaw = 0f;
                    break;
                case "marketdeep":
                    // 超市左侧过道：木箱、货架端头、红柱都在这条线上
                    position = new Vector3(20.85f, 0.3f, 7.55f);
                    yaw = 0f;
                    break;
                case "marketcrate":
                    // 侧过道木箱正前方 0.65 米，面朝 -X，按 E 就能偷吃
                    position = new Vector3(21.25f, 0.3f, 9.86f);
                    yaw = 270f;
                    break;
                case "butcherfood":
                    // 肉店柜台前
                    position = new Vector3(62.75f, 0.3f, 8.4f);
                    yaw = 0f;
                    break;
                default:
                    return;
            }

            var mover = player.GetComponent<SRMover>();
            if (mover != null) mover.TeleportLocal(position, Quaternion.Euler(0f, yaw, 0f));

            Debug.Log("[SRWS] debug tp → " + spot + " " + position);
        }
    }
}
#endif
