// @role 单人模式的猫 bot：沿后巷来回踱步；老鼠进了它的视野（锥形 + 不被墙挡）就追，追丢了回到路线上。只在房主机器上跑，抓人走 SRGame 的正常流程。
// @calls SRGame SRRole SRHud SRLevelDirector SRSpill SRStore
// @tune Speed:float:0.3-3:巡逻步速（米/秒）
// @tune ChaseSpeed:float:1-5:追击速度（米/秒），低于老鼠冲刺 3.9
// @tune SightDist:float:3-25:视野距离（米）
// @tune SightDot:float:-1-1:视野锥宽度（与朝向夹角余弦下限；0.35 ≈ 140° 总视角）
// @tune SightClose:float:0-6:这个距离以内不看朝向也能察觉（米）
// @tune CatchDist:float:0.3-3:多近算抓住（米）
// @tune LoseSeconds:float:0.5-10:看不见多久就放弃追击（秒）

using System.Collections.Generic;
using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 从 GameTwo 的 NbCat 改过来的猫 bot。规则基本照搬：
    /// - 平时沿 <see cref="route"/> 往返踱步，到端点停一下再掉头；
    /// - 视野 = 身前锥形（SightDist 内、夹角余弦 ≥ SightDot），SightClose 内不看朝向；中间不能隔着墙；
    /// - 看见就追「最后看见的位置」，而不是老鼠当前坐标 —— 否则它会隔着楼抄直线；
    /// - 连续 LoseSeconds 看不见，或者追到最后位置人已经不在，就放弃、回最近的路点继续踱步。
    ///
    /// 它不是网络对象：单人模式只有房主一台机器，所以只在本机跑。
    /// 没有碰撞体、没有 NavMesh，避墙靠前方的短球扫掠（Steer），贴地靠向下的射线。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SRCatBot : MonoBehaviour
    {
        /// <summary>传给 SRGame.ServerCatchRat 的「抓人者」id：bot 没有客户端。</summary>
        public const ulong BotClientId = ulong.MaxValue;

        private float _stuckUntil;

        /// <summary>被绿黏液黏住：这段时间不走、不抓。</summary>
        public bool Stuck => Time.time < _stuckUntil;

        /// <summary>SRSpill 调用：黏住若干秒。</summary>
        public void StickFor(float seconds) => _stuckUntil = Time.time + Mathf.Max(0f, seconds);

        [Header("Patrol")]
        [Tooltip("巡逻路线（世界坐标），首尾往返。")]
        [SerializeField] private Vector3[] route;

        [Tooltip("巡逻步速（米/秒）。")]
        [SerializeField] private float speed = 1.4f;

        [Tooltip("到端点后站多久再掉头（秒）。")]
        [SerializeField] private float turnPause = 0.5f;

        [Header("Chase")]
        [Tooltip("追击速度（米/秒）。比老鼠走路 2.6 快、比冲刺 3.9 慢：冲刺一定甩得掉。")]
        [SerializeField] private float chaseSpeed = 3.0f;

        [Tooltip("视野距离（米）。")]
        [SerializeField] private float sightDist = 10f;

        [Tooltip("视野锥：老鼠方向与猫朝向夹角的余弦下限。0.35 ≈ 总视角 140°。")]
        [SerializeField] private float sightDot = 0.35f;

        [Tooltip("这个距离以内不看朝向也能察觉（米）。")]
        [SerializeField] private float sightClose = 2.5f;

        [Tooltip("多近算抓住（米），和玩家猫的 catchRange 一样。")]
        [SerializeField] private float catchDist = 1.1f;

        [Tooltip("连续看不见多久就放弃追击（秒）。")]
        [SerializeField] private float loseSeconds = 3.2f;

        [Header("Body")]
        [Tooltip("眼睛离地高度（米），和玩家猫一样。")]
        [SerializeField] private float eyeHeight = 0.31f;

        [Tooltip("前方避墙探针离地高度（米）。要高过 16 公分的路缘，否则会被路缘挡住上不了人行道。")]
        [SerializeField] private float probeUp = 0.30f;

        [Tooltip("避墙探针半径（米）。")]
        [SerializeField] private float probeRadius = 0.10f;

        [Tooltip("避墙探针前探距离（米）。")]
        [SerializeField] private float probeDist = 0.40f;

        [Tooltip("看见老鼠时叫一声（可留空）。")]
        [SerializeField] private AudioSource meow;

        private int _idx = 1;
        private int _dir = 1;
        private float _wait;
        private float _lost;
        private bool _chasing;
        private Vector3 _lastSeen;
        private float _nextMeow;

        private readonly List<SRRole> _rats = new List<SRRole>();
        private float _ratsAt = -1f;

        public bool Chasing => _chasing;

        // 听到店里的响动（SRStorePuzzle 的「易拉罐地面」）：跑到那间店门口，守一会儿再走。
        private bool _investigating;
        private float _lingerUntil;

        /// <summary>服务器：去 point 看看（当成「最后看见老鼠的位置」去追），到了以后守 linger 秒。</summary>
        public void Investigate(Vector3 point, float linger)
        {
            _chasing = true;
            _investigating = true;
            _lastSeen = point;
            // 路可能很长：多给一段「看不见也不放弃」的时间
            _lost = -Mathf.Max(0f, linger + 8f);
            _lingerUntil = -1f;
            _investigateLinger = linger;
        }

        private float _investigateLinger;

        // ── 看门猫：店里易拉罐一响，在街对面生成一只，过马路到店门口来回踱步 ──
        private bool _guard;
        private bool _leaving;
        private float _paceSeconds;
        private float _paceUntil = -1f;
        private Vector3[] _paceRoute;
        private Vector3 _home;

        public bool IsGuard => _guard;

        /// <summary>
        /// 服务器：变成看门猫。从 spawn（街对面）径直走过马路到 a，在 a ↔ b 之间来回踱 paceSeconds 秒，
        /// 再走回 spawn 消失。中途看见老鼠照常追；追丢了回来接着踱。
        /// 为什么不让巡逻的猫走过来：bot 没有寻路，隔着整排楼根本走不到店门口。
        /// </summary>
        public void BeginGuard(Vector3 spawn, Vector3 a, Vector3 b, float paceSeconds)
        {
            _guard = true;
            _leaving = false;
            _paceSeconds = paceSeconds;
            _paceUntil = -1f;
            _home = spawn;
            _paceRoute = new[] { a, b };
            route = _paceRoute;
            _idx = 0;
            _dir = 1;
            _chasing = false;
            _investigating = false;
            _lost = 0f;
            _wait = 0f;
            _stuckUntil = 0f;
            transform.position = Ground(spawn);
            Vector3 look = a - spawn;
            look.y = 0f;
            if (look.sqrMagnitude > 1e-3f) transform.rotation = Quaternion.LookRotation(look.normalized);
        }

        /// <summary>服务器：又响了一次 —— 踱步时间重新计满（已经在往回走就掉头回来）。</summary>
        public void ExtendGuard()
        {
            if (!_guard) return;
            if (_leaving)
            {
                _leaving = false;
                route = _paceRoute;
                _idx = 0;
                _dir = 1;
                _paceUntil = -1f;
                return;
            }
            if (_paceUntil > 0f) _paceUntil = Time.time + _paceSeconds;
        }

        /// <summary>按关卡改速度和视野（SRLevelDirector 换关时调用）。</summary>
        public void Configure(float patrolSpeed, float chaseSpeedValue, float sight)
        {
            if (patrolSpeed > 0f) speed = patrolSpeed;
            if (chaseSpeedValue > 0f) chaseSpeed = chaseSpeedValue;
            if (sight > 0f) sightDist = sight;
        }

        /// <summary>回到路线起点、清掉追击状态。开局和每次重开时调用。</summary>
        public void ResetToStart()
        {
            _stuckUntil = 0f;
            _chasing = false;
            _investigating = false;
            _lost = 0f;
            _wait = 0f;
            _idx = route != null && route.Length > 1 ? 1 : 0;
            _dir = 1;

            if (route == null || route.Length == 0) return;

            Vector3 start = route[0];
            transform.position = Ground(start);
            if (route.Length > 1)
            {
                Vector3 look = route[1] - start;
                look.y = 0f;
                if (look.sqrMagnitude > 1e-3f) transform.rotation = Quaternion.LookRotation(look.normalized);
            }
        }

        private void Update()
        {
            SRGame game = SRGame.Instance;
            if (game == null || !game.IsServer || game.Ended) return;
            if (route == null || route.Length == 0) return;

            // 关卡面板 / 换关期间全场停住；被抓后的无敌秒数里看不见老鼠。
            SRLevelDirector director = SRLevelDirector.Instance;
            if (director != null && director.Active && !director.ThreatsLive) return;
            bool blind = director != null && director.Active && director.Invulnerable;

            // 踩进绿黏液：原地黏住，不走也不扑。
            if (Stuck) return;

            SRRole target = NearestLivingRat();
            bool see = !blind && target != null && CanSee(target);

            if (see)
            {
                if (!_chasing || _investigating) OnSpotted();
                _investigating = false;
                _chasing = true;
                _lost = 0f;
                _lastSeen = target.transform.position;
            }
            else if (_chasing)
            {
                _lost += Time.deltaTime;
                if (_lost > loseSeconds) GiveUp();
            }

            // 抓人放在移动之前：已经贴到身上了就别再往前挤。
            if (_chasing && !blind && target != null && !target.Caught &&
                FlatDist(transform.position, target.transform.position) < catchDist)
            {
                game.ServerCatchRat(target, BotClientId);
                GiveUp();
                return;
            }

            Vector3 goal = _chasing ? _lastSeen : route[_idx];
            float moveSpeed = _chasing ? chaseSpeed : speed;

            Vector3 flat = goal - transform.position;
            flat.y = 0f;
            float dist = flat.magnitude;

            if (_guard && !_chasing && dist < 0.6f)
            {
                // 回到街对面了：消失
                if (_leaving)
                {
                    Destroy(gameObject);
                    return;
                }
                // 第一次走到店门口才开始计时
                if (_paceUntil < 0f) _paceUntil = Time.time + _paceSeconds;
            }

            if (_guard && !_leaving && !_chasing && _paceUntil > 0f && Time.time > _paceUntil)
            {
                _leaving = true;
                route = new[] { _home };
                _idx = 0;
                return;
            }

            if (!_chasing && dist < 0.5f)
            {
                _wait += Time.deltaTime;
                if (_wait < turnPause) return;
                _wait = 0f;
                StepRoute();
                return;
            }

            // 听见响动跑过来的：到了门口先守着，左右张望，守够了再放弃。
            if (_investigating && dist < 0.8f)
            {
                if (_lingerUntil < 0f) _lingerUntil = Time.time + _investigateLinger;
                if (Time.time < _lingerUntil)
                {
                    Face(new Vector3(Mathf.Sin(Time.time * 1.3f), 0f, Mathf.Cos(Time.time * 1.3f)));
                    return;
                }
                GiveUp();
                return;
            }

            // 追到「最后看见的位置」还是没人：老鼠绕走了，放弃。
            if (_chasing && dist < 0.6f)
            {
                GiveUp();
                return;
            }

            if (dist < 0.001f) return;

            Vector3 move = Steer(flat / dist, target);
            Vector3 next = transform.position + move * (moveSpeed * Time.deltaTime);

            // 猫太大，进不了店：这一步会跨进某间店就原地不动（门口的猫挡也会挡住它的视线，
            // 老鼠躲在店里几秒后它就会放弃追击）。巡逻时直接掉头。
            if (SRStore.CatBlocked(transform.position, next))
            {
                if (!_chasing) StepRoute();
                return;
            }

            transform.position = Ground(next);
            Face(move);
        }

        private void OnSpotted()
        {
            if (meow != null && meow.clip != null && Time.time >= _nextMeow)
            {
                meow.Play();
                _nextMeow = Time.time + meow.clip.length + 1.5f;
            }

            SRHud hud = SRHud.Instance;
            if (hud != null) hud.Toast("THE CAT SAW YOU. RUN!", SRHud.AlertKind.Danger);
        }

        /// <summary>放弃追击，回离自己最近的路点继续踱步。</summary>
        private void GiveUp()
        {
            _chasing = false;
            _investigating = false;
            _lost = 0f;
            _wait = 0f;

            int best = 0;
            float bestD = float.MaxValue;
            for (int i = 0; i < route.Length; i++)
            {
                float d = FlatDist(transform.position, route[i]);
                if (d < bestD) { bestD = d; best = i; }
            }
            _idx = best;
        }

        private void StepRoute()
        {
            if (route.Length <= 1) return;
            _idx += _dir;
            if (_idx >= route.Length) { _idx = route.Length - 2; _dir = -1; }
            else if (_idx < 0) { _idx = 1; _dir = 1; }
        }

        private SRRole NearestLivingRat()
        {
            if (Time.time - _ratsAt > 0.5f)
            {
                _ratsAt = Time.time;
                _rats.Clear();
                foreach (SRRole r in FindObjectsOfType<SRRole>())
                {
                    if (r != null && r.IsSpawned && r.IsRat) _rats.Add(r);
                }
            }

            SRRole best = null;
            float bestD = float.MaxValue;
            foreach (SRRole r in _rats)
            {
                if (r == null || r.Caught) continue;   // 鬼魂抓不到，也不追
                float d = FlatDist(transform.position, r.transform.position);
                if (d < bestD) { bestD = d; best = r; }
            }
            return best;
        }

        /// <summary>锥形视野 + 视线不被挡。老鼠眼高 0.24 米，看它的眼睛而不是头顶上方。</summary>
        private bool CanSee(SRRole rat)
        {
            Vector3 eye = transform.position + Vector3.up * eyeHeight;
            Vector3 at = rat.transform.position + Vector3.up * 0.24f;
            Vector3 d = at - eye;
            float dist = d.magnitude;
            if (dist > sightDist) return false;

            Vector3 flat = new Vector3(d.x, 0f, d.z);
            if (flat.sqrMagnitude < 1e-4f) return true;

            if (dist > sightClose)
            {
                Vector3 fwd = new Vector3(transform.forward.x, 0f, transform.forward.z).normalized;
                if (Vector3.Dot(fwd, flat.normalized) < sightDot) return false;
            }

            if (Physics.Linecast(eye, at, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider != null && hit.collider.transform.root != rat.transform.root) return false;
            }

            return true;
        }

        /// <summary>前方短距离球扫掠：撞到墙就沿表面滑开。撞到老鼠不算障碍（交给距离判定）。</summary>
        private Vector3 Steer(Vector3 dir, SRRole rat)
        {
            Vector3 o = transform.position + Vector3.up * probeUp;
            if (!Physics.SphereCast(o, probeRadius, dir, out RaycastHit h, probeDist, ~0, QueryTriggerInteraction.Ignore))
                return dir;
            if (h.collider == null) return dir;
            if (rat != null && h.collider.transform.root == rat.transform.root) return dir;

            Vector3 n = h.normal;
            n.y = 0f;
            if (n.sqrMagnitude < 1e-4f) return dir;

            Vector3 slide = Vector3.ProjectOnPlane(dir, n.normalized);
            slide.y = 0f;
            return slide.sqrMagnitude > 1e-4f ? slide.normalized : dir;
        }

        /// <summary>贴地：从上方 0.6 米往下找最高的朝上地面（路面 / 人行道 / 石板）。</summary>
        private static Vector3 Ground(Vector3 p)
        {
            var origin = new Vector3(p.x, p.y + 0.6f, p.z);
            RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, 1.5f, ~0, QueryTriggerInteraction.Ignore);

            float best = float.NegativeInfinity;
            foreach (RaycastHit hit in hits)
            {
                if (hit.normal.y < 0.7f) continue;
                if (hit.collider.GetComponentInParent<SRRole>() != null) continue;   // 别踩到老鼠头上
                if (hit.point.y > best) best = hit.point.y;
            }

            if (float.IsNegativeInfinity(best)) return p;
            return new Vector3(p.x, best, p.z);
        }

        private void Face(Vector3 dir)
        {
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-5f) return;
            Quaternion want = Quaternion.LookRotation(dir);
            transform.rotation = Quaternion.Slerp(transform.rotation, want, 7f * Time.deltaTime);
        }

        private static float FlatDist(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }
}
