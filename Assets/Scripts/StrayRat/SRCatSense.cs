// @role 老鼠的「蜘蛛感应」：猫（玩家猫或猫 bot）从 14 米开始靠近时，屏幕四周的暖色光晕从无到有慢慢亮起来（14→10 米柔和过渡，越近越亮、跳得越快）；进到 10 米时四周再轻轻鼓一下，并出现闪动的「刺痒」短线，短线偏向猫所在的那一侧。
//       只在本机、活着的老鼠自己的屏幕上出现（猫和鬼魂看不到）；一个在下水道、一个在街上时默认不触发。SRHud 在鬼魂白边之后调用 DrawOverlay，所以压在界面文字下面。
// @calls SRRole SRCat SRCatBot SRAudio SRHud
// @tune GlowStartRange:float:5-30:猫离多近（米）光晕开始淡淡地出现
// @tune SenseRange:float:3-25:猫离多近（米）出现刺痒短线、四周轻轻鼓一下
// @tune GlowAtSenseRange:float:0-1:猫正好在 SenseRange 时光晕亮到最大亮度的几成
// @tune RearmRange:float:3-30:猫要退到多远（米）之外，下次进来才会再闪一下（比 SenseRange 大一点，免得在边上来回闪）
// @tune FlashCooldown:float:0-15:两次闪光之间至少隔多久（秒）
// @tune FlashSeconds:float:0.1-2:进 SenseRange 时四周「鼓一下」从起到落用多久（秒）
// @tune FlashAlpha:float:0-1:那一下四周最亮时的不透明度（只亮边缘，不盖整屏）
// @tune GlowFadeSpeed:float:0.2-5:光晕跟着距离变亮 / 变暗的速度（每秒最多变多少）
// @tune GlowAlpha:float:0-1:猫贴脸时四周光晕的最大不透明度（远处更淡）
// @tune PulseHzFar:float:0.2-6:猫在范围边上时光晕每秒跳几下
// @tune PulseHzNear:float:0.5-10:猫贴脸时光晕每秒跳几下
// @tune DirectionBias:float:0-1:刺痒短线有多偏向猫的方向（0 = 均匀一圈，1 = 全挤在猫那一侧）
// @tune SenseThroughGround:bool:0-1:下水道和街上隔着地面时是否也感应

