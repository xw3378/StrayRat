using System.Collections;
using System.IO;
using System.Reflection;
using MPBlocks.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StrayRat.EditorTools
{
    public static class SRGifRec
    {
        public static void Run()
        {
            Directory.CreateDirectory("/tmp/gif");
            EditorSceneManager.OpenScene("Assets/Scenes/StrayRat.unity");
            EditorApplication.EnterPlaymode();
        }

        /// <summary>进入 Play 时自己装配 Runner —— 不依赖编辑器里临时物体的存留。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoBoot()
        {
            string clip = System.Environment.GetEnvironmentVariable("SR_GIF_CLIP");
            if (string.IsNullOrEmpty(clip)) return;
            Debug.Log("[GIF] autoboot clip=" + clip);
            GameObject go = new GameObject("SRGifRec");
            go.AddComponent<SRGifRunner>().clip = clip;
        }
    }

    /// <summary>录制副本里的演出 + 抓帧。走真角色、真碰撞、真 R/E 逻辑。</summary>
    public sealed class SRGifRunner : MonoBehaviour
    {
        public string clip = "both";

        private const int W = 720;
        private const int H = 405;
        private const int FPS = 25;

        private Camera cam;
        private RenderTexture rt;
        private Texture2D tex;
        private SRRole rat;
        private SRMover mover;
        private int frame;
        private bool recording;
        private string outDir;

        private float _camBack = 1.15f, _camSide = 0.95f, _camUp = 0.52f, _lookAhead = 0.22f, _lookUp = 0.10f;
        private bool _fixedCam;
        private Vector3 _fixedPos, _fixedLook;

        private IEnumerator Start()
        {
            Debug.Log("[GIF] runner start, clip=" + clip);
            yield return new WaitForSeconds(0.8f);

            SRGame.SinglePlayerRequested = true;
            NetBootstrap boot = FindObjectOfType<NetBootstrap>();
            Debug.Log("[GIF] bootstrap=" + (boot != null));
            if (boot != null) boot.StartServer();
            Debug.Log("[GIF] server start requested");

            float waitUntil = Time.realtimeSinceStartup + 25f;
            while (rat == null)
            {
                foreach (SRRole r in FindObjectsOfType<SRRole>())
                    if (r.IsRat && r.IsOwner) { rat = r; break; }
                if (Time.realtimeSinceStartup > waitUntil)
                {
                    Debug.Log("[GIF] no rat after 25s — abort");
                    EditorApplication.Exit(1);
                    yield break;
                }
                yield return null;
            }
            mover = rat.GetComponent<SRMover>();
            yield return new WaitForSeconds(2.0f);

            SRGame sg = SRGame.Instance;
            if (sg != null) sg.ServerApplyCheeseSet(-1);
            yield return new WaitForSeconds(0.6f);

            Time.captureFramerate = FPS;
            MakeCamera();
            SRGifDrive.Active = true;
            SRGifDrive.Yaw = rat.transform.eulerAngles.y;

            Debug.Log("[GIF] clip=" + clip + " rat=" + rat.transform.position);

            if (clip == "scent" || clip == "both" || clip == "all") yield return ClipScent();
            if (clip == "chase" || clip == "all") yield return ClipChase();
            if (clip == "gap" || clip == "both" || clip == "all") yield return ClipGap();

            recording = false;
            yield return new WaitForSeconds(0.2f);
            Debug.Log("[GIF] done");
            EditorApplication.Exit(0);
        }

        private void MakeCamera()
        {
            var go = new GameObject("GifCam");
            cam = go.AddComponent<Camera>();
            cam.fieldOfView = 45f;
            cam.nearClipPlane = 0.02f;
            cam.farClipPlane = 200f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.04f, 0.05f, 0.07f);
            cam.depth = 50f;

            rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 4;
            rt.Create();
            cam.targetTexture = rt;
            tex = new Texture2D(W, H, TextureFormat.RGB24, false);
        }

        /// <summary>把「自己」的身体打开 —— SRRole 在 IsOwner 分支里会关掉它，否则相机会卡在模型里。</summary>
        private void ShowBody()
        {
            bool isCat = rat != null && rat.IsCat;
            foreach (Transform t in rat.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "RatBody") t.gameObject.SetActive(!isCat);
                else if (t.name == "CatBody") t.gameObject.SetActive(isCat);
            }
        }

        private void Grab()
        {
            cam.Render();
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply(false);
            RenderTexture.active = null;
            File.WriteAllBytes(Path.Combine(outDir, "f" + frame.ToString("D4") + ".png"), tex.EncodeToPNG());
            frame++;
        }

        private void LateUpdate()
        {
            if (!recording || cam == null || rat == null) return;

            ShowBody();

            if (_fixedCam)
            {
                if (frame == 0)
                {
                    cam.transform.position = _fixedPos;
                    cam.transform.rotation = Quaternion.LookRotation(_fixedLook - _fixedPos);
                }
            }
            else
            {
                // 第三人称跟拍：参数取自 SRSpectator（角色 34 cm 高，1.1 m 外、抬高 30 cm 正好整只入画）。
                Vector3 fwd = rat.transform.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
                fwd.Normalize();
                Vector3 right = Vector3.Cross(Vector3.up, fwd);
                cam.transform.position = rat.transform.position - fwd * 0.88f + right * 0.26f + Vector3.up * 0.26f;
                cam.transform.rotation = Quaternion.LookRotation(
                    (rat.transform.position + Vector3.up * 0.12f) - cam.transform.position);
            }

            if (frame % 10 == 0)
            {
                Renderer rd = rat.GetComponentInChildren<Renderer>();
                Vector3 vp = cam.WorldToViewportPoint(rat.transform.position);
                string s = "[GIF] f" + frame + " vp=" + vp.ToString("F2");
                if (rd != null)
                {
                    Vector3 a = cam.WorldToViewportPoint(rd.bounds.min);
                    Vector3 b = cam.WorldToViewportPoint(rd.bounds.max);
                    s += " pxH=" + Mathf.RoundToInt(Mathf.Abs(b.y - a.y) * H)
                       + " pxW=" + Mathf.RoundToInt(Mathf.Abs(b.x - a.x) * W)
                       + " size=" + rd.bounds.size.ToString("F2");
                }
                Debug.Log(s);
            }

            Grab();
        }

        private void BeginClip(string name)
        {
            outDir = "/tmp/gif/" + name;
            Directory.CreateDirectory(outDir);
            frame = 0;
            recording = true;
        }

        private static void Call(object target, string method)
        {
            MethodInfo mi = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic);
            if (mi != null) mi.Invoke(target, null);
            else Debug.LogWarning("[GIF] method not found: " + method);
        }

        private SRCheese NearestStreetCheese()
        {
            SRCheese best = null;
            float bd = float.MaxValue;
            foreach (SRCheese ch in FindObjectsOfType<SRCheese>())
            {
                if (ch.Collected || !ch.gameObject.activeInHierarchy) continue;
                Vector3 p = ch.transform.position;
                if (Mathf.Abs(p.z) > 5.4f || p.y > 1.2f) continue;
                float d = Vector3.Distance(p, rat.transform.position);
                if (d < bd) { bd = d; best = ch; }
            }
            return best;
        }

        private IEnumerator WalkTo(Vector3 target, float stopAt, float maxSeconds)
        {
            int frames = Mathf.RoundToInt(maxSeconds * FPS);
            for (int i = 0; i < frames; i++)
            {
                Vector3 to = target - rat.transform.position;
                to.y = 0f;
                if (to.magnitude <= stopAt) break;
                SRGifDrive.Yaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
                SRGifDrive.MoveY = 1f;
                SRGifDrive.MoveX = 0f;
                yield return null;
            }
            SRGifDrive.MoveY = 0f;
            SRGifDrive.MoveX = 0f;
        }

        private IEnumerator ClipScent()
        {
            SRCheese cheese = NearestStreetCheese();
            if (cheese == null) { Debug.Log("[GIF] no street cheese"); yield break; }
            Debug.Log("[GIF] target cheese " + cheese.name + " " + cheese.transform.position);

            Vector3 fromRat = rat.transform.position - cheese.transform.position;
            fromRat.y = 0f;
            if (fromRat.sqrMagnitude < 0.01f) fromRat = Vector3.forward;
            fromRat.Normalize();
            Vector3 stand = cheese.transform.position + fromRat * 2.6f;
            stand.y = cheese.transform.position.y + 0.02f;

            SRGifDrive.Yaw = Mathf.Atan2(-fromRat.x, -fromRat.z) * Mathf.Rad2Deg;
            mover.TeleportLocal(stand, Quaternion.Euler(0f, SRGifDrive.Yaw, 0f));

            _fixedCam = false;
            _camBack = 0.78f; _camSide = 0.20f; _camUp = 0.30f; _lookAhead = 0.55f; _lookUp = 0.02f;
            BeginClip("scent");

            for (int i = 0; i < 10; i++) yield return null;
            Call(rat.GetComponent<SRRat>(), "TrySmell");
            for (int i = 0; i < 6; i++) yield return null;
            yield return WalkTo(cheese.transform.position, 0.75f, 2.6f);
            for (int i = 0; i < 4; i++) yield return null;
            Call(rat.GetComponent<SRRat>(), "TryContext");
            for (int i = 0; i < 26; i++) yield return null;
            recording = false;
            yield return new WaitForSeconds(0.4f);
        }

        private IEnumerator ClipChase()
        {
            SRCatBot bot = null;
            foreach (SRCatBot b in FindObjectsOfType<SRCatBot>())
                if (b != null && b.gameObject.activeInHierarchy) { bot = b; break; }
            if (bot == null) { Debug.Log("[GIF] no active cat bot"); yield break; }

            Vector3 f = bot.transform.forward;
            f.y = 0f; f.Normalize();
            Vector3 start = bot.transform.position + f * 5.0f;
            start.y = bot.transform.position.y + 0.02f;

            // 面朝猫站定（能看见它逼近），然后转身沿猫来的反方向跑。
            float faceCat = Mathf.Atan2(-f.x, -f.z) * Mathf.Rad2Deg;
            float runaway = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;

            SRGifDrive.Yaw = faceCat;
            mover.TeleportLocal(start, Quaternion.Euler(0f, faceCat, 0f));
            Debug.Log("[GIF] chase: bot=" + bot.name + " at " + bot.transform.position + " rat to " + start);

            _fixedCam = false;
            BeginClip("chase");

            SRGifDrive.MoveY = 0f;
            SRGifDrive.Sprint = false;
            for (int i = 0; i < 14; i++) yield return null;        // 猫迎面逼近

            for (int i = 0; i <= 6; i++)                            // 甩头转向逃跑方向
            {
                SRGifDrive.Yaw = Mathf.LerpAngle(faceCat, runaway, i / 6f);
                yield return null;
            }

            SRGifDrive.Sprint = true;
            SRGifDrive.MoveY = 1f;
            for (int i = 0; i < 50; i++) yield return null;        // 冲刺拉开
            SRGifDrive.MoveY = 0f;
            SRGifDrive.Sprint = false;
            for (int i = 0; i < 10; i++) yield return null;
            recording = false;
            yield return new WaitForSeconds(0.3f);
        }

        private IEnumerator ClipGap()
        {
            // 挑一间「带铰链的玻璃门」店铺：DoorOutside / DoorInside 就在门两侧
            SRStore store = null;
            float best = float.MaxValue;
            foreach (SRStore s in FindObjectsOfType<SRStore>())
            {
                if (s == null || s.IsAuto || !s.isActiveAndEnabled) continue;
                float d = Vector3.Distance(s.DoorOutside, rat.transform.position);
                if (d < best) { best = d; store = s; }
            }
            if (store == null) { Debug.Log("[GIF] no door store"); yield break; }

            Vector3 outside = store.DoorOutside;
            Vector3 inside = store.DoorInside;
            Vector3 dir = inside - outside;
            dir.y = 0f; dir.Normalize();

            Vector3 stand = outside - dir * 1.5f;
            float yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            SRGifDrive.Yaw = yaw;
            mover.TeleportLocal(stand, Quaternion.Euler(0f, yaw, 0f));
            Debug.Log("[GIF] gap: store #" + store.StoreId + " door=" + outside + " stand=" + stand);

            _fixedCam = true;
            Vector3 side = Vector3.Cross(Vector3.up, dir);
            _fixedPos = outside - dir * 1.05f + side * 1.35f + Vector3.up * 0.48f;
            _fixedLook = outside + Vector3.up * 0.05f;
            BeginClip("gap");

            for (int i = 0; i < 14; i++) yield return null;
            SRGifDrive.MoveY = 1f;
            for (int i = 0; i < 70; i++) yield return null;      // 从门缝钻进去
            SRGifDrive.MoveY = 0f;
            for (int i = 0; i < 18; i++) yield return null;
            recording = false;
            yield return new WaitForSeconds(0.3f);
        }
    }
}
