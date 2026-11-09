// @role 大厅相机：还没进局（场景里没有本机玩家对象）时提供唯一视角。
//       玩家预制体里的相机默认是关的，要等 spawn 才开，所以没有它 Game 视图就是
//       "No cameras rendering" —— 而开局按钮是 IMGUI，没相机时连面板都画不出来，直接死锁。
// @calls 无
// @tune 无

using Unity.Netcode;
using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 未进局时的视角。本机玩家对象一出现就关掉自己，把画面让给玩家相机 ——
    /// 两个相机同时启用会互相覆盖，看起来就是画面在抖。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class SRMenuCamera : MonoBehaviour
    {
        private Camera _camera;
        private AudioListener _listener;
        private bool _applied;

        private void Awake()
        {
            _camera = GetComponent<Camera>();
            _listener = GetComponent<AudioListener>();
        }

        private void Update()
        {
            bool hasOwnPlayer = false;
            NetworkManager manager = NetworkManager.Singleton;
            if (manager != null && manager.LocalClient != null)
            {
                hasOwnPlayer = manager.LocalClient.PlayerObject != null;
            }

            bool wantMenu = !hasOwnPlayer;
            if (_applied && _camera != null && _camera.enabled == wantMenu) return;

            _applied = true;
            if (_camera != null) _camera.enabled = wantMenu;
            if (_listener != null) _listener.enabled = wantMenu;
        }
    }
}
