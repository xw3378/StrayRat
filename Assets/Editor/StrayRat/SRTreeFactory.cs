// @role 把 tree.obj（带顶点色）转成网格资产，并给出树用的材质。
// @usedby SRBlock
//
// 为什么要自己转：Unity 的 OBJ 导入器丢掉顶点色（实测 mesh.colors.Length == 0），
// 而树是扫描件，颜色全在顶点色里、没有 UV —— 导入器给的是一棵白树。
// 这里直接读 OBJ 文本自己拼网格，颜色就能原样写进 Mesh。
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace StrayRat.EditorTools
{
    public static class SRTreeFactory
    {
        private const string ObjPath = "Assets/Art/Block/Tree.obj";
        private const string MeshPath = "Assets/Art/Block/TreeMesh.asset";
        private const string MatPath = "Assets/Art/Block/Generated/Tree.mat";

        public static Mesh GetMesh()
        {
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            if (mesh != null) return mesh;
            return Build();
        }

        [MenuItem("Stray Rat/Rebuild Tree Mesh", false, 41)]
        public static Mesh Build()
        {
            var pos = new List<Vector3>(100000);
            var nrm = new List<Vector3>(100000);
            var col = new List<Color>(100000);
            var tri = new List<int>(300000);
            var ci = CultureInfo.InvariantCulture;

            int faceCount = 0;
            using (var reader = new StreamReader(ObjPath))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.Length < 2) continue;
                    if (line[0] == 'v' && line[1] == ' ')
                    {
                        string[] p = line.Split(' ');
                        pos.Add(new Vector3(F(p[1], ci), F(p[2], ci), F(p[3], ci)));
                        col.Add(p.Length >= 7
                            ? new Color(F(p[4], ci), F(p[5], ci), F(p[6], ci), 1f)
                            : new Color(0.4f, 0.45f, 0.3f, 1f));
                    }
                    else if (line[0] == 'v' && line[1] == 'n')
                    {
                        string[] p = line.Split(' ');
                        nrm.Add(new Vector3(F(p[1], ci), F(p[2], ci), F(p[3], ci)));
                    }
                    else if (line[0] == 'f' && line[1] == ' ')
                    {
                        string[] p = line.Split(' ');
                        // f a//an b//bn c//cn
                        tri.Add(Idx(p[1]) - 1);
                        tri.Add(Idx(p[2]) - 1);
                        tri.Add(Idx(p[3]) - 1);
                        faceCount++;
                    }
                }
            }

            var mesh = new Mesh { name = "TreeMesh" };
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(pos);
            mesh.SetColors(col);
            if (nrm.Count == pos.Count) mesh.SetNormals(nrm);
            mesh.SetTriangles(tri, 0);
            mesh.RecalculateBounds();
            if (nrm.Count != pos.Count) mesh.RecalculateNormals();

            if (AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath) != null) AssetDatabase.DeleteAsset(MeshPath);
            AssetDatabase.CreateAsset(mesh, MeshPath);
            AssetDatabase.SaveAssets();

            Debug.Log($"[SR] 树网格已生成：{pos.Count} 顶点 / {faceCount} 面 / 顶点色 {col.Count} → {MeshPath}");
            return mesh;
        }

        private static float F(string s, CultureInfo ci) => float.Parse(s, ci);

        /// <summary>取 f 顶点里的索引部分（a//an → a）。</summary>
        private static int Idx(string token)
        {
            int k = token.IndexOf('/');
            return k < 0 ? int.Parse(token) : int.Parse(token.Substring(0, k));
        }

        public static Material TreeMaterial()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            Shader sh = Shader.Find("StrayRat/TreeVertexColor");
            if (sh == null)
            {
                Debug.LogWarning("[SR] 找不到 StrayRat/TreeVertexColor，树会用 Standard（白色）");
                sh = Shader.Find("Standard");
            }

            if (mat == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(MatPath) ?? "Assets");
                mat = new Material(sh);
                AssetDatabase.CreateAsset(mat, MatPath);
            }

            mat.shader = sh;
            // 扫描件的树干偏灰白，整体压一点亮度、提一点饱和，看着才像黄昏下的树
            mat.SetColor("_Color", new Color(0.78f, 0.80f, 0.72f, 1f));
            mat.SetFloat("_Smoothness", 0.08f);
            mat.SetFloat("_Saturation", 1.28f);
            EditorUtility.SetDirty(mat);
            return mat;
        }
    }
}
