using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace StrayRat.EditorTools
{
    /// <summary>临时诊断：统计跑动 clip 里有多少条曲线真的在变（2 帧常量的就是没动画）。</summary>
    public static class SRClipProbe2
    {
        public static void Run()
        {
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath("Assets/Art/rat-animated/source/RAT.fbx"))
            {
                if (!(o is AnimationClip clip)) continue;
                if (clip.name.StartsWith("__preview__")) continue;

                var bindings = AnimationUtility.GetCurveBindings(clip);
                int constant = 0, animated = 0;
                var moving = new List<string>();

                foreach (var b in bindings)
                {
                    var curve = AnimationUtility.GetEditorCurve(clip, b);
                    if (curve == null || curve.length < 2) { constant++; continue; }

                    float min = float.MaxValue, max = float.MinValue;
                    for (int i = 0; i < curve.length; i++)
                    {
                        float v = curve.keys[i].value;
                        if (v < min) min = v;
                        if (v > max) max = v;
                    }

                    if (max - min > 0.0005f)
                    {
                        animated++;
                        if (moving.Count < 20)
                            moving.Add(b.path + " " + b.propertyName + "  Δ=" + (max - min).ToString("F4")
                                       + " keys=" + curve.length);
                    }
                    else constant++;
                }

                Debug.Log("[P4] clip=" + clip.name + " 总曲线=" + bindings.Length
                          + " 会动=" + animated + " 常量=" + constant);

                var sb = new StringBuilder();
                foreach (var m in moving) sb.Append("  ").Append(m).Append('\n');
                Debug.Log("[P4] 变化最大的：\n" + sb);
            }

            Debug.Log("[P4] done");
        }
    }
}
