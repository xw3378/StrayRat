// @role 绿色黏液：街区 1-3 每关、联机每回合各藏一瓶 —— 放在这一关抽中的「黏液店」正中（没有店时退回原来的藏点）。活着的老鼠碰到就捡起，随时按 F 在脚下倒出一滩半径 2 米的亮绿黏液；猫（玩家或 bot）第一次踩进去就被黏住 2 秒，不能走也不能抓，老鼠照常能在里面跑。没被踩到的黏液 6 秒后干掉。服务器判定，所有屏幕画瓶子和黏液。
// @calls SRGame SRRole SRCatBot SRHud SRStore SRStorePuzzle
// @tune SpillRadius:float:0.5-5:黏液半径（米），也是猫被黏住的判定范围
// @tune StuckSeconds:float:0.5-6:猫被黏住多久（秒）
// @tune SpillLifetime:float:1-30:没被踩到时黏液在地上留多久（秒）
// @tune PickupRange:float:0.3-2:老鼠离瓶子多近自动捡起（米）

using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 不是网络对象：网络状态借用 SRGame（瓶子在不在、在哪）和 SRRole（谁拿着、猫是不是被黏住）。
    /// 这样不用往场景里加新的 NetworkObject，也就不用重新跑 SRBuild。
    ///
    /// 服务器这一侧：每帧看有没有老鼠碰到瓶子、有没有猫踩进黏液。
    /// 所有机器这一侧：按 SRGame 的状态摆瓶子，按 ClientRpc 生成 / 收掉黏液的画面。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SRSpill : MonoBehaviour
    {
        [Header("Stray Rat")]
        [Tooltip("黏液半径（米）。地上那一滩画多大，猫在多大范围里会被黏住。")]
        [SerializeField] private float spillRadius = 2f;

        [Tooltip("猫被黏住多久（秒）。")]
        [SerializeField] private float stuckSeconds = 2f;

        [Tooltip("没被踩到时黏液在地上留多久（秒）。")]
        [SerializeField] private float spillLifetime = 6f;

        [Tooltip("老鼠离瓶子多近自动捡起（米）。")]
        [SerializeField] private float pickupRange = 0.8f;

        public static readonly Color SpillGreen = new Color(0.45f, 1f, 0.2f, 1f);

        // ── 藏瓶子的地方（世界坐标，y 运行时贴地）─────────────────────
        // 「垃圾箱背后」的点只给 x：运行时找到那个 x 上的垃圾箱，放在它和楼后墙之间的人行道上
        // （楼的进深是随机的，垃圾箱跟着后墙走，所以 z 不能写死）。
        // 长椅没有碰撞体，椅面底下也是一个从远处看不见的角落。
        private struct Spot
        {
            public Vector3 Pos;
            public bool BehindDumpster;

            public Spot(float x, float z, bool behindDumpster)
            {
                Pos = new Vector3(x, 0f, z);
                BehindDumpster = behindDumpster;
            }
        }

        private static readonly Spot[] StreetSpots =
        {
            new Spot(4f, -19.45f, true),     // 街区 1：后巷西段，垃圾箱背后（那只猫 bot 就在这段巡逻）
            new Spot(-6f, 8.2f, false),      // 街区 2：主街北侧人行道最西头，长椅底下
            new Spot(25f, -19.45f, true),    // 街区 3：庭院出口西边那只垃圾箱背后
        };

        private static readonly Spot MultiplayerSpot = new Spot(-17f, -19.45f, true); // 后巷最西头的垃圾箱背后

        public static SRSpill Instance { get; private set; }

        public float StuckSeconds => stuckSeconds;

        private SRGame _game;

        // 服务器：地上还在生效的黏液
        private struct Puddle
        {
            public int Id;
            public Vector3 Pos;
            public float Expires;
            public bool Used;
        }

        private readonly List<Puddle> _puddles = new List<Puddle>();
        private int _nextId = 1;

        // 所有机器：黏液和瓶子的画面
        private sealed class PuddleView
        {
            public int Id;
            public GameObject Root;
            public Material Mat;
            public Light Glow;
            public float Born;
            public float EndAt = -1f;
            public float FlashUntil;
        }

        private readonly List<PuddleView> _views = new List<PuddleView>();
        private GameObject _bottle;
        private Light _bottleLight;
        private static Material _sharedSpriteMat;

        private void Awake()
        {
            Instance = this;
            _game = GetComponent<SRGame>();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            ClearViews();
            if (_bottle != null) Destroy(_bottle);
        }

        // ── 服务器 ─────────────────────────────────────────────────────
        /// <summary>
        /// 服务器：换关 / 重开时调用（SRGame.ServerApplyCheeseSet 里）。
        /// 清掉所有人手里的瓶子和地上的黏液，再把这一关的瓶子放回藏点。冰箱关没有猫，所以不放。
        /// </summary>
        public void ServerResetForMask(int mask)
        {
            if (_game == null || !_game.IsServer) return;

            foreach (SRRole role in FindObjectsOfType<SRRole>())
            {
                if (role == null) continue;
                role.ServerSetHasSpill(false);
                role.ServerUnstick();
            }

            _puddles.Clear();
            _game.ServerSpillCleared(-1);

            // 这一关抽中的黏液店（SRGame 在调这里之前已经摆好店门）：瓶子放店堂正中。
            // 冰箱关没有店也没有猫，TrySpotFor 也找不到点 —— 不放。
            bool found = TrySpotFor(mask, out Spot spot);
            if (found && SRStore.TryGetSpillStore(out SRStore store))
            {
                // 谜题的终点（台阶顶上 / 迷宫最深处 / 铁笼里）；没有谜题就是店堂中间
                _game.ServerSetSpillPickup(true, store.GoalPoint);
                return;
            }

            _game.ServerSetSpillPickup(found, found ? Resolve(spot) : Vector3.zero);
        }

        private static bool TrySpotFor(int mask, out Spot spot)
        {
            spot = default;
            if (mask == SRGame.MultiplayerCheeseBit)
            {
                spot = MultiplayerSpot;
                return true;
            }

            for (int i = 0; i < StreetSpots.Length; i++)
            {
                if (mask == 1 << i)
                {
                    spot = StreetSpots[i];
                    return true;
                }
            }

            return false;
        }

        /// <summary>服务器：老鼠按了 F。</summary>
        public void ServerPour(SRRole rat)
        {
            if (_game == null || !_game.IsServer || _game.Ended) return;
            if (rat == null || !rat.IsRat || !rat.HasSpill) return;

            rat.ServerSetHasSpill(false);

            // 从脚下往下找地面；射线起点在老鼠身体里，不会打到它自己的碰撞体。
            Vector3 pos = GroundBelow(rat.transform.position + Vector3.up * 0.3f, 1.5f, rat.transform.position);
            var puddle = new Puddle { Id = _nextId++, Pos = pos, Expires = Time.time + spillLifetime };
            _puddles.Add(puddle);

            _game.ServerSpillPoured(puddle.Id, pos, spillRadius, rat.OwnerClientId, rat.RoleLabel);
            Debug.Log("[SR] " + rat.RoleLabel + " 倒了一滩绿黏液 @ " + pos);
        }

        private void Update()
        {
            if (_game != null && _game.IsServer && _game.IsSpawned) ServerTick();
            UpdateBottleView();
            UpdatePuddleViews();
        }

        private void ServerTick()
        {
            if (_game.Ended) return;

            // 1) 捡瓶子：只有活着、手里没有瓶子的老鼠能捡。
            if (_game.SpillPickupAvailable)
            {
                Vector3 bottle = _game.SpillPickupPos;
                foreach (SRRole role in FindObjectsOfType<SRRole>())
                {
                    if (role == null || !role.IsRat || role.Caught || role.HasSpill) continue;
                    if (!Near(role.transform.position, bottle, pickupRange)) continue;
                    // 店里的瓶子：隔着货架 / 铁笼 / 台子边沿够不着，得真的走到跟前
                    if (SRStore.Containing(bottle) != null &&
                        !SRStorePuzzle.ClearLine(role.transform.position + Vector3.up * 0.2f, bottle + Vector3.up * 0.12f,
                                                 role.transform, null)) continue;

                    role.ServerSetHasSpill(true);
                    _game.ServerSetSpillPickup(false, bottle);
                    _game.ServerSpillPicked(role.OwnerClientId, role.RoleLabel);
                    Debug.Log("[SR] " + role.RoleLabel + " 捡到了绿黏液");
                    break;
                }
            }

            // 2) 黏液：过期就收掉；没用过的看有没有猫踩进来。
            for (int i = _puddles.Count - 1; i >= 0; i--)
            {
                Puddle p = _puddles[i];
                if (Time.time >= p.Expires)
                {
                    _puddles.RemoveAt(i);
                    _game.ServerSpillCleared(p.Id);
                    continue;
                }

                if (p.Used) continue;

                string who = null;
                foreach (SRRole role in FindObjectsOfType<SRRole>())
                {
                    if (role == null || !role.IsCat || role.Stuck) continue;
                    if (!Near(role.transform.position, p.Pos, spillRadius)) continue;
                    role.ServerStick(stuckSeconds);
                    who = role.RoleLabel;
                    break;
                }

                if (who == null)
                {
                    foreach (SRCatBot bot in FindObjectsOfType<SRCatBot>())
                    {
                        if (bot == null || bot.Stuck) continue;
                        if (!Near(bot.transform.position, p.Pos, spillRadius)) continue;
                        bot.StickFor(stuckSeconds);
                        who = "The cat";
                        break;
                    }
                }

                if (who == null) continue;

                // 用掉了：画面再留到猫挣脱为止，然后干掉。
                p.Used = true;
                p.Expires = Time.time + stuckSeconds;
                _puddles[i] = p;
                _game.ServerSpillTrapped(p.Id, who, stuckSeconds);
                Debug.Log("[SR] " + who + " 踩进绿黏液，黏住 " + stuckSeconds + "s");
            }
        }

        /// <summary>水平距离在范围内，高度差也不能太大（下水道里的猫不会被街上的黏液黏住）。</summary>
        private static bool Near(Vector3 a, Vector3 b, float radius)
        {
            if (Mathf.Abs(a.y - b.y) > 1.2f) return false;
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return dx * dx + dz * dz <= radius * radius;
        }

        /// <summary>
        /// 垃圾箱背后的点：找 x 上最近的垃圾箱碰撞体（SRBlock 生成的 "DumpsterCol"），
        /// 放在它背面（朝楼那一侧）再往里 0.6 米 —— 正好是人行道中间。找不到就用写死的坐标。
        /// </summary>
        private static Vector3 Resolve(Spot spot)
        {
            if (!spot.BehindDumpster) return PlaceOnGround(spot.Pos);

            BoxCollider best = null;
            float bestDx = 3f;
            foreach (BoxCollider box in FindObjectsOfType<BoxCollider>())
            {
                if (box == null || box.name != "DumpsterCol") continue;
                Vector3 c = box.bounds.center;
                if (c.z > -15f) continue;   // 只认后巷里的
                float dx = Mathf.Abs(c.x - spot.Pos.x);
                if (dx >= bestDx) continue;
                bestDx = dx;
                best = box;
            }

            if (best == null) return PlaceOnGround(spot.Pos);

            Bounds b = best.bounds;
            return PlaceOnGround(new Vector3(b.center.x, 0f, b.max.z + 0.6f));
        }

        /// <summary>藏点：先确认那里没被墙 / 箱子占着（被占就往巷子中间挪一点），再贴地。</summary>
        private static Vector3 PlaceOnGround(Vector3 spot)
        {
            Vector3 p = spot;
            Vector3 nudge = spot.z < -10f ? Vector3.back * 0.2f : Vector3.zero;
            for (int i = 0; i < 6 && nudge != Vector3.zero; i++)
            {
                // 0.35 米高：在人行道（0.16）上面，只会碰到墙、箱子这种真挡路的东西。
                Vector3 probe = new Vector3(p.x, 0.35f, p.z);
                if (!Physics.CheckSphere(probe, 0.12f, ~0, QueryTriggerInteraction.Ignore)) break;
                p += nudge;
            }

            return GroundBelow(new Vector3(p.x, 1.0f, p.z), 3f, new Vector3(p.x, 0.05f, p.z));
        }

        private static Vector3 GroundBelow(Vector3 from, float length, Vector3 fallback)
        {
            RaycastHit[] hits = Physics.RaycastAll(from, Vector3.down, length, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            Vector3 point = fallback;
            foreach (RaycastHit h in hits)
            {
                if (h.collider == null || h.collider.GetComponentInParent<SRRole>() != null) continue;
                if (h.distance >= best) continue;
                best = h.distance;
                point = h.point;
            }

            return point;
        }

        // ── 所有机器：SRGame 的 ClientRpc 转过来 ───────────────────────
        public void ClientPoured(int id, Vector3 pos, float radius, ulong ratClientId, string ratLabel)
        {
            _views.Add(BuildPuddle(id, pos, radius));

            SRHud hud = SRHud.Instance;
            if (hud == null) return;
            SRRole me = LocalRole();
            if (me != null && me.OwnerClientId == ratClientId) hud.Toast("GREEN SPILL POURED  ·  LURE THE CAT IN", SRHud.AlertKind.Spill);
            else if (me != null && me.IsCat) hud.Toast("WATCH OUT  ·  " + ratLabel.ToUpperInvariant() + " POURED A GREEN SPILL", SRHud.AlertKind.Danger);
            else hud.Toast(ratLabel.ToUpperInvariant() + " POURED THE GREEN SPILL", SRHud.AlertKind.Spill);
        }

        public void ClientPicked(ulong ratClientId, string ratLabel)
        {
            SRHud hud = SRHud.Instance;
            if (hud == null) return;
            SRRole me = LocalRole();
            if (me != null && me.OwnerClientId == ratClientId) hud.Toast("YOU FOUND A GREEN SPILL  ·  PRESS F TO POUR IT", SRHud.AlertKind.Spill);
            else if (me != null && me.IsRat) hud.Toast(ratLabel.ToUpperInvariant() + " FOUND THE GREEN SPILL", SRHud.AlertKind.Spill);
            // 猫不知道有人捡到了：倒出来那一刻它才发现。
        }

        public void ClientTrapped(int id, string who, float seconds)
        {
            foreach (PuddleView v in _views)
            {
                if (v.Id == id) v.FlashUntil = Time.time + 0.35f;
            }

            SRHud hud = SRHud.Instance;
            if (hud == null) return;
            SRRole me = LocalRole();
            // 猫自己那一侧由任务框按「是否被黏住」实时显示，这里不再另发提示。
            if (me != null && me.IsCat) return;
            hud.Toast("THE CAT IS STUCK  ·  RUN", SRHud.AlertKind.Spill, seconds);
        }

        public void ClientCleared(int id)
        {
            foreach (PuddleView v in _views)
            {
                if (id < 0 || v.Id == id)
                {
                    if (v.EndAt < 0f) v.EndAt = Time.time + (id < 0 ? 0f : 0.45f);
                }
            }
        }

        private static SRRole LocalRole()
        {
            NetworkManager nm = NetworkManager.Singleton;
            if (nm == null) return null;
            foreach (SRRole role in FindObjectsOfType<SRRole>())
            {
                if (role != null && role.IsOwner) return role;
            }
            return null;
        }

        // ── 画面：瓶子 ─────────────────────────────────────────────────
        private void UpdateBottleView()
        {
            bool show = _game != null && _game.IsSpawned && _game.SpillPickupAvailable;
            if (!show)
            {
                if (_bottle != null && _bottle.activeSelf) _bottle.SetActive(false);
                return;
            }

            if (_bottle == null) BuildBottle();
            if (!_bottle.activeSelf) _bottle.SetActive(true);

            Vector3 basePos = _game.SpillPickupPos;
            float t = Time.time;
            _bottle.transform.position = basePos + Vector3.up * (0.02f + Mathf.Sin(t * 2.2f) * 0.015f);
            _bottle.transform.rotation = Quaternion.Euler(0f, t * 40f, 0f);
            if (_bottleLight != null) _bottleLight.intensity = 0.55f + Mathf.Sin(t * 3.1f) * 0.15f;
        }

        /// <summary>一个小小的绿瓶子：瓶身 + 瓶颈 + 软木塞，外加一点点绿光（藏得好就看不见）。</summary>
        private void BuildBottle()
        {
            _bottle = new GameObject("GreenSpillBottle");

            Material glass = NewSpriteMat(new Color(0.22f, 0.85f, 0.18f, 0.92f));
            Material cork = NewSpriteMat(new Color(0.42f, 0.30f, 0.18f, 1f));

            Part(PrimitiveType.Cylinder, _bottle.transform, new Vector3(0f, 0.07f, 0f), new Vector3(0.09f, 0.07f, 0.09f), glass);
            Part(PrimitiveType.Sphere, _bottle.transform, new Vector3(0f, 0.14f, 0f), new Vector3(0.09f, 0.05f, 0.09f), glass);
            Part(PrimitiveType.Cylinder, _bottle.transform, new Vector3(0f, 0.18f, 0f), new Vector3(0.035f, 0.03f, 0.035f), glass);
            Part(PrimitiveType.Cylinder, _bottle.transform, new Vector3(0f, 0.215f, 0f), new Vector3(0.04f, 0.012f, 0.04f), cork);

            var lightGo = new GameObject("Glow");
            lightGo.transform.SetParent(_bottle.transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 0.15f, 0f);
            _bottleLight = lightGo.AddComponent<Light>();
            _bottleLight.type = LightType.Point;
            _bottleLight.color = SpillGreen;
            _bottleLight.range = 1.1f;
            _bottleLight.intensity = 0.55f;
            _bottleLight.shadows = LightShadows.None;
        }

        private static void Part(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            Collider c = go.GetComponent<Collider>();
            if (c != null) Destroy(c);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        // ── 画面：黏液 ─────────────────────────────────────────────────
        private PuddleView BuildPuddle(int id, Vector3 pos, float radius)
        {
            var root = new GameObject("GreenSpill_" + id);
            root.transform.position = pos + Vector3.up * 0.02f;

            Material mat = NewSpriteMat(Color.white);
            mat.renderQueue = 3000;

            var rng = new System.Random(id * 7919);

            // 主体：一滩不规则的圆，边缘最亮 —— 那一圈亮边就是 2 米的判定范围。
            var main = new GameObject("Puddle");
            main.transform.SetParent(root.transform, false);
            main.AddComponent<MeshFilter>().sharedMesh = BlobMesh(radius, rng,
                new Color(0.20f, 0.78f, 0.08f, 0.55f),
                new Color(0.30f, 0.90f, 0.12f, 0.62f),
                new Color(0.55f, 1.00f, 0.22f, 0.88f),
                new Color(0.80f, 1.00f, 0.45f, 1.00f));
            SetupRenderer(main.AddComponent<MeshRenderer>(), mat);

            // 几颗亮一点的「气泡」，让它看起来是液体而不是一张贴纸。
            for (int i = 0; i < 6; i++)
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2f;
                float d = Mathf.Lerp(0.25f, 0.75f, (float)rng.NextDouble()) * radius;
                float r = Mathf.Lerp(0.07f, 0.16f, (float)rng.NextDouble());
                var bubble = new GameObject("Bubble");
                bubble.transform.SetParent(root.transform, false);
                bubble.transform.localPosition = new Vector3(Mathf.Cos(a) * d, 0.004f, Mathf.Sin(a) * d);
                var light = new Color(0.75f, 1f, 0.55f, 0.55f);
                bubble.AddComponent<MeshFilter>().sharedMesh = BlobMesh(r, rng, light, light, light, new Color(0.9f, 1f, 0.7f, 0.2f));
                SetupRenderer(bubble.AddComponent<MeshRenderer>(), mat);
            }

            var lightGo = new GameObject("Glow");
            lightGo.transform.SetParent(root.transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 0.5f, 0f);
            Light glow = lightGo.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.color = SpillGreen;
            glow.range = radius * 1.8f;
            glow.intensity = 1.3f;
            glow.shadows = LightShadows.None;

            root.transform.localScale = new Vector3(0.15f, 1f, 0.15f);
            return new PuddleView { Id = id, Root = root, Mat = mat, Glow = glow, Born = Time.time };
        }

        private static void SetupRenderer(MeshRenderer r, Material mat)
        {
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        private void UpdatePuddleViews()
        {
            float now = Time.time;
            for (int i = _views.Count - 1; i >= 0; i--)
            {
                PuddleView v = _views[i];
                if (v.Root == null)
                {
                    _views.RemoveAt(i);
                    continue;
                }

                // 倒出来的那 0.3 秒往外摊开。
                float spread = Mathf.Clamp01((now - v.Born) / 0.3f);
                spread = 1f - (1f - spread) * (1f - spread);
                float s = Mathf.Lerp(0.15f, 1f, spread);
                v.Root.transform.localScale = new Vector3(s, 1f, s);

                float fade = 1f;
                if (v.EndAt >= 0f)
                {
                    fade = Mathf.Clamp01((v.EndAt - now) / 0.45f);
                    if (now >= v.EndAt)
                    {
                        Destroy(v.Root);
                        Destroy(v.Mat);
                        _views.RemoveAt(i);
                        continue;
                    }
                }

                float pulse = 0.92f + Mathf.Sin(now * 3.4f + v.Id) * 0.08f;
                float flash = now < v.FlashUntil ? 1.6f : 1f;
                v.Mat.color = new Color(Mathf.Min(1f, flash), 1f, Mathf.Min(1f, flash * 0.8f), fade * pulse);
                if (v.Glow != null) v.Glow.intensity = 1.3f * fade * pulse * flash;
            }
        }

        private void ClearViews()
        {
            foreach (PuddleView v in _views)
            {
                if (v.Root != null) Destroy(v.Root);
                if (v.Mat != null) Destroy(v.Mat);
            }
            _views.Clear();
        }

        /// <summary>
        /// 一滩不规则的圆：中心点 + 三圈顶点（0.7 / 0.96 / 1.0 倍半径），每圈一个颜色，
        /// 最外面那条窄窄的亮边标出判定范围。半径在 0.88…1.0 之间起伏，所以亮边不会超出判定圈。
        /// </summary>
        private static Mesh BlobMesh(float radius, System.Random rng, Color center, Color inner, Color edge, Color rim)
        {
            const int n = 48;
            float p1 = (float)rng.NextDouble() * 6.283f;
            float p2 = (float)rng.NextDouble() * 6.283f;
            float p3 = (float)rng.NextDouble() * 6.283f;

            float[] ringScale = { 0.70f, 0.96f, 1.0f };
            Color[] ringColor = { inner, edge, rim };

            var verts = new Vector3[1 + n * ringScale.Length];
            var colors = new Color[verts.Length];
            verts[0] = Vector3.zero;
            colors[0] = center;

            for (int i = 0; i < n; i++)
            {
                float a = i / (float)n * Mathf.PI * 2f;
                float k = 0.94f + 0.035f * Mathf.Sin(3f * a + p1) + 0.017f * Mathf.Sin(5f * a + p2) + 0.008f * Mathf.Sin(11f * a + p3);
                for (int ring = 0; ring < ringScale.Length; ring++)
                {
                    float r = radius * k * ringScale[ring];
                    int idx = 1 + ring * n + i;
                    verts[idx] = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                    colors[idx] = ringColor[ring];
                }
            }

            var tris = new List<int>(n * 3 * (1 + 2 * (ringScale.Length - 1)));
            for (int i = 0; i < n; i++)
            {
                int a = 1 + i;
                int b = 1 + (i + 1) % n;
                tris.Add(0); tris.Add(b); tris.Add(a);
            }

            for (int ring = 0; ring < ringScale.Length - 1; ring++)
            {
                for (int i = 0; i < n; i++)
                {
                    int a0 = 1 + ring * n + i;
                    int a1 = 1 + ring * n + (i + 1) % n;
                    int b0 = 1 + (ring + 1) * n + i;
                    int b1 = 1 + (ring + 1) * n + (i + 1) % n;
                    tris.Add(a0); tris.Add(a1); tris.Add(b0);
                    tris.Add(a1); tris.Add(b1); tris.Add(b0);
                }
            }

            var mesh = new Mesh { name = "SpillBlob" };
            mesh.vertices = verts;
            mesh.colors = colors;
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Sprites/Default：不受光、带透明度、认顶点色。气味线和鬼魂老鼠用的也是它。</summary>
        private static Material NewSpriteMat(Color color)
        {
            if (_sharedSpriteMat == null) _sharedSpriteMat = new Material(Shader.Find("Sprites/Default"));
            var m = new Material(_sharedSpriteMat) { color = color };
            return m;
        }
    }
}
