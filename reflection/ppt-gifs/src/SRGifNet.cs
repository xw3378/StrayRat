using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using MPBlocks.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StrayRat.EditorTools
{
    /// <summary>
    /// 两台本机实例联机：主机当猫（拍猫的视角），客户端当老鼠（从街面跑过去）。
    /// 只在录制副本里存在。
    /// </summary>
    public static class SRGifNet
    {
        public static void RunHost()
        {
            Directory.CreateDirectory("/tmp/gif");
            EditorSceneManager.OpenScene("Assets/Scenes/StrayRat.unity");
            var go = new GameObject("SRGifNet");
            go.AddComponent<SRGifNetRunner>().role = "host";
            EditorApplication.EnterPlaymode();
        }

        public static void RunGuest()
        {
            Directory.CreateDirectory("/tmp/gif");
            EditorSceneManager.OpenScene("Assets/Scenes/StrayRat.unity");
            var go = new GameObject("SRGifNet");
            go.AddComponent<SRGifNetRunner>().role = "guest";
            EditorApplication.EnterPlaymode();
        }
    }

    public sealed class SRGifNetRunner : MonoBehaviour
    {
        public string role = "host";

        private const int W = 720;
        private const int H = 405;
        private const int FPS = 25;

        private Camera cam;
        private RenderTexture rt;
        private Texture2D tex;
        private int frame;
        private string outDir = "/tmp/gif/net";

        private IEnumerator Start()
        {
            yield return new WaitForSeconds(0.8f);

            NetBootstrap boot = FindObjectOfType<NetBootstrap>();
            if (boot == null) { Debug.Log("[NET] no bootstrap"); EditorApplication.Exit(1); yield break; }

            if (role == "host")
            {
                SRGame.SinglePlayerRequested = false;
                boot.StartServer();
                // 必须在第一次分配角色之前，让房主直接当猫
                for (int i = 0; i < 200; i++)
                {
                    SRGame g = SRGame.Instance;
                    if (g != null && g.IsServer) { g.DebugHostPlaysCat(); Debug.Log("[NET] host=cat"); break; }
                    yield return null;
                }
                yield return HostFlow();
            }
            else
            {
                boot.StartClient("127.0.0.1");
                yield return GuestFlow();
            }
        }

        // ── 主机：等客人、点 READY、摆位、拍猫视角 ──────────────────────
        private IEnumerator HostFlow()
        {
            SRGame game = null;
            for (int i = 0; i < 600; i++)
            {
                game = SRGame.Instance;
                if (game != null && game.IsServer && game.IsSpawned) break;
                yield return null;
            }
            if (game == null) { Debug.Log("[NET] no game"); EditorApplication.Exit(1); yield break; }

            Debug.Log("[NET] server up, waiting guest");
            float deadline = Time.realtimeSinceStartup + 150f;
            while (Time.realtimeSinceStartup < deadline && game.NetworkManager.ConnectedClientsIds.Count < 2)
                yield return new WaitForSeconds(0.3f);
            Debug.Log("[NET] clients=" + game.NetworkManager.ConnectedClientsIds.Count);

            // 等两个角色都分好
            SRRole cat = null, mouse = null;
            for (int i = 0; i < 600; i++)
            {
                cat = null; mouse = null;
                foreach (SRRole r in FindObjectsOfType<SRRole>())
                {
                    if (!r.HasRole) continue;
                    if (r.IsCat) cat = r;
                    else if (r.IsRat) mouse = r;
                }
                if (cat != null && mouse != null) break;
                yield return new WaitForSeconds(0.2f);
            }
            if (cat == null || mouse == null) { Debug.Log("[NET] roles missing"); EditorApplication.Exit(1); yield break; }
            Debug.Log("[NET] cat=" + cat.name + " mouse=" + mouse.name);

            // 直接替两边点 READY
            game.ServerSetReady(cat, true);
            game.ServerSetReady(mouse, true);
            for (int i = 0; i < 200 && game.WaitingReady; i++) yield return new WaitForSeconds(0.1f);
            Debug.Log("[NET] round started waitingReady=" + game.WaitingReady);

            // 把老鼠摆到猫左前方，让它沿街跑过去
            Vector3 c = cat.transform.position;
            Vector3 start = new Vector3(c.x - 7.5f, c.y, c.z - 2.2f);
            game.ServerTeleport(mouse, start, 90f);
            yield return new WaitForSeconds(1.2f);

            // 猫站定、朝街面看
            SRGifDrive.Active = true;
            SRGifDrive.Yaw = 90f;
            SRGifDrive.MoveY = 0f;
            SRGifDrive.MoveX = 0f;

            // 通知客人：什么时候开始跑
            float epoch = Time.realtimeSinceStartup + 1.5f;
            File.WriteAllText("/tmp/gif/plan.txt",
                (System.DateTime.UtcNow.AddSeconds(1.5).Ticks / System.TimeSpan.TicksPerMillisecond).ToString() + " " + 90f);

            MakeCamera(c + Vector3.up * 0.34f, new Vector3(c.x + 8f, c.y + 0.28f, c.z - 1.6f));
            outDir = "/tmp/gif/net";
            Directory.CreateDirectory(outDir);
            recording = true;

            yield return new WaitForSeconds(1.0f);
            // 让客人的老鼠跑起来：直接驱动它（同一台机器上的 ServerRpc 也照常走）
            yield return new WaitForSeconds(1.0f);

            yield return new WaitForSeconds(9f);
            recording = false;
            yield return new WaitForSeconds(0.3f);
            Debug.Log("[NET] host frames=" + frame);
            EditorApplication.Exit(0);
        }

        // ── 客人：当老鼠，按约定的时间从街面跑过去 ─────────────────────
        private IEnumerator GuestFlow()
        {
            SRRole me = null;
            float tRole = Time.realtimeSinceStartup + 70f;
            while (Time.realtimeSinceStartup < tRole)
            {
                foreach (SRRole r in FindObjectsOfType<SRRole>())
                    if (r.IsOwner && r.HasRole) { me = r; break; }
                if (me != null) break;
                yield return new WaitForSeconds(0.1f);
            }
            if (me == null) { Debug.Log("[NET] guest has no role"); EditorApplication.Exit(1); yield break; }
            Debug.Log("[NET] guest role=" + me.Role + " pos=" + me.transform.position);

            // 等主机的开跑信号
            long epochMs = 0;
            float tPlan = Time.realtimeSinceStartup + 90f;
            while (Time.realtimeSinceStartup < tPlan)
            {
                if (File.Exists("/tmp/gif/plan.txt"))
                {
                    string[] parts = File.ReadAllText("/tmp/gif/plan.txt").Trim().Split(' ');
                    if (parts.Length >= 1 && long.TryParse(parts[0], out epochMs)) break;
                }
                yield return new WaitForSeconds(0.2f);
            }
            if (epochMs == 0) { Debug.Log("[NET] no plan"); EditorApplication.Exit(1); yield break; }

            long nowMs = System.DateTime.UtcNow.Ticks / System.TimeSpan.TicksPerMillisecond;
            while (nowMs < epochMs) { yield return new WaitForSeconds(0.05f); nowMs = System.DateTime.UtcNow.Ticks / System.TimeSpan.TicksPerMillisecond; }

            SRGifDrive.Active = true;
            SRGifDrive.Yaw = 90f;
            SRGifDrive.MoveY = 1f;
            SRGifDrive.Sprint = false;
            Debug.Log("[NET] guest start run");
            yield return new WaitForSeconds(7f);
            SRGifDrive.MoveY = 0f;
            yield return new WaitForSeconds(0.3f);
            EditorApplication.Exit(0);
        }

        private void MakeCamera(Vector3 pos, Vector3 look)
        {
            var go = new GameObject("GifCam");
            cam = go.AddComponent<Camera>();
            cam.fieldOfView = 62f;
            cam.nearClipPlane = 0.02f;
            cam.farClipPlane = 200f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.04f, 0.05f, 0.07f);
            cam.depth = 50f;
            cam.transform.position = pos;
            cam.transform.rotation = Quaternion.LookRotation(look - pos);

            rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 4;
            rt.Create();
            cam.targetTexture = rt;
            tex = new Texture2D(W, H, TextureFormat.RGB24, false);
        }

        private bool recording;

        private void LateUpdate()
        {
            if (!recording || cam == null) return;
            cam.Render();
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply(false);
            RenderTexture.active = null;
            File.WriteAllBytes(Path.Combine(outDir, "f" + frame.ToString("D4") + ".png"), tex.EncodeToPNG());
            frame++;
        }
    }
}
