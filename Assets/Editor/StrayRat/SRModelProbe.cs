using UnityEditor;
using UnityEngine;

namespace StrayRat.EditorTools
{
    /// <summary>临时诊断：确认两个模型能不能被 LoadAssetAtPath 拿到，以及里面有什么。</summary>
    public static class SRModelProbe
    {
        public static void Run()
        {
            Probe("Assets/Art/rat-animated/source/RAT.fbx");
            Probe("Assets/Art/CatMouse/Models/Cat.obj");
            Debug.Log("[PROBE] done");
        }

        private static void Probe(string path)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Debug.Log("[PROBE] " + path + " => " + (go == null ? "NULL" : go.name));
            if (go == null) return;

            var all = AssetDatabase.LoadAllAssetsAtPath(path);
            int clipCount = 0;
            foreach (var o in all)
            {
                if (o is AnimationClip c)
                {
                    clipCount++;
                    Debug.Log("[PROBE]   clip " + c.name + " len=" + c.length.ToString("F2") + "s legacy=" + c.legacy);
                }
            }

            var smr = go.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var mf = go.GetComponentsInChildren<MeshFilter>(true);
            var anims = go.GetComponentsInChildren<Animation>(true);

            Debug.Log("[PROBE]   clips=" + clipCount + " smr=" + smr.Length + " mf=" + mf.Length
                      + " anim=" + anims.Length + " children=" + go.transform.childCount);

            foreach (var a in anims)
            {
                Debug.Log("[PROBE]   Anim on " + a.gameObject.name
                          + " clip=" + (a.clip != null ? a.clip.name : "none")
                          + " states=" + a.GetClipCount());
            }
            foreach (var s in smr)
            {
                Debug.Log("[PROBE]   smr " + s.name + " verts=" + (s.sharedMesh != null ? s.sharedMesh.vertexCount : -1)
                          + " bones=" + (s.bones != null ? s.bones.Length : 0));
            }
            foreach (var m in mf)
            {
                Debug.Log("[PROBE]   mf " + m.name + " verts=" + (m.sharedMesh != null ? m.sharedMesh.vertexCount : -1));
            }
        }
    }
}
