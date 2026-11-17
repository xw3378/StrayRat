#if UNITY_WEBGL && !UNITY_EDITOR
using Unity.Netcode;
using UnityEngine;

namespace StrayRat.Web
{
    /// <summary>
    /// 调试用：URL 带 <c>?spectate=1</c> 时，把玩家自己的第一人称相机拉到角色正后方，
    /// 用来在浏览器里肉眼确认老鼠 / 猫的模型和四肢动画。
    ///
    /// 为什么不写在 LateUpdate：SRMover 也在 LateUpdate 里改「眼」的 localPosition，
    /// 两个脚本谁先谁后没有保证 —— 实测被 SRMover 覆盖，相机一直停在头里朝下看地面。
    /// 这里挂到 <c>Camera.onPreCull</c>（晚于全部 LateUpdate、早于视锥剔除），
    /// 保证这一刻写进去的位姿不会再被别处改掉。
    ///
    /// 正常玩家不会走到这里 —— 没有 <c>spectate=1</c> 就不挂载。
    /// </summary>
    public sealed class SRSpectator : MonoBehaviour
    {
        private Camera _cam;
        private Transform _target;

        // 角色只有 34 公分高：1.1 米外、抬高 30 公分，正好把整只老鼠收进画面中心。
        private float _dist = 1.1f;
        private float _height = 0.30f;
        private float _lookAtY = 0.14f;

        private float _logTimer;

        private void OnEnable()
        {
            Camera.onPreCull += HandlePreCull;
        }

        private void OnDisable()
        {
            Camera.onPreCull -= HandlePreCull;
        }

        private void HandlePreCull(Camera cam)
        {
            if (!Resolve()) return;
            if (cam == null || cam != _cam) return;

            // 只有看自己时才需要把被 SRRole 藏起来的本体打开；别人的身体本来就是显示的。
            if (!_remote) ShowOwnBody();

            // 正后方：yaw 180 直接对准角色背后，模型一定在画面中心。
            Quaternion rot = Quaternion.Euler(0f, 180f, 0f);
            Vector3 offset = rot * new Vector3(0f, 0f, -_dist);

            _cam.transform.position = _target.position + Vector3.up * _height + offset;
            _cam.transform.LookAt(_target.position + Vector3.up * _lookAtY);
            _cam.fieldOfView = 45f;
            _cam.nearClipPlane = 0.02f;

            // 一秒打一行，方便从控制台确认「相机真的在角色身后」而不是又被拽回头里。
            _logTimer -= Time.unscaledDeltaTime;
            if (_logTimer <= 0f)
            {
                _logTimer = 1f;
                Debug.Log("[SRWS] spectator cam=" + _cam.transform.position.ToString("F2")
                          + " target=" + _target.position.ToString("F2")
                          + " dist=" + Vector3.Distance(_cam.transform.position, _target.position).ToString("F2"));
                DumpRig();
            }
        }

        private bool _dumped;

