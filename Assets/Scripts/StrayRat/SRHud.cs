// @role 全部界面：标题页、进局后的状态条、鬼魂聊天与报点、回合计分板。
//       视觉照 GameTwo 的标题页复刻：Kindly Crunch 手写体、黄字、橙色按钮、暗色遮罩。
//       交互提示（E 下井 / 存奶酪 / 吃……）是顶部任务框下面单独的一块暗底提示（左对齐），同一行右侧是老鼠的嗅 / 吱冷却（右对齐，一直显示），鬼魂报点再排在它下面（刚出现时闪三下）；聊天仍在左下、刚到时闪三下；
//       老鼠吱一声时右下角弹出原来那种街区小地图：所有人都能看到吱的那只老鼠（实时位置），外加自己的位置；停 2 秒、闪一下就消失。
//       联机每回合开始前：按角色显示操作说明 + READY 按钮和每个人的 READY 状态。刚变成鬼魂：红色闪完后弹出鬼魂操作说明，点 GOT IT 关掉。
//       自己是鬼魂时屏幕四周一圈白色暗角（中间不再蒙白雾）。猫不显示鬼魂聊天。
// @calls SRGame SRRole SRRat SRCat SRMover SRSpill NetBootstrap
// @tune UiScale:float:0.6-2:整体界面缩放（1 为 1080p 基准）
// @tune ToastSeconds:float:1-6:没有顶部任务框时（还没分到角色）屏幕中间提示条的停留时间（秒）
// @tune AlertSeconds:float:1-12:提示在顶部任务框里闪现、停留多久再恢复成任务（秒）
// @tune SqueakMapSeconds:float:0.5-6:吱一声后小地图稳定显示多久（秒），之后闪一下（约 0.45 秒）消失

