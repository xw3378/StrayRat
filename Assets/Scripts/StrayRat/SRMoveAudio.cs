// @role 每个玩家身上的移动声（SRRole 生成时自动加上）：猫走路声（老鼠离猫近了听得到）、猫冲刺声（更响、步子更快、传得更远）；老鼠在街上冲刺的跑步声；老鼠在下水道里走动 / 冲刺的趟水声。鬼魂没有脚步声。
//       别人的是 3D 声（越远越小，超出范围听不到）；自己的是 2D、小一点。一个在下水道、一个在街上时隔着地面，几乎听不到。
// @calls SRRole SRAudio SRSewerAtmosphere
// @tune CatWalkHearRange:float:4-30:猫走路声能传多远（米）
// @tune CatRunHearRange:float:8-40:猫冲刺声能传多远（米），比走路远
// @tune RatRunHearRange:float:4-40:老鼠跑步 / 趟水声能传多远（米）
// @tune RatWalkHearRange:float:2-30:老鼠走路声能传多远（米），和猫听到走路脚步的距离一致
// @tune SelfScale:float:0-1:自己听自己的脚步声有多大（相对别人听到的）

using UnityEngine;

namespace StrayRat
{
    [DisallowMultipleComponent]
    public sealed class SRMoveAudio : MonoBehaviour
    {
        public const float CatWalkHearRange = 14f;
        public const float CatRunHearRange = 26f;
        public const float RatRunHearRange = 18f;
        public const float RatWalkHearRange = 9f;
        public const float SelfScale = 0.45f;   // 自己的脚步声一直在耳边，再压低一点

        private SRRole _role;
        private AudioSource _src;
        private string _current;
        private Vector3 _last;
        private float _speed;

        private void Awake()
        {
            _role = GetComponent<SRRole>();
            _src = gameObject.AddComponent<AudioSource>();
            _src.loop = true;
            _src.playOnAwake = false;
            _src.rolloffMode = AudioRolloffMode.Linear;
            _src.minDistance = 1.2f;
            _src.maxDistance = RatRunHearRange;
            _src.dopplerLevel = 0f;
            _src.volume = 0f;
            _last = transform.position;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            // 速度用这一帧真实走了多远（别人的位置是网络插值过来的），平滑一下；瞬移（下井、重生）不算。
            Vector3 p = transform.position;
            Vector3 d = p - _last;
            d.y = 0f;
            _last = p;
            float instant = d.magnitude > 3f ? 0f : d.magnitude / dt;
            _speed = Mathf.Lerp(_speed, instant, 1f - Mathf.Exp(-dt * 10f));

            string want = null;
            float volume = 0f, range = RatRunHearRange, pitch = 1f;
            bool underground = p.y < SRAudio.UndergroundY;

            if (_role != null && _role.IsSpawned && _role.HasRole)
            {
                if (_role.IsCat)
                {
                    if (_speed > 0.5f && _role.Sprinting)
                    {
                        // 冲刺：单独一条更响、步子更快的循环（-18.5 LUFS vs 走路 -25），传得更远 ——
                        // 老鼠隔着大半条街就能听到猫在追，走路才是偷偷靠近的办法。
                        want = "CatRunLoop";
                        volume = SRAudio.CatRunVolume;
                        range = CatRunHearRange;
                    }
                    else if (_speed > 0.5f)
                    {
                        want = "CatWalkLoop";
                        volume = SRAudio.CatWalkVolume;
                        range = CatWalkHearRange;
                    }
                }
                else if (_role.IsRat && !_role.Caught)
                {
                    if (underground && _speed > 0.5f)
                    {
                        want = "SewerWadeLoop";
                        volume = SRAudio.WadeVolume * (_role.Sprinting ? 1.25f : 1f);
                        pitch = _role.Sprinting ? 1.2f : 1f;
                    }
                    else if (!underground && _role.Sprinting && _speed > 1.2f)
                    {
                        want = "RatRunningLoop";
                        volume = SRAudio.RatRunVolume;
                    }
                    else if (!underground && _speed > 0.5f)
                    {
                        want = "RatWalkLoop";
                        volume = SRAudio.RatWalkVolume;
                        range = RatWalkHearRange;
                    }
                }
            }

            bool self = _role != null && _role.IsOwner;
            if (want != null)
            {
                if (self) volume *= SelfScale;
                else if (SRAudio.AcrossGround(p)) volume *= SRAudio.ThroughGround;
            }

            if (want != null && want != _current)
            {
                AudioClip clip = SRAudio.Clip(want);
                if (clip == null) want = null;
                else
                {
                    _current = want;
                    _src.clip = clip;
                    _src.volume = 0f;
                    _src.time = Random.Range(0f, clip.length * 0.9f);
                    _src.Play();
                }
            }

            _src.spatialBlend = self ? 0f : 1f;
            // 猫的脚步对老鼠是「提醒」：用提醒的衰减（近一点就听得清）；其余脚步线性衰减。
            if (want == "CatWalkLoop" || want == "CatRunLoop") SRAudio.AlertRolloff(_src, range);
            else
            {
                _src.rolloffMode = AudioRolloffMode.Linear;
                _src.minDistance = 1.2f;
                _src.maxDistance = range;
            }
            _src.pitch = Mathf.MoveTowards(_src.pitch, pitch, dt * 2f);

            float target = want != null ? Mathf.Clamp01(volume) : 0f;
            _src.volume = Mathf.MoveTowards(_src.volume, target, dt * 4f);   // 约 0.2 秒淡入淡出，不会咔哒一声
            if (target <= 0f && _src.volume <= 0.001f && _src.isPlaying)
            {
                _src.Stop();
                _current = null;
            }
        }
    }
}
