// @role 让「进下水道」这件事在画面上成立：本机玩家在地下时压暗环境光、加浓雾；回到地面自动恢复。
// @tune AmbientInside:float:0-1:地下时的环境光强度
// @tune FogInside:float:0-0.2:地下时的雾浓度（指数平方）
// @tune BlendSeconds:float:0.1-3:进出的过渡时间（秒）

using Unity.Netcode;
using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 地下没有天空光。街区的环境光强度是 1.35（见 SRDuskSetup），照进封闭管道里
    /// 会把「很阴暗」冲淡成「阴天室内」。这里在本机玩家沉到地面以下时，
    /// 把环境光压到 0.08、雾换成暗青色 —— 只改本机的 RenderSettings，
    /// 所以别人在地面上看到的仍然是黄昏。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SRSewerAtmosphere : MonoBehaviour
    {
        [SerializeField] private float insideY = -1.2f;
        [Tooltip("地下时的环境光强度。0.08 几乎全黑，只剩灯泡照到的一圈 —— 取 0.14 还能看出墙的轮廓。")]
        [SerializeField] private float ambientInside = 0.14f;
        [SerializeField] private float fogInside = 0.028f;
        [SerializeField] private Color fogColorInside = new Color(0.02f, 0.045f, 0.04f);
        [SerializeField] private float blendSeconds = 0.85f;

        private float _baseAmbient;
        private Color _baseFogColor;
        private float _baseFogDensity;
        private float _weight;

        /// <summary>本机玩家这一刻在不在下水道里（HUD 用来决定要不要显示区域提示）。</summary>
        public static bool LocalInside { get; private set; }

        private void Awake()
        {
            _baseAmbient = RenderSettings.ambientIntensity;
            _baseFogColor = RenderSettings.fogColor;
            _baseFogDensity = RenderSettings.fogDensity;
        }

        private void Update()
        {
            bool inside = IsLocalInside();
            if (inside && !LocalInside) LogAudioState();
            LocalInside = inside;

            float k = 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(0.05f, blendSeconds));
            _weight = Mathf.Lerp(_weight, inside ? 1f : 0f, k);

            RenderSettings.ambientIntensity = Mathf.Lerp(_baseAmbient, ambientInside, _weight);
            RenderSettings.fogColor = Color.Lerp(_baseFogColor, fogColorInside, _weight);
            RenderSettings.fogDensity = Mathf.Lerp(_baseFogDensity, fogInside, _weight);
        }

        /// <summary>
        /// 第一次沉到地下时打一行：水声是不是真的在播。
        /// WebGL 的音频要等第一次点击才解锁，这条日志是「哗啦啦」真的响了的唯一证据。
        /// </summary>
        private static void LogAudioState()
        {
            int playing = 0;
            int total = 0;

            foreach (AudioSource source in FindObjectsOfType<AudioSource>())
            {
                if (source == null || source.clip == null) continue;
                total++;
                if (source.isPlaying) playing++;
            }

            Debug.Log("[SR] 进入下水道：音频源播放中 " + playing + "/" + total);
        }

        private void OnDestroy()
        {
            // 别把街区留在阴沟的配色里。
            RenderSettings.ambientIntensity = _baseAmbient;
            RenderSettings.fogColor = _baseFogColor;
            RenderSettings.fogDensity = _baseFogDensity;
        }

        private bool IsLocalInside()
        {
            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null || manager.LocalClient == null) return false;

            var player = manager.LocalClient.PlayerObject;
            return player != null && player.transform.position.y < insideY;
        }
    }
}
