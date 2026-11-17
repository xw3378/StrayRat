// @role 拼静态几何用的小工具：把四边形/盒子/圆柱/三角面写进同一份网格，按材质分 submesh。
// @usedby SRBlock
//
// 为什么不用 GameObject.CreatePrimitive：一条街要几百个盒子（每盒 6 面、每面单独贴图比例），
// 那样是上千个 draw call。这里全部并进一份网格、按材质切 submesh —— 一条街只剩十来个 draw call。
//
// UV 一律用世界坐标投影（按面的主法线选平面），除以 tile（米/张贴图），所以
// 墙面砖块的尺寸、地面石板的尺寸都是真实米数，不用为每个盒子单独调 tiling。
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace StrayRat.EditorTools
{
    public class MeshKit
    {
        private readonly List<Vector3> _v = new List<Vector3>();
        private readonly List<Vector3> _n = new List<Vector3>();
        private readonly List<Vector2> _uv = new List<Vector2>();
        private readonly List<Material> _order = new List<Material>();
        private readonly Dictionary<Material, List<int>> _tris = new Dictionary<Material, List<int>>();
        private Material _cur;

        public int VertexCount => _v.Count;
        public bool IsEmpty => _v.Count == 0;

        public void Use(Material mat)
        {
            if (mat == null) return;
            if (!_tris.ContainsKey(mat))
            {
                _order.Add(mat);
                _tris[mat] = new List<int>();
            }
            _cur = mat;
        }

        private int Vert(Vector3 p, Vector3 n, float tile)
        {
            _v.Add(p);
            _n.Add(n);
            _uv.Add(UvOf(p, n, tile));
            return _v.Count - 1;
        }

        private static Vector2 UvOf(Vector3 p, Vector3 n, float tile)
        {
            float ax = Mathf.Abs(n.x), ay = Mathf.Abs(n.y), az = Mathf.Abs(n.z);
            float u, v;
            if (ay >= ax && ay >= az) { u = p.x; v = p.z; }        // 水平面：俯视投影
            else if (ax >= az) { u = p.z; v = p.y; }              // 朝 ±X 的墙
            else { u = p.x; v = p.y; }                            // 朝 ±Z 的墙
            return new Vector2(u / tile, v / tile);
        }

        /// <summary>四边形。绕序决定正面；给了 outward 就自动纠正（省得每处手推朝向）。</summary>
        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float tile, Vector3? outward = null)
        {
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (n.sqrMagnitude < 1e-12f) return;
            n.Normalize();

            if (outward.HasValue && Vector3.Dot(n, outward.Value) < 0f)
            {
                Vector3 t = b; b = d; d = t;
                n = -n;
            }

            int i0 = Vert(a, n, tile), i1 = Vert(b, n, tile), i2 = Vert(c, n, tile), i3 = Vert(d, n, tile);
            List<int> t3 = _tris[_cur];
            t3.Add(i0); t3.Add(i1); t3.Add(i2);
            t3.Add(i0); t3.Add(i2); t3.Add(i3);
        }

        /// <summary>用自己给的 UV 铺一个四边形（招牌这类「整张图贴一次」的面）。</summary>
        public void QuadUv(Vector3 a, Vector3 b, Vector3 c, Vector3 d,
                           Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, Vector3? outward = null)
        {
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (n.sqrMagnitude < 1e-12f) return;
            n.Normalize();

            if (outward.HasValue && Vector3.Dot(n, outward.Value) < 0f)
            {
                Vector3 t = b; b = d; d = t;
                Vector2 tu = ub; ub = ud; ud = tu;
                n = -n;
            }

            int i0 = Raw(a, n, ua), i1 = Raw(b, n, ub), i2 = Raw(c, n, uc), i3 = Raw(d, n, ud);
            List<int> t3 = _tris[_cur];
            t3.Add(i0); t3.Add(i1); t3.Add(i2);
            t3.Add(i0); t3.Add(i2); t3.Add(i3);
        }

        private int Raw(Vector3 p, Vector3 n, Vector2 uv)
        {
            _v.Add(p);
            _n.Add(n);
            _uv.Add(uv);
            return _v.Count - 1;
        }

        public void Triangle(Vector3 a, Vector3 b, Vector3 c, float tile, Vector3? outward = null)
        {
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (n.sqrMagnitude < 1e-12f) return;
            n.Normalize();
            if (outward.HasValue && Vector3.Dot(n, outward.Value) < 0f)
            {
                Vector3 t = b; b = c; c = t;
                n = -n;
            }

            int i0 = Vert(a, n, tile), i1 = Vert(b, n, tile), i2 = Vert(c, n, tile);
            List<int> t3 = _tris[_cur];
            t3.Add(i0); t3.Add(i1); t3.Add(i2);
        }

        public void Box(Vector3 center, Vector3 size, float tile)
        {
            Vector3 h = size * 0.5f;
            Vector3 p = center - h;

            // -Z / +Z
            Quad(new Vector3(p.x, p.y, p.z), new Vector3(p.x + size.x, p.y, p.z),
                 new Vector3(p.x + size.x, p.y + size.y, p.z), new Vector3(p.x, p.y + size.y, p.z),
                 tile, Vector3.back);
            Quad(new Vector3(p.x, p.y, p.z + size.z), new Vector3(p.x + size.x, p.y, p.z + size.z),
                 new Vector3(p.x + size.x, p.y + size.y, p.z + size.z), new Vector3(p.x, p.y + size.y, p.z + size.z),
                 tile, Vector3.forward);
            // -X / +X
            Quad(new Vector3(p.x, p.y, p.z), new Vector3(p.x, p.y, p.z + size.z),
                 new Vector3(p.x, p.y + size.y, p.z + size.z), new Vector3(p.x, p.y + size.y, p.z),
                 tile, Vector3.left);
            Quad(new Vector3(p.x + size.x, p.y, p.z), new Vector3(p.x + size.x, p.y, p.z + size.z),
                 new Vector3(p.x + size.x, p.y + size.y, p.z + size.z), new Vector3(p.x + size.x, p.y + size.y, p.z),
                 tile, Vector3.right);
            // -Y / +Y
            Quad(new Vector3(p.x, p.y, p.z), new Vector3(p.x + size.x, p.y, p.z),
                 new Vector3(p.x + size.x, p.y, p.z + size.z), new Vector3(p.x, p.y, p.z + size.z),
                 tile, Vector3.down);
            Quad(new Vector3(p.x, p.y + size.y, p.z), new Vector3(p.x + size.x, p.y + size.y, p.z),
                 new Vector3(p.x + size.x, p.y + size.y, p.z + size.z), new Vector3(p.x, p.y + size.y, p.z + size.z),
                 tile, Vector3.up);
        }

        /// <summary>只出面高亮的盒子（用来做「贴在墙上的薄片」，比如招牌、窗框）。</summary>
        public void Plate(Vector3 center, Vector3 size, float tile, Vector3 facing)
        {
            Vector3 h = size * 0.5f;
            Vector3 c = center;
            if (Mathf.Abs(facing.z) > 0.5f)
            {
                float z = c.z + Mathf.Sign(facing.z) * h.z;
                Quad(new Vector3(c.x - h.x, c.y - h.y, z), new Vector3(c.x + h.x, c.y - h.y, z),
                     new Vector3(c.x + h.x, c.y + h.y, z), new Vector3(c.x - h.x, c.y + h.y, z),
                     tile, facing);
            }
            else
            {
                float x = c.x + Mathf.Sign(facing.x) * h.x;
                Quad(new Vector3(x, c.y - h.y, c.z - h.z), new Vector3(x, c.y - h.y, c.z + h.z),
                     new Vector3(x, c.y + h.y, c.z + h.z), new Vector3(x, c.y + h.y, c.z - h.z),
                     tile, facing);
            }
        }

        /// <summary>竖圆柱（不封顶）。用于路灯杆、消防栓、垃圾桶。</summary>
        public void Cylinder(Vector3 baseCenter, float radius, float height, int segs, float tile, bool capTop = true)
        {
            for (int i = 0; i < segs; i++)
            {
                float a0 = Mathf.PI * 2f * i / segs;
                float a1 = Mathf.PI * 2f * (i + 1) / segs;
                Vector3 d0 = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0));
                Vector3 d1 = new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1));
                Vector3 b0 = baseCenter + d0 * radius, b1 = baseCenter + d1 * radius;
                Vector3 t0 = b0 + Vector3.up * height, t1 = b1 + Vector3.up * height;
                Quad(b0, b1, t1, t0, tile, (d0 + d1) * 0.5f);

                if (capTop)
                {
                    Triangle(baseCenter + Vector3.up * height, t0, t1, tile, Vector3.up);
                }
            }
        }

        /// <summary>
        /// 椭球（果子、肉块、火腿）。
        ///
        /// 之前所有「圆的东西」都被做成方块，一排苹果在 24 厘米眼高下就是一块彩纸屑拼贴。
        /// 这里用经纬网格拼，绕序交给 Quad 的 outward 自动纠正；
        /// 两极那一圈的四边形有两条边重合，Quad 会自己退化成三角形，不用单独写。
        /// **triangle 数 ≈ segs × rings × 2**，果子用 8×5（80 面），别拿它做几百个。
        /// </summary>
        public void Ellipsoid(Vector3 center, Vector3 radii, int segs, int rings, float tile)
        {
            if (segs < 3 || rings < 2) return;
            for (int i = 0; i < rings; i++)
            {
                float v0 = Mathf.PI * i / rings, v1 = Mathf.PI * (i + 1) / rings;
                for (int j = 0; j < segs; j++)
                {
                    float u0 = Mathf.PI * 2f * j / segs, u1 = Mathf.PI * 2f * (j + 1) / segs;
                    Vector3 p00 = OnSphere(center, radii, u0, v0);
                    Vector3 p10 = OnSphere(center, radii, u1, v0);
                    Vector3 p11 = OnSphere(center, radii, u1, v1);
                    Vector3 p01 = OnSphere(center, radii, u0, v1);
                    Vector3 n = (p00 + p11) * 0.5f - center;
                    if (n.sqrMagnitude < 1e-10f) n = (p00 - center).sqrMagnitude > 1e-10f ? p00 - center : Vector3.up;
                    Quad(p00, p10, p11, p01, tile, n.normalized);
                }
            }
        }

        private static Vector3 OnSphere(Vector3 c, Vector3 r, float u, float v)
        {
            float sv = Mathf.Sin(v), cv = Mathf.Cos(v);
            return c + new Vector3(r.x * sv * Mathf.Cos(u), r.y * cv, r.z * sv * Mathf.Sin(u));
        }

        /// <summary>横放圆柱（车轮、管道）。</summary>
        public void CylinderX(Vector3 center, float radius, float length, int segs, float tile)
        {
            for (int i = 0; i < segs; i++)
            {
                float a0 = Mathf.PI * 2f * i / segs;
                float a1 = Mathf.PI * 2f * (i + 1) / segs;
                Vector3 d0 = new Vector3(0f, Mathf.Cos(a0), Mathf.Sin(a0));
                Vector3 d1 = new Vector3(0f, Mathf.Cos(a1), Mathf.Sin(a1));
                Vector3 c0 = center + d0 * radius - Vector3.right * (length * 0.5f);
                Vector3 c1 = center + d1 * radius - Vector3.right * (length * 0.5f);
                Vector3 c2 = center + d1 * radius + Vector3.right * (length * 0.5f);
                Vector3 c3 = center + d0 * radius + Vector3.right * (length * 0.5f);
                Quad(c0, c1, c2, c3, tile, (d0 + d1) * 0.5f);

                Vector3 l = center - Vector3.right * (length * 0.5f);
                Vector3 r = center + Vector3.right * (length * 0.5f);
                Triangle(l, l + d0 * radius, l + d1 * radius, tile, Vector3.left);
                Triangle(r, r + d0 * radius, r + d1 * radius, tile, Vector3.right);
            }
        }

        /// <summary>把收集到的几何写成网格并挂到 go 上。</summary>
        public Mesh Apply(GameObject go)
        {
            if (IsEmpty) return null;

            var mesh = new Mesh { name = go.name };
            if (_v.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(_v);
            mesh.SetNormals(_n);
            mesh.SetUVs(0, _uv);
            mesh.subMeshCount = _order.Count;
            for (int i = 0; i < _order.Count; i++)
            {
                mesh.SetTriangles(_tris[_order[i]], i);
            }
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = _order.ToArray();
            return mesh;
        }
    }
}