using System.Collections.Generic;
using MPBlocks.Core;
using MPBlocks.Gameplay;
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

        [Tooltip("没有顶部任务框时，屏幕中间提示条的停留时间（秒）。")]
        [SerializeField] private float toastSeconds = 2.4f;

        [Tooltip("提示在顶部任务框里停留多久再恢复成任务（秒）。")]
        [SerializeField] private float alertSeconds = 6f;

        [Tooltip("吱一声后小地图稳定显示多久（秒），之后闪一会儿再消失。")]
        [SerializeField] private float squeakMapSeconds = 2f;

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
        private static readonly Color HpOn = new Color(0.86f, 0.36f, 0.30f);
        private static readonly Color Danger = new Color(1.0f, 0.42f, 0.30f);

        private struct ToastLine
        {
            public string Text;
            public float Born;
        }

        private static readonly List<ToastLine> Toasts = new List<ToastLine>();

        // 这一帧的交互提示（E 下井 / 存奶酪 / 吃……）：不再单独画一块，并进顶部任务框里。
        private string _promptText;
        private Color _promptColor;
        private int _promptSize;

        /// <summary>提示刚出现时闪三下（1.2 秒），快到时间时淡出。和任务框的 ALERT 闪法一样。</summary>
        private static float FlashAlpha(float born, float until)
        {
            float t = Time.time - born;
            float flash = t < 1.2f
                ? 0.35f + 0.65f * (0.5f + 0.5f * Mathf.Cos(t * Mathf.PI * 2f * 2.5f))
                : 0.35f;
            return flash * Mathf.Clamp01((until - Time.time) / 0.5f);
        }
        private static float _toastUntil;

        /// <summary>提示的种类，决定顶部任务框闪什么颜色。</summary>
        public enum AlertKind { Info, Danger, Good, Spill }

        private static readonly Color GoodTint = new Color(0.55f, 0.88f, 0.48f);

        // 顶部任务框里的提示：最新的一条顶掉旧的。
        private static string _alertText;
        private static Color _alertColor;
        private static float _alertStart;
        private static float _alertUntil;
        private bool _guideDrawn;

        // 自己被抓的那一刻：任务框先闪红 GhostIntroSeconds 秒，再褪成鬼魂的白色。
        private static float _caughtAt = -100f;
        private const float GhostIntroSeconds = 2f;
        private const float GhostFadeSeconds = 0.6f;
        private static readonly Color GhostWhite = new Color(0.95f, 0.97f, 1f);
        private static string _lanIp;

        private struct ChatLine
        {
            public string Text;
            public float Born;
            public float Until;
            public Color Tint;
        }

        // 鬼魂聊天发给谁：RAT / CAT / BOTH。记住上一次的选择（这一局里一直有效）。
        private static int _chatTarget = SRGame.ChatToRat;
        private static readonly string[] ChatTargetNames = { "RAT", "CAT", "BOTH" };

        private static Color ChatTargetColor(int target) =>
            target == SRGame.ChatToCat ? Danger : target == SRGame.ChatToBoth ? Accent : GhostTint;

        private static readonly List<ChatLine> Chats = new List<ChatLine>();

        private readonly Dictionary<string, GUIStyle> _styles = new Dictionary<string, GUIStyle>();

        // 界面用的世界对象缓存：每 0.3 秒重建一次，避免每帧 FindObjectsOfType。
        private readonly List<SRRole> _roles = new List<SRRole>();
        private readonly List<SRCheese> _cheeses = new List<SRCheese>();
        private float _cacheAt;

        private NetBootstrap _bootstrap;
        private Font _font;      // 标题字体（Matcha Style，退回 KindlyCrunch）
        private Font _bodyFont;  // 正文字体（Cheese Milky）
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

        /// <summary>鬼魂的输入框开着：这时候左键 / 按键不该触发游戏操作。</summary>
        public bool ChatOpen => _chatOpen;

        // 鬼魂操作说明：这一回合点过 GOT IT 就不再弹；不是鬼魂了（新回合 / 重生）就重置。
        private bool _ghostHelpDismissed;

        /// <summary>鬼魂操作说明正开着（红色「YOU WERE CAUGHT」闪完之后、点 GOT IT 之前）。</summary>
        public bool GhostHelpOpen
        {
            get
            {
                if (_ghostHelpDismissed) return false;
                SRRole me = LocalRole();
                if (me == null || !me.IsGhost) return false;
                SRGame game = SRGame.Instance;
                if (game != null && game.Ended) return false;
                return Time.time - _caughtAt >= GhostIntroSeconds;
            }
        }

        /// <summary>联机开局前还在等 READY。</summary>
        public static bool WaitingForReady
        {
            get
            {
                SRGame game = SRGame.Instance;
                return game != null && game.IsSpawned && game.WaitingReady;
            }
        }

        /// <summary>这时候按键 / 鼠标不该变成游戏操作：在打字、在看鬼魂说明、或者还在开局前的 READY 页。</summary>
        public bool BlocksGameInput => _chatOpen || GhostHelpOpen || WaitingForReady;

        // ── 一次性教学提示（屏幕正中）：按过一次 R 就再也不出现，直到关掉游戏 ──
        // 每个操作一把钥匙。做过一次（不管成没成功）就记下来，之后那块提示不再出现 —— 只记在内存里，关掉游戏就忘。
        public const string TutLook = "look", TutSniff = "sniff", TutPickup = "pickup", TutManhole = "manhole",
            TutStore = "store", TutClimb = "climb", TutEat = "eat", TutLever = "lever", TutSpill = "spill",
            TutSprint = "sprint", TutSqueak = "squeak", TutPounce = "pounce";

        private static readonly HashSet<string> Taught = new HashSet<string>();

        /// <summary>这台机器上的玩家已经做过这个操作了（SRRat / SRCat 在按键时写；其余的由 HUD 看状态变化判断）。</summary>
        public static void MarkTaught(string key) => Taught.Add(key);

        private bool _tutWasCarrying;
        private bool _tutWasInside;

        // ── 吱一声的小地图（雷达） ──
        private struct Blip
        {
            public Vector3 Pos;
            public string Label;
            public bool Ghost;
            public bool Self;
            public bool Squeaker;
            public bool Cat;
        }

        private readonly List<Blip> _blips = new List<Blip>();
        private float _squeakAt = -100f;
        private string _squeakFrom = string.Empty;
        private string _squeakKind = "SQUEAK";   // 小地图标题前半：SQUEAK / CANS / PIGEONS
        private ulong _squeakerId = ulong.MaxValue;
        private Vector3 _squeakPos;

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// 发一条提示。进局后它在顶部任务框里闪一下颜色、替换任务文字，停 alertSeconds 秒后恢复；
        /// 还没分到角色（看不到任务框）时，退回屏幕中间的提示条。seconds &gt; 0 时用它代替默认时长。
        /// </summary>
        public void Toast(string message, AlertKind kind = AlertKind.Info, float seconds = -1f)
        {
            if (string.IsNullOrEmpty(message)) return;
            Toasts.Add(new ToastLine { Text = message, Born = Time.time });
            if (Toasts.Count > 4) Toasts.RemoveAt(0);
            _toastUntil = Time.time + toastSeconds;

            _alertText = message;
            _alertColor = ColorFor(kind);
            _alertStart = Time.time;
            _alertUntil = Time.time + (seconds > 0f ? seconds : alertSeconds);
        }

        private static Color ColorFor(AlertKind kind)
        {
            switch (kind)
            {
                case AlertKind.Danger: return Danger;
                case AlertKind.Good: return GoodTint;
                case AlertKind.Spill: return SRSpill.SpillGreen;
                default: return Accent;
            }
        }

        // 黑场：传送、重生这类硬切用。画在 OnGUI 的最后，盖在所有界面之上。
        private static float _fadeUntil;
        private static float _fadeSeconds = 1f;

        /// <summary>闪一下黑，seconds 秒内从全黑褪回正常。</summary>
        public static void Fade(float seconds)
        {
            _fadeSeconds = Mathf.Max(0.05f, seconds);
            _fadeUntil = Time.time + _fadeSeconds;
        }

        private static float FadeAlpha()
        {
            float left = _fadeUntil - Time.time;
            if (left <= 0f) return 0f;

            return Mathf.Clamp01(left / _fadeSeconds);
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
                _ghostEndsAt = ghostFor > 0f ? Time.time + ghostFor : 0f;
                _chatOpen = false;
                _chatText = string.Empty;
                // 不发普通提示：任务框自己会闪红「YOU WERE CAUGHT」再变成鬼魂任务。
                _caughtAt = Time.time;
                _alertUntil = 0f;
                return;
            }

            Toast("A RAT BECAME A GHOST", AlertKind.Danger);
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
                Toast("YOU ARE BACK", AlertKind.Good);
                return;
            }

            Toast("A RAT IS BACK", AlertKind.Good);
        }

        public void PushChat(string senderLabel, string text, int target = SRGame.ChatToRat)
        {
            // 谁收得到由服务器决定（鬼魂自己选 RAT / CAT / BOTH），这里只负责显示：
            // 发消息的鬼魂自己看到「YOU TO CAT: …」（颜色跟收件人走，知道自己发给了谁）；
            // 其他人一律只看到「GHOST: …」、淡蓝色 —— 收到的人看不出这条还发给了谁，所以骗猫和真话看起来一样。
            SRRole me = LocalRole();
            bool mine = me != null && string.Equals(me.RoleLabel, senderLabel, System.StringComparison.OrdinalIgnoreCase);

            Chats.Add(new ChatLine
            {
                Text = mine ? "YOU TO " + SRGame.ChatTargetLabel(target) + ":  " + text : "GHOST:  " + text,
                Born = Time.time,
                Until = Time.time + 10f,
                Tint = mine ? ChatTargetColor(target) : GhostTint,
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

            // 标题 / 大标题用 Matcha Style；没导进来就退回原来的 KindlyCrunch
            _font = Resources.Load<Font>("StrayRat/MatchaStyle");
            if (_font == null) _font = Resources.Load<Font>("StrayRat/KindlyCrunch");
            // 正文用 Cheese Milky；没导进来就跟着标题字体走，别让界面变空白
            _bodyFont = Resources.Load<Font>("StrayRat/CheeseMilky");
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

            if (_bodyFont == null) _bodyFont = _font;

            _lookReady = true;
        }

        private float K =>
            Mathf.Clamp((Screen.height / 1080f) * Mathf.Max(0.2f, uiScale), 0.45f, 3f);

        /// <summary>正文字体。界面上绝大多数文字都走这里。</summary>
        private GUIStyle Style(int size, Color color, TextAnchor anchor)
        {
            return StyleWith(false, size, color, anchor);
        }

        /// <summary>标题字体：标题页（STRAY RAT / 副标题 / 署名）、READY 屏标题、YOU'RE A GHOST、单人关卡面板、回合结果。</summary>
        private GUIStyle StyleTitle(int size, Color color, TextAnchor anchor)
        {
            return StyleWith(true, size, color, anchor);
        }

        private GUIStyle StyleWith(bool title, int size, Color color, TextAnchor anchor)
        {
            // key 里必须带上字体，否则同字号同色的标题和正文会互相复用样式
            string key = (title ? "t|" : "b|") + size + "|" + (int)anchor + "|" + ColorUtility.ToHtmlStringRGBA(color);
            GUIStyle cached;
            if (_styles.TryGetValue(key, out cached)) return cached;

            var st = new GUIStyle
            {
                font = title ? _font : _bodyFont,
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

        /// <summary>写一行正文，纵坐标用「顶部」而不是基线。</summary>
        private void Text(float cx, float top, string text, int size, Color color, TextAnchor anchor = TextAnchor.MiddleCenter)
        {
            DrawText(false, cx, top, text, size, color, anchor);
        }

        /// <summary>写一行标题（Matcha Style），用法跟 Text 一样。</summary>
        private void TextTitle(float cx, float top, string text, int size, Color color, TextAnchor anchor = TextAnchor.MiddleCenter)
        {
            DrawText(true, cx, top, text, size, color, anchor);
        }

        private void DrawText(bool title, float cx, float top, string text, int size, Color color, TextAnchor anchor)
        {
            if (string.IsNullOrEmpty(text)) return;

            GUIStyle st = title ? StyleTitle(size, color, anchor) : Style(size, color, anchor);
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
            DrawHud();

            // 黑场画在最上面：它要盖住 HUD，而不是被 HUD 盖住。
            float alpha = FadeAlpha();
            if (alpha <= 0f) return;

            GUI.color = new Color(0f, 0f, 0f, alpha);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        private void DrawHud()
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
            TextTitle(w * 0.5f, h * 0.185f, "S T R A Y   R A T", Mathf.RoundToInt(140f * k), Accent);
            TextTitle(w * 0.5f, h * 0.343f, "a residential block, after dark", Mathf.RoundToInt(40f * k), Accent);
            HLine(w * 0.5f, h * 0.398f, w * 0.62f, Mathf.Max(1f, 2f * k), Accent);

            int body = Mathf.RoundToInt(44f * k);
            float bodyW = w * 0.88f;
            Fit(w * 0.5f, h * 0.438f, "ONE CAT HUNTS TWO RATS ON ONE CITY BLOCK AFTER DARK.", body, Ink, bodyW);
            Fit(w * 0.5f, h * 0.487f, "THE RATS SMELL OUT CHEESE  ·  MORE OF IT EVERY ROUND.", body, Ink, bodyW);
            Fit(w * 0.5f, h * 0.536f, "CAUGHT RATS BECOME GHOSTS THAT SCOUT FOR THE LIVING ONE.", body, Ink, bodyW);

            TextTitle(w * 0.5f, h * 0.622f, "By Maile & Xinyuan", Mathf.RoundToInt(38f * k), Accent);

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
                // 单人：开局会放出猫 bot，拉杆留在门前两侧。
                SRGame.SinglePlayerRequested = true;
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
                SRGame.SinglePlayerRequested = false;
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
            // 往下挪：0.650 会和上面的署名（0.622）叠在一起。
            Text(w * 0.5f, h * 0.700f, "JOIN A FRIEND'S GAME", Mathf.RoundToInt(26f * k), InkDim);

            if (string.IsNullOrEmpty(address))
            {
                string fallback = bootstrap.Config != null ? bootstrap.Config.DefaultAddress : "127.0.0.1";
                address = PlayerPrefs.GetString("sr_last_ip", fallback);
            }

            float fy = h * 0.760f;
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
                SRGame.SinglePlayerRequested = false;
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
            WarnIfGameMissing(game, me);

            // 自己变成鬼魂：第一人称看不到自己的身体，所以整个画面蒙一层很淡的白雾，
            // 四周再压一圈稍浓的白边。先画它，其余界面文字都盖在上面。
            DrawGhostHaze(me, w, h, k);
            _guideDrawn = false;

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
            SRLevelDirector levels = SRLevelDirector.Instance;
            bool inLevels = levels != null && levels.Active;
            if (inLevels)
            {
                // 单人关卡：这一行换成「第几关」+ 血条（耐力条往下挪一格）。
                Text(x, listY, levels.LevelLabel, tiny, Accent, TextAnchor.UpperLeft);
                float hpY = listY + 32f * k;
                Text(x, hpY, "HEALTH", tiny, InkDim, TextAnchor.UpperLeft);
                Text(x + 210f * k, hpY, levels.Hp + "/" + levels.MaxHp, tiny, InkDim, TextAnchor.UpperRight);
                SegBar(new Rect(x, hpY + 26f * k, 210f * k, 10f * k), levels.Hp / (float)Mathf.Max(1, levels.MaxHp), HpOn);
                listY = hpY + 44f * k;
            }
            else
            {
                int online = manager != null && manager.IsListening ? manager.ConnectedClientsIds.Count : 0;
                Text(x, listY, "PLAYERS " + online + "/3", tiny, InkDim, TextAnchor.UpperLeft);
            }

            // 耐力：照参考图的分段条
            if (me != null && me.HasRole)
            {
                float barY = listY + 32f * k;
                Text(x, barY, "STAMINA", tiny, InkDim, TextAnchor.UpperLeft);
                // 上限会随吃东西长（每份 +20 点），所以右边写「当前 / 上限」两个数。
                Text(x + 210f * k, barY, me.StaminaPoints + "/" + me.StaminaMaxPoints, tiny,
                    me.StaminaMaxPoints > 100 ? BarOn : InkDim, TextAnchor.UpperRight);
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
                    // 嗅 / 吱的冷却不在左栏了：挪到顶部交互提示那一行的右侧（见 DrawAbilityRow）。
                    // 手里有绿黏液：左栏多一行，提醒随时能按 F。
                    if (me.HasSpill)
                    {
                        Text(x, barY + 46f * k, "GREEN SPILL  ·  PRESS F", tiny, SRSpill.SpillGreen, TextAnchor.UpperLeft);
                    }
                }
            }

            DrawRatStates(w - x, y, k, mid, me);

            DrawChatInput(me, w, h, k);
            DrawChatLog(w, h, k);
            // 交互提示和鬼魂报点不单独画：先收集起来，DrawGuide 把它们并进顶部任务框。
            _promptText = null;
            DrawSewerPrompts(me, w, h, k);

            // 交互提示单独一块，放在顶部任务框（h*0.035 起、高 92k）正下方；鬼魂报点再往下排。
            // 同一行：左边是交互提示（和任务框左边对齐），右边是嗅 / 吱的冷却（和任务框右边对齐）。
            // 冷却那块一直在（老鼠才有），没有交互提示时也不跳位置。
            float under = h * 0.035f + 92f * k + 16f * k;
            {
                float cw = Mathf.Min(w * 0.62f, 980f * k);
                float rowH = 0f;
                if (!string.IsNullOrEmpty(_promptText))
                {
                    rowH = DrawPromptPlate((w - cw) * 0.5f, under, _promptText, _promptSize, _promptColor, null, k);
                }
                rowH = Mathf.Max(rowH, DrawAbilityRow(me, (w + cw) * 0.5f, under, rowH, k));
                if (rowH > 0f) under += rowH + 10f * k;
            }
            DrawGhostMark(me, w, h, k, under);
            DrawSqueakMap(me, w, h, k);
            DrawTutorial(game, me, w, h, k);
            DrawGuide(me, w, h, k);
            DrawKeyHints(me, w, h, k);

            DrawToasts(k);
            if (inLevels) DrawLevelOverlay(levels, w, h, k);

            if (game != null && game.IsSpawned && game.WaitingReady) DrawReadyScreen(game, me, w, h, k);
            else if (GhostHelpOpen) DrawGhostHelp(w, h, k);

            DrawRoundEnd(game, k);
        }

        // ── 操作说明：开局前（READY）和刚变成鬼魂 ─────────────────────────
        private static readonly string[,] RatControls =
        {
            { "WASD", "MOVE" },
            { "HOLD RIGHT MOUSE", "LOOK AROUND" },
            { "SHIFT", "SPRINT  ·  USES STAMINA, EAT SNACKS TO REFILL" },
            { "E", "PICK UP / STORE CHEESE  ·  MANHOLES  ·  LEVERS  ·  EAT" },
            { "R", "SNIFF  ·  A SCENT TRAIL TO THE NEAREST CHEESE (OR THE NEST)" },
            { "LEFT CLICK", "SQUEAK  ·  EVERYONE SEES WHERE YOU ARE, THE CAT TOO" },
            { "F", "POUR GREEN SPILL (IF YOU FIND IT)  ·  THE CAT GETS STUCK" },
        };

        private static readonly string[,] CatControls =
        {
            { "WASD", "MOVE" },
            { "HOLD RIGHT MOUSE", "LOOK AROUND" },
            { "SHIFT", "SPRINT  ·  USES STAMINA" },
            { "LEFT CLICK", "POUNCE  ·  CATCH A RAT RIGHT IN FRONT OF YOU" },
            { "LISTEN", "FOOTSTEPS, SQUEAKS AND RATTLING CANS GIVE RATS AWAY" },
            { "AVOID", "GREEN SPILL PUDDLES STICK YOU IN PLACE" },
        };

        private static readonly string[,] GhostControls =
        {
            { "T", "TEXT THE RAT, THE CAT OR BOTH  ·  TAB PICKS WHO" },
            { "HOLD RIGHT MOUSE", "LOOK IN ANY DIRECTION, UP AND DOWN TOO" },
            { "LEFT CLICK", "SQUEAK  ·  THE CAT SEES IT TOO, USE IT TO LURE THE CAT AWAY" },
            { "R", "SNIFF FOR CHEESE" },
            { "E", "PULL LEVERS" },
            { "WASD", "FLY  ·  AS FAST AS A SPRINT, THROUGH WALLS" },
            { "SPACE / SHIFT", "FLY UP / DOWN" },
            { "F", "POUR GREEN SPILL (IF YOU HAVE IT)" },
        };

        /// <summary>左对齐写一行，太长就缩字号。</summary>
        private void FitLeft(float x, float top, string text, int prefer, Color color, float maxWidth)
        {
            int size = Mathf.Max(8, prefer);
            while (size > 8 && Style(size, color, TextAnchor.UpperLeft).CalcSize(new GUIContent(text)).x > maxWidth) size--;
            Text(x, top, text, size, color, TextAnchor.UpperLeft);
        }

        /// <summary>一张按键表：按键右对齐在 split 左边（琥珀色），说明左对齐在右边。返回画完之后的 y。</summary>
        private float DrawControlTable(string[,] rows, float left, float width, float top, float k)
        {
            float split = left + width * 0.34f;
            float gap = 16f * k;
            int size = Mathf.RoundToInt(22f * k);
            float y = top;
            for (int i = 0; i < rows.GetLength(0); i++)
            {
                Text(split - gap, y, rows[i, 0], size, Accent, TextAnchor.UpperRight);
                FitLeft(split + gap, y, rows[i, 1], size, Ink, left + width - (split + gap));
                y += 34f * k;
            }
            return y;
        }

        /// <summary>
        /// 联机每回合开始前：自己的角色、目标、按键，下面是每个人的 READY 状态和 READY 按钮。
        /// 在线的每个人都 READY 了服务器才开始（SRGame.ServerRefreshReady）。
        /// </summary>
        private void DrawReadyScreen(SRGame game, SRRole me, float w, float h, float k)
        {
            GUI.color = new Color(0.02f, 0.02f, 0.018f, 0.86f);
            GUI.DrawTexture(new Rect(0f, 0f, w, h), Texture2D.whiteTexture);
            GUI.color = Color.white;

            float pw = Mathf.Min(w * 0.72f, 1040f * k);
            float left = (w - pw) * 0.5f;
            float cx = w * 0.5f;
            float y = h * 0.08f;

            bool hasRole = me != null && me.HasRole;
            bool cat = hasRole && me.IsCat;
            string title = !hasRole ? "CHOOSE YOUR SIDE" : cat ? "YOU ARE THE CAT" : "YOU ARE " + me.RoleLabel.ToUpperInvariant();
            TextTitle(cx, y, title, Mathf.RoundToInt(58f * k), cat ? Danger : Accent);
            y += 82f * k;

            if (!hasRole)
            {
                // 还没角色：先让他自己挑，挑完服务器立刻分配，这一页就换成操作说明。
                if (me == null)
                {
                    Text(cx, y, "GETTING YOUR ROLE...", Mathf.RoundToInt(24f * k), InkDim);
                    return;
                }

                Fit(cx, y, "TWO RATS, ONE CAT  ·  PICK YOUR SIDE", Mathf.RoundToInt(30f * k), Ink, pw);
                Fit(cx, y + 40f * k, "NOTHING PICKED? YOU'LL BE ASSIGNED AUTOMATICALLY", Mathf.RoundToInt(20f * k), InkDim, pw);
                y += 110f * k;

                float bh = Mathf.Max(66f * k, h * 0.085f);
                float bw = Mathf.Min(pw * 0.40f, 430f * k);
                float gap = 26f * k;
                var ratRect = new Rect(cx - bw - gap * 0.5f, y, bw, bh);
                var catRect = new Rect(cx + gap * 0.5f, y, bw, bh);

                int freeRat = FreeRatSlot(me);
                if (freeRat == SRRole.RoleNone) BlockOff(ratRect, "RATS TAKEN", Mathf.RoundToInt(24f * k));
                else if (Block(ratRect, "I'M A RAT", Mathf.RoundToInt(28f * k))) me.RequestRole(freeRat);

                if (CatTaken()) BlockOff(catRect, "CAT TAKEN", Mathf.RoundToInt(24f * k));
                else if (Block(catRect, "I'M THE CAT", Mathf.RoundToInt(28f * k))) me.RequestRole(SRRole.RoleCat);

                y += bh + 30f * k;
                Fit(cx, y, "THE ROUND STARTS WHEN EVERYONE ONLINE IS READY", Mathf.RoundToInt(20f * k), InkDim, pw);
                return;
            }

            if (hasRole)
            {
                SRGame g = SRGame.Instance;
                int n = g != null && g.TotalCheese > 0 ? g.TotalCheese : 3;
                string goal = cat ? "CATCH BOTH RATS BEFORE THEY STORE ALL " + n + " CHEESES" : "FIND THE " + n + " CHEESES AND STORE THEM IN THE SEWER NEST";
                if (g != null && !g.SinglePlayer) goal = "ROUND " + g.Round + "  ·  " + goal;
                string more = cat ? "RATS CAN ESCAPE DOWN THE MANHOLES  ·  YOU'RE TOO BIG TO FOLLOW"
                                  : "IF THE CAT CATCHES YOU, YOU BECOME A GHOST  ·  BOTH RATS GHOSTS = THE CAT WINS";
                Fit(cx, y, goal, Mathf.RoundToInt(26f * k), Ink, pw);
                Fit(cx, y + 34f * k, more, Mathf.RoundToInt(19f * k), InkDim, pw);
                y += 76f * k;
                HLine(cx, y, pw, Mathf.Max(1f, 2f * k), new Color(Accent.r, Accent.g, Accent.b, 0.5f));
                y += 22f * k;
                y = DrawControlTable(cat ? CatControls : RatControls, left, pw, y, k);
                y += 10f * k;
                HLine(cx, y, pw, Mathf.Max(1f, 2f * k), new Color(Accent.r, Accent.g, Accent.b, 0.5f));
                y += 22f * k;
            }

            // 每个人的 READY 状态：RAT A · READY    RAT B · NOT READY    CAT · READY
            var players = new List<SRRole>();
            foreach (SRRole role in _roles)
            {
                if (role != null && role.IsSpawned && role.HasRole) players.Add(role);
            }
            players.Sort((a, b) => a.Role.CompareTo(b.Role));

            int psize = Mathf.RoundToInt(22f * k);
            float spacing = 44f * k;
            var parts = new List<(string text, Color color)>();
            foreach (SRRole role in players)
            {
                bool ready = game.IsRoleReady(role.Role);
                string who = role.IsCat ? "CAT" : role.RoleLabel.ToUpperInvariant();
                if (role == me) who += " (YOU)";
                parts.Add((who + "  ·  " + (ready ? "READY" : "NOT READY"), ready ? Accent : InkDim));
            }
            float total = 0f;
            foreach (var p in parts) total += Style(psize, p.color, TextAnchor.UpperLeft).CalcSize(new GUIContent(p.text)).x;
            total += spacing * Mathf.Max(0, parts.Count - 1);
            float px = cx - total * 0.5f;
            foreach (var p in parts)
            {
                Text(px, y, p.text, psize, p.color, TextAnchor.UpperLeft);
                px += Style(psize, p.color, TextAnchor.UpperLeft).CalcSize(new GUIContent(p.text)).x + spacing;
            }
            y += 36f * k;
            Text(cx, y, "THE ROUND STARTS WHEN EVERYONE ONLINE IS READY", Mathf.RoundToInt(18f * k), InkDim);
            y += 40f * k;

            bool meReady = game.IsRoleReady(me.Role);

            // 分到角色以后还想换边：目标角色还空着就能换，换完要重新 READY。
            int freeNow = FreeRatSlot(me);
            bool canBecomeCat = !cat && !CatTaken();
            bool canBecomeRat = cat && freeNow != SRRole.RoleNone;

            if ((canBecomeCat || canBecomeRat) && y + 96f * k < h)
            {
                Text(cx, y, "WRONG SIDE?  SWITCH BEFORE THE ROUND STARTS", Mathf.RoundToInt(18f * k), InkDim);
                y += 30f * k;
                float sw = Mathf.Min(pw * 0.22f, 280f * k);
                var swRect = new Rect(cx - sw * 0.5f, y, sw, Mathf.Max(38f * k, h * 0.05f));
                if (canBecomeCat)
                {
                    if (Block(swRect, "BECOME THE CAT", Mathf.RoundToInt(20f * k))) me.RequestRole(SRRole.RoleCat);
                }
                else if (Block(swRect, "BECOME A RAT", Mathf.RoundToInt(20f * k)))
                {
                    me.RequestRole(freeNow);
                }
                y += swRect.height + 18f * k;
            }

            float btnH = Mathf.Max(48f * k, h * 0.062f);
            float btnY = Mathf.Min(y, h - btnH - 14f);
            var btn = new Rect(cx - w * 0.11f, btnY, w * 0.22f, btnH);
            if (Block(btn, meReady ? "WAITING...  (CLICK TO CANCEL)" : "READY", Mathf.RoundToInt((meReady ? 22f : 30f) * k)))
            {
                me.SetReady(!meReady);
            }
        }

        /// <summary>还有没有空的老鼠位（有就返回 A 或 B；两只都被占了返回 0）。</summary>
        private int FreeRatSlot(SRRole me)
        {
            bool a = false, b = false;
            foreach (SRRole r in _roles)
            {
                if (r == null || !r.HasRole) continue;
                if (r.Role == SRRole.RoleRatA) a = true;
                else if (r.Role == SRRole.RoleRatB) b = true;
            }

            // 自己点过老鼠 B 就优先给 B，免得两个人都抢 A。
            if (me != null && me.PickedRole == SRRole.RoleRatB && !b) return SRRole.RoleRatB;
            if (!a) return SRRole.RoleRatA;
            if (!b) return SRRole.RoleRatB;
            return SRRole.RoleNone;
        }

        /// <summary>猫位有没有人（只有一只猫）。</summary>
        private bool CatTaken()
        {
            foreach (SRRole r in _roles)
            {
                if (r != null && r.HasRole && r.Role == SRRole.RoleCat) return true;
            }
            return false;
        }

        /// <summary>点不了的方块：画成暗的，写 TAKEN，点了没反应。</summary>
        private void BlockOff(Rect rect, string text, int size)
        {
            GUI.color = new Color(BtnFill.r * 0.42f, BtnFill.g * 0.42f, BtnFill.b * 0.42f, 0.75f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(rect, text, Style(size, new Color(0.60f, 0.58f, 0.53f), TextAnchor.MiddleCenter));
        }

        /// <summary>刚变成鬼魂（红色「YOU WERE CAUGHT」闪完之后）：鬼魂能做什么。点 GOT IT 关掉，这一回合不再出现。</summary>
        private void DrawGhostHelp(float w, float h, float k)
        {
            GUI.color = new Color(0.02f, 0.025f, 0.03f, 0.78f);
            GUI.DrawTexture(new Rect(0f, 0f, w, h), Texture2D.whiteTexture);
            GUI.color = Color.white;

            float pw = Mathf.Min(w * 0.72f, 1040f * k);
            float left = (w - pw) * 0.5f;
            float cx = w * 0.5f;
            float y = h * 0.14f;

            TextTitle(cx, y, "YOU'RE A GHOST", Mathf.RoundToInt(58f * k), GhostTint);
            y += 82f * k;
            Fit(cx, y, "THE CAT CAN'T CATCH YOU NOW, BUT YOU CAN'T CARRY CHEESE", Mathf.RoundToInt(26f * k), Ink, pw);
            string stay = _ghostEndsAt > 0f
                ? "HELP THE LIVING RAT  ·  YOU'RE BACK IN " + Mathf.CeilToInt(Mathf.Max(0f, _ghostEndsAt - Time.time)) + "s"
                : "HELP THE LIVING RAT  ·  YOU STAY A GHOST UNTIL THE ROUND ENDS";
            Fit(cx, y + 34f * k, stay, Mathf.RoundToInt(19f * k), InkDim, pw);
            y += 76f * k;
            HLine(cx, y, pw, Mathf.Max(1f, 2f * k), new Color(GhostTint.r, GhostTint.g, GhostTint.b, 0.5f));
            y += 22f * k;
            y = DrawControlTable(GhostControls, left, pw, y, k);
            y += 26f * k;

            var btn = new Rect(cx - w * 0.09f, y, w * 0.18f, Mathf.Max(48f * k, h * 0.062f));
            if (Block(btn, "GOT IT", Mathf.RoundToInt(30f * k))) _ghostHelpDismissed = true;
        }

        /// <summary>单人关卡：冰箱门预警 / 门开着的提示，以及过关 / 失败 / 逃出的面板。</summary>
        private void DrawLevelOverlay(SRLevelDirector levels, float w, float h, float k)
        {
            float warn = levels.DoorWarnRemaining;
            if (warn > 0f)
            {
                Text(w * 0.5f, h * 0.20f, "DOOR OPENING  " + Mathf.CeilToInt(warn), Mathf.RoundToInt(46f * k), Danger);
                Text(w * 0.5f, h * 0.27f, "GET BEHIND SOMETHING", Mathf.RoundToInt(24f * k), Ink);
            }
            else if (levels.DoorOpenNow)
            {
                Text(w * 0.5f, h * 0.20f, "THE DOOR IS OPEN", Mathf.RoundToInt(46f * k), Danger);
            }

            if (!levels.ShowingPanel) return;

            GUI.color = new Color(0f, 0f, 0f, 0.66f);
            GUI.DrawTexture(new Rect(0f, h * 0.30f, w, h * 0.30f), Texture2D.whiteTexture);
            GUI.color = Color.white;

            TextTitle(w * 0.5f, h * 0.335f, levels.PanelTitle, Mathf.RoundToInt(64f * k), Accent);
            HLine(w * 0.5f, h * 0.435f, w * 0.22f, Mathf.Max(1f, 2f * k), Accent);
            Text(w * 0.5f, h * 0.455f, levels.PanelBody, Mathf.RoundToInt(26f * k), InkDim);
            Text(w * 0.5f, h * 0.525f, levels.PanelRemaining.ToString("F1") + " seconds", Mathf.RoundToInt(22f * k), InkDim);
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

        /// <summary>
        /// 鬼魂按 Q 报的点：一条方向 + 距离，只有活着的老鼠能用来找路。
        /// 不再单独画在屏幕上 —— 由 DrawGuide 当作一条会闪的提示并进顶部任务框（距离每帧实时更新）。
        /// </summary>
        private bool GhostMarkText(SRRole me, out string head, out string line)
        {
            head = line = null;
            if (Time.time > _markUntil) return false;
            if (me == null || !me.IsRat) return false;

            Vector3 delta = _markPosition - me.transform.position;
            float degrees = Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg;

            // 鬼魂自己看「已送达」，活着的同伴看「谁报的」——同一件事，两种视角。
            head = me.Caught
                ? "MARKED AND SENT TO THE LIVING RAT"
                : _markFrom.ToUpperInvariant() + " MARKS A CHEESE";
            line = Mathf.RoundToInt(delta.magnitude) + " M  " + Compass(degrees);
            return true;
        }

        /// <summary>鬼魂报点：单独两行，排在交互提示下面，刚出现时闪三下。</summary>
        private void DrawGhostMark(SRRole me, float w, float h, float k, float top)
        {
            if (!GhostMarkText(me, out string head, out string line)) return;

            float a = Mathf.Lerp(0.55f, 1f, FlashAlpha(_markUntil - 9f, _markUntil));
            Text(w * 0.5f, top, head, Mathf.RoundToInt(22f * k), new Color(GhostTint.r, GhostTint.g, GhostTint.b, a));
            Text(w * 0.5f, top + 28f * k, line, Mathf.RoundToInt(40f * k), new Color(Accent.r, Accent.g, Accent.b, a));
        }

        private static string Compass(float degrees)
        {
            string[] names = { "NORTH", "NORTH EAST", "EAST", "SOUTH EAST", "SOUTH", "SOUTH WEST", "WEST", "NORTH WEST" };
            int index = Mathf.RoundToInt(Mathf.Repeat(degrees, 360f) / 45f) % 8;
            return names[index];
        }

        private void DrawGhostHaze(SRRole me, float w, float h, float k)
        {
            if (me == null || !me.IsGhost) return;

            // 只有四周一圈白色暗角，中间不再蒙白雾（看得清路）。

            // 一圈渐淡的白边：每一层往里收一点、更透明一点。
            const int layers = 6;
            float band = Mathf.Min(w, h) * 0.035f;
            for (int i = 0; i < layers; i++)
            {
                float a = 0.10f * (1f - i / (float)layers);
                float inset = band * i;
                GUI.color = new Color(0.95f, 0.97f, 1f, a);
                GUI.DrawTexture(new Rect(inset, inset, w - inset * 2f, band), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(inset, h - inset - band, w - inset * 2f, band), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(inset, inset + band, band, h - inset * 2f - band * 2f), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(w - inset - band, inset + band, band, h - inset * 2f - band * 2f), Texture2D.whiteTexture);
            }

            GUI.color = Color.white;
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

            // 打开 / 发送 / 关闭的按键在 Update 里处理（HandleChatKeys），这里只画输入框。
            if (!_chatOpen) return;

            // Enter / Esc 必须在 TextField 之前看：输入框拿到焦点后会把这两个键吃掉，后面就再也收不到了。
            Event e = Event.current;
            if (e.type == EventType.KeyDown)
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter || e.character == '\n')
                {
                    SubmitChat();
                    e.Use();
                    return;
                }
                if (e.keyCode == KeyCode.Escape)
                {
                    CloseChat();
                    e.Use();
                    return;
                }
                // Tab 切换收件人（在 Update 里切），这里只把它吃掉：不然输入框会丢焦点、或者多一个制表符。
                if (e.keyCode == KeyCode.Tab || e.character == '\t')
                {
                    e.Use();
                    return;
                }
                // 打开输入框的那一下 T 不要变成输入框里的第一个字。
                if (Time.frameCount == _chatOpenedFrame && (e.character == 't' || e.character == 'T' || e.keyCode == KeyCode.T))
                {
                    e.Use();
                }
            }

            var rect = new Rect(w * 0.5f - 370f * k, h - 142f * k, 740f * k, 56f * k);

            GUI.color = new Color(0f, 0f, 0f, 0.72f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            Color tc = ChatTargetColor(_chatTarget);
            GUI.color = new Color(tc.r, tc.g, tc.b, 0.85f);
            GUI.DrawTexture(new Rect(rect.x, rect.yMax - 3f * k, rect.width, 3f * k), Texture2D.whiteTexture);
            GUI.color = Color.white;

            var fieldStyle = new GUIStyle(Style(Mathf.RoundToInt(31f * k), Ink, TextAnchor.MiddleLeft))
            {
                padding = new RectOffset(18, 18, 10, 10),
            };

            GUI.SetNextControlName("SRChatField");
            _chatText = GUI.TextField(rect, _chatText, 90, fieldStyle);

            if (_focusChat)
            {
                GUI.FocusControl("SRChatField");
                _focusChat = false;
            }

            // 空着的时候写一句灰字：这条会发给谁。
            if (string.IsNullOrEmpty(_chatText))
            {
                string ph = _chatTarget == SRGame.ChatToCat ? "MESSAGE THE CAT..." :
                            _chatTarget == SRGame.ChatToBoth ? "MESSAGE THE RAT AND THE CAT..." : "MESSAGE THE LIVING RAT...";
                Text(rect.x + 18f * k, rect.y + (rect.height - 31f * k) * 0.5f - 2f * k, ph, Mathf.RoundToInt(31f * k),
                    new Color(InkDim.r, InkDim.g, InkDim.b, 0.55f), TextAnchor.UpperLeft);
            }

            // 输入框上面一排：SEND TO  [RAT] [CAT] [BOTH]，右边是按键说明。点一下或按 Tab 切换。
            int chipSize = Mathf.RoundToInt(21f * k);
            float rowY = rect.y - 44f * k, chipH = 34f * k;
            Text(rect.x, rowY + (chipH - 24f * k) * 0.5f, "SEND TO", chipSize, InkDim, TextAnchor.UpperLeft);
            float cx = rect.x + Style(chipSize, InkDim, TextAnchor.UpperLeft).CalcSize(new GUIContent("SEND TO")).x + 14f * k;
            for (int i = 0; i < ChatTargetNames.Length; i++)
            {
                string label = ChatTargetNames[i];
                float cw = Style(chipSize, Ink, TextAnchor.MiddleCenter).CalcSize(new GUIContent(label)).x + 28f * k;
                var chip = new Rect(cx, rowY, cw, chipH);
                bool on = i == _chatTarget;
                Color c = ChatTargetColor(i);

                GUI.color = on ? new Color(c.r * 0.55f, c.g * 0.55f, c.b * 0.55f, 0.92f) : new Color(0f, 0f, 0f, 0.6f);
                GUI.DrawTexture(chip, Texture2D.whiteTexture);
                GUI.color = new Color(c.r, c.g, c.b, on ? 1f : 0.45f);
                GUI.DrawTexture(new Rect(chip.x, chip.yMax - 2f * k, chip.width, 2f * k), Texture2D.whiteTexture);
                GUI.color = Color.white;
                GUI.Label(chip, label, Style(chipSize, on ? Ink : new Color(c.r, c.g, c.b, 0.7f), TextAnchor.MiddleCenter));

                if (GUI.Button(chip, GUIContent.none, GUIStyle.none))
                {
                    _chatTarget = i;
                    _focusChat = true;       // 点完按钮，光标回到输入框
                }
                cx += cw + 8f * k;
            }

            Text(rect.xMax, rowY + (chipH - 21f * k) * 0.5f, "TAB SWITCH  ·  ENTER SEND  ·  ESC CLOSE",
                Mathf.RoundToInt(19f * k), InkDim, TextAnchor.UpperRight);
        }

        private int _chatOpenedFrame = -1;
        private int _chatClosedFrame = -1;

        /// <summary>
        /// 每帧：鬼魂按 T 打开输入框；Enter 发送、Esc 关闭（OnGUI 里也会处理，这里是保险：
        /// 有的平台 / 网页版里输入框拿着焦点时 OnGUI 收不到这两个键）。
        /// </summary>
        private void Update()
        {
            SRRole me = LocalRole();
            PollTaught(me);
            bool canTalk = me != null && me.IsGhost;
            if (!canTalk)
            {
                if (_chatOpen) CloseChat();
                _ghostHelpDismissed = false;
                return;
            }

            if (!_chatOpen)
            {
                if (GhostHelpOpen || WaitingForReady) return;   // 说明页还开着：先点 GOT IT

                // 刚按 Enter 发完的同一帧里不要马上又打开。
                if (Input.GetKeyDown(KeyCode.T) && Time.frameCount != _chatClosedFrame)
                {
                    _chatOpen = true;
                    _chatText = string.Empty;
                    _focusChat = true;
                    _chatOpenedFrame = Time.frameCount;
                }
                return;
            }

            if (Time.frameCount == _chatOpenedFrame) return;
            if (Input.GetKeyDown(KeyCode.Tab))
            {
                bool back = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                _chatTarget = (_chatTarget + (back ? 2 : 1)) % 3;
                _focusChat = true;
            }
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) SubmitChat();
            else if (Input.GetKeyDown(KeyCode.Escape)) CloseChat();
        }

        private void SubmitChat()
        {
            if (!_chatOpen) return;
            string text = _chatText;
            CloseChat();
            if (string.IsNullOrEmpty(text) || text.Trim().Length == 0) return;

            SRRole me = LocalRole();
            SRRat rat = me != null ? me.GetComponent<SRRat>() : null;
            if (rat != null) rat.SendGhostMessage(text, _chatTarget);
        }

        private void CloseChat()
        {
            _chatOpen = false;
            _chatText = string.Empty;
            _focusChat = false;
            _chatClosedFrame = Time.frameCount;
            GUIUtility.keyboardControl = 0;
        }

        private void DrawChatLog(float w, float h, float k)
        {
            if (Chats.Count == 0) return;

            float x = w * 0.042f;
            float lineY = h * 0.80f;
            int size = Mathf.RoundToInt(27f * k);

            for (int i = Chats.Count - 1; i >= 0; i--)
            {
                if (Time.time > Chats[i].Until) continue;
                float born = Chats[i].Born;

                // 街区的画面很亮，手写体又细，垫一条暗底才读得清；刚到的那条底色闪三下。
                Color tint = Chats[i].Tint.a > 0f ? Chats[i].Tint : GhostTint;
                GUIStyle st = Style(size, tint, TextAnchor.UpperLeft);
                Vector2 sz = st.CalcSize(new GUIContent(Chats[i].Text));

                float flash = FlashAlpha(Chats[i].Born, Chats[i].Until);
                Color dark = new Color(0f, 0f, 0f, 0.45f);
                Color lit = new Color(tint.r * 0.45f, tint.g * 0.45f, tint.b * 0.55f, 0.75f);
                GUI.color = Color.Lerp(dark, lit, flash);
                GUI.DrawTexture(new Rect(x - 6f * k, lineY - 2f * k, sz.x + 12f * k, sz.y + 2f * k), Texture2D.whiteTexture);
                GUI.color = Color.white;

                GUI.Label(new Rect(x, lineY, sz.x + 2f, sz.y), Chats[i].Text, st);

                // 往上一行的间距看两条之间隔了多久：3 秒内紧挨着（一口气说的），3–7 秒空一点，7 秒以上空两倍 ——
                // 连着说的话读起来是一段，隔了一会儿的是新的一句。
                float gap = 0f;
                for (int j = i - 1; j >= 0; j--)
                {
                    if (Time.time > Chats[j].Until) continue;
                    gap = born - Chats[j].Born;
                    break;
                }
                lineY -= (34f + ChatGapPadding(gap)) * k;
                if (lineY < h * 0.5f) break;
            }
        }

        /// <summary>两条聊天之间的额外间距（1080p 下的像素，再乘 k）：不到 3 秒 0，3–7 秒 12，7 秒以上 24。</summary>
        private static float ChatGapPadding(float seconds) =>
            seconds < 3f ? 0f : seconds < 7f ? 12f : 24f;

        /// <summary>
        /// 下水道相关提示，一次只说一句（最要紧的那句）：
        /// 在窝边 → 能存；叼着但不在窝边 → 该往哪走；站在井盖上 → 能钻；在地下 → 猫追不进来。
        /// </summary>
        /// <summary>
        /// 交互提示：这类字多半压在明亮的地板 / 货架上，纯色字根本读不出来。
        /// 给它一块暗底 + 左侧一道强调色，和下面那块 NEXT 面板用同一套视觉。
        /// </summary>
        private void Prompt(float cx, float top, string text, int size, Color color)
        {
            // 只记下来，DrawGameHud 统一画在顶部任务框下面（一次只出一句）。
            if (string.IsNullOrEmpty(text) || _promptText != null) return;
            _promptText = text;
            _promptColor = color;
            _promptSize = size;
        }

        /// <summary>
        /// 交互提示的那块暗底：左边和任务框对齐，左侧一道强调色；hint 不为空时下面再加一行小字（R 嗅 / 左键吱）。
        /// 返回这块的高度，下面的报点接着往下排。
        /// </summary>
        private float DrawPromptPlate(float left, float top, string text, int size, Color color, string hint, float k)
        {
            GUIStyle st = Style(size, color, TextAnchor.UpperLeft);
            Vector2 sz = st.CalcSize(new GUIContent(text));

            int hintSize = Mathf.RoundToInt(15f * k);
            Vector2 hsz = Vector2.zero;
            if (!string.IsNullOrEmpty(hint)) hsz = Style(hintSize, InkDim, TextAnchor.UpperLeft).CalcSize(new GUIContent(hint));

            float px = 20f * k, py = 7f * k;
            float inner = sz.y + (hsz.y > 0f ? 4f * k + hsz.y : 0f);
            var plate = new Rect(left, top, Mathf.Max(sz.x, hsz.x) + px * 2f, inner + py * 2f);

            GUI.color = new Color(0.03f, 0.03f, 0.025f, 0.60f);
            GUI.DrawTexture(plate, Texture2D.whiteTexture);
            GUI.color = new Color(color.r, color.g, color.b, 0.85f);
            GUI.DrawTexture(new Rect(plate.x, plate.y, Mathf.Max(3f, 3f * k), plate.height), Texture2D.whiteTexture);
            GUI.color = Color.white;

            Text(left + px, top + py, text, size, color, TextAnchor.UpperLeft);
            if (hsz.y > 0f) Text(left + px, top + py + sz.y + 4f * k, hint, hintSize, InkDim, TextAnchor.UpperLeft);

            return plate.height;
        }

        /// <summary>
        /// 老鼠的嗅 / 吱冷却：一行、右对齐到任务框右边，和左边的交互提示在同一行。
        /// 有交互提示时高度跟它一样（matchHeight），文字竖直居中。准备好的那一半用琥珀色，冷却中的用暗色。
        /// 宽度按「最长的写法」固定，倒计时跳数字时这块不会左右抖。返回高度（不是老鼠就返回 0，什么都不画）。
        /// </summary>
        private float DrawAbilityRow(SRRole me, float right, float top, float matchHeight, float k)
        {
            if (me == null || !me.HasRole || !me.IsRat) return 0f;
            var rat = me.GetComponent<SRRat>();
            if (rat == null) return 0f;

            const string SniffReady = "SNIFF READY  ·  R";
            const string SqueakReady = "SQUEAK READY  ·  LEFT CLICK";

            float sn = rat.SmellCooldownRemaining;
            float sq = rat.SqueakCooldownRemaining;
            string sniff = sn > 0f ? "SNIFF IN " + sn.ToString("F1") : SniffReady;
            string squeak = sq > 0f ? "SQUEAK IN " + sq.ToString("F1") : SqueakReady;

            int size = Mathf.RoundToInt(20f * k);
            GUIStyle st = Style(size, InkDim, TextAnchor.UpperLeft);
            float sniffW = Mathf.Max(st.CalcSize(new GUIContent(SniffReady)).x, st.CalcSize(new GUIContent("SNIFF IN 00.0")).x);
            float squeakW = Mathf.Max(st.CalcSize(new GUIContent(SqueakReady)).x, st.CalcSize(new GUIContent("SQUEAK IN 00.0")).x);
            float textH = st.CalcSize(new GUIContent(SqueakReady)).y;

            float px = 20f * k, py = 7f * k, gap = 30f * k;
            float plateW = sniffW + gap + squeakW + px * 2f;
            float plateH = Mathf.Max(matchHeight, textH + py * 2f);
            var plate = new Rect(right - plateW, top, plateW, plateH);

            // 和交互提示同一种暗底；强调线画在右边，跟左边那块对称。
            GUI.color = new Color(0.03f, 0.03f, 0.025f, 0.60f);
            GUI.DrawTexture(plate, Texture2D.whiteTexture);
            GUI.color = new Color(InkDim.r, InkDim.g, InkDim.b, 0.70f);
            float bar = Mathf.Max(3f, 3f * k);
            GUI.DrawTexture(new Rect(plate.xMax - bar, plate.y, bar, plate.height), Texture2D.whiteTexture);
            GUI.color = Color.white;

            float ty = top + (plateH - textH) * 0.5f;
            Text(plate.xMax - px, ty, squeak, size, sq > 0f ? InkDim : Accent, TextAnchor.UpperRight);
            Text(plate.xMax - px - squeakW - gap, ty, sniff, size, sn > 0f ? InkDim : Accent, TextAnchor.UpperRight);
            return plateH;
        }

        private void DrawSewerPrompts(SRRole me, float w, float h, float k)
        {
            if (me == null) return;

            // 交互提示（E 存奶酪 / E 下井……）原来在屏幕底部，现在是顶部任务框下面单独的一块（见 DrawPromptPlate）。
            float y = 0f;

            // 猫走到井盖上：明说「你钻不进去」，不然玩家会一直按 E 试。
            if (me.IsCat)
            {
                SRManhole hole = SRManhole.Nearest(me.transform.position, 2.4f);
                if (hole != null)
                {
                    Prompt(w * 0.5f, y, "TOO NARROW FOR A CAT", Mathf.RoundToInt(22f * k), InkDim);
                }
                return;
            }

            if (!me.IsRat) return;

            if (me.Carrying)
            {
                SRCheeseStash stash = SRCheeseStash.Active;
                bool atStash = stash != null &&
                               Vector3.Distance(stash.transform.position, me.transform.position) <= stash.StoreRadius;

                if (atStash)
                {
                    Prompt(w * 0.5f, y, "E   STORE THE CHEESE", Mathf.RoundToInt(26f * k), Accent);
                    return;
                }

                SRManhole carryHole = SRManhole.Nearest(me.transform.position, 2.2f);
                if (carryHole != null)
                {
                    Prompt(w * 0.5f, y, carryHole.IsExit ? "E   CLIMB OUT  ·  CARRYING CHEESE" : "E   ENTER THE SEWER  ·  CARRYING CHEESE",
                        Mathf.RoundToInt(26f * k), Accent);
                    return;
                }

                Prompt(w * 0.5f, y, "CARRYING CHEESE  ·  TAKE IT DOWN THE MANHOLE",
                    Mathf.RoundToInt(24f * k), Accent);
                return;
            }

            if (me.Eating)
            {
                Prompt(w * 0.5f, y, "EATING  ·  STAND STILL", Mathf.RoundToInt(24f * k), Accent);
                return;
            }

            // 店里的食物：站在货架 / 柜台前按 E 就是啃一口。
            SRFood nearFood = SRFood.Nearest(me.transform.position, 1.9f);
            if (nearFood != null)
            {
                Prompt(w * 0.5f, y, "E   EAT", Mathf.RoundToInt(26f * k), Accent);
                return;
            }

            SRManhole manhole = SRManhole.Nearest(me.transform.position, 2.2f);
            if (manhole != null)
            {
                Prompt(w * 0.5f, y, manhole.IsExit ? "E   CLIMB OUT" : "E   ENTER THE SEWER",
                    Mathf.RoundToInt(26f * k), Accent);
                return;
            }

            if (SRSewerAtmosphere.LocalInside)
            {
                Prompt(w * 0.5f, y, "THE SEWER  ·  THE CAT CANNOT FOLLOW YOU",
                    Mathf.RoundToInt(20f * k), new Color(0.70f, 0.82f, 0.78f, 0.95f));
            }
        }

        /// <summary>
        /// 半透明提示框：这一步该干什么，以及猎物 / 危险在哪。
        ///
        /// 为什么要有它：三个玩家各在一处，屏幕角落那几行数字说明不了「现在往哪走」。
        /// 一局里最容易卡住的三个时刻 —— 开局不知道去哪找奶酪、叼着奶酪忘了要下井、
        /// 猫不知道人跑哪去了 —— 都被这两行字覆盖掉。
        ///
        /// 样式沿用标题页：半透明深底 + 顶部一道琥珀色细线 + KindlyCrunch 字。
        /// </summary>
        private void DrawGuide(SRRole me, float w, float h, float k)
        {
            if (me == null || !me.HasRole) return;

            string step, sub, threat = null;
            Color threatColor = InkDim;

            if (me.IsCat)
            {
                SRRole prey = NearestRole(me.transform.position, false);
                SRRole carrier = CarryingRat();

                step = carrier != null
                    ? "CUT OFF " + carrier.RoleLabel.ToUpperInvariant() + " — IT HAS CHEESE"
                    : "HUNT THE RATS";

                sub = prey != null
                    ? "NEAREST RAT  " + DistanceLine(me.transform.position, prey.transform.position)
                    : "PATROL THE BLOCK";

                // 老鼠钻进下水道时，猫做不了任何事 —— 直接说出来，别让他站在井盖上发呆。
                SRRole hidden = UndergroundRat();
                if (hidden != null)
                {
                    threat = hidden.RoleLabel.ToUpperInvariant() + " IS IN THE SEWER";
                    threatColor = InkDim;
                }
            }
            else if (me.Caught)
            {
                GhostTask(me, out step, out sub, out threat, out threatColor);
            }
            else if (me.Eating)
            {
                step = "EATING";
                sub = "STAND STILL  ·  STAMINA COMING BACK";
            }
            else if (me.Carrying)
            {
                SRCheeseStash stash = SRCheeseStash.Active;
                bool atStash = stash != null &&
                               Vector3.Distance(stash.transform.position, me.transform.position) <= stash.StoreRadius;

                if (atStash)
                {
                    step = "PUT IT IN THE NEST";
                    sub = "PRESS E";
                }
                else if (SRSewerAtmosphere.LocalInside)
                {
                    step = "TAKE IT TO THE NEST";
                    sub = stash != null
                        ? "NEST  " + DistanceLine(me.transform.position, stash.transform.position)
                        : "FOLLOW THE TUNNEL";
                }
                else
                {
                    SRManhole hole = SRManhole.NearestTo(me.transform.position, isExit: false);
                    step = "STORE THE CHEESE IN THE SEWER";
                    sub = hole != null
                        ? "MANHOLE  " + DistanceLine(me.transform.position, hole.transform.position)
                        : "FIND A MANHOLE";
                }
            }
            else if (SRSewerAtmosphere.LocalInside)
            {
                SRManhole exit = SRManhole.NearestTo(me.transform.position, isExit: true);
                step = "CLIMB OUT AND FIND A CHEESE";
                sub = exit != null
                    ? "LADDER  " + DistanceLine(me.transform.position, exit.transform.position)
                    : "FOLLOW THE LADDER";
            }
            else
            {
                SRCheese cheese = NearestCheese(me.transform.position);
                SRFood food = SRFood.Nearest(me.transform.position, 3.2f);

                if (food != null && me.Stamina01 < 0.45f)
                {
                    step = "EAT SOMETHING";
                    sub = "PRESS E  ·  IT REFILLS YOUR STAMINA";
                }
                else
                {
                    step = "FIND A CHEESE";
                    sub = cheese != null
                        ? "NEAREST  " + DistanceLine(me.transform.position, cheese.transform.position)
                        : "SNIFF WITH R";
                }
            }

            // 老鼠这一侧的危险永远是那只猫。
            if (me.IsRat && !me.Caught)
            {
                if (SRSewerAtmosphere.LocalInside)
                {
                    threat = "THE CAT CANNOT FOLLOW YOU";
                    threatColor = new Color(0.62f, 0.80f, 0.72f);
                }
                else
                {
                    SRRole cat = NearestRole(me.transform.position, true);
                    if (cat != null)
                    {
                        float d = Vector3.Distance(cat.transform.position, me.transform.position);
                        threat = "CAT  " + DistanceLine(me.transform.position, cat.transform.position);
                        threatColor = d < 7f ? Danger : InkDim;
                    }
                }
            }

            float cw = Mathf.Min(w * 0.62f, 980f * k);
            float ch = 92f * k;
            // NEXT 面板放在屏幕顶部正中，避开左上状态栏和右上的老鼠状态。
            var rect = new Rect((w - cw) * 0.5f, h * 0.035f, cw, ch);
            float pad = 20f * k;

            // ── 提示：在任务框里闪颜色、替换文字，时间到了再恢复成任务 ──────
            // 猫被黏住是持续状态而不是一次性提示：黏多久就显示多久。
            string label = "N E X T";
            Color tint = Accent;
            float flash = 0f;
            bool alert = false;

            bool ghost = me.IsGhost;
            float sinceCaught = Time.time - _caughtAt;

            if (me.IsCat && me.Stuck)
            {
                alert = true;
                step = "STUCK IN THE GREEN SPILL";
                sub = "YOU CAN'T MOVE OR CATCH  ·  WAIT IT OUT";
                tint = SRSpill.SpillGreen;
                flash = 0.45f + 0.25f * Mathf.Sin(Time.time * 9f);
            }
            else if (ghost && sinceCaught < GhostIntroSeconds)
            {
                // 刚被抓：红色连闪，说清楚发生了什么、还会不会回来。
                alert = true;
                step = "YOU WERE CAUGHT";
                sub = _ghostEndsAt > 0f
                    ? "YOU ARE A GHOST  ·  BACK IN " + Mathf.CeilToInt(Mathf.Max(0f, _ghostEndsAt - Time.time)) + "s"
                    : "YOU ARE A GHOST NOW  ·  NO RESPAWN THIS ROUND";
                tint = Danger;
                flash = 0.35f + 0.65f * (0.5f + 0.5f * Mathf.Cos(sinceCaught * Mathf.PI * 2f * 2f));
            }
            else if (!string.IsNullOrEmpty(_alertText) && Time.time < _alertUntil)
            {
                alert = true;
                tint = _alertColor;

                // "主句  ·  补充" 拆成两行：前半句大字，后半句放小字那一行。
                int dot = _alertText.IndexOf("  ·  ", System.StringComparison.Ordinal);
                step = dot > 0 ? _alertText.Substring(0, dot) : _alertText;
                sub = dot > 0 ? _alertText.Substring(dot + 5) : string.Empty;

                // 前 1.2 秒连闪三下，之后保持淡淡的底色；最后 0.5 秒褪回原样。
                float t = Time.time - _alertStart;
                flash = t < 1.2f
                    ? 0.30f + 0.70f * (0.5f + 0.5f * Mathf.Cos(t * Mathf.PI * 2f * 2.5f))
                    : 0.30f;
                flash *= Mathf.Clamp01((_alertUntil - Time.time) / 0.5f);
            }

            if (alert) label = ghost && sinceCaught < GhostIntroSeconds ? "C A U G H T" : "A L E R T";

            // 鬼魂平时：任务框一直是淡淡的白色，刚被抓完那 0.6 秒从红色褪过来。
            if (ghost && !alert)
            {
                label = "G H O S T";
                float blend = Mathf.Clamp01((sinceCaught - GhostIntroSeconds) / GhostFadeSeconds);
                tint = Color.Lerp(Danger, GhostWhite, blend);
                flash = Mathf.Lerp(0.6f, 0.35f, blend);
            }

            Color dark = new Color(0.04f, 0.04f, 0.035f, 0.58f);
            Color lit = new Color(tint.r * 0.55f, tint.g * 0.55f, tint.b * 0.55f, 0.82f);
            GUI.color = Color.Lerp(dark, lit, flash);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = new Color(tint.r, tint.g, tint.b, alert ? 1f : 0.80f);
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, Mathf.Max(2f, (alert ? 4f : 2f) * k)), Texture2D.whiteTexture);
            GUI.color = Color.white;

            Text(rect.x + pad, rect.y + 9f * k, label, Mathf.RoundToInt(14f * k),
                new Color(tint.r, tint.g, tint.b, 0.95f), TextAnchor.UpperLeft);
            Text(rect.x + pad, rect.y + 27f * k, step, Mathf.RoundToInt(25f * k), Ink, TextAnchor.UpperLeft);
            Text(rect.x + pad, rect.y + 60f * k, sub, Mathf.RoundToInt(15f * k), alert ? Ink : InkDim, TextAnchor.UpperLeft);
            _guideDrawn = true;

            if (!string.IsNullOrEmpty(threat))
            {
                Text(rect.x + rect.width - pad, rect.y + 48f * k, threat,
                    Mathf.RoundToInt(17f * k), threatColor, TextAnchor.UpperRight);
            }
        }

        /// <summary>"12 M  ·  NORTH EAST"：只给距离和方位，别给坐标。</summary>
        private static string DistanceLine(Vector3 from, Vector3 to)
        {
            Vector3 delta = to - from;
            float degrees = Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg;
            return Mathf.RoundToInt(delta.magnitude) + " M  ·  " + Compass(degrees);
        }

        /// <summary>
        /// 鬼魂这一刻最该做的事（按优先级）：
        /// 手里有绿黏液 → 倒在猫的路上；站在拉杆旁 → 替队友拉；队友还活着 → 替它侦察；都没了 → 看完这一局。
        /// 右侧那一行：猫离队友近时红字报警（提醒按 T 告诉它），否则显示队友在哪。
        /// </summary>
        private void GhostTask(SRRole me, out string step, out string sub, out string side, out Color sideColor)
        {
            side = null;
            sideColor = InkDim;

            SRRole partner = null;
            foreach (SRRole role in _roles)
            {
                if (role == null || role == me || !role.IsRat || role.Caught) continue;
                partner = role;
                break;
            }

            string name = partner != null ? partner.RoleLabel.ToUpperInvariant() : "YOUR PARTNER";

            bool nearLever = false;
            foreach (Interactable lever in FindObjectsOfType<Interactable>())
            {
                if (lever != null && Vector3.Distance(lever.transform.position, me.transform.position) <= 3f)
                {
                    nearLever = true;
                    break;
                }
            }

            if (me.HasSpill)
            {
                step = "POUR YOUR SPILL IN THE CAT'S PATH";
                sub = "F POURS IT  ·  THE CAT CAN'T CATCH YOU, SO WALK RIGHT UP TO IT";
            }
            else if (nearLever)
            {
                step = "PULL THE LEVER FOR " + name;
                sub = "E PULLS IT  ·  HELP OPEN THE DOOR";
            }
            else if (partner != null)
            {
                step = "SCOUT FOR " + name;
                sub = "T TO WARN ABOUT THE CAT  ·  R SNIFFS  ·  LEFT CLICK SQUEAKS";
            }
            else
            {
                step = "NO RATS LEFT";
                sub = "THE ROUND IS ALMOST OVER";
            }

            if (partner == null) return;

            SRRole cat = NearestRole(partner.transform.position, true);
            float catToPartner = cat != null ? Vector3.Distance(cat.transform.position, partner.transform.position) : float.MaxValue;
            if (catToPartner < 10f)
            {
                side = "CAT IS " + Mathf.RoundToInt(catToPartner) + " M FROM " + name;
                sideColor = Danger;
            }
            else
            {
                side = name + "  " + DistanceLine(me.transform.position, partner.transform.position);
                sideColor = InkDim;
            }
        }

        private SRRole NearestRole(Vector3 from, bool cat)
        {
            SRRole best = null;
            float bestDistance = float.MaxValue;

            foreach (SRRole role in _roles)
            {
                if (role == null || !role.HasRole) continue;
                if (role.IsCat != cat) continue;
                if (role.Caught) continue;

                float d = Vector3.Distance(role.transform.position, from);
                if (d >= bestDistance) continue;

                bestDistance = d;
                best = role;
            }

            return best;
        }

        private SRRole CarryingRat()
        {
            foreach (SRRole role in _roles)
            {
                if (role == null || !role.IsRat || role.Caught) continue;
                if (role.Carrying) return role;
            }

            return null;
        }

        private SRRole UndergroundRat()
        {
            foreach (SRRole role in _roles)
            {
                if (role == null || !role.IsRat || role.Caught) continue;
                if (role.transform.position.y < -1.2f) return role;
            }

            return null;
        }

        private SRCheese NearestCheese(Vector3 from)
        {
            SRCheese best = null;
            float bestDistance = float.MaxValue;

            foreach (SRCheese cheese in _cheeses)
            {
                if (cheese == null || cheese.Collected) continue;

                float d = Vector3.Distance(cheese.transform.position, from);
                if (d >= bestDistance) continue;

                bestDistance = d;
                best = cheese;
            }

            return best;
        }

        /// <summary>
        /// 不靠按键、看状态变化就能知道「做过了」的那几个：拿起奶酪、下井、存进窝、爬上来、吃东西、冲刺、右键环顾。
        /// 每帧跑一次（Update 里），所以「上一帧还叼着、这一帧没了」这种边沿判断才可靠。
        /// </summary>
        private void PollTaught(SRRole me)
        {
            if (me == null || !me.HasRole || WaitingForReady) return;

            bool inside = SRSewerAtmosphere.LocalInside;
            if (Input.GetMouseButton(1)) MarkTaught(TutLook);
            if (me.Sprinting) MarkTaught(TutSprint);

            if (me.IsRat && !me.Caught)
            {
                if (me.Carrying) MarkTaught(TutPickup);
                if (me.Eating) MarkTaught(TutEat);
                if (inside && !_tutWasInside) MarkTaught(TutManhole);
                if (!inside && _tutWasInside) MarkTaught(TutClimb);
                if (_tutWasCarrying && !me.Carrying && inside) MarkTaught(TutStore);   // 在下水道里把奶酪放下了 = 存进窝
            }

            _tutWasCarrying = me.Carrying;
            _tutWasInside = inside;
        }

        /// <summary>
        /// 屏幕正中的一次性教学框：每个操作第一次「用得上」的时候出现，做过一次就再也不出现（直到关掉游戏）。
        /// 一次只出一块（半透明暗底、无边线，框中心在屏幕高 58% 处），按下面的顺序挑第一个「用得上又还没教过」的 —— 眼前能做的事优先，其次是通用的操作。
        /// 鬼魂不出这些框（变鬼魂时有单独的说明页）；READY 页 / 鬼魂说明 / 打字 / 结算时不画。
        /// </summary>
        private void DrawTutorial(SRGame game, SRRole me, float w, float h, float k)
        {
            if (game == null || !game.IsSpawned || game.Ended) return;
            if (BlocksGameInput || me == null || !me.HasRole || me.Caught) return;

            // 只出主提示那一行（PickTutorial 里的副标题不再画）。
            if (!PickTutorial(me, out string head, out _)) return;

            int headSize = Mathf.RoundToInt(40f * k);
            Vector2 hs = Style(headSize, Ink, TextAnchor.MiddleCenter).CalcSize(new GUIContent(head));
            // 框贴着字：左右各留 20k、上下各留 8k。
            float padX = 20f * k, padY = 8f * k;
            float bw = hs.x + padX * 2f;
            float bh = hs.y + padY * 2f;
            // 放在准星下面一点（屏幕高 58% 处为框中心），不挡正前方的视线。
            var box = new Rect((w - bw) * 0.5f, h * 0.58f - bh * 0.5f, bw, bh);

            // 只有一块半透明暗底（比任务框淡），没有顶上那道线。
            GUI.color = new Color(0.04f, 0.04f, 0.035f, 0.5f);
            GUI.DrawTexture(box, Texture2D.whiteTexture);
            GUI.color = Color.white;

            Text(w * 0.5f, box.y + padY, head, headSize, Accent);
        }

        /// <summary>挑这一刻该出哪一块。返回 false = 什么都不出。</summary>
        private bool PickTutorial(SRRole me, out string head, out string sub)
        {
            head = sub = null;
            Vector3 pos = me.transform.position;
            bool inside = SRSewerAtmosphere.LocalInside;

            bool Want(string key, bool when, string h, string s, out string oh, out string os)
            {
                oh = h; os = s;
                return when && !Taught.Contains(key);
            }

            if (me.IsCat)
            {
                SRRole prey = NearestRole(pos, false);
                float preyD = prey != null && prey.transform.position.y > -1f ? Vector3.Distance(prey.transform.position, pos) : float.MaxValue;

                if (Want(TutPounce, preyD < 2.5f, "LEFT CLICK  TO POUNCE", "CATCH THE RAT RIGHT IN FRONT OF YOU", out head, out sub)) return true;
                if (Want(TutSprint, preyD < 12f, "HOLD  SHIFT  TO SPRINT", "FAST BUT IT USES STAMINA", out head, out sub)) return true;
                if (Want(TutLook, true, "HOLD  RIGHT MOUSE  TO LOOK AROUND", "", out head, out sub)) return true;
                return false;
            }

            if (!me.IsRat) return false;

            // ── 眼前能做的事 ──
            SRCheeseStash stash = SRCheeseStash.Active;
            bool atStash = stash != null && Vector3.Distance(stash.transform.position, pos) <= stash.StoreRadius;
            SRManhole hole = SRManhole.Nearest(pos, 2.2f);
            SRCheese cheese = NearestCheese(pos);
            bool nearCheese = cheese != null && Vector3.Distance(cheese.transform.position, pos) < 2.2f;
            bool nearFood = !me.Carrying && SRFood.Nearest(pos, 1.9f) != null;
            bool nearLever = SRStorePuzzle.NearestLever(pos, 1.2f, out _, out _, out _);
            if (!nearLever)
            {
                foreach (Interactable lever in FindObjectsOfType<Interactable>())
                {
                    if (lever != null && Vector3.Distance(lever.transform.position, pos) <= 1.8f) { nearLever = true; break; }
                }
            }

            if (Want(TutStore, me.Carrying && atStash, "PRESS  E  TO STORE THE CHEESE", "EVERY CHEESE IN THE NEST COUNTS FOR THE RATS", out head, out sub)) return true;
            if (Want(TutManhole, me.Carrying && !inside && hole != null && !hole.IsExit,
                    "PRESS  E  TO GO DOWN THE MANHOLE", "THE NEST IS IN THE SEWER  ·  THE CAT CAN'T FOLLOW", out head, out sub)) return true;
            if (Want(TutPickup, !me.Carrying && nearCheese, "PRESS  E  TO PICK UP THE CHEESE", "THEN TAKE IT DOWN A MANHOLE TO THE NEST", out head, out sub)) return true;
            if (Want(TutEat, nearFood, "PRESS  E  TO EAT", "REFILLS STAMINA AND RAISES YOUR MAX", out head, out sub)) return true;
            if (Want(TutLever, nearLever, "PRESS  E  TO PULL THE LEVER", "BOTH LEVERS DOWN AT ONCE OPENS THE DOOR", out head, out sub)) return true;
            if (Want(TutClimb, inside && !me.Carrying && hole != null && hole.IsExit, "PRESS  E  TO CLIMB OUT", "BACK UP TO THE STREET", out head, out sub)) return true;
            if (Want(TutSpill, me.HasSpill, "PRESS  F  TO POUR THE GREEN SPILL", "THE CAT GETS STUCK IN IT", out head, out sub)) return true;

            // ── 有危险 / 有队友时才用得上 ──
            SRRole cat = NearestRole(pos, true);
            bool catNear = !inside && cat != null && Vector3.Distance(cat.transform.position, pos) < 12f;
            if (Want(TutSprint, catNear, "HOLD  SHIFT  TO SPRINT", "RUN FROM THE CAT  ·  USES STAMINA", out head, out sub)) return true;

            // ── 通用：开局就教 ──
            if (Want(TutLook, true, "HOLD  RIGHT MOUSE  TO LOOK AROUND", "", out head, out sub)) return true;
            if (Want(TutSniff, true, "PRESS  R  TO SNIFF", "A YELLOW SCENT TRAIL POINTS TO THE NEAREST CHEESE", out head, out sub)) return true;

            SRRole partner = null;
            foreach (SRRole r in _roles)
            {
                if (r != null && r != me && r.IsRat && !r.Caught) { partner = r; break; }
            }
            bool partnerFar = partner != null && Vector3.Distance(partner.transform.position, pos) > 20f;
            if (Want(TutSqueak, partnerFar, "LEFT CLICK  TO SQUEAK", "EVERYONE SEES WHERE YOU ARE  ·  THE CAT TOO", out head, out sub)) return true;

            return false;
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
                keys = "WASD fly  ·  space up  ·  shift down  ·  E levers / manhole  ·  R sniff  ·  left click squeak  ·  T talk";
                if (me.HasSpill) keys += "  ·  F pour spill";
            }
            else
            {
                keys = "WASD move  ·  hold right mouse to look  ·  E collect / store / manhole  ·  R sniff  ·  left click squeak  ·  shift to sprint";
                if (me.HasSpill) keys += "  ·  F pour spill";
            }

            Text(w * 0.5f, h - 48f * k, keys, Mathf.RoundToInt(20f * k), new Color(0.88f, 0.86f, 0.80f, 0.72f));
        }

        private void DrawToasts(float k)
        {
            // 进局后提示都在顶部任务框里出；只有还没分到角色（没有任务框）时才在屏幕中间画，刚出现时闪三下。
            if (_guideDrawn) return;
            if (Time.time > _toastUntil || Toasts.Count == 0) return;

            int size = Mathf.RoundToInt(24f * k);
            float y = Screen.height * 0.46f;
            for (int i = 0; i < Toasts.Count; i++)
            {
                string msg = Toasts[i].Text;
                float flash = FlashAlpha(Toasts[i].Born, _toastUntil);

                // 播报经常压在亮色店面/货架上，纯文字根本读不出来。
                // 每一条自己带一块暗底，位置跟着文字宽度走。
                GUIStyle st = Style(size, Ink, TextAnchor.MiddleCenter);
                Vector2 sz = st.CalcSize(new GUIContent(msg));
                float px = 14f * k, py = 5f * k;
                var plate = new Rect(Screen.width * 0.5f - sz.x * 0.5f - px, y - py, sz.x + px * 2f, sz.y + py * 2f);

                Color dark = new Color(0.03f, 0.03f, 0.025f, 0.70f);
                Color lit = new Color(Accent.r * 0.55f, Accent.g * 0.55f, Accent.b * 0.55f, 0.85f);
                GUI.color = Color.Lerp(dark, lit, flash);
                GUI.DrawTexture(plate, Texture2D.whiteTexture);
                GUI.color = new Color(Accent.r, Accent.g, Accent.b, 0.75f);
                GUI.DrawTexture(new Rect(plate.x, plate.y, Mathf.Max(2f, 2f * k), plate.height), Texture2D.whiteTexture);
                GUI.color = Color.white;

                Text(Screen.width * 0.5f, y, msg, size, Ink);
                y += 34f * k;
            }
        }

        // ── 吱一声：小地图（雷达） ─────────────────────────────────────
        // 街区的范围（和 SRBlock 的常数一致；SRBlock 在编辑器程序集里，运行时引用不到）。
        private const float MapXMin = -26f, MapXMax = 120f, MapZMin = -40f, MapZMax = 30f;

        /// <summary>
        /// SRGame 的 ClientRpc 调过来：某只老鼠吱了一声。
        /// 小地图上只有两样：吱的那只老鼠（所有人都看得到，显示期间实时跟着它走），和看地图的人自己。
        /// 别的玩家（另一只老鼠、猫）不会出现在你的地图上。
        /// </summary>
        public void OnSqueak(ulong squeakerClientId, Vector3 squeakPosition, string squeakerLabel)
        {
            _squeakerId = squeakerClientId;
            _squeakPos = squeakPosition;
            _squeakAt = Time.time;
            _squeakFrom = string.IsNullOrEmpty(squeakerLabel) ? "A RAT" : squeakerLabel.ToUpperInvariant();
            _squeakKind = "SQUEAK";
        }

        /// <summary>
        /// 店里的易拉罐被踩响了（只在猫的机器上调用）：和吱一声同一张小地图，画出踩响的那只老鼠 + 猫自己。
        /// 老鼠一直在罐子上走，就一直刷新，地图一直亮着。
        /// </summary>
        public void OnCanClatter(ulong ratClientId) => OnCanClatter(ratClientId, "CANS");

        /// <summary>某只老鼠弄出了动静（罐子：只在猫的屏幕上；鸽子：所有人的屏幕上），小地图上闪出它。label 是小地图标题的前半。</summary>
        public void OnCanClatter(ulong ratClientId, string label)
        {
            SRRole rat = null;
            foreach (SRRole role in FindObjectsOfType<SRRole>())
            {
                if (role != null && role.IsRat && role.OwnerClientId == ratClientId) { rat = role; break; }
            }
            if (rat == null) return;

            _squeakerId = ratClientId;
            _squeakPos = rat.transform.position;
            _squeakAt = Time.time;
            _squeakFrom = rat.RoleLabel.ToUpperInvariant();
            _squeakKind = string.IsNullOrEmpty(label) ? "SQUEAK" : label;
        }

        /// <summary>每帧重建：吱的那只（实时位置）+ 自己（实时位置）。</summary>
        private void BuildSqueakBlips(SRRole me)
        {
            _blips.Clear();

            SRRole squeaker = null;
            foreach (SRRole role in _roles)
            {
                if (role != null && role.HasRole && role.OwnerClientId == _squeakerId) { squeaker = role; break; }
            }

            if (squeaker != null) _squeakPos = squeaker.transform.position;   // 掉线了就停在最后的位置
            bool selfIsSqueaker = me != null && me.OwnerClientId == _squeakerId;

            _blips.Add(new Blip
            {
                Pos = _squeakPos,
                Label = squeaker == null ? "RAT" : squeaker.Role == SRRole.RoleRatB ? "B" : "A",
                Ghost = squeaker != null && squeaker.Caught,
                Self = selfIsSqueaker,
                Squeaker = true,
            });

            if (me == null || !me.HasRole || selfIsSqueaker) return;

            _blips.Add(new Blip
            {
                Pos = me.transform.position,
                Label = me.IsCat ? "CAT" : me.Role == SRRole.RoleRatB ? "B" : "A",
                Ghost = me.IsGhost,
                Self = true,
                Cat = me.IsCat,
            });
        }

        /// <summary>
        /// 吱一声的小地图：沿用最早那版街区小地图（DrawRadar）的样子（放大到 1.5 倍）—— 右下角一块暗底、细琥珀边框、
        /// 上面一行小字标题、浅色块是街区轮廓、圆点是人。只是投影范围换成了现在这条重新生成的街区。
        /// 稳定显示 squeakMapSeconds 秒，然后灭一下、再亮一下，就消失（只闪一次）。
        /// </summary>
        private void DrawSqueakMap(SRRole me, float w, float h, float k)
        {
            float t = Time.time - _squeakAt;
            float hold = Mathf.Max(0.2f, squeakMapSeconds);
            const float offFor = 0.15f, onFor = 0.30f;
            if (t < 0f || t > hold + offFor + onFor) return;
            if (t > hold && t < hold + offFor) return;   // 闪的那一下：灭 0.15 秒
            BuildSqueakBlips(me);

            // 原来的位置：右下角；尺寸是原来（220k 宽）的 1.5 倍；高度按现在街区的长宽比算。
            float x = w * 0.042f;
            float rw = 330f * k;
            float rh = rw * (MapZMax - MapZMin) / (MapXMax - MapXMin);
            var rect = new Rect(w - x - rw, h - 144f * k - rh, rw, rh);

            GUI.color = new Color(0f, 0f, 0f, 0.52f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);

            GUI.color = new Color(Accent.r, Accent.g, Accent.b, 0.30f);
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, 1f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.x, rect.yMax - 1f, rect.width, 1f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.x, rect.y, 1f, rect.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.xMax - 1f, rect.y, 1f, rect.height), Texture2D.whiteTexture);
            GUI.color = Color.white;

            Text(rect.x, rect.y - 28f * k, _squeakKind + "  ·  " + _squeakFrom, Mathf.RoundToInt(22f * k), InkDim, TextAnchor.UpperLeft);

            // 街区轮廓（浅色块）：主街、横街、后巷、庭院。
            Color block = new Color(Accent.r, Accent.g, Accent.b, 0.13f);
            MapRect(rect, MapXMin, MapXMax, -6.6f, 6.6f, block);
            MapRect(rect, 42.5f, 59.5f, MapZMin, MapZMax, block);
            MapRect(rect, MapXMin, MapXMax, -27f, -16.2f, block);
            MapRect(rect, 27.5f, 34.5f, -16.2f, -6.6f, block);

            foreach (Blip b in _blips)
            {
                Color c = b.Cat ? new Color(0.9f, 0.45f, 0.35f, 1f)
                        : b.Self ? Color.white
                        : b.Ghost ? new Color(0.72f, 0.84f, 1f, 0.75f)
                        : new Color(0.55f, 0.85f, 0.55f, 0.95f);
                float size = (b.Self ? 8f : 7f) * 1.5f;
                Vector2 p = MapPoint(rect, b.Pos);

                // 吱的那只：外面一圈往外扩的细框，看得出「声音从这儿来」。
                if (b.Squeaker)
                {
                    float ring = Mathf.Repeat(t * 1.4f, 1f);
                    float rr = size * 0.5f + ring * 18f * k;
                    Outline(new Rect(p.x - rr, p.y - rr, rr * 2f, rr * 2f), new Color(c.r, c.g, c.b, 1f - ring), 1.5f);
                }

                GUI.color = c;
                GUI.DrawTexture(new Rect(p.x - size * 0.5f, p.y - size * 0.5f, size, size), Texture2D.whiteTexture);
                GUI.color = Color.white;
            }
        }

        private static Vector2 MapPoint(Rect map, Vector3 world)
        {
            float u = Mathf.Clamp01(Mathf.InverseLerp(MapXMin, MapXMax, world.x));
            float v = Mathf.Clamp01(Mathf.InverseLerp(MapZMax, MapZMin, world.z));
            return new Vector2(map.x + u * map.width, map.y + v * map.height);
        }

        private static void MapRect(Rect map, float x0, float x1, float z0, float z1, Color color)
        {
            Vector2 a = MapPoint(map, new Vector3(x0, 0f, z1));
            Vector2 b = MapPoint(map, new Vector3(x1, 0f, z0));
            GUI.color = color;
            GUI.DrawTexture(new Rect(a.x, a.y, b.x - a.x, b.y - a.y), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        private static void Outline(Rect r, Color color, float thick)
        {
            GUI.color = color;
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, thick), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.yMax - thick, r.width, thick), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.y, thick, r.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.xMax - thick, r.y, thick, r.height), Texture2D.whiteTexture);
            GUI.color = Color.white;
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

            TextTitle(w * 0.5f, h * 0.315f, title, Mathf.RoundToInt(64f * k), color);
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

            // 不再自动重开：任何一名玩家点 CONTINUE，所有人一起进下一回合。
            // 刚结束的 ContinueDelay 秒里按钮是灰的：那一刻猫 / 老鼠可能正在点左键。
            var btn = new Rect(w * 0.5f - w * 0.09f, h * 0.595f, w * 0.18f, h * 0.056f);
            bool ready = Time.time - _roundEndAt >= game.ContinueDelay;
            if (ready)
            {
                if (Block(btn, "CONTINUE", Mathf.RoundToInt(28f * k))) game.RequestContinue();
            }
            else
            {
                GUI.color = new Color(BtnFill.r, BtnFill.g, BtnFill.b, 0.45f);
                GUI.DrawTexture(btn, Texture2D.whiteTexture);
                GUI.color = Color.white;
                GUI.Label(btn, "CONTINUE", Style(Mathf.RoundToInt(28f * k), new Color(0.97f, 0.95f, 0.89f, 0.5f), TextAnchor.MiddleCenter));
            }
        }

        // 联机测试时奶酪计数、结算面板都靠 SRGame。拿不到（或没 spawn）时记一条警告，只记一次，方便查 Player.log / Console。
        private bool _warnedGameMissing;
        private float _inGameSince = -1f;

        private void WarnIfGameMissing(SRGame game, SRRole me)
        {
            if (_inGameSince < 0f) _inGameSince = Time.time;
            if (_warnedGameMissing || Time.time - _inGameSince < 3f) return;
            if (game != null && game.IsSpawned) return;

            _warnedGameMissing = true;
            var nm = NetworkManager.Singleton;
            Debug.LogWarning("[SR] HUD: SRGame " + (game == null ? "找不到" : "存在但没 spawn") +
                             "  isServer=" + (nm != null && nm.IsServer) +
                             "  localClientId=" + (nm != null ? nm.LocalClientId.ToString() : "-") +
                             "  role=" + (me != null ? me.RoleLabel : "-") +
                             "  SRGame 数量=" + FindObjectsOfType<SRGame>().Length);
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
