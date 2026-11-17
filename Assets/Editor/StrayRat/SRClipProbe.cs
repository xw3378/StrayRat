using System.Text;
using UnityEditor;
using UnityEngine;

namespace StrayRat.EditorTools
{
    /// <summary>临时诊断：看跑动 clip 里到底有没有骨骼曲线数据。</summary>
    public static class SRClipProbe
    {
        public static void Run()
        {
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath("Assets/Art/rat-animated/source/RAT.fbx"))
            {
                if (!(o is AnimationClip clip)) continue;
                if (clip.name.StartsWith("__preview__")) continue;

                var bindings = AnimationUtility.GetCurveBindings(clip);
                var objBindings = AnimationUtility.GetObjectReferenceCurveBindings(clip);

                Debug.Log("[P3] clip=" + clip.name + " len=" + clip.length.ToString("F3")
                          + " curves=" + bindings.Length + " objCurves=" + objBindings.Length
                          + " legacy=" + clip.legacy + " wrap=" + clip.wrapMode);

                var sb = new StringBuilder();
                int shown = 0;
                foreach (var b in bindings)
                {
                    sb.Append("  ").Append(b.path).Append(" :: ").Append(b.propertyName).Append('\n');
                    if (++shown >= 12) break;
                }
                Debug.Log("[P3] 前几条绑定：\n" + sb);

                // 抽一根骨骼曲线看看值是不是在变
                foreach (var b in bindings)
                {
                    if (b.propertyName != "localEulerAnglesRaw.x" && b.propertyName != "m_LocalRotation.x") continue;
                    var curve = AnimationUtility.GetEditorCurve(clip, b);
                    if (curve == null || curve.length < 2) continue;
                    float a = curve.Evaluate(0f);
                    float m = curve.Evaluate(clip.length * 0.5f);
                    Debug.Log("[P3] 曲线样本 " + b.path + " " + b.propertyName
                              + " t0=" + a.ToString("F4") + " tMid=" + m.ToString("F4")
                              + " keys=" + curve.length);
                    break;
                }
            }

            Debug.Log("[P3] done");
        }
    }
}
