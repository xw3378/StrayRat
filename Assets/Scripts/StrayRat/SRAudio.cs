// @role 声音总管：读 Resources/StrayRat/Audio 里的音效，放一次性的 3D 音效（叼奶酪、下井、猫扑）；标题页和 READY 页放背景音乐（开局淡出，下一次 READY 再淡入）；人在下水道里才放下水道环境声，并关掉场景里旧的水流 / 滴水声源。
//       响度直接做进了音效文件里（按人耳听感 LUFS 调好）：提醒别人的声音（惨叫 / 猫扑 -12，吱 / 易拉罐 / 喷雾警报 -14~-15，鸽子 -16）最响；
//       叼奶酪 / 下井 -18~-19；猫冲刺 -18.5、跑 -24、猫走路 -25、趟水 -27、老鼠走路 -28、音乐 -27；下水道环境声 -33 最轻。下面的音量只是在这之上的微调（1 = 原样）。
//       提醒类的声音用 AlertRolloff：近处满音量、越远越小但大半个范围里都听得清，不再是一离开 2 米就线性往下掉。
// @calls SRHud SRSewerAtmosphere SRSewerDrip
// @tune MusicVolume:float:0-1:背景音乐（最轻）
// @tune SewerAmbienceVolume:float:0-1:下水道环境声（只在下水道里）
// @tune CatWalkVolume:float:0-1:猫走路声，老鼠离猫近了才听得到
// @tune CatRunVolume:float:0-1:猫冲刺的脚步声（文件比走路响约 6.5 dB、步子快 30%），传得比走路远
// @tune RatWalkVolume:float:0-1:老鼠在街上普通走路的脚步声（比跑步轻）
// @tune WadeVolume:float:0-1:在下水道里走动的趟水声
// @tune RatRunVolume:float:0-1:老鼠冲刺的跑步声（比走路响）
// @tune NomVolume:float:0-1:叼起奶酪「啊呜」一口
// @tune ScurryVolume:float:0-1:钻下井盖的窸窣声（和跑步一样大）
// @tune RatKilledVolume:float:0-1:老鼠被抓时的惨叫（比普通吱声响，比猫扑轻一点）
// @tune YowlVolume:float:0-1:猫扑的嚎叫 + 哈气（最响）
// @tune MusicFadeOut:float:0.5-8:开局时音乐淡出用多少秒

