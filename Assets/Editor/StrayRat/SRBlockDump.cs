using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StrayRat.EditorTools
{
    /// <summary>诊断：把生成的街区 renderer 上「材质 ↔ submesh 面数 ↔ 包围盒」对起来。</summary>
    public static class SRBlockDump
    {
        [MenuItem("Stray Rat/Dump Block Meshes", false, 42)]
        public static void Dump()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/StrayRat.unity", OpenSceneMode.Single);

            foreach (string name in new[] { "Street", "Buildings", "Lamps", "Props" })
            {
                var go = GameObject.Find(name);
                if (go == null) { Debug.Log($"[SR] 找不到 {name}"); continue; }

                var mr = go.GetComponent<MeshRenderer>();
                var mf = go.GetComponent<MeshFilter>();
                Mesh mesh = mf.sharedMesh;
                Debug.Log($"[SR] === {name}: {mesh.vertexCount} 顶点 / {mesh.triangles.Length / 3} 面 / {mesh.subMeshCount} 材质");

                for (int i = 0; i < mesh.subMeshCount; i++)
                {
                    int[] tris = mesh.GetTriangles(i);
                    if (tris.Length == 0) continue;
                    Bounds b = new Bounds(mesh.vertices[tris[0]], Vector3.zero);
                    for (int t = 0; t < tris.Length; t += 7) b.Encapsulate(mesh.vertices[tris[t]]);
                    string mat = i < mr.sharedMaterials.Length && mr.sharedMaterials[i] != null
                        ? mr.sharedMaterials[i].name : "null";
                    Debug.Log($"[SR]   sub{i} {mat}: {tris.Length / 3} 面  size={b.size:F1} center={b.center:F1}");
                }
            }
        }
    }
}
