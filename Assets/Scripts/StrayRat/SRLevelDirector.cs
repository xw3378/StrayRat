// @role 单人模式的关卡流程：街区 1→2→3 →（老鼠洞）→ 冰箱 1→2→3 → 逃出。管血量、过关 / 失败面板、换关时摆奶酪和猫 bot、冰箱门的开关与判定。联机时完全不工作。
// @calls SRGame SRStorePuzzle SRLevels SRCatBot SRMouseHole SRFridge SRRole SRHud CoopDoor InteractToggle
// @tune (数值都在 SRLevels)

using System.Collections;
using System.Collections.Generic;
using MPBlocks.Gameplay;
using MPBlocks.Sync;
using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 只在房主机器、单人模式下工作（SRGame 调 <see cref="ServerBegin"/> 才启动）。
    ///
    /// 状态只有三种：等老鼠出生 → 正在玩 → 面板（过关 / 失败 / 逃出，几秒后自动进下一步）。
    /// 胜负都从这里出：SRGame 在单人模式下把「收齐奶酪」和「被抓」转给这里，而不是自己结算。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SRLevelDirector : MonoBehaviour
    {
        private enum Phase { Idle, Playing, Panel }

        public static SRLevelDirector Instance { get; private set; }

        private SRGame _game;
        private Phase _phase = Phase.Idle;
        private int _level;
        private int _nextLevel;
        private float _panelUntil;
        private float _invulnUntil;

        private readonly List<SRCatBot> _bots = new List<SRCatBot>();
        private SRMouseHole _hole;
        private SRFridge _fridge;
        private SRRole _rat;

        // 冰箱门
        private float _doorT;
        private bool _doorOpen;
        private float _doorCloseAt;

        // ── 给 HUD 读的 ────────────────────────────────────────────────
        public bool Active => _phase != Phase.Idle;
        public int Level => _level;
        public string LevelLabel => SRLevels.Label(_level);
        public int Hp { get; private set; }
        public int MaxHp => SRLevels.StartHp;
        public bool ThreatsLive => _phase == Phase.Playing;
        public bool Invulnerable => Time.time < _invulnUntil;
        public bool MouseHoleLit => _hole != null && _hole.Lit;
        public string PanelTitle { get; private set; }
        public string PanelBody { get; private set; }
        public bool ShowingPanel => _phase == Phase.Panel;
        public float PanelRemaining => Mathf.Max(0f, _panelUntil - Time.time);

        /// <summary>冰箱门预警剩余秒数；不在预警中返回 0。</summary>
        public float DoorWarnRemaining
        {
            get
            {
                if (_phase != Phase.Playing || !SRLevels.Get(_level).Fridge || _doorOpen) return 0f;
                float gap = SRLevels.Get(_level).DoorGap;
                float left = gap - _doorT;
                return left <= SRLevels.DoorWarnSeconds ? Mathf.Max(0f, left) : 0f;
            }
        }

        public bool DoorOpenNow => _doorOpen;

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>SRGame 在单人开局时调用。</summary>
        public void ServerBegin(SRGame game)
        {
            _game = game;

            _bots.Clear();
            _bots.AddRange(FindObjectsOfType<SRCatBot>(true));
            _bots.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            foreach (SRCatBot bot in _bots) bot.gameObject.SetActive(false);

            _hole = FindObjectOfType<SRMouseHole>(true);
            _fridge = FindObjectOfType<SRFridge>(true);

            Debug.Log("[SR] 关卡模式：" + _bots.Count + " 只猫 bot，老鼠洞 " + (_hole != null) + "，冰箱 " + (_fridge != null));
            StartCoroutine(WaitForRatThenStart());
        }

        private IEnumerator WaitForRatThenStart()
        {
            while (FindRat() == null) yield return new WaitForSeconds(0.2f);
            // 让 SRGame 的分角色先把人放到出生点，再由这里接手。
            yield return new WaitForSeconds(0.3f);
            LoadLevel(0);
        }

        // ── 换关 ───────────────────────────────────────────────────────
        private void LoadLevel(int index)
        {
            _level = Mathf.Clamp(index, 0, SRLevels.Count - 1);
            SRLevelCfg cfg = SRLevels.Get(_level);

            _game.ServerApplyCheeseSet(1 << _level);

            for (int i = 0; i < _bots.Count; i++)
            {
                SRCatBot bot = _bots[i];
                bool on = !cfg.Fridge && i < cfg.Cats;
                bot.gameObject.SetActive(on);
                if (!on) continue;
                bot.Configure(cfg.Patrol, cfg.Chase, cfg.Sight);
                bot.ResetToStart();
            }

            ResetDoorsAndLevers();
            if (_hole != null) _hole.SetLit(false);
            if (_fridge != null) _fridge.SnapClosed();
            _doorT = 0f;
            _doorOpen = false;

            Hp = SRLevels.StartHp;
            _invulnUntil = Time.time + SRLevels.StartGraceSeconds;
            SRRole levelRat = FindRat();
            if (levelRat != null) levelRat.ServerClearStaminaBonus();   // 吃东西攒的上限只算这一关
            SendRatToStart();

            _phase = Phase.Playing;
            SRHud hud = SRHud.Instance;
            if (hud != null) hud.Toast(cfg.Name + "  ·  FIND " + cfg.Cheese + " CHEESE");
            Debug.Log("[SR] 载入 " + cfg.Name + "（奶酪 " + cfg.Cheese + "，猫 " + cfg.Cats + "）");
        }

        private void SendRatToStart()
        {
            SRRole rat = FindRat();
            if (rat == null) return;

            rat.SetServerCaught(false);
            rat.ServerResetStamina();

            SRLevelCfg cfg = SRLevels.Get(_level);
            if (cfg.Fridge && _fridge != null)
                _game.ServerTeleport(rat, _fridge.SpawnPosition, _fridge.SpawnYaw);
            else
                _game.ServerTeleport(rat, _game.SpawnPosition(SRRole.RoleRatA), 0f);
        }

        /// <summary>每关开局把门 / 闸门关回去、拉杆复位（单人才做；联机的门开了就一直开着）。</summary>
        private static void ResetDoorsAndLevers()
        {
            foreach (CoopDoor door in FindObjectsOfType<CoopDoor>())
            {
                var open = door.GetComponent<SyncedBool>();
                if (open != null) open.SetServerValue(false);
            }

            foreach (InteractToggle toggle in FindObjectsOfType<InteractToggle>())
            {
                if (toggle.State != null) toggle.State.SetServerValue(false);
            }
        }

        // ── SRGame 转过来的事件 ────────────────────────────────────────
        public void ServerOnCheeseCollected(int left)
        {
            if (_phase != Phase.Playing || left > 0) return;

            if (_level == SRLevels.LastStreet && _hole != null)
            {
                // 街区最后一关：收齐不是过关，而是点亮老鼠洞（还得先开洞前的闸门）。
                _hole.SetLit(true);
                SRHud hud = SRHud.Instance;
                if (hud != null) hud.Toast("THE MOUSE HOLE IS OPEN  ·  END OF THE ALLEY", SRHud.AlertKind.Good);
                Debug.Log("[SR] 街区第 3 关收齐 —— 老鼠洞亮了");
                return;
            }

            Clear();
        }

        public void ServerOnCatch(SRRole rat)
        {
            if (_phase != Phase.Playing || Invulnerable || rat == null) return;
            Hurt("THE CAT GOT YOU", true);
        }

        /// <summary>店里的机关（杀虫剂喷雾）打中了老鼠：和冰箱门光一样扣血、不回起点。</summary>
        public bool ServerHazard(string why)
        {
            if (_phase != Phase.Playing || Invulnerable) return false;
            Hurt(why, false);
            return true;
        }

        private void Hurt(string why, bool sendToStart)
        {
            Hp = Mathf.Max(0, Hp - SRLevels.Damage);
            SRHud hud = SRHud.Instance;
            if (hud != null) hud.Toast(why + "  ·  -" + SRLevels.Damage + " HEALTH", SRHud.AlertKind.Danger);
            Debug.Log("[SR] " + why + "，血量 " + Hp + "/" + SRLevels.StartHp);

            if (Hp <= 0)
            {
                Fail();
                return;
            }

            _invulnUntil = Time.time + SRLevels.InvulnSeconds;
            if (!sendToStart) return;

            SendRatToStart();
            foreach (SRCatBot bot in _bots)
            {
                if (bot.gameObject.activeSelf) bot.ResetToStart();
            }
        }

        // ── 过关 / 失败 ────────────────────────────────────────────────
        private void Clear()
        {
            if (SRLevels.IsLast(_level))
            {
                ShowPanel("YOU ESCAPED", "OUT OF THE FRIDGE AND INTO THE NIGHT", SRLevels.EscapeSeconds, 0);
                return;
            }

            SRLevelCfg next = SRLevels.Get(_level + 1);
            ShowPanel(SRLevels.Get(_level).Name + " CLEAR", "NEXT: " + next.Name, SRLevels.PanelSeconds, _level + 1);
        }

        private void Fail()
        {
            ShowPanel("OUT OF HEALTH", "TRY " + SRLevels.Get(_level).Name + " AGAIN", SRLevels.PanelSeconds, _level);
        }

        private void ShowPanel(string title, string body, float seconds, int next)
        {
            _phase = Phase.Panel;
            PanelTitle = title;
            PanelBody = body;
            _panelUntil = Time.time + seconds;
            _nextLevel = next;
            if (_fridge != null) _fridge.SetDoor(false);
            _doorOpen = false;
        }

        // ── 每帧 ───────────────────────────────────────────────────────
        private void Update()
        {
            if (_phase == Phase.Idle || _game == null) return;

            if (_phase == Phase.Panel)
            {
                if (Time.time >= _panelUntil) LoadLevel(_nextLevel);
                return;
            }

            SRLevelCfg cfg = SRLevels.Get(_level);

            if (_level == SRLevels.LastStreet && _hole != null && _hole.Lit)
            {
                SRRole rat = FindRat();
                if (rat != null && FlatDist(rat.transform.position, _hole.EnterPoint) < _hole.EnterRadius)
                {
                    Clear();
                    return;
                }
            }

            if (cfg.Fridge) UpdateDoor(cfg);
        }

        /// <summary>
        /// 冰箱门：DoorGap 秒一个周期，最后 DoorWarnSeconds 秒是预警（HUD 倒数），
        /// 到点开门并**只判一次**：门口那一点到老鼠眼睛之间没东西挡 ⇒ 扣血。之后门开 DoorOpen 秒再关。
        /// </summary>
        private void UpdateDoor(SRLevelCfg cfg)
        {
            if (_doorOpen)
            {
                if (Time.time >= _doorCloseAt)
                {
                    _doorOpen = false;
                    if (_fridge != null) _fridge.SetDoor(false);
                    _doorT = 0f;
                }
                return;
            }

            _doorT += Time.deltaTime;
            if (_doorT < cfg.DoorGap) return;

            _doorOpen = true;
            _doorCloseAt = Time.time + cfg.DoorOpen;
            if (_fridge != null) _fridge.SetDoor(true);

            SRRole rat = FindRat();
            if (rat != null && !Invulnerable && DoorSees(rat)) Hurt("THE LIGHT FOUND YOU", false);
        }

        private bool DoorSees(SRRole rat)
        {
            if (_fridge == null) return false;
            Vector3 from = _fridge.DoorEye;
            Vector3 to = rat.transform.position + Vector3.up * 0.24f;

            // DefaultRaycastLayers 不含 Ignore Raycast：门洞里那层「挡人不挡光」的空气墙就放在那一层。
            if (Physics.Linecast(from, to, out RaycastHit hit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                return hit.collider != null && hit.collider.transform.root == rat.transform.root;
            }
            return true;
        }

        // ── 工具 ───────────────────────────────────────────────────────
        private SRRole FindRat()
        {
            if (_rat != null && _rat.IsSpawned && _rat.IsRat) return _rat;
            _rat = null;
            foreach (SRRole r in FindObjectsOfType<SRRole>())
            {
                if (r != null && r.IsSpawned && r.IsRat) { _rat = r; break; }
            }
            return _rat;
        }

        private static float FlatDist(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }
}
