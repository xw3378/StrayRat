// @role 展示用离线录制（编辑器工具，不改玩法）：在 StrayRat 场景里摆出 鼠 A / 鼠 B / 猫 三个角色，按脚本路线跑过各个区域，逐帧渲染成 PNG，再在外部拼成 GIF。
// @calls SRDuskSetup.Apply, SRGrade, SRAutoDoor.ForceOpen
// @usedby 菜单 Stray Rat/Showcase/*；命令行 -executeMethod StrayRat.EditorTools.SRShowcaseRecorder.Batch
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StrayRat.EditorTools
{
    public static class SRShowcaseRecorder
    {
        private const string ScenePath = "Assets/Scenes/StrayRat.unity";
        private const string PrefabPath = "Assets/Prefabs/CMPlayer.prefab";
        private const int W = 960, H = 540;
        private const int Fps = 12;

        private static string OutDir =>
            Path.Combine(Directory.GetCurrentDirectory(), "Claude outputs", "showcase_frames");

        [MenuItem("Stray Rat/Showcase/Quick Stills (check framing)", false, 40)]
        private static void StillsMenu() => Run(true);

        [MenuItem("Stray Rat/Showcase/Record GIF Frames", false, 41)]
        private static void RecordMenu() => Run(false);

        public static void Batch() => Run(false);

        // ───────────────────────── actors ─────────────────────────

        private sealed class Route
        {
            public Vector3[] Pts;
            public float Speed = 2.6f;
            public float Delay;
            public bool Carry;

            public Vector3 Eval(float t, out Vector3 dir, out float spd)
            {
                dir = Pts.Length > 1 ? (Pts[1] - Pts[0]) : Vector3.forward;
                dir.y = 0f;
                spd = 0f;
                if (Pts.Length == 1) return Pts[0];

                float d = Mathf.Max(0f, t - Delay) * Speed;
                for (int i = 0; i < Pts.Length - 1; i++)
                {
                    Vector3 seg = Pts[i + 1] - Pts[i];
                    float len = new Vector2(seg.x, seg.z).magnitude;
                    dir = new Vector3(seg.x, 0f, seg.z);
                    if (d <= len)
                    {
                        spd = t > Delay ? Speed : 0f;
                        return Vector3.Lerp(Pts[i], Pts[i + 1], len > 0f ? d / len : 1f);
                    }
                    d -= len;
                }
                return Pts[Pts.Length - 1];
            }
        }

        private sealed class Actor
        {
            public string Name;
            public GameObject Go;
            public bool IsCat;
            public Animator Anim;
            public AnimationClip Clip;
            public Transform[] Legs = new Transform[0];
            public GameObject CarryVisual;
            public float AnimT, Phase, Yaw;
            public Vector3 Pos, Forward = Vector3.forward;
            public Route Route;
        }

        private static Actor _ratA, _ratB, _cat;
        private static bool _diag;

        private static Actor MakeActor(GameObject prefab, string name, int role)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            go.name = "Showcase_" + name;
            var a = new Actor { Name = name, Go = go, IsCat = role == 2 };

            foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            foreach (Camera c in go.GetComponentsInChildren<Camera>(true)) c.enabled = false;
            foreach (AudioListener l in go.GetComponentsInChildren<AudioListener>(true)) l.enabled = false;
            foreach (AudioSource s in go.GetComponentsInChildren<AudioSource>(true)) s.enabled = false;

            Transform ratBody = go.transform.Find("RatBody");
            Transform catBody = go.transform.Find("CatBody");
            if (ratBody != null) ratBody.gameObject.SetActive(!a.IsCat);
            if (catBody != null) catBody.gameObject.SetActive(a.IsCat);

            // 同 SRRole：老鼠 0.9，猫 1.12
            if (ratBody != null) ratBody.localScale *= 0.9f;
            if (catBody != null) catBody.localScale *= 1.12f;

            Transform body = a.IsCat ? catBody : ratBody;
            Renderer r = body != null ? body.GetComponentInChildren<Renderer>(true) : null;
            if (r != null && r.sharedMaterial != null)
            {
                bool textured = r.sharedMaterial.mainTexture != null;
                Color c;
                if (a.IsCat) c = textured ? Color.white : new Color(0.16f, 0.14f, 0.13f, 1f);   // 同 SRRole
                else if (textured) c = role == 0 ? new Color(1.00f, 0.92f, 0.82f, 1f) : new Color(0.82f, 0.85f, 0.95f, 1f);
                else c = role == 0 ? new Color(0.55f, 0.42f, 0.30f, 1f) : new Color(0.62f, 0.62f, 0.66f, 1f);
                var m = new Material(r.sharedMaterial) { color = c };
                r.sharedMaterial = m;
            }

            if (body != null)
            {
                a.Anim = body.GetComponentInChildren<Animator>(true);
                if (a.Anim != null && a.Anim.runtimeAnimatorController != null)
                {
                    AnimationClip[] clips = a.Anim.runtimeAnimatorController.animationClips;
                    if (clips != null && clips.Length > 0) a.Clip = clips[0];
                }
            }

            if (a.IsCat && catBody != null && a.Clip == null)
            {
                var ca = catBody.GetComponent<SRCatAnim>();
                if (ca != null)
                {
                    var so = new SerializedObject(ca);
                    SerializedProperty legs = so.FindProperty("legs");
                    if (legs != null)
                    {
                        a.Legs = new Transform[legs.arraySize];
                        for (int i = 0; i < legs.arraySize; i++)
                            a.Legs[i] = legs.GetArrayElementAtIndex(i).objectReferenceValue as Transform;
                    }
                }
            }

            var role2 = go.GetComponent<SRRole>();
            if (role2 != null)
            {
                var so = new SerializedObject(role2);
                SerializedProperty cv = so.FindProperty("carryVisual");
                if (cv != null) a.CarryVisual = cv.objectReferenceValue as GameObject;
            }
            if (a.CarryVisual != null) a.CarryVisual.SetActive(false);
            return a;
        }

        private static float Ground(Vector3 p)
        {
            var o = new Vector3(p.x, p.y + 0.9f, p.z);
            if (Physics.Raycast(o, Vector3.down, out RaycastHit hit, 3f, ~0, QueryTriggerInteraction.Ignore))
                return hit.point.y;
            return p.y;
        }

        private static void Step(Actor a, float t, float dt, bool first)
        {
            if (a.Route == null)
            {
                a.Go.SetActive(false);
                return;
            }
            a.Go.SetActive(true);
            if (a.CarryVisual != null) a.CarryVisual.SetActive(a.Route.Carry);

            Vector3 p = a.Route.Eval(t, out Vector3 dir, out float spd);
            p.y = Ground(p);
            if (p.y < -2f) p.y = Mathf.Max(p.y, -2.93f);
            a.Pos = p;
            if (dir.sqrMagnitude > 1e-6f) a.Forward = dir.normalized;

            float yaw = Mathf.Atan2(a.Forward.x, a.Forward.z) * Mathf.Rad2Deg;
            a.Yaw = first ? yaw : Mathf.LerpAngle(a.Yaw, yaw, 0.5f);
            a.Go.transform.SetPositionAndRotation(p, Quaternion.Euler(0f, a.Yaw, 0f));

            if (first) { a.AnimT = 0f; a.Phase = 0f; }

            if (a.Anim != null && a.Clip != null)
            {
                float refSpeed = a.IsCat ? 1.9f : 2.6f;   // 同 SRCatAnim / SRRatAnim
                if (spd > 0.05f) a.AnimT += dt * Mathf.Clamp(spd / refSpeed, 0.25f, 2.6f);
                else a.AnimT = 0f;
                a.Clip.SampleAnimation(a.Anim.gameObject, Mathf.Repeat(a.AnimT, a.Clip.length));
            }

            if (a.IsCat && a.Clip == null && a.Legs.Length > 0)
            {
                float gait = spd < 0.08f ? 0f : Mathf.Clamp(spd / 2.6f, 0.25f, 2.2f);
                a.Phase += gait * Mathf.PI * 2f * 1.6f * dt;
                float amp = 24f * Mathf.SmoothStep(0f, 1f, gait);
                for (int i = 0; i < a.Legs.Length; i++)
                {
                    if (a.Legs[i] == null) continue;
                    float off = (i == 0 || i == 3) ? 0f : Mathf.PI;
                    a.Legs[i].localRotation = Quaternion.Euler(Mathf.Sin(a.Phase + off) * amp, 0f, 0f);
                }
            }
        }

        // ───────────────────────── camera helpers ─────────────────────────

        private struct CamPose
        {
            public Vector3 Pos, Look;
            public CamPose(Vector3 p, Vector3 l) { Pos = p; Look = l; }
        }

        private static CamPose Follow(Actor a, float back, float up, float side, float ahead, float lookUp)
        {
            Vector3 f = a.Forward;
            Vector3 r = Vector3.Cross(Vector3.up, f);
            return new CamPose(a.Pos - f * back + Vector3.up * up + r * side,
                               a.Pos + f * ahead + Vector3.up * lookUp);
        }

        private static float Ease(float u) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(u));

        private static CamPose Rail(float u, Vector3 p0, Vector3 p1, Vector3 l0, Vector3 l1)
        {
            float e = Ease(u);
            return new CamPose(Vector3.Lerp(p0, p1, e), Vector3.Lerp(l0, l1, e));
        }

        private static Vector3 Mid(params Actor[] xs)
        {
            Vector3 s = Vector3.zero;
            foreach (Actor a in xs) s += a.Pos;
            return s / xs.Length;
        }

        // ───────────────────────── shots ─────────────────────────

        private sealed class Shot
        {
            public string Id, Title, Sub;
            public float Dur;
            public float Fov = 62f;
            public Route A, B, C;
            public Func<float, CamPose> Cam;
        }

        private static Route R(float speed, float delay, bool carry, params Vector3[] pts) =>
            new Route { Speed = speed, Delay = delay, Carry = carry, Pts = pts };

        private static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

        private static List<Shot> BuildShots()
        {
            float mx = (SRBlock.Market.x + SRBlock.Market.y) * 0.5f;
            float cx = (SRBlock.Court.x + SRBlock.Court.y) * 0.5f;
            float crossMid = (SRBlock.CrossX0 + SRBlock.CrossX1) * 0.5f;
            float nAlley = (SRBlock.NorthAlleyNear + SRBlock.NorthAlleyFar) * 0.5f;
            float bAlley = (SRBlock.AlleyNear + SRBlock.AlleyFar) * 0.5f;

            var shots = new List<Shot>();

            shots.Add(new Shot
            {
                Id = "intro", Title = "STRAY RAT", Sub = "two rats, one cat, one street at dusk", Dur = 3.0f, Fov = 55f,
                A = R(3.2f, 0f, false, V(34, 0, -1.2f), V(46, 0, -1.2f)),
                B = R(3.2f, 0f, false, V(36, 0, 1.0f), V(48, 0, 1.0f)),
                C = R(3.4f, 0.3f, false, V(28, 0, 0), V(40, 0, 0)),
                Cam = t => Rail(t / 3.0f, V(30, 26, -58), V(36, 21, -44), SRBuild.MenuLook, V(44, 1, 0)),
            });

            shots.Add(new Shot
            {
                Id = "ratA", Title = "RAT A", Sub = "Main Street - sniff out the cheese", Dur = 3.5f, Fov = 42f,
                A = R(2.4f, 0.2f, false, V(4, 0.16f, -4.8f), V(11.3f, 0.16f, -5.25f)),
                Cam = t => Follow(_ratA, 0.62f, 0.2f, 0.5f, 0.9f, 0.08f),
            });

            shots.Add(new Shot
            {
                Id = "ratB", Title = "RAT B", Sub = "Back Alley - carry it home", Dur = 3.5f, Fov = 42f,
                B = R(2.5f, 0.1f, true, V(44, 0.05f, bAlley), V(37, 0.05f, bAlley - 0.4f)),
                Cam = t => Follow(_ratB, -0.75f, 0.2f, 0.45f, 0f, 0.1f),
            });

            shots.Add(new Shot
            {
                Id = "cat", Title = "THE CAT", Sub = "one pounce and a rat becomes a ghost", Dur = 3.5f, Fov = 40f,
                C = R(1.7f, 0.2f, false, V(29, 0.16f, 4.6f), V(23.6f, 0.16f, 4.6f)),
                Cam = t => new CamPose(V(21.9f, 0.4f, 3.7f), _cat.Pos + Vector3.up * 0.24f),
            });

            shots.Add(new Shot
            {
                Id = "chase", Title = "THE CHASE", Sub = "Cross Street", Dur = 4.0f, Fov = 44f,
                A = R(4.2f, 0f, false, V(crossMid - 0.3f, 0, 6), V(crossMid - 0.3f, 0, -16)),
                B = R(4.2f, 0.12f, true, V(crossMid + 0.3f, 0, 6.3f), V(crossMid + 0.3f, 0, -16)),
                C = R(4.6f, 0.2f, false, V(crossMid, 0, 8.0f), V(crossMid, 0, -14)),
                Cam = t =>
                {
                    Vector3 m = Mid(_ratA, _ratB);
                    return new CamPose(V(crossMid + 0.25f, 0.5f, m.z - 1.9f), Mid(_ratA, _ratB, _cat) + Vector3.up * 0.1f);
                },
            });

            shots.Add(new Shot
            {
                Id = "market", Title = "THE MARKET", Sub = "aisles, shelves and a lever puzzle", Dur = 3.0f, Fov = 50f,
                A = R(2.6f, 0.1f, false, V(mx, 0.16f, 3.6f), V(mx, 0.2f, 11.5f)),
                Cam = t => Follow(_ratA, 0.7f, 0.28f, 0.4f, 1.6f, 0.15f),
            });

            shots.Add(new Shot
            {
                Id = "court", Title = "THE COURTYARD", Sub = "a shortcut between street and alley", Dur = 3.0f, Fov = 40f,
                B = R(2.9f, 0.1f, false, V(cx, 0.05f, -7.4f), V(cx, 0.05f, -16.0f)),
                C = R(3.5f, 0.2f, false, V(cx + 0.3f, 0.05f, -5.6f), V(cx + 0.3f, 0.05f, -14.8f)),
                Cam = t => new CamPose(_ratB.Pos + _ratB.Forward * 1.5f + V(0.5f, 0.32f, 0f), Mid(_ratB, _cat) + Vector3.up * 0.15f),
            });

            shots.Add(new Shot
            {
                Id = "sewer", Title = "THE SEWER", Sub = "rats only - the hidden cheese stash", Dur = 3.5f, Fov = 46f,
                B = R(2.6f, 0.1f, true, V(31, -2.9f, 0.4f), V(39.6f, -2.9f, 0.9f), V(41f, -2.9f, 2.4f)),
                Cam = t => Follow(_ratB, 0.7f, 0.25f, 0.4f, 1.2f, 0.1f),
            });

            shots.Add(new Shot
            {
                Id = "north", Title = "NORTH ALLEY", Sub = "flagstones, bins and nowhere to hide", Dur = 3.0f, Fov = 50f,
                A = R(3.4f, 0f, false, V(14, 0.05f, 23.0f), V(26, 0.05f, 23.0f)),
                C = R(3.6f, 0.35f, false, V(12.2f, 0.05f, 23.7f), V(25, 0.05f, 23.7f)),
                Cam = t => new CamPose(V(_ratA.Pos.x + 1.7f, 0.42f, 21.6f), Mid(_ratA, _cat) + Vector3.up * 0.15f),
            });

            shots.Add(new Shot
            {
                Id = "outro", Title = "COLLECT THE CHEESE", Sub = "don't get caught", Dur = 3.0f, Fov = 58f,
                A = R(3f, 0f, false, V(10, 0, -1), V(18, 0, -1)),
                B = R(3f, 0f, false, V(60, 0, 1), V(52, 0, 1)),
                C = R(3f, 0f, false, V(34, 0, 0), V(40, 0, 0)),
                Cam = t => Rail(t / 3.0f, V(51, 6, -8), V(47, 34, -40), V(44, 0, 2), V(47, 0, -2)),
            });

            if (_diag)
            {
                shots.Add(new Shot
                {
                    Id = "diag_north", Title = "diag", Sub = "", Dur = 0.5f, Fov = 60f,
                    Cam = t => new CamPose(V(25, 45, 8), V(25, 0, 20)),
                });
                shots.Add(new Shot
                {
                    Id = "diag_south", Title = "diag", Sub = "", Dur = 0.5f, Fov = 60f,
                    Cam = t => new CamPose(V(35, 45, -30), V(35, 0, -18)),
                });
            }

            return shots;
        }

        // ───────────────────────── run ─────────────────────────

        private static void Run(bool stills)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[SR Showcase] 先退出 Play 模式。");
                return;
            }
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            string dir = stills ? Path.Combine(OutDir, "stills") : OutDir;
            if (Directory.Exists(dir))
                foreach (string f in Directory.GetFiles(dir, "*.png")) File.Delete(f);
            Directory.CreateDirectory(dir);

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            SRDuskSetup.Apply(false);
            DynamicGI.UpdateEnvironment();

            foreach (SRCheese c in UnityEngine.Object.FindObjectsOfType<SRCheese>(true)) c.gameObject.SetActive(true);
            foreach (SRAutoDoor d in UnityEngine.Object.FindObjectsOfType<SRAutoDoor>()) d.ForceOpen(true);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            _ratA = MakeActor(prefab, "RatA", 0);
            _ratB = MakeActor(prefab, "RatB", 1);
            _cat = MakeActor(prefab, "Cat", 2);
            Physics.SyncTransforms();

            var camGo = new GameObject("ShowcaseCam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.nearClipPlane = 0.03f;
            cam.farClipPlane = 600f;
            camGo.AddComponent<SRGrade>();
            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            cam.targetTexture = rt;
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);

            _diag = stills;
            List<Shot> shots = BuildShots();
            var manifest = new StringBuilder();
            int frame = 0;
            int total = 0;
            foreach (Shot s in shots) total += Mathf.RoundToInt(s.Dur * Fps);
            float dt = 1f / Fps;
            bool cancelled = false;

            try
            {
                for (int si = 0; si < shots.Count && !cancelled; si++)
                {
                    Shot s = shots[si];
                    int n = Mathf.RoundToInt(s.Dur * Fps);
                    _ratA.Route = s.A; _ratB.Route = s.B; _cat.Route = s.C;
                    cam.fieldOfView = s.Fov;
                    int start = frame;
                    var pick = new HashSet<int> { Mathf.RoundToInt(n * 0.1f), n / 2, n - 2 };

                    for (int i = 0; i < n; i++, frame++)
                    {
                        float t = i * dt;
                        Step(_ratA, t, dt, i == 0);
                        Step(_ratB, t, dt, i == 0);
                        Step(_cat, t, dt, i == 0);

                        bool render = !stills || pick.Contains(i);
                        if (!render) continue;

                        if (EditorUtility.DisplayCancelableProgressBar("Stray Rat showcase",
                                $"{s.Title}  ({frame + 1}/{total})", (float)frame / total))
                        {
                            cancelled = true;
                            break;
                        }

                        CamPose pose = s.Cam(t);
                        camGo.transform.position = pose.Pos;
                        Vector3 fwd = pose.Look - pose.Pos;
                        camGo.transform.rotation = Quaternion.LookRotation(fwd.sqrMagnitude > 1e-6f ? fwd : Vector3.forward, Vector3.up);

                        cam.Render();
                        if (i == 0 || stills) cam.Render();

                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                        tex.Apply();
                        RenderTexture.active = null;

                        string name = stills ? $"{s.Id}_{i:000}.png" : $"f{frame:0000}.png";
                        File.WriteAllBytes(Path.Combine(dir, name), tex.EncodeToPNG());
                    }
                    manifest.AppendLine($"{s.Id}|{start}|{frame - 1}|{s.Title}|{s.Sub}");
                }
                File.WriteAllText(Path.Combine(dir, "shots.txt"), manifest.ToString());
                if (stills)
                {
                    var pr = new StringBuilder();
                    foreach (float x in new[] { 10f, 20f, 30f, 40f })
                        for (float z = 12f; z <= 30f; z += 0.5f)
                        {
                            bool hit = Physics.Raycast(new Vector3(x, 30f, z), Vector3.down, out RaycastHit h, 40f, ~0, QueryTriggerInteraction.Ignore);
                            pr.AppendLine($"{x} {z} {(hit ? h.point.y.ToString("F2") + " " + h.collider.name : "none")}");
                        }
                    File.WriteAllText(Path.Combine(dir, "probe.txt"), pr.ToString());
                }
                Debug.Log($"[SR Showcase] {(cancelled ? "cancelled" : "done")} -> {dir}");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                cam.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(tex);
                UnityEngine.Object.DestroyImmediate(camGo);
                foreach (Actor a in new[] { _ratA, _ratB, _cat })
                    if (a != null && a.Go != null) UnityEngine.Object.DestroyImmediate(a.Go);
                // 重新打开场景，丢掉这次临时摆的东西（不保存）
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
        }
    }
}
