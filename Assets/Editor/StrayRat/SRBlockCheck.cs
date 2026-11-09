using UnityEditor;
using UnityEngine;

namespace StrayRat.EditorTools
{
    /// <summary>一次性体检：确认树模型的导入结果（面数、顶点色、法线、包围盒）。</summary>
    public static class SRBlockCheck
    {
        [MenuItem("Stray Rat/Check Tree Import", false, 40)]
        public static void CheckTree()
        {
            const string path = "Assets/Art/Block/Tree.obj";
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go == null) { Debug.LogError("[SR] 载入失败 " + path); return; }

            foreach (MeshFilter mf in go.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh m = mf.sharedMesh;
                if (m == null) continue;
                Bounds b = m.bounds;
                Debug.Log($"[SR] TREE mesh={m.name} verts={m.vertexCount} tris={m.triangles.Length / 3} " +
                          $"colors={m.colors.Length} normals={m.normals.Length} uv={m.uv.Length} " +
                          $"bounds={b.size} center={b.center} sub={m.subMeshCount}");
            }

            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                string mats = "";
                foreach (Material m in r.sharedMaterials) mats += (m != null ? m.name + " " : "null ");
                Debug.Log($"[SR] TREE renderer {r.name} mats={mats}");
            }

            // 贴图导入设置
            foreach (string tex in new[] { "flagstone", "brick", "asphalt" })
            {
                var t = AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/Art/Block/Tex/{tex}.png");
                Debug.Log(t == null
                    ? $"[SR] TEX 缺失 {tex}"
                    : $"[SR] TEX {tex} {t.width}x{t.height} fmt={t.format} mip={t.mipmapCount}");
            }
        }
    }
}