        /// <summary>
        /// 一次性把角色身上所有 Renderer 的真实状态打出来：
        /// 能不能画、包围盒在哪、mesh 有多少顶点、蒙皮有几根骨、Avatar 有效没。
        /// 「看不见模型」这种问题靠猜没用，只有这几个数能定位。
        /// </summary>
        private void DumpRig()
        {
            if (_dumped) return;
            _dumped = true;

            var sb = new System.Text.StringBuilder();
            sb.Append("[SRWS] rig dump root=").Append(_target.name)
              .Append(" pos=").Append(_target.position.ToString("F3"))
              .Append(" lossyScale=").Append(_target.lossyScale.ToString("F2")).Append('\n');

            foreach (Renderer r in _target.GetComponentsInChildren<Renderer>(true))
            {
                sb.Append("  ").Append(RelPath(r.transform))
                  .Append(" on=").Append(r.enabled ? 1 : 0)
                  .Append(" vis=").Append(r.isVisible ? 1 : 0)
                  .Append(" bpos=").Append(r.bounds.center.ToString("F2"))
                  .Append(" bsize=").Append(r.bounds.size.ToString("F2"));

                if (r is SkinnedMeshRenderer smr)
                {
                    Mesh m = smr.sharedMesh;
                    sb.Append(" mesh=").Append(m != null ? m.name : "NULL")
                      .Append(" v=").Append(m != null ? m.vertexCount : -1)
                      .Append(" bones=").Append(smr.bones != null ? smr.bones.Length : 0)
                      .Append(" root=").Append(smr.rootBone != null ? smr.rootBone.name : "NULL");
                }

                sb.Append(" mat=").Append(r.sharedMaterial != null ? r.sharedMaterial.shader.name : "NULL")
                  .Append('\n');
            }

            Animator anim = _target.GetComponentInChildren<Animator>(true);
            if (anim != null)
            {
                sb.Append("  animator avatar=")
                  .Append(anim.avatar == null ? "NULL" : (anim.avatar.isValid ? "valid" : "INVALID"))
                  .Append(" ctrl=").Append(anim.runtimeAnimatorController != null ? anim.runtimeAnimatorController.name : "NULL")
                  .Append(" speed=").Append(anim.speed.ToString("F2"))
                  .Append(" enabled=").Append(anim.enabled ? 1 : 0)
                  .Append('\n');
            }

            Debug.Log(sb.ToString());
        }

        private string RelPath(Transform t)
        {
            string s = t.name;
            while (t.parent != null && t.parent != _target)
            {
                t = t.parent;
                s = t.name + "/" + s;
            }
            return s;
        }

        private bool Resolve()
        {
            bool wantRemote = SRSessionBootstrap.SpectateWatch == "remote";

            // 相机永远是「我自己」那一台：别人的相机在 SRMover 里被 enabled = IsOwner 关掉了，
            // 挂在它上面的 onPreCull 根本不会触发，画面会一直停在自己的第一人称。
            if (_cam == null)
            {
                foreach (SRRole role in FindObjectsOfType<SRRole>())
                {
                    var nb = role.GetComponent<NetworkBehaviour>();
                    if (nb == null || !nb.IsOwner) continue;

                    _cam = role.GetComponentInChildren<Camera>(true);
                    break;
                }
            }

            if (_target == null)
            {
                foreach (SRRole role in FindObjectsOfType<SRRole>())
                {
                    var nb = role.GetComponent<NetworkBehaviour>();
                    if (nb == null) continue;

                    // watch=remote 时盯别人：这是「别人屏幕上我的模型长什么样」的唯一验证方式。
                    bool match = wantRemote
                        ? (!nb.IsOwner && role.HasRole)
                        : nb.IsOwner;
                    if (!match) continue;

                    _target = role.transform;
                    _role = role;
                    _remote = wantRemote;
                    CacheBodies();
                    break;
                }
            }

            return _cam != null && _target != null;
        }

        private SRRole _role;
        private bool _remote;
        private GameObject _ratBody;
        private GameObject _catBody;

        private void CacheBodies()
        {
            foreach (Transform child in _target)
            {
                if (child.name == "RatBody") _ratBody = child.gameObject;
                else if (child.name == "CatBody") _catBody = child.gameObject;
            }
        }

        /// <summary>
        /// SRRole.ApplyRole 对拥有者会把自己身体 SetActive(false)（第一人称不该看到自己的模型，
        /// 否则相机正好卡在脑袋里）。旁观相机必须把它打开，否则盯着的就是一团空气。
        /// 每帧检查一次，因为变身（老鼠 ↔ 猫）会重新走一遍 ApplyRole 把身体再藏起来。
        /// </summary>
        private void ShowOwnBody()
        {
            if (_role == null) return;

            bool isCat = _role.IsCat;
            GameObject want = isCat ? _catBody : _ratBody;
            GameObject other = isCat ? _ratBody : _catBody;

            if (want != null && !want.activeSelf) want.SetActive(true);
            if (other != null && other.activeSelf) other.SetActive(false);
        }
    }
}
#endif
