using UnityEditor;
using UnityEngine;

namespace StrayRat.EditorTools
{
    /// <summary>临时诊断：把 CMPlayer 预制体实例化，看 Animator / 蒙皮骨骼到底挂在哪一层。</summary>
    public static class SRPrefabProbe
    {
        public static void Run()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/CMPlayer.prefab");
            if (prefab == null)
            {
                Debug.Log("[P2] 找不到预制体");
                return;
            }

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            Dump(inst.transform, 0);

            // RAT.fbx 里有没有生成 Avatar
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath("Assets/Art/rat-animated/source/RAT.fbx"))
            {
                if (o is Avatar av) Debug.Log("[P2] FBX Avatar: " + av.name + " valid=" + av.isValid);
            }

            var ctrl = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>("Assets/Art/rat-animated/RatRun.controller");
            Debug.Log("[P2] controller => " + (ctrl == null ? "NULL" : ctrl.name));

            Object.DestroyImmediate(inst);
            Debug.Log("[P2] done");
        }

        private static void Dump(Transform t, int depth)
        {
            string pad = new string(' ', depth * 2);
            var comps = t.GetComponents<Component>();
            string names = "";
            foreach (var c in comps)
            {
                if (c == null) continue;
                names += c.GetType().Name + " ";
            }

            string extra = "";
            var anim = t.GetComponent<Animator>();
            if (anim != null)
            {
                extra += " [avatar=" + (anim.avatar != null ? anim.avatar.name + "/valid=" + anim.avatar.isValid : "NULL")
                       + " ctrl=" + (anim.runtimeAnimatorController != null ? anim.runtimeAnimatorController.name : "NULL") + "]";
            }
            var smr = t.GetComponent<SkinnedMeshRenderer>();
            if (smr != null)
            {
                extra += " [smr mesh=" + (smr.sharedMesh != null ? smr.sharedMesh.name + " v=" + smr.sharedMesh.vertexCount : "NULL")
                       + " bones=" + (smr.bones != null ? smr.bones.Length : 0)
                       + " weights=" + (smr.sharedMesh != null && smr.sharedMesh.boneWeights != null ? smr.sharedMesh.boneWeights.Length : 0) + "]";
            }

            Debug.Log("[P2] " + pad + t.name + " :: " + names + extra
                      + " rot=" + t.localRotation.eulerAngles.ToString("F0")
                      + " scale=" + t.localScale.ToString("F3")
                      + " pos=" + t.localPosition.ToString("F3"));

            for (int i = 0; i < t.childCount; i++) Dump(t.GetChild(i), depth + 1);
        }
    }
}
