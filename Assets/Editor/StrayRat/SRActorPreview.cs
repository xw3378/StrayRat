using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StrayRat.EditorTools
{
    /// <summary>
    /// 临时诊断：把 CMPlayer 摆到场景里，分别按几个动画时刻渲染特写，
    /// 用来肉眼确认「老鼠/猫的四肢到底动没动」。
    /// </summary>
    public static class SRActorPreview
    {
        private const int Size = 640;

        public static void Run()
        {
            Scene scene = EditorSceneManager.OpenScene("Assets/Scenes/StrayRat.unity");
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/CMPlayer.prefab");
            if (prefab == null) { Debug.Log("[PV] 找不到预制体"); return; }

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            inst.transform.position = new Vector3(47f, 0.02f, -5f);
            inst.transform.rotation = Quaternion.Euler(0f, 90f, 0f);

            var ratBody = inst.transform.Find("RatBody");
            var catBody = inst.transform.Find("CatBody");

            // 老鼠：让 Animator 采样到不同时间点
            if (ratBody != null && catBody != null)
            {
                ratBody.gameObject.SetActive(true);
                catBody.gameObject.SetActive(false);

                var animator = inst.GetComponentInChildren<Animator>(true);
                Debug.Log("[PV] rat animator=" + (animator != null)
                          + " avatar=" + (animator != null && animator.avatar != null)
                          + " ctrl=" + (animator != null && animator.runtimeAnimatorController != null));

                if (animator != null)
                {
                    AnimationClip clip = FindRunClip();
                    Debug.Log("[PV] run clip = " + (clip != null ? clip.name + " len=" + clip.length : "NULL"));

                    if (clip != null)
                    {
                        // 非播放模式下 Animator 不会自己评估，必须用编辑器的采样 API 才能看到姿势。
                        AnimationMode.StartAnimationMode();
                        for (int i = 0; i < 3; i++)
                        {
                            float t = clip.length * (i / 6f);   // 0, 1/6, 1/3 个循环
                            AnimationMode.BeginSampling();
                            // 必须传 Animator 所在的物体（RAT）：clip 的骨骼路径是相对模型根的，
                            // 从 CMPlayer 根开始找 "Armature/..." 会找不到，采样出来一动不动。
                            AnimationMode.SampleAnimationClip(animator.gameObject, clip, t);
                            AnimationMode.EndSampling();
                            Render("rat_" + i, inst.transform, 1.55f);
                        }
                        AnimationMode.StopAnimationMode();
                    }
                }
                else
                {
                    Render("rat_only", inst.transform, 0.62f);
                }
            }

            // 猫：手动把四条腿摆到不同相位
            if (ratBody != null && catBody != null)
            {
                ratBody.gameObject.SetActive(false);
                catBody.gameObject.SetActive(true);

                Transform rig = catBody.Find("Cat/default/CatRig");
                Transform[] legs = new Transform[4];
                string[] names = { "LegFL", "LegFR", "LegBL", "LegBR" };
                for (int i = 0; i < 4; i++)
                {
                    legs[i] = rig != null ? rig.Find(names[i]) : null;
                    Debug.Log("[PV] leg " + names[i] + " => " + (legs[i] != null));
                }

                for (int k = 0; k < 3; k++)
                {
                    float phase = k * Mathf.PI / 3f;
                    for (int i = 0; i < 4; i++)
                    {
                        if (legs[i] == null) continue;
                        float offset = (i == 0 || i == 3) ? 0f : Mathf.PI;
                        legs[i].localRotation = Quaternion.Euler(Mathf.Sin(phase + offset) * 35f, 0f, 0f);
                    }
                    Render("cat_" + k, inst.transform, 1.55f);
                }
            }

            Object.DestroyImmediate(inst);
            Debug.Log("[PV] done");
        }

        private static AnimationClip FindRunClip()
        {
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath("Assets/Art/rat-animated/source/RAT.fbx"))
            {
                if (o is AnimationClip c && !c.name.StartsWith("__preview__")) return c;
            }
            return null;
        }

        private static void Render(string tag, Transform target, float distance)
        {
            var camGo = new GameObject("PVCam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.13f, 0.14f, 0.16f);
            cam.fieldOfView = 32f;
            cam.nearClipPlane = 0.02f;
            cam.farClipPlane = 60f;

            Vector3 look = target.position + Vector3.up * 0.16f;
            Vector3 side = target.right * (distance * 0.85f) + target.forward * (distance * 0.35f);
            camGo.transform.position = look + side + Vector3.up * (distance * 0.35f);
            camGo.transform.LookAt(look);

            cam.enabled = false;

            var rt = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();

            RenderTexture.active = rt;
            var tex = new Texture2D(Size, Size, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
            tex.Apply();
            RenderTexture.active = null;

            string path = "/tmp/pv_" + tag + ".png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Debug.Log("[PV] 写入 " + path);

            cam.targetTexture = null;
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(camGo);
        }
    }
}
