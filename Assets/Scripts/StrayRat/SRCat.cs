// @role 猫：左键抓身边的老鼠（客户端只发申请，服务器校验是不是猫、距离、冷却），并把服务器转来的脚步声在自己屏幕上画成扩散圆环。
// @calls SRRole SRGame SRRat SRHud
// @tune CatchRange:float:0.8-4:抓取判定距离（米）
// @tune CatchCooldown:float:0.3-5:两次抓取之间的冷却（秒）
// @tune PingSeconds:float:0.3-3:脚步声圆环停留时间（秒）
// @tune PingMaxRadius:float:0.5-4:圆环最大半径（米），越大越像「很远都听得见」
// @tune CatPingSeconds:float:0.3-3:老鼠看到的猫圆环停留时间（秒）
// @tune CatPingMaxRadius:float:0.5-4:老鼠看到的猫圆环最大半径（米）

using Unity.Netcode;
using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 猫的行为：抓老鼠 + 听脚步。
    ///
    /// 「听」这件事的意义在于它是**非对称信息**：老鼠本机上报自己的位置，服务器按真实距离
    /// 筛一遍，只把听得到的那几条发给猫。老鼠跑得越快，圆环越大越亮 —— 冲刺因此有了代价。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SRCat : NetworkBehaviour
    {
        [Header("Stray Rat")]
        [Tooltip("抓取判定距离（米）。服务器用双方真实坐标复算。")]
        [SerializeField] private float catchRange = 1.1f;

        [Tooltip("两次抓取之间的冷却（秒），避免连点一次抓两只。")]
        [SerializeField] private float catchCooldown = 1.2f;

        [Tooltip("脚步声圆环停留时间（秒）。")]
        [SerializeField] private float pingSeconds = 1.1f;

        [Tooltip("脚步声圆环最大半径（米）。")]
        [SerializeField] private float pingMaxRadius = 2.6f;

        [Tooltip("圆环颜色。")]
        [SerializeField] private Color pingColor = new Color(0.85f, 0.95f, 1f, 0.85f);

        [Tooltip("老鼠看到的「猫在哪」圆环停留时间（秒）。")]
        [SerializeField] private float catPingSeconds = 1.3f;

        [Tooltip("老鼠看到的「猫在哪」圆环最大半径（米）。")]
        [SerializeField] private float catPingMaxRadius = 2.2f;

        [Tooltip("老鼠看到的「猫在哪」圆环颜色 —— 和老鼠自己的白环区分开。")]
        [SerializeField] private Color catPingColor = new Color(1f, 0.52f, 0.24f, 0.9f);

        [Tooltip("猫多久给老鼠报一次位置（秒）。越小越像「一直开着透视」。")]
        [SerializeField] private float catPingInterval = 0.45f;

        [Tooltip("老鼠能「听见」猫的最远距离（米）。超过就不发环，猫还是能靠距离藏起来。")]
        [SerializeField] private float catPingRange = 14f;

        [Tooltip("老鼠跑动声（一次性播放）。留空则不发声，只画圆环。")]
        [SerializeField] private AudioClip footstepClip;

        private SRRole _role;

        // 两个冷却分开存：_readyAt 是本机预测（只喂 HUD），_serverReadyAt 才是服务器判定用的。
        // 合并成一个字段会让房主那只猫永远抓不到人 —— 客户端先压了冷却，服务器的自己再读就还没到点。
        private float _readyAt;
        private float _serverReadyAt;

        public float CatchCooldownRemaining => Mathf.Max(0f, _readyAt - Time.time);

        private void Awake()
        {
            _role = GetComponent<SRRole>();
        }

        /// <summary>服务器/客户端都可调用：找到场景里那只猫。</summary>
        public static SRCat FindCat()
        {
            foreach (SRCat cat in FindObjectsOfType<SRCat>())
            {
                if (cat._role != null && cat._role.IsCat) return cat;
            }

            return null;
        }

        private void Update()
        {
            ReportFootstepsToRats();   // 服务器侧：猫的脚步 → 老鼠屏幕上的橙色环（不受 IsOwner 限制）

            if (!IsOwner) return;
            if (_role == null || !_role.IsCat) return;
            if (_role.Stuck) return;   // 黏在绿黏液里：扑不出去
            SRHud hud = SRHud.Instance;
            if (hud != null && hud.BlocksGameInput) return;   // 开局前等 READY：点 READY 按钮不算扑

            if (Input.GetMouseButtonDown(0) && Time.time >= _readyAt)
            {
                _readyAt = Time.time + catchCooldown; // 本机先压冷却，HUD 立刻有反馈
                SRHud.MarkTaught(SRHud.TutPounce);    // 中间那块「左键扑」的教学提示从此不再出现
                RequestCatchServerRpc();

                // 扑出去：0.2 秒、1.5 倍速往前冲（SRMover.Lunge）。
                SRMover mover = GetComponent<SRMover>();
                if (mover != null) mover.Lunge();
            }
        }

        private float _serverYowlAt;

        // ── 反方向的那条信息：老鼠也能「听见」猫 ────────────────────────────
        // 原来只有单向（老鼠的脚步 → 猫的屏幕），猫是纯猎手、老鼠全瞎。
        // 现在补上反方向：猫只要在动，就按固定间隔把自己的位置发给两只老鼠（鬼魂也算），
        // 老鼠屏幕上会在猫脚下荡开一个**橙色**的环 —— 和老鼠自己的白环颜色分开，
        // 一眼看得出这一圈是谁。跑得越快环越大，老鼠能读出「猫在走还是在冲」。
        // 超过 catPingRange 不发：猫仍然可以靠拉开距离藏起来，只是不能在近处无声接近。

        private Vector3 _catLastPos;
        private float _catPingTimer;

        private void ReportFootstepsToRats()
        {
            if (!IsServer || !IsSpawned) return;
            if (_role == null || !_role.IsCat) return;

            Vector3 now = transform.position;
            float step = Vector3.Distance(now, _catLastPos);
            _catLastPos = now;

            if (step > 3f) return;   // 被瞬移回出生点，不算脚步

            _catPingTimer += Time.deltaTime;
            if (_catPingTimer < catPingInterval) return;

            float speed = Time.deltaTime > 0.00001f ? step / Time.deltaTime : 0f;
            if (speed < 0.8f) return;   // 站着不动 = 完全安静，这时候老鼠找不到它

            _catPingTimer = 0f;
            SendCatPing(now, Mathf.Clamp01(speed / 7f));
        }

        private void SendCatPing(Vector3 position, float loudness)
        {
            NetworkManager nm = NetworkManager.Singleton;
            if (nm == null) return;

            var targets = new System.Collections.Generic.List<ulong>();
            foreach (ulong id in nm.ConnectedClientsIds)
            {
                if (id == OwnerClientId) continue;   // 猫自己不需要看自己的环
                targets.Add(id);
            }

            if (targets.Count == 0) return;

            var p = new ClientRpcParams
            {
                Send = new ClientRpcSendParams { TargetClientIds = targets.ToArray() },
            };

            CatHeardClientRpc(position, Mathf.Max(0.35f, loudness), p);
        }

        [ClientRpc]
        private void CatHeardClientRpc(Vector3 position, float loudness, ClientRpcParams rpcParams = default)
        {
            // 远了就不画：既看不见，也省一个 LineRenderer。
            NetworkManager nm = NetworkManager.Singleton;
            if (nm != null && nm.LocalClient != null && nm.LocalClient.PlayerObject != null)
            {
                Vector3 me = nm.LocalClient.PlayerObject.transform.position;
                if (Vector3.Distance(me, position) > catPingRange) return;
            }

            StartCoroutine(Ripple(position, loudness, catPingColor, catPingSeconds, catPingMaxRadius));
        }

        [ClientRpc]
        private void PounceClientRpc(Vector3 position)
        {
            SRAudio.PlayAt("CatYowl", position + Vector3.up * 0.3f, SRAudio.YowlVolume, 32f, IsOwner, alert: true);
        }

        [ServerRpc]
        private void RequestCatchServerRpc(ServerRpcParams rpcParams = default)
        {
            if (!IsServer) return;

            // 三条校验，对应作业里 Request 那一页：是不是猫、冷却过了没、老鼠在不在范围内。
            if (!_role.IsCat || _role.Caught || _role.Stuck) return;
            if (Time.time < _serverReadyAt) return;

            // 每一扑都嚎一声（扑空也嚎），所有人都听得到。服务器自己限一下频率，改客户端也刷不了屏。
            SRGame yowlGame = SRGame.Instance;
            bool live = yowlGame == null || (!yowlGame.WaitingReady && !yowlGame.Ended);
            if (live && Time.time >= _serverYowlAt)
            {
                _serverYowlAt = Time.time + 0.9f;
                PounceClientRpc(transform.position);
            }

            SRRole best = null;
            float bestDistance = catchRange;

            foreach (SRRole candidate in FindObjectsOfType<SRRole>())
            {
                if (candidate == null || !candidate.IsRat || candidate.Caught) continue;

                float d = Vector3.Distance(candidate.transform.position, transform.position);
                if (d > bestDistance) continue;

                bestDistance = d;
                best = candidate;
            }

            if (best == null) return;

            _serverReadyAt = Time.time + catchCooldown;

            SRGame game = SRGame.Instance;
            if (game != null) game.ServerCatchRat(best, rpcParams.Receive.SenderClientId);
        }

        /// <summary>服务器用：把一条听得到的脚步声发给猫（只有猫的屏幕会收到）。</summary>
        public void NotifySound(Vector3 position, float loudness)
        {
            if (!IsServer || !IsSpawned) return;

            ulong target = OwnerClientId;
            var parameters = new ClientRpcParams
            {
                Send = new ClientRpcSendParams { TargetClientIds = new[] { target } },
            };

            SoundHeardClientRpc(position, Mathf.Clamp01(loudness), parameters);
        }

        [ClientRpc]
        private void SoundHeardClientRpc(Vector3 position, float loudness, ClientRpcParams rpcParams = default)
        {
            if (footstepClip != null)
            {
                AudioSource.PlayClipAtPoint(footstepClip, position, Mathf.Lerp(0.25f, 0.7f, loudness));
            }

            StartCoroutine(Ripple(position, loudness));
        }

        private System.Collections.IEnumerator Ripple(Vector3 position, float loudness)
        {
            return Ripple(position, loudness, pingColor, pingSeconds, pingMaxRadius);
        }

        private System.Collections.IEnumerator Ripple(Vector3 position, float loudness,
                                                      Color tint, float seconds, float maxRadius)
        {
            var go = new GameObject("SoundPing");
            go.transform.position = position + Vector3.up * 0.06f;

            var line = go.AddComponent<LineRenderer>();
            line.material = new Material(Shader.Find("Sprites/Default"));
            line.useWorldSpace = false;
            line.loop = true;
            line.widthMultiplier = 0.05f;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.positionCount = 32;

            for (int i = 0; i < line.positionCount; i++)
            {
                float a = i / (float)line.positionCount * Mathf.PI * 2f;
                line.SetPosition(i, new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)));
            }

            float radius = Mathf.Lerp(maxRadius * 0.6f, maxRadius, loudness);

            float t = 0f;
            while (t < seconds)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / seconds);

                go.transform.localScale = Vector3.one * Mathf.Lerp(0.12f, radius, k);
                float alpha = Mathf.Lerp(tint.a, 0f, k);
                line.startColor = new Color(tint.r, tint.g, tint.b, alpha);
                line.endColor = line.startColor;

                yield return null;
            }

            Destroy(go);
        }
    }
}