using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StrayRat
{
    /// <summary>
    /// 不挂在场景里：第一次加载场景后自己建一个常驻物体（跨场景保留），所以标题页就有音乐。
    /// 音效文件统一放在 Resources/StrayRat/Audio，已经调成同样的响度（约 -18 dBFS），所以下面的音量就是它们之间的相对大小。
    /// </summary>
    public sealed class SRAudio : MonoBehaviour
    {
        // 文件已经按听感响度做好（见文件头），这些都是 1 = 原样的微调。
        public const float MusicVolume = 1f;
        public const float SewerAmbienceVolume = 1f;
        public const float CatWalkVolume = 1f;
        public const float CatRunVolume = 1f;       // CatRunLoop 文件本身比走路响 6.5 dB（-18.5 LUFS）
        public const float RatWalkVolume = 1f;
        public const float WadeVolume = 0.8f;        // 普通走；冲刺时 ×1.25 = 1
        public const float RatRunVolume = 1f;
        public const float NomVolume = 1f;
        public const float ScurryVolume = 1f;
        public const float RatKilledVolume = 1f;
        public const float YowlVolume = 1f;

        public const float MusicFadeOut = 3f;
        private const float MusicFadeIn = 1.5f;
        private const float SewerFade = 0.8f;

        /// <summary>一边在下水道、一边在街上：中间隔着地面，声音只剩这么一点。</summary>
        public const float ThroughGround = 0.12f;
        public const float UndergroundY = -1.2f;

        private static readonly Dictionary<string, AudioClip> Clips = new Dictionary<string, AudioClip>();
        private static SRAudio _instance;

        private AudioSource _music;
        private AudioSource _sewer;

        public static AudioClip Clip(string name)
        {
            if (Clips.TryGetValue(name, out AudioClip clip)) return clip;
            clip = Resources.Load<AudioClip>("StrayRat/Audio/" + name);
            if (clip == null) Debug.LogWarning("[SR] 找不到音效 Resources/StrayRat/Audio/" + name);
            Clips[name] = clip;
            return clip;
        }

        /// <summary>声源和听的人（本机玩家）是不是隔着地面（一个在下水道、一个在街上）。</summary>
        public static bool AcrossGround(Vector3 source) => (source.y < UndergroundY) != SRSewerAtmosphere.LocalInside;

        private static AnimationCurve _alertCurve;

        /// <summary>
        /// 「提醒别人」的声音的距离衰减：前 20% 的距离满音量，到一半距离还有约 60%，最远处才降到 0。
        /// （线性衰减从 2 米就开始掉，十几米外的鸽子、吱声几乎听不见。）
        /// </summary>
        public static void AlertRolloff(AudioSource src, float maxDistance)
        {
            if (_alertCurve == null)
            {
                _alertCurve = new AnimationCurve(
                    new Keyframe(0f, 1f), new Keyframe(0.2f, 1f), new Keyframe(0.5f, 0.6f),
                    new Keyframe(0.8f, 0.25f), new Keyframe(1f, 0f));
            }
            src.rolloffMode = AudioRolloffMode.Custom;
            src.SetCustomCurve(AudioSourceCurveType.CustomRolloff, _alertCurve);
            src.minDistance = 1f;
            src.maxDistance = maxDistance;
        }

        /// <summary>
        /// 一次性音效。self = 这件事是本机玩家自己做的：2D、不衰减；否则在 position 放 3D 声，maxDistance 外听不到。
        /// alert = 提醒别人的声音（惨叫、猫扑）：用 AlertRolloff，远一点也听得清。
        /// </summary>
        public static void PlayAt(string clipName, Vector3 position, float volume, float maxDistance, bool self, bool alert = false)
        {
            AudioClip clip = Clip(clipName);
            if (clip == null) return;

            if (!self && AcrossGround(position)) volume *= ThroughGround;

            var go = new GameObject("SFX_" + clipName);
            go.transform.position = position;
            var src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.volume = volume;
            src.spatialBlend = self ? 0f : 1f;
            if (alert) AlertRolloff(src, maxDistance);
            else
            {
                src.rolloffMode = AudioRolloffMode.Linear;
                src.minDistance = 1.5f;
                src.maxDistance = maxDistance;
            }
            src.dopplerLevel = 0f;
            src.pitch = Random.Range(0.96f, 1.04f);
            src.Play();
            Destroy(go, clip.length / src.pitch + 0.2f);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (_instance != null) return;
            var go = new GameObject("SRAudio");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<SRAudio>();
        }

        private void Awake()
        {
            _music = MakeLoop("MenuMusic");
            _sewer = MakeLoop("SewerAmbience");
            SceneManager.sceneLoaded += OnSceneLoaded;
            SilenceOldSewerAudio();
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (_instance == this) _instance = null;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => SilenceOldSewerAudio();

        private AudioSource MakeLoop(string clipName)
        {
            var src = gameObject.AddComponent<AudioSource>();
            src.clip = Clip(clipName);
            src.loop = true;
            src.playOnAwake = false;
            src.spatialBlend = 0f;
            src.volume = 0f;
            src.ignoreListenerPause = true;
            return src;
        }

        /// <summary>场景里原来的下水道声（两处水流循环 + 随机滴水）：换成新的环境声，旧的全部关掉。</summary>
        private static void SilenceOldSewerAudio()
        {
            foreach (SRSewerDrip drip in FindObjectsOfType<SRSewerDrip>(true)) drip.enabled = false;
            foreach (AudioSource src in FindObjectsOfType<AudioSource>(true))
            {
                if (src == null) continue;
                string n = src.gameObject.name;
                if (!n.StartsWith("Sewer_WaterLoop") && !n.StartsWith("Sewer_Drip")) continue;
                src.Stop();
                src.enabled = false;
            }
        }

        private void Update()
        {
            NetworkManager nm = NetworkManager.Singleton;
            bool inGame = nm != null && nm.IsListening;

            // 音乐：标题页（还没开局）和 READY 页。开局慢慢淡出；结算页不放，下一回合的 READY 页再淡入，接着上次的地方放。
            bool wantMusic = !inGame || SRHud.WaitingForReady;
            Fade(_music, wantMusic ? MusicVolume : 0f, wantMusic ? MusicVolume / MusicFadeIn : MusicVolume / MusicFadeOut, pause: true);

            // 下水道环境声：只有自己在下水道里时才有（地面上听不到）。
            bool wantSewer = inGame && SRSewerAtmosphere.LocalInside;
            Fade(_sewer, wantSewer ? SewerAmbienceVolume : 0f, SewerAmbienceVolume / SewerFade, pause: false);
        }

        private static void Fade(AudioSource src, float target, float perSecond, bool pause)
        {
            if (src == null || src.clip == null) return;

            if (target > 0f && !src.isPlaying)
            {
                if (pause && src.time > 0f) src.UnPause();
                else
                {
                    if (!pause) src.time = Random.Range(0f, src.clip.length * 0.9f);   // 环境声每次从随机一处开始
                    src.Play();
                }
            }

            src.volume = Mathf.MoveTowards(src.volume, target, perSecond * Time.unscaledDeltaTime);

            if (target <= 0f && src.volume <= 0.0001f && src.isPlaying)
            {
                if (pause) src.Pause();
                else src.Stop();
            }
        }
    }
}