using System.Collections.Generic;
using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// SRRole 生成时自动挂上（每个玩家物体都有），但只有本机拥有、而且是活着的老鼠时才工作。
    /// 猫的位置本来就同步到了每台机器上（别人的屏幕上看得见猫），所以这里只是本机算距离，不加网络消息。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SRCatSense : MonoBehaviour
    {
        public const float GlowStartRange = 14f;
        public const float SenseRange = 10f;
        public const float GlowAtSenseRange = 0.35f;
        public const float GlowFadeSpeed = 0.9f;
        public const float RearmRange = 12f;
        public const float FlashCooldown = 4f;
        public const float FlashSeconds = 0.9f;
        public const float FlashAlpha = 0.28f;
        public const float GlowAlpha = 0.34f;
        public const float PulseHzFar = 1.2f;
        public const float PulseHzNear = 4.5f;
        public const float DirectionBias = 0.6f;
        public const bool SenseThroughGround = false;

        // 偏暖的淡黄白：和 HUD 的黄字一个色系，又不会和鬼魂的冷白边、被抓的红闪混在一起。
        private static readonly Color SenseColor = new Color(1f, 0.93f, 0.62f, 1f);

        private const int StreakCount = 14;
        private const float CatListRefresh = 0.5f;

        private SRRole _role;
        private readonly List<Transform> _cats = new List<Transform>();
        private float _nextCatScan;

        private bool _armed = true;
        private float _flashAt = -99f;
        private float _proximity;          // 光晕强度：14 米外 0 → 10 米 GlowAtSenseRange → 贴脸 1（平滑过）
        private float _near;               // 短线用：10 米外 0 → 贴脸 1（平滑过）
        private float _streakFade;         // 短线整体显隐（进出 10 米时淡入淡出）
        private float _phase;
        private Vector3 _catDirLocal;      // 猫在自己身体坐标里的方向（只取水平）
        private float _nextStreakShuffle;
        private readonly float[] _streakAngle = new float[StreakCount];
        private readonly float[] _streakLen = new float[StreakCount];
        private readonly float[] _streakAlpha = new float[StreakCount];

        private static Texture2D _edgeTex;

        public bool Active { get; private set; }

        private void Awake()
        {
            _role = GetComponent<SRRole>();
        }

        private bool IsSensingRat =>
            _role != null && _role.IsSpawned && _role.IsOwner && _role.HasRole && _role.IsRat && !_role.Caught;

        private void Update()
        {
            float dt = Time.deltaTime;
            bool blocked = SRHud.WaitingForReady;
            if (!IsSensingRat || blocked)
            {
                Active = false;
                _proximity = 0f;
                _near = 0f;
                _streakFade = 0f;
                _armed = true;
                return;
            }

            float nearest = NearestCat(out Vector3 catPos);
            Vector3 me = transform.position;

            if (nearest <= SenseRange)
            {
                // 进到范围里：先闪一下（离上次闪够久、而且猫之前退出去过）。
                if (_armed && Time.time - _flashAt >= FlashCooldown)
                {
                    _flashAt = Time.time;
                    _armed = false;
                }

                Vector3 d = transform.InverseTransformDirection(catPos - me);
                d.y = 0f;
                if (d.sqrMagnitude > 1e-4f) _catDirLocal = d.normalized;
            }
            else if (nearest > RearmRange)
            {
                _armed = true;
            }

            // 光晕：随距离连续变化，没有台阶 —— 14→10 米从 0 柔和地升到 GlowAtSenseRange，再往里线性升到 1。
            // 变化速度也限住（GlowFadeSpeed），猫突然冲进来时也是「渐亮」而不是「一下亮」。
            _proximity = Mathf.MoveTowards(_proximity, GlowIntensity(nearest), GlowFadeSpeed * dt);

            float nearTarget = nearest <= SenseRange ? 1f - Mathf.Clamp01(nearest / SenseRange) : 0f;
            _near = Mathf.MoveTowards(_near, nearTarget, 2f * dt);
            _streakFade = Mathf.MoveTowards(_streakFade, nearest <= SenseRange ? 1f : 0f, 2.5f * dt);

            Active = _proximity > 0.001f || _streakFade > 0.001f || Time.time - _flashAt < FlashSeconds;

            float hz = Mathf.Lerp(PulseHzFar, PulseHzNear, _proximity);
            _phase = Mathf.Repeat(_phase + hz * dt, 1f);

            if (Active && Time.time >= _nextStreakShuffle)
            {
                // 刺痒的短线每隔一小会儿换一批位置 —— 越近换得越勤，看起来像在抖。
                _nextStreakShuffle = Time.time + Mathf.Lerp(0.16f, 0.06f, _near);
                ShuffleStreaks();
            }
        }

        /// <summary>光晕目标亮度（0~1）：GlowStartRange 外为 0，SenseRange 处为 GlowAtSenseRange，贴脸为 1。</summary>
        private static float GlowIntensity(float d)
        {
            if (d >= GlowStartRange) return 0f;
            if (d >= SenseRange)
            {
                float u = Mathf.InverseLerp(GlowStartRange, SenseRange, d);
                return GlowAtSenseRange * Mathf.SmoothStep(0f, 1f, u);
            }
            return Mathf.Lerp(GlowAtSenseRange, 1f, 1f - Mathf.Clamp01(d / SenseRange));
        }

        /// <summary>最近一只猫的距离（玩家猫 + 场上开着的猫 bot）；没有猫时返回无穷大。</summary>
        private float NearestCat(out Vector3 position)
        {
            if (Time.time >= _nextCatScan)
            {
                _nextCatScan = Time.time + CatListRefresh;
                _cats.Clear();
                foreach (SRRole r in FindObjectsOfType<SRRole>())
                {
                    if (r != _role && r.HasRole && r.IsCat) _cats.Add(r.transform);
                }
                foreach (SRCatBot bot in FindObjectsOfType<SRCatBot>())
                {
                    _cats.Add(bot.transform);
                }
            }

            Vector3 me = transform.position;
            bool meUnder = me.y < SRAudio.UndergroundY;
            float best = float.PositiveInfinity;
            position = me;
            foreach (Transform t in _cats)
            {
                if (t == null || !t.gameObject.activeInHierarchy) continue;
                Vector3 p = t.position;
                if (!SenseThroughGround && (p.y < SRAudio.UndergroundY) != meUnder) continue;

                float d = Vector3.Distance(me, p);
                if (d < best)
                {
                    best = d;
                    position = p;
                }
            }
            return best;
        }

        private void ShuffleStreaks()
        {
            // 猫在屏幕上的方向：身体坐标 x 往右、z 往前 → 屏幕上「前」= 上方。
            float catAngle = Mathf.Atan2(_catDirLocal.x, _catDirLocal.z) * Mathf.Rad2Deg;
            for (int i = 0; i < StreakCount; i++)
            {
                float uniform = Random.Range(0f, 360f);
                float toward = catAngle + Random.Range(-70f, 70f);
                _streakAngle[i] = Random.value < DirectionBias ? toward : uniform;
                _streakLen[i] = Random.Range(0.6f, 1.25f);
                _streakAlpha[i] = Random.Range(0.35f, 1f);
            }
        }

        /// <summary>SRHud 在 OnGUI 里调用（鬼魂白边之后、界面文字之前）。</summary>
        public void DrawOverlay(float w, float h, float k)
        {
            if (!Active || Event.current.type != EventType.Repaint) return;
            EnsureTexture();

            Color c = SenseColor;

            // ① 进 10 米的那一下：只让四周轻轻鼓起再落下（正弦，起落都是渐变），不盖整屏。
            float sinceFlash = Time.time - _flashAt;
            if (sinceFlash < FlashSeconds)
            {
                float f = Mathf.Sin(Mathf.Clamp01(sinceFlash / FlashSeconds) * Mathf.PI);
                GUI.color = new Color(c.r, c.g, c.b, FlashAlpha * f);
                GUI.DrawTexture(new Rect(0f, 0f, w, h), _edgeTex);
            }

            // ② 四周光晕：跟着心跳一样的节奏一亮一暗，越近越亮。
            float beat = Mathf.Pow(0.5f + 0.5f * Mathf.Cos(_phase * Mathf.PI * 2f), 3f);
            // 范围边上也要看得出来（反馈：提示不明显），所以下限给到一半以上。
            float glow = GlowAlpha * _proximity * Mathf.Lerp(0.6f, 1f, beat);
            if (glow > 0.002f)
            {
                GUI.color = new Color(c.r, c.g, c.b, glow);
                GUI.DrawTexture(new Rect(0f, 0f, w, h), _edgeTex);
            }

            if (_streakFade <= 0.001f)
            {
                GUI.color = Color.white;
                return;
            }

            // ③ 刺痒短线：从屏幕边上往中间戳的细线，偏向猫那一侧，近了更多更长。
            int count = Mathf.CeilToInt(StreakCount * Mathf.Lerp(0.5f, 1f, _near));
            Vector2 center = new Vector2(w * 0.5f, h * 0.5f);
            float rx = w * 0.47f, ry = h * 0.45f;
            float baseLen = Mathf.Min(w, h) * Mathf.Lerp(0.05f, 0.11f, _near);
            float thick = Mathf.Max(3f, 5f * k);
            Matrix4x4 saved = GUI.matrix;
            for (int i = 0; i < count; i++)
            {
                float a = _streakAngle[i] * Mathf.Deg2Rad;
                // 角度 0 = 屏幕正上方（猫在前面），顺时针。
                Vector2 dir = new Vector2(Mathf.Sin(a), -Mathf.Cos(a));
                Vector2 edge = center + new Vector2(dir.x * rx, dir.y * ry);
                float len = baseLen * _streakLen[i];

                float alpha = Mathf.Lerp(0.45f, 0.95f, _near) * _streakAlpha[i] * Mathf.Lerp(0.6f, 1f, beat) * _streakFade;
                GUI.color = new Color(c.r, c.g, c.b, alpha);
                GUIUtility.RotateAroundPivot(_streakAngle[i], edge);
                // 旋转前的短线是竖的：从边上（edge）往屏幕中心方向伸 len。
                GUI.DrawTexture(new Rect(edge.x - thick * 0.5f, edge.y, thick, len), Texture2D.whiteTexture);
                GUI.matrix = saved;
            }

            GUI.color = Color.white;
        }

        /// <summary>中间透明、越靠边越亮的一张贴图（四周光晕和闪光共用）。</summary>
        private static void EnsureTexture()
        {
            if (_edgeTex != null) return;
            const int size = 128;
            _edgeTex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.DontSave,
            };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size * 2f - 1f;
                    float v = (y + 0.5f) / size * 2f - 1f;
                    // 方形屏幕上的「离边多近」：取两轴里更靠边的那个，再柔化一下角。
                    float e = Mathf.Max(Mathf.Abs(u), Mathf.Abs(v));
                    float r = Mathf.Sqrt(u * u + v * v) / 1.4142f;
                    float edge = Mathf.Max(e, r);
                    float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.55f, 1f, edge));
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            _edgeTex.SetPixels32(px);
            _edgeTex.Apply();
        }
    }
}
