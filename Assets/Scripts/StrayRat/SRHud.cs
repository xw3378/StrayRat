// @role 全部界面：标题页、进局后的状态条（含街区小地图）、鬼魂聊天与报点、回合计分板。
//       视觉照 GameTwo 的标题页复刻：Kindly Crunch 手写体、黄字、橙色按钮、暗色遮罩。
// @calls SRGame SRRole SRRat SRCat SRMover NetBootstrap
// @tune UiScale:float:0.6-2:整体界面缩放（1 为 1080p 基准）
// @tune ToastSeconds:float:1-6:提示条停留时间（秒）

using System.Collections.Generic;
using MPBlocks.Core;
using Unity.Netcode;
using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// IMGUI 版界面，场景里放一个空物体挂上它就能用。
    ///
    /// 排版照 GameTwo 的标题页：手写体标题 + 一行副标题 + 细横线 + 三行说明 + 署名 + 橙色按钮。
    /// 字体是 GameTwo 用的 Kindly Crunch，只覆盖拉丁字符，所以界面文案统一用英文 ——
    /// 写中文进去会整片空白，且不报任何错。
    ///
    /// 这一版按设计文档的「共享状态」重排过：
    /// - 场上只显示<b>共享</b>的奶酪总数，个人得分留到回合结算才公布（老鼠之间要比，但不实时比）；
    /// - 右上角是两只老鼠的<b>生死状态</b>（FREE / GHOST），这是所有人都该知道的状态；
    /// - 只有鬼魂按 T 能打字，消息所有人都看得到 —— 聊天是「死亡换来的能力」。
    /// </summary>
    public sealed class SRHud : MonoBehaviour
    {
        [Header("Stray Rat")]
        [Tooltip("整体界面缩放，1 为 1080p 基准。")]
        [SerializeField] private float uiScale = 1f;

        [Tooltip("提示条停留时间（秒）。")]
        [SerializeField] private float toastSeconds = 2.4f;

        [Tooltip("联机地址输入框的默认值。")]
        [SerializeField] private string address = "127.0.0.1";

        // 参考图取色
        private static readonly Color Ink = new Color(0.95f, 0.93f, 0.86f);
        private static readonly Color InkDim = new Color(0.70f, 0.68f, 0.62f);
        private static readonly Color Accent = new Color(0.93f, 0.79f, 0.29f);
        private static readonly Color BtnFill = new Color(0.66f, 0.39f, 0.23f);
        private static readonly Color BtnHot = new Color(0.80f, 0.49f, 0.29f);
        private static readonly Color BarOn = new Color(0.47f, 0.60f, 0.35f);
        private static readonly Color BarOff = new Color(1f, 1f, 1f, 0.12f);
        private static readonly Color GhostTint = new Color(0.72f, 0.84f, 1f);

        // 街区的地面范围（米），小地图按这个投影。值来自 GameTwo 烘焙出来的场景。
        private static readonly Vector2 MapMin = new Vector2(-20f, -80f);
        private static readonly Vector2 MapMax = new Vector2(118f, 18f);

        // 街区的三块建筑（minX, minZ, maxX, maxZ）。小地图上没有参照物就只是几个孤零零的点，
        // 所以把主街那排店铺、住宅区、储物间画成浅色块，一眼能对上自己在哪一段。
        private static readonly Vector4[] Blocks =
        {
            new Vector4(-12.5f, 0.6f, 27.5f, 10.6f),    // 主街：6 栋连排店铺
            new Vector4(34f, -71f, 109f, -5f),          // 住宅区：16 栋
            new Vector4(28.3f, -24.7f, 33.7f, -19.3f),  // 储物间
        };

        private static readonly List<string> Toasts = new List<string>();
        private static float _toastUntil;
        private static string _lanIp;

        private struct ChatLine
        {
            public string Text;
            public float Until;
        }

        private static readonly List<ChatLine> Chats = new List<ChatLine>();

        private readonly Dictionary<string, GUIStyle> _styles = new Dictionary<string, GUIStyle>();

        // 小地图 / 雷达用的世界对象缓存：每 0.3 秒重建一次，避免每帧 FindObjectsOfType。
        private readonly List<SRRole> _roles = new List<SRRole>();
        private readonly List<SRCheese> _cheeses = new List<SRCheese>();
        private float _cacheAt;

        private NetBootstrap _bootstrap;
        private Font _font;
        private bool _lookReady;
        private float _roundEndAt;

        private enum LobbyView
        {
            Mode,
            Multi,
            Join,
        }

        private LobbyView _lobbyView = LobbyView.Mode;

        private float _ghostEndsAt;
        private bool _chatOpen;
        private string _chatText = string.Empty;
        private bool _focusChat;

        private Vector3 _markPosition;
        private string _markFrom = string.Empty;
        private float _markUntil;

        public static SRHud Instance { get; private set; }

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void Toast(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            Toasts.Add(message);
            if (Toasts.Count > 4) Toasts.RemoveAt(0);
            _toastUntil = Time.time + toastSeconds;
        }

        public void ShowRoundEnd(int winner)
        {
            // 谁赢已经在 SRGame.Winner 这个 NetworkVariable 里，HUD 直接读就行，
            // 这里只记「此刻回合结束」，用来数自动重开的倒计时。
            _roundEndAt = Time.time;
            _chatOpen = false;
        }

        // ── 网络事件回调（由 SRGame 的 ClientRpc 调用） ─────────────────
        public void OnRatCaught(ulong ratClientId, float ghostFor)
        {
            NetworkManager manager = NetworkManager.Singleton;
            bool mine = manager != null && manager.LocalClientId == ratClientId;

            if (mine)
            {
                _ghostEndsAt = Time.time + ghostFor;
                _chatOpen = false;
                _chatText = string.Empty;
                Toast("YOU ARE DEAD");
                return;
            }

            Toast("A RAT BECAME A GHOST");
        }

        public void OnRatRespawned(ulong ratClientId)
        {
            NetworkManager manager = NetworkManager.Singleton;
            bool mine = manager != null && manager.LocalClientId == ratClientId;

            if (mine)
            {
                _ghostEndsAt = 0f;
                _chatOpen = false;
                _chatText = string.Empty;
                Toast("YOU ARE BACK");
                return;
            }

            Toast("A RAT IS BACK");
        }

        public void PushChat(string senderLabel, string text)
        {
            Chats.Add(new ChatLine
            {
                Text = senderLabel + ": " + text,
                Until = Time.time + 10f,
            });

            if (Chats.Count > 6) Chats.RemoveAt(0);
        }

        public void OnGhostMark(Vector3 cheesePosition, string senderLabel)
        {
            _markPosition = cheesePosition;
            _markFrom = senderLabel;
            _markUntil = Time.time + 9f;
        }

        // ── 排版基础设施 ───────────────────────────────────────────────
        private void EnsureLook()
        {
            if (_lookReady) return;

            _font = Resources.Load<Font>("StrayRat/KindlyCrunch");
            if (_font == null)
            {
                // 字体没导进来时退回系统字体，英文照样能看清。
                string[] candidates = { "Arial", "Helvetica", "PingFang SC", "Hiragino Sans GB" };
                foreach (string name in candidates)
                {
                    _font = Font.CreateDynamicFontFromOSFont(name, 32);
                    if (_font != null) break;
                }
            }

            _lookReady = true;
        }

        private float K =>
            Mathf.Clamp((Screen.height / 1080f) * Mathf.Max(0.2f, uiScale), 0.45f, 3f);

        private GUIStyle Style(int size, Color color, TextAnchor anchor)
        {
            string key = size + "|" + (int)anchor + "|" + ColorUtility.ToHtmlStringRGBA(color);
            GUIStyle cached;
            if (_styles.TryGetValue(key, out cached)) return cached;

            var st = new GUIStyle
            {
                font = _font,
                fontSize = size,
                alignment = anchor,
                clipping = TextClipping.Overflow,
                wordWrap = false,
                richText = false,
            };
            st.normal.textColor = color;
            _styles[key] = st;
            return st;
        }

        /// <summary>写一行字，纵坐标用「顶部」而不是基线。</summary>
        private void Text(float cx, float top, string text, int size, Color color, TextAnchor anchor = TextAnchor.MiddleCenter)
        {
            if (string.IsNullOrEmpty(text)) return;

            GUIStyle st = Style(size, color, anchor);
            Vector2 sz = st.CalcSize(new GUIContent(text));
            float x = anchor == TextAnchor.MiddleCenter ? cx - sz.x * 0.5f
                    : anchor == TextAnchor.UpperRight ? cx - sz.x
                    : cx;
            GUI.Label(new Rect(x, top, sz.x + 2f, sz.y), text, st);
        }

        /// <summary>太长就自动缩字号，保证一行塞得进给定宽度。</summary>
        private void Fit(float cx, float top, string text, int prefer, Color color, float maxWidth)
        {
            int size = Mathf.Max(8, prefer);
            GUIStyle st;
            Vector2 sz;
            while (true)
            {
                st = Style(size, color, TextAnchor.MiddleCenter);
                sz = st.CalcSize(new GUIContent(text));
                if (sz.x <= maxWidth || size <= 8) break;
                size--;
            }
            GUI.Label(new Rect(cx - sz.x * 0.5f, top, sz.x + 2f, sz.y), text, st);
        }

        private void HLine(float cx, float y, float width, float height, Color color)
        {
            GUI.color = color;
            GUI.DrawTexture(new Rect(cx - width * 0.5f, y, width, height), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        private bool Block(Rect rect, string text, int size)
        {
            bool hot = rect.Contains(Event.current.mousePosition);

            GUI.color = hot ? BtnHot : BtnFill;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = Color.white;

            GUI.Label(rect, text, Style(size, new Color(0.97f, 0.95f, 0.89f), TextAnchor.MiddleCenter));

            // 透明按钮盖在上面接点击，底下的方块和字已经画好了。
            return GUI.Button(rect, GUIContent.none, GUIStyle.none);
        }

        private void SegBar(Rect rect, float value01, Color on)
        {
            const int Segments = 10;
            float gap = Mathf.Max(2f, rect.width * 0.008f);
            float sw = (rect.width - gap * (Segments - 1)) / Segments;
            int filled = Mathf.RoundToInt(Mathf.Clamp01(value01) * Segments);

            for (int i = 0; i < Segments; i++)
            {
                GUI.color = i < filled ? on : BarOff;
                GUI.DrawTexture(new Rect(rect.x + i * (sw + gap), rect.y, sw, rect.height), Texture2D.whiteTexture);
            }
            GUI.color = Color.white;
        }

        // ── 入口 ───────────────────────────────────────────────────────
        private void OnGUI()
        {
            EnsureLook();

            if (_bootstrap == null) _bootstrap = FindObjectOfType<NetBootstrap>();

            NetworkManager manager = NetworkManager.Singleton;
            if (_bootstrap == null || manager == null)
            {
                Text(16f, 16f, "NO NETBOOTSTRAP IN SCENE", Mathf.RoundToInt(20f * K), Ink, TextAnchor.UpperLeft);
                return;
            }

            if (!manager.IsListening)
            {
                DrawLobby(_bootstrap);
                return;
            }

            DrawGameHud();
        }

        // ── 标题页 ─────────────────────────────────────────────────────
        private void DrawLobby(NetBootstrap bootstrap)
        {
            float w = Screen.width;
            float h = Screen.height;
            float k = K;

            // 场景压暗，标题才立得起来
            GUI.color = new Color(0f, 0f, 0f, 0.58f);
            GUI.DrawTexture(new Rect(0f, 0f, w, h), Texture2D.whiteTexture);
            GUI.color = Color.white;

            // 字间距靠空格撑开（IMGUI 没有 letter spacing），这个字体的空格是有宽度的
            Text(w * 0.5f, h * 0.185f, "S T R A Y   R A T", Mathf.RoundToInt(140f * k), Accent);
            Text(w * 0.5f, h * 0.343f, "a residential block, after dark", Mathf.RoundToInt(40f * k), Accent);
            HLine(w * 0.5f, h * 0.398f, w * 0.62f, Mathf.Max(1f, 2f * k), Accent);

            int body = Mathf.RoundToInt(44f * k);
            float bodyW = w * 0.88f;
            Fit(w * 0.5f, h * 0.438f, "ONE CAT HUNTS TWO RATS ON ONE CITY BLOCK AFTER DARK.", body, Ink, bodyW);
            Fit(w * 0.5f, h * 0.487f, "THE RATS SMELL OUT THREE CHEESE AND COMPETE FOR THE MOST.", body, Ink, bodyW);
            Fit(w * 0.5f, h * 0.536f, "CAUGHT RATS BECOME GHOSTS THAT SCOUT FOR THE LIVING ONE.", body, Ink, bodyW);

            Text(w * 0.5f, h * 0.622f, "By Maile & Xinyuan", Mathf.RoundToInt(38f * k), Accent);

            switch (_lobbyView)
            {
                case LobbyView.Multi:
                    DrawHostJoinButtons(w, h, k);
                    break;
                case LobbyView.Join:
                    DrawJoinForm(bootstrap, w, h, k);
                    break;
                default:
                    DrawModeButtons(w, h, k);
                    break;
            }

            if (_lobbyView == LobbyView.Mode)
            {
                Text(w * 0.5f, h * 0.890f, "PICK A MODE TO BEGIN", Mathf.RoundToInt(30f * k), InkDim);
            }
            else
            {
                var back = new Rect(w * 0.5f - w * 0.09f, h * 0.880f, w * 0.18f, h * 0.052f);
                if (Block(back, "BACK", Mathf.RoundToInt(22f * k)))
                {
                    _lobbyView = LobbyView.Mode;
                }
            }
            Text(w * 0.028f, h * 0.952f, "STRAY RAT MULTIPLAYER, 3 PLAYERS", Mathf.RoundToInt(13f * k), new Color(1f, 1f, 1f, 0.32f), TextAnchor.UpperLeft);
        }

        private void DrawModeButtons(float w, float h, float k)
        {
            float cx = w * 0.5f;
            float bw = w * 0.32f;
            float gap = w * 0.04f;
            float bh = h * 0.092f;
            float y = h * 0.730f;
            int size = Mathf.RoundToInt(32f * k);

            var single = new Rect(cx - bw - gap * 0.5f, y, bw, bh);
            if (Block(single, "SINGLE PLAYER", size))
            {
                _bootstrap.StartServer();
            }

            var multi = new Rect(cx + gap * 0.5f, y, bw, bh);
            if (Block(multi, "MULTIPLAYER", size))
            {
                _lobbyView = LobbyView.Multi;
            }
        }

        private void DrawHostJoinButtons(float w, float h, float k)
        {
            float cx = w * 0.5f;
            float bw = w * 0.32f;
            float gap = w * 0.04f;
            float bh = h * 0.092f;
            float y = h * 0.730f;
            int size = Mathf.RoundToInt(32f * k);

            var host = new Rect(cx - bw - gap * 0.5f, y, bw, bh);
            if (Block(host, "HOST GAME", size))
            {
                _bootstrap.StartServer();
            }

            var join = new Rect(cx + gap * 0.5f, y, bw, bh);
            if (Block(join, "JOIN GAME", size))
            {
                _lobbyView = LobbyView.Join;
            }
        }

        private void DrawJoinForm(NetBootstrap bootstrap, float w, float h, float k)
        {
            Text(w * 0.5f, h * 0.650f, "JOIN A FRIEND'S GAME", Mathf.RoundToInt(26f * k), InkDim);

            if (string.IsNullOrEmpty(address))
            {
                string fallback = bootstrap.Config != null ? bootstrap.Config.DefaultAddress : "127.0.0.1";
                address = PlayerPrefs.GetString("sr_last_ip", fallback);
            }

            float fy = h * 0.712f;
            Text(w * 0.5f - 250f * k, fy + 12f * k, "ADDRESS", Mathf.RoundToInt(22f * k), InkDim, TextAnchor.UpperLeft);

            var fieldStyle = new GUIStyle(Style(Mathf.RoundToInt(26f * k), Ink, TextAnchor.MiddleLeft))
            {
                padding = new RectOffset(12, 12, 8, 8),
            };
            var field = new Rect(w * 0.5f - 130f * k, fy, 230f * k, 42f * k);
            GUI.color = new Color(1f, 1f, 1f, 0.08f);
            GUI.DrawTexture(field, Texture2D.whiteTexture);
            GUI.color = Color.white;
            address = GUI.TextField(field, address, 48, fieldStyle);

            var go = new Rect(w * 0.5f + 116f * k, fy, 134f * k, 42f * k);
            if (Block(go, "CONNECT", Mathf.RoundToInt(24f * k)))
            {
                string target = string.IsNullOrEmpty(address) ? "127.0.0.1" : address.Trim();
                PlayerPrefs.SetString("sr_last_ip", target);
                PlayerPrefs.Save();
                bootstrap.StartClient(target);
            }
        }

        // ── 游戏内 ─────────────────────────────────────────────────────
        private void DrawGameHud()
        {
            float w = Screen.width;
            float h = Screen.height;
            float k = K;

            SRGame game = SRGame.Instance;
            SRRole me = LocalRole();
            NetworkManager manager = NetworkManager.Singleton;

            RefreshWorldCache();

            int tiny = Mathf.RoundToInt(20f * k);
            int mid = Mathf.RoundToInt(24f * k);
            int big = Mathf.RoundToInt(46f * k);

            float x = w * 0.042f;
            float y = h * 0.045f;
            float rowGap = 28f * k;

            Text(x, y, "STRAY RAT", tiny, Accent, TextAnchor.UpperLeft);
            Text(x, y + rowGap, "CHEESE FOUND", tiny, InkDim, TextAnchor.UpperLeft);

            if (game != null)
            {
                // 共享状态：全队找齐了几块，跟谁找的无关。
                Text(x, y + rowGap + 24f * k, (game.TotalCheese - game.CheeseLeft) + "/" + game.TotalCheese, big, Accent, TextAnchor.UpperLeft);
            }

            float listY = y + rowGap + 24f * k + 56f * k;
            int online = manager != null && manager.IsListening ? manager.ConnectedClientsIds.Count : 0;
            Text(x, listY, "PLAYERS " + online + "/3", tiny, InkDim, TextAnchor.UpperLeft);

            // 耐力：照参考图的分段条
            if (me != null && me.HasRole)
            {
                float barY = listY + 32f * k;
                Text(x, barY, "STAMINA", tiny, InkDim, TextAnchor.UpperLeft);
                Text(x + 210f * k, barY, Mathf.RoundToInt(me.Stamina01 * 100f) + "/100", tiny, InkDim, TextAnchor.UpperRight);
                SegBar(new Rect(x, barY + 26f * k, 210f * k, 10f * k), me.Stamina01, BarOn);

                if (me.IsCat)
                {
                    var cat = me.GetComponent<SRCat>();
                    if (cat != null)
                    {
                        Text(x, barY + 46f * k, "CATCH IN " + cat.CatchCooldownRemaining.ToString("F1"), tiny, InkDim, TextAnchor.UpperLeft);
                    }
                }
                else if (me.IsRat)
                {
                    var ratComp = me.GetComponent<SRRat>();
                    if (ratComp != null)
                    {
                        Text(x, barY + 46f * k, "SNIFF IN " + ratComp.SmellCooldownRemaining.ToString("F1"), tiny, InkDim, TextAnchor.UpperLeft);
                    }
                }
            }

            // 小地图放右下：左侧留给聊天记录，中央留给鬼魂横幅，互不遮挡。
            DrawRadar(w - x - 220f * k, h - 300f * k, 220f * k, 156f * k, me, k);

            DrawRatStates(w - x, y, k, mid, me);
            DrawGhostMark(me, w, h, k);
            DrawGhostBanner(me, w, h, k);
            DrawChatInput(me, w, h, k);
            DrawChatLog(w, h, k);
            DrawKeyHints(me, w, h, k);

            DrawToasts(k);
            DrawRoundEnd(game, k);
        }

        /// <summary>右上角：两只老鼠的生死。这是「共享状态」，所以不做成个人分数。</summary>
        private void DrawRatStates(float right, float top, float k, int size, SRRole me)
        {
            int line = 0;
            foreach (SRRole role in _roles)
            {
                if (role == null || !role.IsRat) continue;

                bool ghost = role.Caught;
                string label = role.RoleLabel.ToUpperInvariant() + "  " + (ghost ? "GHOST" : "FREE");
                Color color = ghost ? GhostTint : Accent;

                Text(right, top + line * 32f * k, label, size, color, TextAnchor.UpperRight);
                line++;
            }

            if (me != null && me.IsCat)
            {
                Text(right, top + line * 32f * k, "YOU ARE THE CAT", Mathf.RoundToInt(18f * k), InkDim, TextAnchor.UpperRight);
                line++;
            }

            // 房主屏幕上显示自己的局域网地址：另外两个人要把它敲进标题页的 ADDRESS 输入框。
            // 不显示的话，房主得自己开终端敲 ipconfig 才知道该让朋友连什么。
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer)
            {
                int port = _bootstrap != null && _bootstrap.Config != null ? _bootstrap.Config.Port : 7777;
                Text(right, top + line * 32f * k, "HOST  " + LanIp(), Mathf.RoundToInt(16f * k),
                    new Color(InkDim.r, InkDim.g, InkDim.b, 0.9f), TextAnchor.UpperRight);
                Text(right, top + (line + 1) * 32f * k, "PORT  " + port, Mathf.RoundToInt(16f * k),
                    new Color(InkDim.r, InkDim.g, InkDim.b, 0.9f), TextAnchor.UpperRight);
            }
        }

        /// <summary>本机局域网 IPv4。房主把自己的地址念给另外两个人就行。</summary>
        private static string LanIp()
        {
            if (!string.IsNullOrEmpty(_lanIp)) return _lanIp;

            try
            {
                foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;

                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;

                        string s = ua.Address.ToString();
                        if (s.StartsWith("169.254")) continue;   // 自分配地址，连不通

                        _lanIp = s;
                        return s;
                    }
                }
            }
            catch
            {
                // 拿不到就用回环地址：本机三开仍然能用。
            }

            _lanIp = "127.0.0.1";
            return _lanIp;
        }

        /// <summary>街区小地图。奶酪所有人可见；另一只老鼠只对老鼠/鬼魂可见；猫不在图上（非对称信息）。</summary>
        private void DrawRadar(float x, float y, float w, float h, SRRole me, float k)
        {
            var rect = new Rect(x, y, w, h);

            GUI.color = new Color(0f, 0f, 0f, 0.52f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);

            GUI.color = new Color(Accent.r, Accent.g, Accent.b, 0.30f);
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, 1f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.x, rect.yMax - 1f, rect.width, 1f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.x, rect.y, 1f, rect.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.xMax - 1f, rect.y, 1f, rect.height), Texture2D.whiteTexture);
            GUI.color = Color.white;

            Text(x, y - 20f * k, "BLOCK", Mathf.RoundToInt(16f * k), InkDim, TextAnchor.UpperLeft);

            // 建筑轮廓
            GUI.color = new Color(Accent.r, Accent.g, Accent.b, 0.13f);
            foreach (Vector4 b in Blocks)
            {
                Vector2 a = ToRadar(new Vector3(b.x, 0f, b.y));
                Vector2 c = ToRadar(new Vector3(b.z, 0f, b.w));
                GUI.DrawTexture(new Rect(rect.x + Mathf.Min(a.x, c.x) * rect.width,
                                         rect.y + Mathf.Min(a.y, c.y) * rect.height,
                                         Mathf.Abs(c.x - a.x) * rect.width,
                                         Mathf.Abs(c.y - a.y) * rect.height), Texture2D.whiteTexture);
            }
            GUI.color = Color.white;

            // 奶酪
            foreach (SRCheese cheese in _cheeses)
            {
                if (cheese == null || cheese.Collected) continue;
                Dot(rect, ToRadar(cheese.transform.position), new Color(1f, 0.85f, 0.35f, 1f), 6f);
            }

            // 老鼠（含自己）：猫看不到老鼠的位置，这是它必须靠听的代价。
            if (me != null && me.IsRat)
            {
                foreach (SRRole role in _roles)
                {
                    if (role == null || !role.IsRat) continue;

                    bool self = role == me;
                    Color c = self
                        ? Color.white
                        : role.Caught ? new Color(0.72f, 0.84f, 1f, 0.55f) : new Color(0.55f, 0.85f, 0.55f, 0.9f);
                    Dot(rect, ToRadar(role.transform.position), c, self ? 8f : 6f);
                }
            }
            else if (me != null && me.IsCat)
            {
                Dot(rect, ToRadar(me.transform.position), new Color(0.9f, 0.45f, 0.35f, 1f), 8f);
            }

            GUI.color = Color.white;
        }

        private static Vector2 ToRadar(Vector3 world)
        {
            float u = Mathf.InverseLerp(MapMin.x, MapMax.x, world.x);
            float v = Mathf.InverseLerp(MapMin.y, MapMax.y, world.z);
            return new Vector2(u, 1f - v);
        }

        private void Dot(Rect r, Vector2 uv, Color color, float size)
        {
            GUI.color = color;
            GUI.DrawTexture(new Rect(r.x + uv.x * r.width - size * 0.5f,
                                     r.y + uv.y * r.height - size * 0.5f,
                                     size, size), Texture2D.whiteTexture);
        }

        /// <summary>鬼魂按 Q 报的点：一条方向 + 距离，只有活着的老鼠能用来找路。</summary>
        private void DrawGhostMark(SRRole me, float w, float h, float k)
        {
            if (Time.time > _markUntil) return;
            if (me == null || !me.IsRat) return;

            Vector3 delta = _markPosition - me.transform.position;
            float distance = delta.magnitude;
            float degrees = Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg;

            // 鬼魂自己看「已送达」，活着的同伴看「谁报的」——同一件事，两种视角。
            string head = me.Caught
                ? "MARKED AND SENT TO THE LIVING RAT"
                : _markFrom.ToUpperInvariant() + " MARKS A CHEESE";

            Text(w * 0.5f, h * 0.115f, head, Mathf.RoundToInt(22f * k), GhostTint);
            Text(w * 0.5f, h * 0.145f, Mathf.RoundToInt(distance) + " M  " + Compass(degrees), Mathf.RoundToInt(40f * k), Accent);
        }

        private static string Compass(float degrees)
        {
            string[] names = { "NORTH", "NORTH EAST", "EAST", "SOUTH EAST", "SOUTH", "SOUTH WEST", "WEST", "NORTH WEST" };
            int index = Mathf.RoundToInt(Mathf.Repeat(degrees, 360f) / 45f) % 8;
            return names[index];
        }

        private void DrawGhostBanner(SRRole me, float w, float h, float k)
        {
            if (me == null || !me.Caught) return;

            float left = _ghostEndsAt > 0f ? Mathf.Max(0f, _ghostEndsAt - Time.time) : 0f;

            var rect = new Rect(0f, h * 0.30f, w, 86f * k);
            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = Color.white;

            Text(w * 0.5f, rect.y + 10f * k, "YOU ARE A GHOST", Mathf.RoundToInt(36f * k), GhostTint);
            Text(w * 0.5f, rect.y + 52f * k,
                "T TO TALK  ·  Q TO MARK CHEESE  ·  BACK IN " + left.ToString("F0") + "s",
                Mathf.RoundToInt(22f * k), InkDim);
        }

        /// <summary>只有鬼魂能打开输入框；消息由服务器校验后再广播给所有人。</summary>
        private void DrawChatInput(SRRole me, float w, float h, float k)
        {
            bool canTalk = me != null && me.IsGhost;

            if (!canTalk)
            {
                _chatOpen = false;
                return;
            }

            if (!_chatOpen && Input.GetKeyDown(KeyCode.T))
            {
                _chatOpen = true;
                _chatText = string.Empty;
                _focusChat = true;
            }

            if (!_chatOpen) return;

            var rect = new Rect(w * 0.5f - 320f * k, h - 128f * k, 640f * k, 44f * k);

            GUI.color = new Color(0f, 0f, 0f, 0.72f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = new Color(GhostTint.r, GhostTint.g, GhostTint.b, 0.55f);
            GUI.DrawTexture(new Rect(rect.x, rect.yMax - 2f, rect.width, 2f), Texture2D.whiteTexture);
            GUI.color = Color.white;

            var fieldStyle = new GUIStyle(Style(Mathf.RoundToInt(24f * k), Ink, TextAnchor.MiddleLeft))
            {
                padding = new RectOffset(14, 14, 8, 8),
            };

            GUI.SetNextControlName("SRChatField");
            _chatText = GUI.TextField(rect, _chatText, 90, fieldStyle);

            if (_focusChat)
            {
                GUI.FocusControl("SRChatField");
                _focusChat = false;
            }

            Text(rect.x, rect.y - 26f * k, "TELL THE LIVING RAT WHAT YOU SEE  ·  ENTER TO SEND  ·  ESC TO CLOSE",
                Mathf.RoundToInt(18f * k), InkDim, TextAnchor.UpperLeft);

            Event e = Event.current;
            if (e.type != EventType.KeyDown) return;

            if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
            {
                SRGame game = SRGame.Instance;
                if (game != null && !string.IsNullOrEmpty(_chatText)) game.SubmitGhostMessage(_chatText);

                _chatText = string.Empty;
                _chatOpen = false;
                e.Use();
            }
            else if (e.keyCode == KeyCode.Escape)
            {
                _chatText = string.Empty;
                _chatOpen = false;
                e.Use();
            }
        }

        private void DrawChatLog(float w, float h, float k)
        {
            if (Chats.Count == 0) return;

            float x = w * 0.042f;
            float lineY = h * 0.80f;
            int size = Mathf.RoundToInt(22f * k);

            for (int i = Chats.Count - 1; i >= 0; i--)
            {
                if (Time.time > Chats[i].Until) continue;

                // 街区的画面很亮，手写体又细，垫一条暗底才读得清。
                GUIStyle st = Style(size, GhostTint, TextAnchor.UpperLeft);
                Vector2 sz = st.CalcSize(new GUIContent(Chats[i].Text));

                GUI.color = new Color(0f, 0f, 0f, 0.45f);
                GUI.DrawTexture(new Rect(x - 6f * k, lineY - 2f * k, sz.x + 12f * k, sz.y + 2f * k), Texture2D.whiteTexture);
                GUI.color = Color.white;

                GUI.Label(new Rect(x, lineY, sz.x + 2f, sz.y), Chats[i].Text, st);

                lineY -= 28f * k;
                if (lineY < h * 0.5f) break;
            }
        }

        private void DrawKeyHints(SRRole me, float w, float h, float k)
        {
            string keys;
            if (me == null)
            {
                keys = "WAITING FOR A ROLE";
            }
            else if (me.IsCat)
            {
                keys = "WASD move  ·  hold right mouse to look  ·  left click to catch  ·  shift to sprint";
            }
            else if (me.Caught)
            {
                keys = "WASD drift  ·  E levers  ·  R sniff  ·  Q mark cheese  ·  T talk";
            }
            else
            {
                keys = "WASD move  ·  hold right mouse to look  ·  E collect or pull  ·  R sniff  ·  shift to sprint";
            }

            Text(w * 0.5f, h - 48f * k, keys, Mathf.RoundToInt(20f * k), new Color(0.88f, 0.86f, 0.80f, 0.72f));
        }

        private void DrawToasts(float k)
        {
            if (Time.time > _toastUntil || Toasts.Count == 0) return;

            float y = Screen.height * 0.46f;
            for (int i = 0; i < Toasts.Count; i++)
            {
                Text(Screen.width * 0.5f, y + i * 28f * k, Toasts[i], Mathf.RoundToInt(24f * k), Ink);
            }
        }

        private void DrawRoundEnd(SRGame game, float k)
        {
            if (game == null || !game.Ended) return;

            float w = Screen.width;
            float h = Screen.height;

            GUI.color = new Color(0f, 0f, 0f, 0.66f);
            GUI.DrawTexture(new Rect(0f, h * 0.28f, w, h * 0.40f), Texture2D.whiteTexture);
            GUI.color = Color.white;

            string title;
            string reason;
            Color color;

            switch (game.Winner)
            {
                case SRGame.WinnerRats:
                    title = "THE RATS WIN";
                    reason = "ALL " + game.TotalCheese + " CHEESE FOUND";
                    color = Accent;
                    break;
                case SRGame.WinnerCat:
                    title = "THE CAT WINS";
                    reason = "BOTH RATS ARE GHOSTS";
                    color = new Color(0.9f, 0.45f, 0.35f);
                    break;
                default:
                    title = "ROUND ABANDONED";
                    reason = "A PLAYER LEFT";
                    color = InkDim;
                    break;
            }

            Text(w * 0.5f, h * 0.315f, title, Mathf.RoundToInt(64f * k), color);
            HLine(w * 0.5f, h * 0.415f, w * 0.22f, Mathf.Max(1f, 2f * k), color);
            Text(w * 0.5f, h * 0.435f, reason, Mathf.RoundToInt(26f * k), InkDim);

            // 个人奶酪数只在这里揭晓 —— 场上比的是共享目标，结算才比谁收得多。
            Text(w * 0.5f, h * 0.500f,
                "RAT A  " + game.ScoreA + "        RAT B  " + game.ScoreB,
                Mathf.RoundToInt(30f * k), Ink);

            if (game.ScoreA != game.ScoreB)
            {
                string best = game.ScoreA > game.ScoreB ? "RAT A" : "RAT B";
                Text(w * 0.5f, h * 0.548f, "MOST CHEESE: " + best, Mathf.RoundToInt(24f * k), Accent);
            }

            float left = Mathf.Max(0f, game.RestartSeconds - (Time.time - _roundEndAt));
            Text(w * 0.5f, h * 0.605f, left.ToString("F1") + " seconds to restart", Mathf.RoundToInt(24f * k), InkDim);
        }

        // ── 世界对象缓存 ───────────────────────────────────────────────
        private void RefreshWorldCache()
        {
            if (Time.time - _cacheAt < 0.3f) return;
            _cacheAt = Time.time;

            _roles.Clear();
            _roles.AddRange(FindObjectsOfType<SRRole>());

            _cheeses.Clear();
            _cheeses.AddRange(FindObjectsOfType<SRCheese>());
        }

        private static SRRole LocalRole()
        {
            var manager = NetworkManager.Singleton;
            if (manager == null || manager.LocalClient == null) return null;
            if (manager.LocalClient.PlayerObject == null) return null;

            return manager.LocalClient.PlayerObject.GetComponent<SRRole>();
        }
    }
}
