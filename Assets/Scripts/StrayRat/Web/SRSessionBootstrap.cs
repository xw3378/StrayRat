#if UNITY_WEBGL && !UNITY_EDITOR
using System.Collections;
using MPBlocks.Core;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StrayRat.Web
{
    /// <summary>
    /// 网页版会话入口。
    ///
    /// 浏览器里没有命令行参数，NetBootstrap 原本靠 -mp-server / -mp-client 决定角色，
    /// 这里改成从 URL 读：
    ///
    ///   ?room=abc&amp;role=host   房主（先开的人）
    ///   ?room=abc               加入者
    ///   （没有 room）            走原本的标题页菜单
    ///
    /// 同时把 NetBootstrap 的传输层换成 WebSocket 版本。
    /// </summary>
    public static class SRSessionBootstrap
    {
        /// <summary>部署后把这里换成真实的中继地址，也可以在 URL 上用 relay= 覆盖。</summary>
        private const string FallbackRelay = "ws://127.0.0.1:8080";

        public static string RelayUrl { get; private set; }
        public static string Room { get; private set; }
        public static bool IsHost { get; private set; }
        public static bool HasRoom => !string.IsNullOrEmpty(Room);

        /// <summary>观察相机看谁：默认自己；<c>watch=remote</c> 看另一个玩家（验证别人屏幕上的模型）。</summary>
        public static string SpectateWatch { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Init()
        {
            Room = Query("room");
            IsHost = string.Equals(Query("role"), "host", System.StringComparison.OrdinalIgnoreCase);
            SpectateWatch = Query("watch");

            string relay = Query("relay");
            RelayUrl = string.IsNullOrEmpty(relay) ? DeriveRelay() : relay;

            // 注意：ws:// 配 https:// 页面会被浏览器当成混合内容拦掉，
            // 部署到正式域名时必须用 wss://。
            if (RelayUrl.StartsWith("ws://") && Application.absoluteURL.StartsWith("https://"))
            {
                Debug.LogError("[SRWS] 页面是 https，但中继配的是 ws://，浏览器会拦截。请改用 wss://");
            }

            // mpblocks v0.6.5 删掉了 NetBootstrap.TransportOverride 这个注入点：
            // 它在 Awake 里固定 AddComponent<UnityTransport>()，并把
            // NetworkConfig.NetworkTransport 指向那个组件。所以不能再"提前注册工厂"，
            // 只能等它的 Awake 跑完（= 场景加载完成，OnSceneLoaded）再把传输层换掉。
            SceneManager.sceneLoaded += OnSceneLoaded;

            Debug.Log($"[SRWS] room={Room} role={(IsHost ? "host" : "client")} relay={RelayUrl}");
        }

        private static bool _spectatorSpawned;
        private static bool _teleportSpawned;

        /// <summary>调试：?tp=&lt;点&gt; 出生即传送；?tpkey=1 打开 1..4 热键。用来检查下水道。</summary>
        private static void EnsureTeleport()
        {
            if (_teleportSpawned) return;

            string spot = Query("tp");
            bool keys = Query("tpkey") == "1";
            if (string.IsNullOrEmpty(spot) && !keys) return;

            _teleportSpawned = true;
            var go = new GameObject("SRDebugTeleport");
            go.AddComponent<SRDebugTeleport>().Configure(spot, keys);
            Debug.Log("[SRWS] 调试传送已挂载 tp=" + spot + " keys=" + keys);
        }

        /// <summary>
        /// 挂观察相机。必须等到场景加载之后 —— BeforeSceneLoad 阶段建的物体会被
        /// 场景加载直接销毁（DontDestroyOnLoad 也救不回来），表现就是「日志打了但相机没动」。
        /// </summary>
        private static void EnsureSpectator()
        {
            if (_spectatorSpawned) return;
            if (Query("spectate") != "1") return;

            _spectatorSpawned = true;
            var go = new GameObject("SRSpectator");
            go.AddComponent<SRSpectator>();
            Debug.Log("[SRWS] spectator 相机已挂载");
        }

        /// <summary>
        /// 没有 relay 参数时，从页面自己的地址推出同源中继。
        ///
        /// 入口页会显式带上 relay，但别人可能直接打开 game.html，
        /// 那时候如果退回写死的 127.0.0.1，就只有开发机能连上。
        /// 部署形态下静态页面和 /ws 是同一个进程同端口，所以同源推导永远是对的。
        /// </summary>
        private static string DeriveRelay()
        {
            string page = Application.absoluteURL;

            if (!string.IsNullOrEmpty(page) &&
                System.Uri.TryCreate(page, System.UriKind.Absolute, out var uri) &&
                !string.IsNullOrEmpty(uri.Host))
            {
                string scheme = uri.Scheme == "https" ? "wss" : "ws";
                return $"{scheme}://{uri.Authority}/ws";
            }

            return FallbackRelay;
        }

        /// <summary>
        /// 把 NetworkManager 的传输层换成 WebSocket 版本。
        ///
        /// 那个 UnityTransport 组件必须留着：v0.6.5 的 NetBootstrap.StartServer / StartClient
        /// 里写死了 <c>Manager.GetComponent&lt;UnityTransport&gt;().SetConnectionData(...)</c>，
        /// 删掉它会直接抛 NullReferenceException。它只是留在那里当占位，
        /// 真正收发字节的是 NetworkConfig.NetworkTransport 指向的 SRWebSocketTransport。
        /// </summary>
        private static void InstallTransport(NetworkManager manager)
        {
            if (manager == null)
            {
                Debug.LogError("[SRWS] 没有 NetworkManager，无法安装 WebSocket 传输层");
                return;
            }

            var transport = manager.GetComponent<SRWebSocketTransport>();
            if (transport == null)
            {
                transport = manager.gameObject.AddComponent<SRWebSocketTransport>();
            }

            transport.RelayUrl = RelayUrl;
            transport.Room = string.IsNullOrEmpty(Room) ? "default" : Room;
            transport.OnStatus += message => Debug.Log($"[SRWS] {message}");

            manager.NetworkConfig ??= new NetworkConfig();
            manager.NetworkConfig.NetworkTransport = transport;

            Debug.Log("[SRWS] 传输层已换成 WebSocket");
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!HasRoom) return;

            var bootstrap = Object.FindObjectOfType<NetBootstrap>();
            if (bootstrap == null)
            {
                Debug.LogError("[SRWS] 场景里没有 NetBootstrap，无法启动网络");
                return;
            }

            if (bootstrap.Manager != null && bootstrap.Manager.IsListening) return;

            InstallTransport(bootstrap.Manager);

            EnsureSpectator();
            EnsureTeleport();

            // 调试：?hostcat=1 让房主当猫，用来在浏览器里看猫的四肢动画。
            // 必须在开局分配角色之前设置，否则房主已经被定成 Rat A。
            if (Query("hostcat") == "1")
            {
                var game = Object.FindObjectOfType<SRGame>();
                if (game != null)
                {
                    game.DebugHostPlaysCat();
                    Debug.Log("[SRWS] hostcat=1：房主将扮演猫");
                }
                else
                {
                    Debug.LogWarning("[SRWS] 场景里没有 SRGame，hostcat 开关无效");
                }
            }

            var runner = bootstrap.gameObject.AddComponent<StartRunner>();
            runner.Init(bootstrap, IsHost);
        }

        /// <summary>
        /// NGO 在 Awake 里注册消息处理器，紧接着启动会让客户端拿到
        /// "ConnectionRequestMessage not present in the dictionary"，所以晚一帧。
        /// </summary>
        private sealed class StartRunner : MonoBehaviour
        {
            private NetBootstrap _bootstrap;
            private bool _host;

            public void Init(NetBootstrap bootstrap, bool host)
            {
                _bootstrap = bootstrap;
                _host = host;
            }

            private IEnumerator Start()
            {
                yield return null;
                yield return null;

                if (_bootstrap.Manager != null && _bootstrap.Manager.IsListening)
                {
                    Destroy(this);
                    yield break;
                }

                if (_host)
                {
                    Debug.Log("[SRWS] 以房主身份开局");
                    _bootstrap.StartServer();
                }
                else
                {
                    Debug.Log("[SRWS] 以加入者身份连接");
                    _bootstrap.StartClient(RelayUrl);
                }

                Destroy(this);
            }
        }

        private static string Query(string key)
        {
            string url = Application.absoluteURL;
            if (string.IsNullOrEmpty(url)) return string.Empty;

            int q = url.IndexOf('?');
            if (q < 0) return string.Empty;

            string query = url.Substring(q + 1);
            int hash = query.IndexOf('#');
            if (hash >= 0) query = query.Substring(0, hash);

            foreach (string pair in query.Split('&'))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                if (pair.Substring(0, eq) == key)
                {
                    return System.Uri.UnescapeDataString(pair.Substring(eq + 1));
                }
            }
            return string.Empty;
        }
    }
}
#endif
