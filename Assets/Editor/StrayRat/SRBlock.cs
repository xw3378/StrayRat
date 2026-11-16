// @role 程序化生成整条街区：马路 / 石板人行道 / 连排楼房（店面、窗、雨棚、檐口、屋顶）/ 路灯 / 树木 / 街具。
// @calls SRMeshKit SRTreeFactory
// @usedby SRBuild.Build
// @tune LampSpacing:float:8-30:路灯间距（米）
// @tune TreeSpacing:float:8-30:行道树间距（米）
//
// 为什么自己生成而不是继续用 GameTwo 烘焙的街景：烘焙件只有「能看见的那一面」，楼体没有厚度、
// 没有室内、顶上敞着 —— 俯视就是一个空盒子（就是玩家截图里那栋）。街区要经得起俯视，
// 必须是实心体量 + 真立面细节，这只能靠参数化生成。
//
// 坐标约定：主街沿 X 轴，路面 y=0，人行道 y=0.16；北侧立面在 z=+9，南侧在 z=-9；
// 南侧楼后面是一条后巷（z -19..-27），再往南一排背街房。
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace StrayRat.EditorTools
{
    public static class SRBlock
    {
        // ── 街区尺寸（这几个数一动，玩法布点要跟着改，见 SRBuild）──────────
        public const float RoadHalf = 4.6f;
        public const float WalkWidth = 4.4f;
        public const float CurbHeight = 0.16f;
        public const float NorthFront = RoadHalf + WalkWidth;    // 9.0
        public const float SouthFront = -NorthFront;
        public const float AlleyNear = -19f;
        public const float AlleyFar = -27f;
        public const float AlleyFloorY = 0.05f;    // 后巷 + 庭院石板的高度
        public const float XMin = -26f;
        public const float XMax = 120f;
        public const float CrossX0 = 46f;
        public const float CrossX1 = 56f;
        public const float CrossZNorth = 30f;
        public const float CrossZSouth = -40f;
        public const float CrossWalkWidth = 3.5f;

        // 南排 A 的缺口：一块通往后巷的庭院（老鼠的后门）
        public static readonly Vector2 Court = new Vector2(27.5f, 34.5f);

        private const string TexDir = "Assets/Art/Block/Tex";
        private const string GenDir = "Assets/Art/Block/Generated";

        private const float LampSpacing = 17f;
        private const float TreeSpacing = 13.5f;

        // ═══════════════════════════════════════════════════════ 入口
        public static void Build(Transform parent)
        {
            EnsureDir(GenDir);
            var root = new GameObject("Block");
            root.transform.SetParent(parent, false);

            MatSet m = MatSet.Create();
            var rng = new System.Random(20261109);
            _lampSpots.Clear();
            _treeSpots.Clear();
            _openShops = 0;
            _shutShops = 0;
            _signIdx = 0;

            BuildStreet(root.transform, m);
            BuildBuildings(root.transform, m, rng);
            BuildSkyline(root.transform, m);
            BuildLamps(root.transform, m);
            BuildTrees(root.transform, m, rng);
            BuildProps(root.transform, m, rng);

            Debug.Log($"[SR] 街区已生成（营业中店面 {_openShops}，打烊 {_shutShops}）");
        }

        // ═══════════════════════════════════════════════════════ 材质
        public class MatSet
        {
            public Material asphalt, flagstone, granite, roof, marking;
            public Material brick, brickDark, plaster, plasterOchre, plasterGreen;
            public Material trim, metal, glassDark, glassLit, wood, interior, cloth, glow;
            public Material shopWall, shopFloor, shopCeil, bulb;
            public Material[] signs;
            public Material tree;
            public Material skylineNear, skylineFar;

            public static MatSet Create()
            {
                var s = new MatSet();
                // 沥青法线压到 0.55：贴地看时 1.0 会让低角度阳光在凹坑里炸成一片白斑（豹纹）。
                s.asphalt = Make("BlockAsphalt", "asphalt", new Color(0.95f, 0.95f, 0.98f), 0.20f, 0f, "asphalt_n", 0.55f);
                s.flagstone = Make("BlockFlagstone", "flagstone", new Color(0.88f, 0.86f, 0.83f), 0.22f, 0f, "flagstone_n", 0.9f);
                s.granite = Make("BlockGranite", "granite", new Color(0.80f, 0.79f, 0.76f), 0.28f, 0f, "granite_n", 1.0f);
                s.roof = Make("BlockRoof", "roof", new Color(1.95f, 1.92f, 1.86f), 0.12f, 0f, "roof_n", 1.0f);
                s.marking = Make("BlockMarking", null, new Color(0.66f, 0.64f, 0.57f), 0.30f, 0f, null, 1f);

                s.brick = Make("BlockBrick", "brick", new Color(1.04f, 0.99f, 0.95f), 0.16f, 0f, "brick_n", 1.1f);
                s.brickDark = Make("BlockBrickDark", "brick", new Color(0.64f, 0.58f, 0.54f), 0.16f, 0f, "brick_n", 1.1f);
                s.plaster = Make("BlockPlaster", "plaster", new Color(0.92f, 0.90f, 0.87f), 0.14f, 0f, "plaster_n", 0.9f);
                s.plasterOchre = Make("BlockPlasterOchre", "plaster", new Color(1.00f, 0.87f, 0.66f), 0.14f, 0f, "plaster_n", 0.9f);
                s.plasterGreen = Make("BlockPlasterGreen", "plaster", new Color(0.74f, 0.84f, 0.72f), 0.14f, 0f, "plaster_n", 0.9f);

                s.trim = Make("BlockTrim", null, new Color(0.52f, 0.50f, 0.46f), 0.20f, 0f, null, 1f);
                // 金属压到 0.25 的金属度：纯金属没有反射源就是一块纯黑（贴地看时垃圾桶会变成黑洞）。
                s.metal = Make("BlockMetal", null, new Color(0.20f, 0.21f, 0.23f), 0.30f, 0.25f, null, 1f);
                s.glassDark = Make("BlockGlass", null, new Color(0.09f, 0.11f, 0.13f), 0.72f, 0.35f, null, 1f);
                s.glassLit = MakeLit("BlockGlassLit", new Color(1.00f, 0.60f, 0.26f));
                s.wood = Make("BlockWood", "wood", new Color(0.86f, 0.82f, 0.78f), 0.18f, 0f, "wood_n", 1.0f);
                s.interior = Make("BlockInterior", null, new Color(0.035f, 0.035f, 0.04f), 0.08f, 0f, null, 1f);
                s.cloth = Make("BlockCloth", null, new Color(0.36f, 0.15f, 0.13f), 0.10f, 0f, null, 1f);
                s.glow = MakeGlow("BlockGlow", new Color(0.62f, 0.42f, 0.22f));

                // 店面室内：没有实时光，靠材质自带的微弱自发光撑亮度（见 ShopShell 注释）
                s.shopWall = MakeDim("BlockShopWall", new Color(0.40f, 0.33f, 0.26f), new Color(0.24f, 0.16f, 0.09f));
                s.shopFloor = MakeDim("BlockShopFloor", new Color(0.30f, 0.25f, 0.21f), new Color(0.18f, 0.13f, 0.09f));
                s.shopCeil = MakeDim("BlockShopCeil", new Color(0.34f, 0.31f, 0.28f), new Color(0.20f, 0.16f, 0.12f));
                s.bulb = MakeDim("BlockBulb", new Color(0.10f, 0.09f, 0.08f), new Color(1.00f, 0.82f, 0.55f) * 1.05f);

                string[] signs = { "sign_noodle", "sign_pawn", "sign_liquor", "sign_arcade", "sign_laundry", "sign_tattoo" };
                s.signs = new Material[signs.Length];
                for (int i = 0; i < signs.Length; i++) s.signs[i] = MakeBoard("BlockSign_" + signs[i], signs[i]);

                s.tree = SRTreeFactory.TreeMaterial();

                // 远景天际线：近一圈压暗、远一圈接近雾色。两档颜色 + 雾，就有「层层退远」的纵深。
                s.skylineNear = MakeSkyline("BlockSkylineNear", new Color(0.24f, 0.205f, 0.205f),
                                            new Color(0.40f, 0.325f, 0.315f), 26f);
                s.skylineFar = MakeSkyline("BlockSkylineFar", new Color(0.38f, 0.30f, 0.295f),
                                           new Color(0.50f, 0.385f, 0.365f), 34f);
                return s;
            }

            private static Material Make(string name, string tex, Color tint, float smooth, float metal,
                                         string ntex, float nscale)
            {
                string path = GenDir + "/" + name + ".mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null)
                {
                    mat = new Material(Shader.Find("Standard"));
                    AssetDatabase.CreateAsset(mat, path);
                }

                mat.shader = Shader.Find("Standard");
                mat.color = tint;
                mat.SetFloat("_Glossiness", smooth);
                mat.SetFloat("_Metallic", metal);
                mat.mainTexture = LoadTex(tex);
                mat.mainTextureScale = Vector2.one;

                var nt = LoadTex(ntex);
                if (nt != null)
                {
                    mat.SetTexture("_BumpMap", nt);
                    mat.SetFloat("_BumpScale", nscale);
                    mat.EnableKeyword("_NORMALMAP");
                }
                else
                {
                    mat.SetTexture("_BumpMap", null);
                    mat.DisableKeyword("_NORMALMAP");
                }

                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                EditorUtility.SetDirty(mat);
                return mat;
            }

            private static Material MakeLit(string name, Color emission)
            {
                var mat = Make(name, null, new Color(0.05f, 0.05f, 0.06f), 0.85f, 0.2f, null, 1f);
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission * 0.62f);
                EditorUtility.SetDirty(mat);
                return mat;
            }

            private static Material MakeDim(string name, Color albedo, Color emission)
            {
                var mat = Make(name, null, albedo, 0.16f, 0f, null, 1f);
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission);
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                EditorUtility.SetDirty(mat);
                return mat;
            }

            private static Material MakeBoard(string name, string tex)
            {
                var mat = Make(name, tex, Color.white, 0.25f, 0f, null, 1f);
                mat.EnableKeyword("_EMISSION");
                // 自发光必须挂「自发光贴图」，不能只给一个平色：
                // 平色会把整块底板一起点亮，招牌就变成一条奶油色亮带（字母反而看不见了）。
                // 挂上贴图后是「底板黑 → 不发光，字母亮 → 发光」，才是霓虹招牌。
                mat.SetTexture("_EmissionMap", LoadTex(tex));
                mat.SetColor("_EmissionColor", new Color(0.95f, 0.88f, 0.75f));
                EditorUtility.SetDirty(mat);
                return mat;
            }

            private static Material MakeGlow(string name, Color color)
            {
                string path = GenDir + "/" + name + ".mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                Shader sh = Shader.Find("StrayRat/Glow");
                if (sh == null)
                {
                    Debug.LogWarning("[SR] 找不到 StrayRat/Glow，光斑会缺失");
                    return null;
                }

                if (mat == null)
                {
                    mat = new Material(sh);
                    AssetDatabase.CreateAsset(mat, path);
                }
                mat.shader = sh;
                mat.SetTexture("_MainTex", LoadTex("lightpool"));
                mat.SetColor("_Color", color);
                EditorUtility.SetDirty(mat);
                return mat;
            }

            private static Material MakeSkyline(string name, Color baseCol, Color topCol, float topY)
            {
                Shader sh = Shader.Find("StrayRat/Skyline");
                if (sh == null)
                {
                    Debug.LogWarning("[SR] 找不到 StrayRat/Skyline，远景天际线会缺失");
                    return null;
                }

                string path = GenDir + "/" + name + ".mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null)
                {
                    mat = new Material(sh);
                    AssetDatabase.CreateAsset(mat, path);
                }

                mat.shader = sh;
                mat.SetColor("_Color", baseCol);
                mat.SetColor("_TopColor", topCol);
                mat.SetFloat("_BottomY", -1f);
                mat.SetFloat("_TopY", topY);
                EditorUtility.SetDirty(mat);
                return mat;
            }
        }

        private static Texture2D LoadTex(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var t = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/" + name + ".png");
            if (t == null) Debug.LogWarning("[SR] 缺贴图 " + name);
            return t;
        }

        // ═══════════════════════════════════════════════════════ 路面
        private static void BuildStreet(Transform parent, MatSet m)
        {
            var kit = new MeshKit();
            const float y = 0.012f;

            // 车行道：主街 + 横街（横街在路口断开，避免两层沥青叠着打架）
            kit.Use(m.asphalt);
            kit.Quad(new Vector3(XMin, y, -RoadHalf), new Vector3(XMax, y, -RoadHalf),
                     new Vector3(XMax, y, RoadHalf), new Vector3(XMin, y, RoadHalf), 4.2f, Vector3.up);
            kit.Quad(new Vector3(CrossX0, y, CrossZSouth), new Vector3(CrossX1, y, CrossZSouth),
                     new Vector3(CrossX1, y, -RoadHalf), new Vector3(CrossX0, y, -RoadHalf), 4.2f, Vector3.up);
            kit.Quad(new Vector3(CrossX0, y, RoadHalf), new Vector3(CrossX1, y, RoadHalf),
                     new Vector3(CrossX1, y, CrossZNorth), new Vector3(CrossX0, y, CrossZNorth), 4.2f, Vector3.up);

            // 中线虚线（路口断开）
            kit.Use(m.marking);
            for (float x = XMin + 2f; x < XMax - 4f; x += 7f)
            {
                if (x + 3f > CrossX0 - 1.6f && x < CrossX1 + 1.6f) continue;
                kit.Quad(new Vector3(x, y + 0.004f, -0.07f), new Vector3(x + 2.8f, y + 0.004f, -0.07f),
                         new Vector3(x + 2.8f, y + 0.004f, 0.07f), new Vector3(x, y + 0.004f, 0.07f), 1f, Vector3.up);
            }

            // 路口斑马线
            for (int side = 0; side < 2; side++)
            {
                float x0 = side == 0 ? CrossX0 - 2.6f : CrossX1 + 0.2f;
                for (float z = -RoadHalf + 0.45f; z < RoadHalf - 0.4f; z += 1.15f)
                {
                    kit.Quad(new Vector3(x0, y + 0.004f, z), new Vector3(x0 + 2.4f, y + 0.004f, z),
                             new Vector3(x0 + 2.4f, y + 0.004f, z + 0.55f), new Vector3(x0, y + 0.004f, z + 0.55f),
                             1f, Vector3.up);
                }
            }

            // 人行道（主街两侧，横街打断）
            Sidewalk(kit, m, XMin, CrossX0, RoadHalf, NorthFront);
            Sidewalk(kit, m, CrossX1, XMax, RoadHalf, NorthFront);
            Sidewalk(kit, m, XMin, CrossX0, SouthFront, -RoadHalf);
            Sidewalk(kit, m, CrossX1, XMax, SouthFront, -RoadHalf);
            Sidewalk(kit, m, CrossX0 - CrossWalkWidth, CrossX0, NorthFront, CrossZNorth);
            Sidewalk(kit, m, CrossX1, CrossX1 + CrossWalkWidth, NorthFront, CrossZNorth);
            Sidewalk(kit, m, CrossX0 - CrossWalkWidth, CrossX0, CrossZSouth, SouthFront);
            Sidewalk(kit, m, CrossX1, CrossX1 + CrossWalkWidth, CrossZSouth, SouthFront);

            // 后巷地面 + 庭院地面（石板）
            kit.Use(m.flagstone);
            kit.Quad(new Vector3(XMin, 0.05f, AlleyFar), new Vector3(XMax, 0.05f, AlleyFar),
                     new Vector3(XMax, 0.05f, AlleyNear), new Vector3(XMin, 0.05f, AlleyNear), 3f, Vector3.up);
            kit.Quad(new Vector3(Court.x, 0.05f, AlleyNear), new Vector3(Court.y, 0.05f, AlleyNear),
                     new Vector3(Court.y, 0.05f, SouthFront), new Vector3(Court.x, 0.05f, SouthFront), 3f, Vector3.up);

            var go = new GameObject("Street");
            go.transform.SetParent(parent, false);
            SaveMesh(kit.Apply(go), "Street");

            // 台面碰撞：几个盒子就够，不必给整份网格挂 MeshCollider
            var col = new GameObject("WalkColliders");
            col.transform.SetParent(parent, false);
            AddSlab(col.transform, XMin, CrossX0, RoadHalf, NorthFront);
            AddSlab(col.transform, CrossX1, XMax, RoadHalf, NorthFront);
            AddSlab(col.transform, XMin, CrossX0, SouthFront, -RoadHalf);
            AddSlab(col.transform, CrossX1, XMax, SouthFront, -RoadHalf);
            AddSlab(col.transform, CrossX0 - CrossWalkWidth, CrossX0, NorthFront, CrossZNorth);
            AddSlab(col.transform, CrossX1, CrossX1 + CrossWalkWidth, NorthFront, CrossZNorth);
            AddSlab(col.transform, CrossX0 - CrossWalkWidth, CrossX0, CrossZSouth, SouthFront);
            AddSlab(col.transform, CrossX1, CrossX1 + CrossWalkWidth, CrossZSouth, SouthFront);
            // 庭院和后巷的石板画在 0.05 高：碰撞也放在 0.05，
            // 否则庭院里老鼠浮在石板上 11 公分、后巷里又陷进石板 5 公分。
            AddSlab(col.transform, Court.x, Court.y, AlleyNear, SouthFront, AlleyFloorY);
            AddSlab(col.transform, XMin, XMax, AlleyFar, AlleyNear, AlleyFloorY);
        }

        /// <summary>人行道板：顶面石板、侧面花岗岩（正对马路那面就是路缘石）。</summary>
        private static void Sidewalk(MeshKit kit, MatSet m, float x0, float x1, float z0, float z1)
        {
            if (x1 - x0 < 0.05f || z1 - z0 < 0.05f) return;
            const float h = CurbHeight;

            kit.Use(m.flagstone);
            kit.Quad(new Vector3(x0, h, z0), new Vector3(x1, h, z0),
                     new Vector3(x1, h, z1), new Vector3(x0, h, z1), 3f, Vector3.up);

            kit.Use(m.granite);
            kit.Quad(new Vector3(x0, 0f, z1), new Vector3(x1, 0f, z1),
                     new Vector3(x1, h, z1), new Vector3(x0, h, z1), 2f, Vector3.forward);
            kit.Quad(new Vector3(x0, 0f, z0), new Vector3(x1, 0f, z0),
                     new Vector3(x1, h, z0), new Vector3(x0, h, z0), 2f, Vector3.back);
            kit.Quad(new Vector3(x0, 0f, z0), new Vector3(x0, 0f, z1),
                     new Vector3(x0, h, z1), new Vector3(x0, h, z0), 2f, Vector3.left);
            kit.Quad(new Vector3(x1, 0f, z0), new Vector3(x1, 0f, z1),
                     new Vector3(x1, h, z1), new Vector3(x1, h, z0), 2f, Vector3.right);
        }

        private static void AddSlab(Transform parent, float x0, float x1, float z0, float z1, float h = CurbHeight)
        {
            if (x1 - x0 < 0.05f || z1 - z0 < 0.05f) return;
            var go = new GameObject("Walk");
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3((x0 + x1) * 0.5f, h * 0.5f, (z0 + z1) * 0.5f);
            go.AddComponent<BoxCollider>().size = new Vector3(x1 - x0, h, z1 - z0);
        }

        // ═══════════════════════════════════════════════════════ 楼房
        private static void BuildBuildings(Transform parent, MatSet m, System.Random rng)
        {
            var kit = new MeshKit();
            var cols = new GameObject("BuildingColliders");
            cols.transform.SetParent(parent, false);

            // 北排：立面朝 -Z
            Row(kit, m, cols.transform, rng, XMin, CrossX0 - CrossWalkWidth, NorthFront, -1, false);
            Row(kit, m, cols.transform, rng, CrossX1 + CrossWalkWidth, XMax, NorthFront, -1, false);

            // 南排 A：立面朝 +Z，中间留庭院缺口
            Row(kit, m, cols.transform, rng, XMin, Court.x, SouthFront, 1, false);
            Row(kit, m, cols.transform, rng, Court.y, CrossX0 - CrossWalkWidth, SouthFront, 1, false);
            Row(kit, m, cols.transform, rng, CrossX1 + CrossWalkWidth, XMax, SouthFront, 1, false);

            // 后巷南排 B：立面朝 +Z，更矮更糙
            Row(kit, m, cols.transform, rng, XMin, CrossX0, AlleyFar, 1, true);
            Row(kit, m, cols.transform, rng, CrossX1, XMax, AlleyFar, 1, true);

            var go = new GameObject("Buildings");
            go.transform.SetParent(parent, false);
            SaveMesh(kit.Apply(go), "Buildings");
        }

        // ═══════════════════════════════════════════════════════ 远景天际线
        // 街区只有两排楼，抬头就是一片空天 —— 从街上看像是「搭在一个空棚里」。
        // 这里在四边外围再堆 2~3 圈体块（没有窗、没有材质细节，只有高度差和雾），
        // 用「越远越高、越远越淡」把地平线填住，同时也让俯视图里街区落在城市里而不是空地上。
        //
        // 两个约束：
        //   ① 菜单机位在南侧 58 米、26 米高，正对这排远景 —— 南侧近圈要给 x∈[-25, 85] 留一条走廊，
        //      否则菜单画面会先看到一排楼顶。
        //   ② 主相机 farClipPlane 是 250，最远的一圈压到 210 米以内，别在雾里被裁断。
        private static void BuildSkyline(Transform parent, MatSet m)
        {
            if (m.skylineNear == null) return;

            var kit = new MeshKit();
            var rng = new System.Random(77103);

            kit.Use(m.skylineNear);

            // ── 北侧：两排（36~48 米 / 62~78 米），高度往上递进
            SkylineRow(kit, rng, XMin - 110f, XMax + 110f, 40f, 4f, 9f, 19f, true);
            SkylineRow(kit, rng, XMin - 110f, XMax + 110f, 68f, 8f, 13f, 28f, true);

            // ── 南侧：同样两排，但第一排避开菜单机位的视线走廊
            SkylineRow(kit, rng, XMin - 110f, -26f, -54f, 4f, 9f, 18f, true);
            SkylineRow(kit, rng, 86f, XMax + 110f, -54f, 4f, 9f, 18f, true);
            SkylineRow(kit, rng, XMin - 110f, XMax + 110f, -84f, 9f, 12f, 27f, true);

            // ── 东西两端：把街道的灭点堵住（沿着街看过去，尽头得是城市而不是天空）
            SkylineRow(kit, rng, -150f, 140f, XMin - 62f, 6f, 9f, 22f, false);
            SkylineRow(kit, rng, -170f, 160f, XMin - 104f, 11f, 14f, 30f, false);
            SkylineRow(kit, rng, -150f, 140f, XMax + 42f, 7f, 9f, 24f, false);
            SkylineRow(kit, rng, -170f, 160f, XMax + 96f, 12f, 16f, 38f, false);

            // ── 最远一圈：只有大体量，靠雾化成地平线上的灰影
            if (m.skylineFar != null)
            {
                kit.Use(m.skylineFar);
                SkylineRow(kit, rng, XMin - 190f, XMax + 190f, 142f, 24f, 18f, 46f, true);
                SkylineRow(kit, rng, XMin - 190f, XMax + 190f, -154f, 26f, 18f, 44f, true);
                SkylineRow(kit, rng, -190f, 180f, XMin - 168f, 26f, 22f, 46f, false);
                SkylineRow(kit, rng, -190f, 180f, XMax + 168f, 26f, 22f, 46f, false);
            }

            var go = new GameObject("Skyline");
            go.transform.SetParent(parent, false);
            SaveMesh(kit.Apply(go), "Skyline");
        }

        /// <summary>
        /// 沿一条带子（alongX=true 沿 X 铺、false 沿 Z 铺）摆一排体块。
        /// bMid 是带子的中心线，bJitter 让每栋楼前后错开 —— 齐平的一排看起来像一面墙。
        /// </summary>
        private static void SkylineRow(MeshKit kit, System.Random rng,
                                       float a0, float a1, float bMid, float bJitter,
                                       float hMin, float hMax, bool alongX)
        {
            if (a1 <= a0) return;
            float a = a0;

            while (a < a1 - 6f)
            {
                float w = 7f + (float)rng.NextDouble() * 15f;
                float d = 8f + (float)rng.NextDouble() * 13f;
                float h = hMin + (float)rng.NextDouble() * (hMax - hMin);

                // 一成概率留个缺口：真实的街区有天井、停车场、街口，连续不断的一堵墙反而假。
                if (rng.NextDouble() < 0.10f)
                {
                    a += w * 0.7f;
                    continue;
                }

                float b = bMid + ((float)rng.NextDouble() * 2f - 1f) * bJitter;
                Vector3 c = alongX
                    ? new Vector3(a + w * 0.5f, h * 0.5f - 1f, b)
                    : new Vector3(b, h * 0.5f - 1f, a + w * 0.5f);
                Vector3 s = alongX ? new Vector3(w, h, d) : new Vector3(d, h, w);
                kit.Box(c, s, 1f);

                // 屋顶小件（水塔 / 楼梯间 / 广告牌支架）：远景里唯一能读出「这是楼」的东西。
                // 只给轮廓不给细节，剩下的交给雾。
                if (rng.NextDouble() < 0.42f)
                {
                    float tw = 1.4f + (float)rng.NextDouble() * 3.2f;
                    float th = 0.7f + (float)rng.NextDouble() * 2.6f;
                    float jitter = ((float)rng.NextDouble() - 0.5f) * Mathf.Max(0f, w - tw - 1.5f);
                    Vector3 pc = alongX
                        ? new Vector3(c.x + jitter, c.y + h * 0.5f + th * 0.5f, b)
                        : new Vector3(b, c.y + h * 0.5f + th * 0.5f, c.z + jitter);
                    kit.Box(pc, alongX ? new Vector3(tw, th, Mathf.Min(d, tw + 1f))
                                       : new Vector3(Mathf.Min(d, tw + 1f), th, tw), 1f);
                }

                a += w + 1.2f + (float)rng.NextDouble() * 3.4f;
            }
        }

        private static void Row(MeshKit kit, MatSet m, Transform colRoot, System.Random rng,
                                float x0, float x1, float frontZ, int facing, bool backRow)
        {
            float span = x1 - x0;
            if (span < 5f) return;

            int n = Mathf.Max(1, Mathf.RoundToInt(span / (backRow ? 11f : 9.2f)));
            var cuts = new float[n + 1];
            cuts[0] = x0; cuts[n] = x1;
            for (int i = 1; i < n; i++)
            {
                cuts[i] = Mathf.Lerp(x0, x1, i / (float)n) + ((float)rng.NextDouble() - 0.5f) * 2.2f;
            }

            for (int i = 0; i < n; i++)
            {
                if (cuts[i + 1] - cuts[i] < 3.4f) continue;
                House(kit, m, colRoot, rng, cuts[i], cuts[i + 1], frontZ, facing, backRow);
            }
        }

        private static void House(MeshKit kit, MatSet m, Transform colRoot, System.Random rng,
                                  float x0, float x1, float frontZ, int facing, bool backRow)
        {
            float w = x1 - x0;
            float cx = (x0 + x1) * 0.5f;

            int floors = backRow ? 2 + rng.Next(2) : 2 + rng.Next(3);
            float groundH = backRow ? 3.4f : 3.9f;
            float floorH = backRow ? 3.0f : 3.15f;
            float depth = (backRow ? 9f : 10f) + (float)rng.NextDouble() * 3.2f;
            float H = groundH + (floors - 1) * floorH + 0.42f;

            float zBack = frontZ - facing * depth;
            float zc = (frontZ + zBack) * 0.5f;
            Vector3 outN = new Vector3(0f, 0f, facing);
            Material wall = PickWall(m, rng, backRow);

            // 店面那一层要做成「真房间」：玻璃后面不能是一块背板，得看得出进深。
            // 所以楼体拆成「楼上实体 + 一层只剩三面墙」，一层的后墙/地面/天花由 ShopShell 补。
            bool shop = !backRow && rng.NextDouble() < 0.72;

            // 楼体往里缩 36 公分：前面那 36 公分留给「立面」，窗户才能是真正的洞而不是贴片。
            const float inset = 0.36f;
            float inHalf = (depth - inset * 2f) * 0.5f;
            float inFront = facing < 0 ? zc - inHalf : zc + inHalf;   // 靠街那一侧的内表面
            float inBack = facing < 0 ? zc + inHalf : zc - inHalf;    // 靠巷子那一侧的内表面

            kit.Use(wall);
            if (shop)
            {
                kit.Box(new Vector3(cx, (H + groundH) * 0.5f, zc),
                        new Vector3(w - 0.04f, H - groundH, depth - inset * 2f), 2.4f);
                ShopShell(kit, m, x0, x1, inBack, inFront, groundH, facing);
            }
            else
            {
                kit.Box(new Vector3(cx, H * 0.5f, zc),
                        new Vector3(w - 0.04f, H, depth - inset * 2f), 2.4f);
            }

            // ① 勒脚（店面那层得让开洞口，否则整间铺子地上压着一块 60 公分高的石头）
            kit.Use(m.granite);
            if (shop)
            {
                kit.Box(new Vector3(x0 + 0.28f, 0.30f, zc + facing * 0.035f),
                        new Vector3(0.62f, 0.60f, depth + 0.07f), 2.2f);
                kit.Box(new Vector3(x1 - 0.28f, 0.30f, zc + facing * 0.035f),
                        new Vector3(0.62f, 0.60f, depth + 0.07f), 2.2f);
                kit.Box(new Vector3(cx, 0.30f, frontZ + facing * 0.20f),
                        new Vector3(w, 0.60f, 0.66f), 2.2f);
            }
            else
            {
                kit.Box(new Vector3(cx, 0.30f, zc + facing * 0.035f),
                        new Vector3(w + 0.07f, 0.60f, depth + 0.07f), 2.2f);
            }

            // ② 檐口
            kit.Use(m.trim);
            kit.Box(new Vector3(cx, H - 0.16f, zc + facing * 0.10f),
                    new Vector3(w + 0.30f, 0.32f, depth + 0.20f), 1.6f);

            // ③ 女儿墙
            kit.Use(wall);
            kit.Box(new Vector3(cx, H + 0.26f, frontZ - facing * 0.15f), new Vector3(w, 0.52f, 0.30f), 2.4f);
            kit.Box(new Vector3(cx, H + 0.26f, zBack + facing * 0.15f), new Vector3(w, 0.52f, 0.30f), 2.4f);
            kit.Box(new Vector3(x0 + 0.15f, H + 0.26f, zc), new Vector3(0.30f, 0.52f, depth), 2.4f);
            kit.Box(new Vector3(x1 - 0.15f, H + 0.26f, zc), new Vector3(0.30f, 0.52f, depth), 2.4f);

            // ④ 屋面
            kit.Use(m.roof);
            kit.Quad(new Vector3(x0 + 0.28f, H + 0.012f, zBack + 0.28f), new Vector3(x1 - 0.28f, H + 0.012f, zBack + 0.28f),
                     new Vector3(x1 - 0.28f, H + 0.012f, frontZ - 0.28f), new Vector3(x0 + 0.28f, H + 0.012f, frontZ - 0.28f),
                     3.2f, Vector3.up);

            // ⑤ 屋顶杂物
            int clutter = rng.Next(3);
            for (int i = 0; i < clutter; i++)
            {
                float bx = Mathf.Lerp(x0 + 1.6f, x1 - 1.6f, (float)rng.NextDouble());
                float bz = Mathf.Lerp(zBack + 2f, frontZ - facing * 2f, (float)rng.NextDouble());
                kit.Use(m.metal);
                kit.Box(new Vector3(bx, H + 0.42f, bz), new Vector3(1.15f, 0.82f, 0.85f), 1.2f);
            }
            if (rng.NextDouble() < 0.4)
            {
                kit.Use(m.trim);
                kit.Box(new Vector3(Mathf.Lerp(x0 + 1.6f, x1 - 1.6f, 0.35f), H + 1.1f, zc + facing * 1.4f),
                        new Vector3(2.6f, 2.2f, 2.4f), 2f);
            }

            // ⑥ 立面（带真正洞口的前面 / 侧面 / 背面）
            FacadeFront(kit, m, rng, wall, x0, x1, frontZ, facing, groundH, floorH, floors, H, shop, inBack);
            FacadeSide(kit, m, rng, wall, x0, zBack, frontZ, H, groundH, floorH, floors, -1);
            FacadeSide(kit, m, rng, wall, x1, zBack, frontZ, H, groundH, floorH, floors, 1);
            FacadeBack(kit, m, rng, wall, x0, x1, zBack, facing, groundH, floorH, floors, H);

            // ⑦ 落水管
            kit.Use(m.metal);
            kit.Cylinder(new Vector3(x0 + 0.24f, 0.6f, frontZ + facing * 0.09f), 0.07f, H - 0.7f, 6, 1f);
            kit.Cylinder(new Vector3(x1 - 0.24f, 0.6f, frontZ + facing * 0.09f), 0.07f, H - 0.7f, 6, 1f);

            // ⑧ 碰撞
            var col = new GameObject("House");
            col.transform.SetParent(colRoot, false);
            col.transform.position = new Vector3(cx, H * 0.5f, zc);
            col.AddComponent<BoxCollider>().size = new Vector3(w, H, depth);
        }

        private static Material PickWall(MatSet m, System.Random rng, bool backRow)
        {
            int r = rng.Next(100);
            if (backRow)
            {
                if (r < 45) return m.brickDark;
                if (r < 75) return m.brick;
                return m.plaster;
            }
            if (r < 34) return m.brick;
            if (r < 48) return m.brickDark;
            if (r < 72) return m.plaster;
            if (r < 88) return m.plasterOchre;
            return m.plasterGreen;
        }

        // ── 立面 ───────────────────────────────────────────────────────
        /// <summary>立面墙板：一块没有厚度的面，靠背后的楼体当洞口的「里子」。</summary>
        private static void Panel(MeshKit kit, float xa, float xb, float ya, float yb, float z, Vector3 outN, float tile)
        {
            if (xb - xa < 0.02f || yb - ya < 0.02f) return;
            Vector3 right = Vector3.Cross(Vector3.up, outN);
            Frame(kit, new Vector3((xa + xb) * 0.5f, (ya + yb) * 0.5f, z), right, Vector3.up, xb - xa, yb - ya, tile, outN);
        }

        /// <summary>把一块矩形面挖掉一个洞（洞外切四条）。</summary>
        private static void PanelHole(MeshKit kit, float xa, float xb, float ya, float yb,
                                      float hxa, float hxb, float hya, float hyb, float z, Vector3 outN, float tile)
        {
            Panel(kit, xa, xb, ya, Mathf.Min(hya, yb), z, outN, tile);
            Panel(kit, xa, xb, Mathf.Max(hyb, ya), yb, z, outN, tile);
            float iy0 = Mathf.Max(hya, ya), iy1 = Mathf.Min(hyb, yb);
            Panel(kit, xa, Mathf.Clamp(hxa, xa, xb), iy0, iy1, z, outN, tile);
            Panel(kit, Mathf.Clamp(hxb, xa, xb), xb, iy0, iy1, z, outN, tile);
        }

        /// <summary>前立面：两端墙垛 + 一层店面/门户 + 楼上每层每跨一扇窗。</summary>
        private static void FacadeFront(MeshKit kit, MatSet m, System.Random rng, Material wall,
                                        float x0, float x1, float frontZ, int facing,
                                        float groundH, float floorH, int floors, float H, bool shop, float inBack)
        {
            Vector3 outN = new Vector3(0f, 0f, facing);
            const float pier = 0.5f;
            kit.Use(wall);
            Panel(kit, x0, x0 + pier, 0f, H, frontZ, outN, 2.4f);
            Panel(kit, x1 - pier, x1, 0f, H, frontZ, outN, 2.4f);

            float ix0 = x0 + pier, ix1 = x1 - pier;
            float iw = ix1 - ix0;
            if (iw < 1.4f) return;

            if (shop)
            {
                float hy0 = 0.60f, hy1 = groundH - 0.80f;
                Panel(kit, ix0, ix1, hy1, groundH, frontZ, outN, 2.4f);
                Storefront(kit, m, rng, ix0, ix1, frontZ, inBack, outN, hy0, hy1);
            }
            else
            {
                Dwelling(kit, m, rng, wall, ix0, ix1, frontZ, outN, groundH);
            }

            int bays = Mathf.Max(1, Mathf.RoundToInt(iw / 2.7f));
            float bayW = iw / bays;
            float winW = Mathf.Min(1.30f, bayW * 0.60f);
            for (int f = 1; f < floors; f++)
            {
                float fy = groundH + (f - 1) * floorH;
                float fy1 = f == floors - 1 ? H : fy + floorH;
                float wy0 = fy + 1.00f, wy1 = fy + 2.65f;
                for (int b = 0; b < bays; b++)
                {
                    float bx0 = ix0 + bayW * b, bx1 = bx0 + bayW;
                    float bxc = (bx0 + bx1) * 0.5f;
                    kit.Use(wall);   // 上面 Storefront 会把当前材质改成招牌，这里必须切回来
                    PanelHole(kit, bx0, bx1, fy, fy1, bxc - winW * 0.5f, bxc + winW * 0.5f,
                              wy0, wy1, frontZ, outN, 2.4f);
                    WindowIn(kit, m, rng, bxc, wy0 + 0.85f, frontZ, Vector3.right, winW, 1.70f, outN);
                }
            }

            _ = H;
        }

        /// <summary>侧立面：整片墙 + 凸出 4 公分的「盲窗」（这一侧不需要真洞口，看得过去就行）。</summary>
        private static void FacadeSide(MeshKit kit, MatSet m, System.Random rng, Material wall, float xWall,
                                       float zBack, float frontZ, float H, float groundH, float floorH, int floors, int side)
        {
            Vector3 outN = new Vector3(side, 0f, 0f);
            Vector3 right = Vector3.Cross(Vector3.up, outN);
            float depth = frontZ - zBack;

            kit.Use(wall);
            Frame(kit, new Vector3(xWall, H * 0.5f, (zBack + frontZ) * 0.5f), right, Vector3.up,
                  depth, H, 2.4f, outN);

            // 盲窗阵列
            int bays = Mathf.Max(1, Mathf.RoundToInt((depth - 2f) / 3.6f));
            for (int f = 1; f < floors; f++)
            {
                float fy = groundH + (f - 1) * floorH + 1.85f;
                for (int b = 0; b < bays; b++)
                {
                    float t = (b + 0.5f) / bays;
                    float zc = Mathf.Lerp(zBack + 1.2f, frontZ - 1.2f, t);
                    Vector3 c = new Vector3(xWall, fy, zc);
                    kit.Use(rng.NextDouble() < 0.22 ? m.glassLit : m.glassDark);
                    Frame(kit, c + outN * 0.04f, right, Vector3.up, 1.0f, 1.45f, 1f, outN);
                    kit.Use(m.trim);
                    Frame(kit, c + outN * 0.06f, right, Vector3.up, 1.12f, 0.07f, 1f, outN);
                    Frame(kit, c + outN * 0.06f, right, Vector3.up, 0.07f, 1.45f, 1f, outN);
                    kit.Use(m.granite);
                    Frame(kit, c - Vector3.up * 0.80f + outN * 0.09f, right, Vector3.up, 1.10f, 0.10f, 1f, outN);
                }
            }
        }

        /// <summary>背立面：后巷里天天看见，给几扇小窗和后门。</summary>
        private static void FacadeBack(MeshKit kit, MatSet m, System.Random rng, Material wall,
                                       float x0, float x1, float zBack, int facing,
                                       float groundH, float floorH, int floors, float H)
        {
            Vector3 outN = new Vector3(0f, 0f, -facing);
            float w = x1 - x0;
            if (w < 4f) return;
            const float pier = 0.4f;

            kit.Use(wall);
            Panel(kit, x0, x0 + pier, 0f, H, zBack, outN, 2.4f);
            Panel(kit, x1 - pier, x1, 0f, H, zBack, outN, 2.4f);

            float ix0 = x0 + pier, ix1 = x1 - pier;
            float iw = ix1 - ix0;

            int bayCount = Mathf.Max(1, Mathf.RoundToInt(iw / 3.6f));
            float bayW = iw / bayCount;

            // 一层：大部分是实墙，一扇后门
            float doorW = 1.0f;
            float doorX = Mathf.Lerp(ix0 + 1.0f, ix1 - 1.0f, (float)rng.NextDouble());
            PanelHole(kit, ix0, ix1, 0f, groundH, doorX - doorW * 0.5f, doorX + doorW * 0.5f,
                      0f, 2.10f, zBack, outN, 2.4f);
            // 后门：门扇要贴在洞口外侧一点点，用木色；用金属又往里缩 10 公分的话，
            // 巷子里就是墙上一个纯黑的方块（远看像洞穿了）。
            kit.Use(m.wood);
            Frame(kit, new Vector3(doorX, 1.05f, zBack) + outN * 0.04f, Vector3.Cross(Vector3.up, outN),
                  Vector3.up, doorW - 0.04f, 2.06f, 1.2f, outN);
            kit.Use(m.metal);
            kit.Box(new Vector3(doorX + 0.36f, 1.02f, zBack) + outN * 0.09f,
                    AxisSize(Vector3.Cross(Vector3.up, outN), 0.05f, 0.22f, 0.06f), 1f);
            kit.Use(m.granite);
            kit.Box(new Vector3(doorX, 0.06f, zBack) + outN * 0.28f,
                    AxisSize(Vector3.Cross(Vector3.up, outN), doorW + 0.30f, 0.12f, 0.56f), 1.5f);

            for (int f = 1; f < floors; f++)
            {
                float fy = groundH + (f - 1) * floorH;
                float fy1 = f == floors - 1 ? H : fy + floorH;
                for (int b = 0; b < bayCount; b++)
                {
                    float bx0 = ix0 + bayW * b, bx1 = bx0 + bayW;
                    float bxc = (bx0 + bx1) * 0.5f;
                    float ww = Mathf.Min(0.85f, bayW * 0.42f);
                    kit.Use(wall);
                    PanelHole(kit, bx0, bx1, fy, fy1, bxc - ww * 0.5f, bxc + ww * 0.5f,
                              fy + 1.15f, fy + 2.25f, zBack, outN, 2.4f);
                    WindowIn(kit, m, rng, bxc, fy + 1.70f, zBack, Vector3.Cross(Vector3.up, outN), ww, 1.10f, outN);
                }
            }
        }

        /// <summary>店面那一层的外壳：左右侧墙 + 后墙 + 地面 + 天花。临街那面留给立面。</summary>
        private static void ShopShell(MeshKit kit, MatSet m, float x0, float x1,
                                      float zBack, float zFront, float groundH, int facing)
        {
            const float t = 0.30f;
            float w = x1 - x0;
            float d = Mathf.Abs(zFront - zBack);
            if (d < 2f || w < 2f) return;
            float zc = (zBack + zFront) * 0.5f;

            // 室内墙面用「微自发光」的暖色：一层没有真实灯光，靠它自己撑起亮度。
            // 否则玻璃后面是一片纯黑 —— 那和之前那块橙色背板一样假，只是换个颜色。
            kit.Use(m.shopWall);
            kit.Box(new Vector3(x0 + t * 0.5f, groundH * 0.5f, zc), new Vector3(t, groundH, d), 2f);
            kit.Box(new Vector3(x1 - t * 0.5f, groundH * 0.5f, zc), new Vector3(t, groundH, d), 2f);
            kit.Box(new Vector3((x0 + x1) * 0.5f, groundH * 0.5f, zBack - facing * t * 0.5f),
                    new Vector3(w - t * 2f, groundH, t), 2f);

            kit.Use(m.shopFloor);
            kit.Quad(new Vector3(x0 + t, 0.03f, zBack), new Vector3(x1 - t, 0.03f, zBack),
                     new Vector3(x1 - t, 0.03f, zFront), new Vector3(x0 + t, 0.03f, zFront), 1.6f, Vector3.up);
            kit.Use(m.shopCeil);
            kit.Quad(new Vector3(x0 + t, groundH - 0.02f, zBack), new Vector3(x1 - t, groundH - 0.02f, zBack),
                     new Vector3(x1 - t, groundH - 0.02f, zFront), new Vector3(x0 + t, groundH - 0.02f, zFront),
                     2f, Vector3.down);

            // 护墙板：三面墙脚一条一米高的深色带。没有它，侧墙在斜视时就是一大片米色空白。
            const float skirt = 1.05f;
            float sd = d - 0.02f;
            kit.Use(m.shopFloor);
            Frame(kit, new Vector3(x0 + t + 0.01f, skirt * 0.5f, zc), Vector3.forward, Vector3.up,
                  sd, skirt, 2f, Vector3.right);
            Frame(kit, new Vector3(x1 - t - 0.01f, skirt * 0.5f, zc), Vector3.forward, Vector3.up,
                  sd, skirt, 2f, Vector3.left);
            Frame(kit, new Vector3((x0 + x1) * 0.5f, skirt * 0.5f, zBack + facing * 0.01f),
                  Vector3.right, Vector3.up, w - t * 2f, skirt, 2f, new Vector3(0f, 0f, facing));
        }

        /// <summary>
        /// 一层店面：洞口 + 竖框分格 + 门 + 室内（货架/柜台/天花灯）+ 招牌 + 雨棚。
        /// 从前这里是「一块背板 + 一块通亮玻璃」，看上去就是一块橙色灯箱；
        /// 现在玻璃后面是真房间，进深 6~10 米，能看见货架和灯。
        /// </summary>
        private static void Storefront(MeshKit kit, MatSet m, System.Random rng,
                                       float x0, float x1, float zFront, float zBack,
                                       Vector3 outN, float y0, float y1)
        {
            float iw = x1 - x0;
            float cx = (x0 + x1) * 0.5f;
            Vector3 right = Vector3.Cross(Vector3.up, outN);
            Vector3 up = Vector3.up;
            float hh = y1 - y0, cy = (y0 + y1) * 0.5f;

            // 洞口四壁
            kit.Use(m.trim);
            Frame(kit, new Vector3(x0, cy, zFront) - outN * 0.17f, outN, up, 0.34f, hh, 2f, right);
            Frame(kit, new Vector3(x1, cy, zFront) - outN * 0.17f, outN, up, 0.34f, hh, 2f, -right);
            Frame(kit, new Vector3(cx, y1, zFront) - outN * 0.17f, right, outN, iw, 0.34f, 2f, -up);
            Frame(kit, new Vector3(cx, y0, zFront) - outN * 0.17f, right, outN, iw, 0.34f, 2f, up);

            int bays = Mathf.Max(2, Mathf.RoundToInt(iw / 1.9f));
            float bayW = iw / bays;

            // 打烊的铺子挂暗玻璃（能反出天光），营业的让室内自己说话
            bool open = rng.NextDouble() < 0.74;
            if (open)
            {
                _openShops++;
                ShopInside(kit, m, rng, x0, x1, zFront, zBack, outN, y0, y1);
            }
            else
            {
                _shutShops++;
                kit.Use(m.glassDark);
                Frame(kit, new Vector3(cx, cy, zFront) - outN * 0.12f, right, up,
                      iw - 0.06f, hh - 0.06f, 1.6f, outN);
            }

            // 竖框（落地） + 上亮子横档
            kit.Use(m.trim);
            for (int i = 1; i < bays; i++)
            {
                float mx = x0 + bayW * i;
                kit.Box(new Vector3(mx, cy, zFront) - outN * 0.10f,
                        AxisSize(right, 0.11f, hh, 0.17f), 1f);
            }
            kit.Box(new Vector3(cx, y1 - 0.46f, zFront) - outN * 0.10f,
                    AxisSize(right, iw - 0.12f, 0.08f, 0.17f), 1f);

            // 门：落在最左或最右一格里，凹进去 10 公分
            int doorBay = rng.NextDouble() < 0.5 ? 0 : bays - 1;
            float doorX = x0 + bayW * (doorBay + 0.5f);
            float doorW = Mathf.Min(1.15f, bayW - 0.34f);
            float doorH = 2.12f;
            kit.Use(m.interior);
            Frame(kit, new Vector3(doorX, doorH * 0.5f, zFront) - outN * 0.10f, right, up, doorW, doorH, 1f, outN);
            kit.Use(m.wood);
            Frame(kit, new Vector3(doorX, doorH * 0.5f, zFront) - outN * 0.07f, right, up,
                  doorW - 0.06f, doorH - 0.05f, 1.2f, outN);
            kit.Use(m.metal);
            kit.Box(new Vector3(doorX + doorW * 0.34f, 1.02f, zFront) - outN * 0.03f,
                    AxisSize(right, 0.05f, 0.26f, 0.07f), 1f);
            kit.Use(m.granite);
            kit.Box(new Vector3(doorX, 0.02f, zFront) + outN * 0.22f,
                    AxisSize(right, doorW + 0.24f, 0.10f, 0.46f), 1.5f);
            _ = cx; _ = iw;

            // 招牌：架在洞口上沿之上，别压在玻璃上
            float signH = 0.62f;
            float signY = y1 + 0.41f;
            kit.Use(m.trim);
            // 底板薄一点、招贴面离板面留 5 公分，避免两块面共面打架
            kit.Box(new Vector3(cx, signY, zFront) + outN * 0.03f,
                    AxisSize(right, iw - 0.10f, signH, 0.14f), 1f);

            Material sign = m.signs[(_signIdx++) % m.signs.Length];
            kit.Use(sign);
            float sw = iw - 0.30f, sh = signH - 0.12f;
            Vector3 sc = new Vector3(cx, signY, zFront) + outN * 0.15f;
            // u 的方向：站在街上往回看时 +X 在画面哪一侧取决于立面朝哪边，
            // 用 Cross(outN, up) 才能让 u 永远从「看到的左边」往右递增，不然字是反的。
            Vector3 sr = Vector3.Cross(outN, Vector3.up);
            Vector3 sa = sc - sr * (sw * 0.5f) - Vector3.up * (sh * 0.5f);
            Vector3 sb = sc + sr * (sw * 0.5f) - Vector3.up * (sh * 0.5f);
            Vector3 scc = sc + sr * (sw * 0.5f) + Vector3.up * (sh * 0.5f);
            Vector3 sd = sc - sr * (sw * 0.5f) + Vector3.up * (sh * 0.5f);
            kit.QuadUv(sa, sb, scc, sd,
                       new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f), outN);

            // 雨棚：挂在招牌下、盖住玻璃上沿，向外挑 1.2 米
            if (rng.NextDouble() < 0.68)
            {
                kit.Use(m.cloth);
                float topY = y1 + 0.04f;
                const float outLen = 1.20f, drop = 0.46f;
                float bx0 = x0 + 0.14f, bx1 = x1 - 0.14f;
                Vector3 p0 = new Vector3(bx0, topY, zFront);
                Vector3 p1 = new Vector3(bx1, topY, zFront);
                Vector3 p2 = new Vector3(bx1, topY - drop, zFront) + outN * outLen;
                Vector3 p3 = new Vector3(bx0, topY - drop, zFront) + outN * outLen;
                kit.Quad(p0, p1, p2, p3, 1f, Vector3.up);
                kit.Quad(p3, p2, p1, p0, 1f, Vector3.down);
                kit.Triangle(p0, p3, p2, 1f, outN);
                kit.Triangle(p0, p2, p1, 1f, outN);
                // 前沿垂布
                Vector3 v0 = p3 + Vector3.down * 0.20f, v1 = p2 + Vector3.down * 0.20f;
                kit.Quad(p3, p2, v1, v0, 1f, outN);
                kit.Quad(v0, v1, p2, p3, 1f, -outN);
            }
        }

        /// <summary>室内：货架、柜台、天花灯、地面光斑。全部是「看起来对」的假光，不挂实时灯。</summary>
        /// <remarks>
        /// 方位约定容易搞反：outN 是「从墙面向街道」的方向，所以从立面往屋里走是 −outN。
        /// 之前写成 +outN，结果天花灯、柜台、地面光斑全被摆到了人行道上空 ——
        /// 远看就是一块悬在街上的奶白色亮条。
        /// </remarks>
        private static void ShopInside(MeshKit kit, MatSet m, System.Random rng,
                                       float x0, float x1, float zFront, float zBack,
                                       Vector3 outN, float y0, float y1)
        {
            Vector3 right = Vector3.Cross(Vector3.up, outN);
            float w = x1 - x0;
            float ceilY = y1 - 0.06f;
            float depth = Mathf.Abs(zFront - zBack);

            // 天花灯：发光盒 + 地面一块加色光斑，模拟一层照明
            kit.Use(m.bulb);
            int lights = Mathf.Clamp(Mathf.RoundToInt(w / 3.2f), 1, 3);
            for (int i = 0; i < lights; i++)
            {
                float t = lights == 1 ? 0.5f : i / (float)(lights - 1);
                float lx = Mathf.Lerp(x0 + Mathf.Min(1.2f, w * 0.28f), x1 - Mathf.Min(1.2f, w * 0.28f), t);
                float lz = zFront - outN.z * (depth * 0.42f);
                kit.Box(new Vector3(lx, ceilY, lz), AxisSize(right, 1.05f, 0.10f, 0.18f), 1f);
            }

            // 地面光斑
            if (m.glow != null)
            {
                kit.Use(m.glow);
                float r = Mathf.Clamp(w * 0.55f, 1.6f, 3.2f);
                Vector3 gm = new Vector3((x0 + x1) * 0.5f, 0.05f, zFront - outN.z * 1.4f);
                kit.Quad(gm - new Vector3(r, 0f, r), gm + new Vector3(r, 0f, -r),
                         gm + new Vector3(r, 0f, r), gm - new Vector3(r, 0f, -r), 3.4f, Vector3.up);
            }

            // 靠后墙的货架
            float backZ = zBack + outN.z * 0.55f;
            int units = Mathf.Max(1, Mathf.RoundToInt(w / 2.6f));
            float unitW = Mathf.Min(1.9f, (w - 0.8f) / units);
            Material[] goods = { m.cloth, m.plasterOchre, m.wood, m.granite, m.metal, m.plasterGreen };
            for (int u = 0; u < units; u++)
            {
                float ux = x0 + 0.55f + unitW * (u + 0.5f);
                kit.Use(m.wood);
                kit.Box(new Vector3(ux, 0.92f, backZ), new Vector3(unitW - 0.12f, 1.80f, 0.34f), 1.2f);
                for (int s = 0; s < 3; s++)
                {
                    float sy = 0.42f + s * 0.60f;
                    kit.Use(m.metal);
                    kit.Box(new Vector3(ux, sy, backZ + outN.z * 0.20f),
                            new Vector3(unitW - 0.16f, 0.04f, 0.40f), 1f);
                    // 货
                    int n = 3 + rng.Next(3);
                    for (int g = 0; g < n; g++)
                    {
                        kit.Use(goods[rng.Next(goods.Length)]);
                        float gx = ux + Mathf.Lerp(-unitW * 0.36f, unitW * 0.36f, (g + 0.5f) / n);
                        float gh = 0.14f + (float)rng.NextDouble() * 0.18f;
                        kit.Box(new Vector3(gx, sy + 0.02f + gh * 0.5f, backZ + outN.z * 0.20f),
                                new Vector3(0.13f + (float)rng.NextDouble() * 0.10f, gh, 0.22f), 1f);
                    }
                }
            }

            // 柜台：离街一两米，斜对着门
            float counterX = rng.NextDouble() < 0.5 ? x0 + w * 0.30f : x0 + w * 0.70f;
            float counterZ = zFront - outN.z * 1.55f;
            kit.Use(m.wood);
            kit.Box(new Vector3(counterX, 0.50f, counterZ), new Vector3(2.0f, 1.00f, 0.62f), 1.2f);
            kit.Use(m.trim);
            kit.Box(new Vector3(counterX, 1.02f, counterZ), new Vector3(2.06f, 0.05f, 0.68f), 1f);
        }

        /// <summary>住宅一层：入户门 + 台阶 + 两扇窗（都是真洞口）。</summary>
        private static void Dwelling(MeshKit kit, MatSet m, System.Random rng, Material wall,
                                     float x0, float x1, float zFront, Vector3 outN, float groundH)
        {
            float w = x1 - x0;
            float cx = (x0 + x1) * 0.5f;
            Vector3 right = Vector3.Cross(Vector3.up, outN);

            float doorX = cx + ((float)rng.NextDouble() - 0.5f) * Mathf.Max(0f, w - 4.0f);
            const float doorW = 1.10f, doorH = 2.25f;

            kit.Use(wall);
            // 门洞条
            PanelHole(kit, doorX - 0.80f, doorX + 0.80f, 0f, groundH,
                      doorX - doorW * 0.5f, doorX + doorW * 0.5f, 0f, doorH, zFront, outN, 2.4f);
            // 左右两条（有窗就挖洞）
            float lx1 = doorX - 0.80f, rx0 = doorX + 0.80f;
            float ww = 1.25f;
            AddHouseWindow(kit, m, rng, wall, x0, lx1, zFront, outN, ww, groundH);
            AddHouseWindow(kit, m, rng, wall, rx0, x1, zFront, outN, ww, groundH);

            // 门扇 + 门框 + 台阶
            kit.Use(m.interior);
            Frame(kit, new Vector3(doorX, doorH * 0.5f, zFront) - outN * 0.34f, right, Vector3.up, doorW, doorH, 1f, outN);
            kit.Use(m.trim);
            Frame(kit, new Vector3(doorX - doorW * 0.5f, doorH * 0.5f, zFront) - outN * 0.17f, outN, Vector3.up, 0.34f, doorH, 1f, right);
            Frame(kit, new Vector3(doorX + doorW * 0.5f, doorH * 0.5f, zFront) - outN * 0.17f, outN, Vector3.up, 0.34f, doorH, 1f, -right);
            Frame(kit, new Vector3(doorX, doorH, zFront) - outN * 0.17f, right, outN, doorW, 0.34f, 1f, Vector3.down);
            kit.Use(m.wood);
            Frame(kit, new Vector3(doorX, doorH * 0.5f, zFront) - outN * 0.14f, right, Vector3.up, doorW - 0.08f, doorH - 0.06f, 1.2f, outN);
            kit.Use(m.granite);
            kit.Box(new Vector3(doorX, 0.12f, zFront) + outN * 0.34f, new Vector3(1.7f, 0.24f, 0.55f), 1.5f);
        }

        private static void AddHouseWindow(MeshKit kit, MatSet m, System.Random rng, Material wall,
                                           float xa, float xb, float zFront, Vector3 outN, float ww, float topY)
        {
            float strip = xb - xa;
            if (strip < 1.0f) { kit.Use(wall); Panel(kit, xa, xb, 0f, topY, zFront, outN, 2.4f); return; }

            float w = Mathf.Min(ww, strip - 0.6f);
            float cx = (xa + xb) * 0.5f;
            kit.Use(wall);
            PanelHole(kit, xa, xb, 0f, topY, cx - w * 0.5f, cx + w * 0.5f, 1.05f, 2.55f, zFront, outN, 2.4f);
            WindowIn(kit, m, rng, cx, 1.80f, zFront, Vector3.right, w, 1.50f, outN);
        }

        /// <summary>一扇窗：洞口四壁 + 玻璃 + 窗框 + 窗台 + 窗楣。位置/朝向都由 outN 与 right 推出来。</summary>
        private static void WindowIn(MeshKit kit, MatSet m, System.Random rng, float cx, float cy,
                                     float zFront, Vector3 rightUnused, float w, float h, Vector3 outN)
        {
            Vector3 right = Vector3.Cross(Vector3.up, outN);
            Vector3 u = Vector3.up;
            Vector3 c = new Vector3(cx, cy, zFront);

            // 室内背板（洞底）
            kit.Use(m.interior);
            Frame(kit, c - outN * 0.34f, right, u, w, h, 1f, outN);

            // 玻璃
            kit.Use(rng.NextDouble() < 0.18 ? m.glassLit : m.glassDark);
            Frame(kit, c - outN * 0.17f, right, u, w, h, 1f, outN);

            // 洞口四壁
            kit.Use(m.trim);
            Frame(kit, c - right * (w * 0.5f) - outN * 0.17f, outN, u, 0.34f, h, 1f, right);
            Frame(kit, c + right * (w * 0.5f) - outN * 0.17f, outN, u, 0.34f, h, 1f, -right);
            Frame(kit, c + u * (h * 0.5f) - outN * 0.17f, right, outN, w, 0.34f, 1f, -u);
            Frame(kit, c - u * (h * 0.5f) - outN * 0.17f, right, outN, w, 0.34f, 1f, u);

            // 窗框十字
            kit.Box(c - outN * 0.16f, AxisSize(right, 0.05f, h, 0.08f), 1f);
            kit.Box(c - outN * 0.16f, AxisSize(right, w, 0.05f, 0.08f), 1f);

            // 窗台石 + 窗楣
            kit.Use(m.granite);
            kit.Box(c - u * (h * 0.5f + 0.06f) + outN * 0.05f, AxisSize(right, w + 0.26f, 0.12f, 0.22f), 1.4f);
            kit.Use(m.trim);
            kit.Box(c + u * (h * 0.5f + 0.09f) + outN * 0.03f, AxisSize(right, w + 0.18f, 0.14f, 0.14f), 1.4f);

            _ = rightUnused;
        }

        /// <summary>按倒下的是 X 轴还是 Z 轴，给出轴对齐盒子的尺寸。</summary>
        /// <remarks>
        /// 这里的两个分支以前写反了：right 沿 X 时（北/南立面），盒子的 X 应取 alongRight（窗宽），
        /// Z 取 alongOut（出墙厚度）；写反以后窗台石/窗楣/窗框横档全变成「沿 Z 捅出去一米多」的横杆，
        /// 正对着看是玻璃里一个灰楔子，斜着看是一道斜插进墙的灰条。
        /// </remarks>
        private static Vector3 AxisSize(Vector3 right, float alongRight, float alongUp, float alongOut)
        {
            if (Mathf.Abs(right.x) > 0.5f) return new Vector3(alongRight, alongUp, alongOut);
            return new Vector3(alongOut, alongUp, alongRight);
        }

        /// <summary>在任意朝向上铺一个四边形；outward 决定正面朝向。</summary>
        private static void Frame(MeshKit kit, Vector3 c, Vector3 right, Vector3 up, float w, float h,
                                  float tile, Vector3 outward)
        {
            Vector3 r = right.normalized * (w * 0.5f);
            Vector3 u = up.normalized * (h * 0.5f);
            kit.Quad(c - r - u, c + r - u, c + r + u, c - r + u, tile, outward);
        }

        // ═══════════════════════════════════════════════════════ 路灯
        private static void BuildLamps(Transform parent, MatSet m)
        {
            var kit = new MeshKit();
            var props = new GameObject("LampProps");
            props.transform.SetParent(parent, false);

            for (float x = XMin + 8f; x < XMax - 4f; x += LampSpacing)
            {
                if (x > CrossX0 - 2.5f && x < CrossX1 + 2.5f) continue;
                // 灯杆立在人行道上、离路缘 55 公分；灯臂再伸回马路上方。
                // （早先写成 RoadHalf - 0.55，杆子落在马路上、又按人行道高度摆，悬空 16 公分。）
                Lamp(kit, m, props.transform, new Vector3(x, CurbHeight, RoadHalf + 0.55f), -1);
            }
            for (float x = XMin + 16f; x < XMax - 4f; x += LampSpacing)
            {
                if (x > CrossX0 - 2.5f && x < CrossX1 + 2.5f) continue;
                Lamp(kit, m, props.transform, new Vector3(x, CurbHeight, -RoadHalf - 0.55f), 1);
            }
            for (float z = NorthFront + 7f; z < CrossZNorth - 2f; z += LampSpacing)
            {
                Lamp(kit, m, props.transform, new Vector3(CrossX1 + 0.75f, CurbHeight, z), 0);
            }
            for (float z = CrossZSouth + 7f; z < SouthFront - 2f; z += LampSpacing)
            {
                Lamp(kit, m, props.transform, new Vector3(CrossX1 + 0.75f, CurbHeight, z), 0);
            }

            var go = new GameObject("Lamps");
            go.transform.SetParent(parent, false);
            SaveMesh(kit.Apply(go), "Lamps");
        }

        private static void Lamp(MeshKit kit, MatSet m, Transform propRoot, Vector3 p, int roadSide)
        {
            _lampSpots.Add(p);
            const float poleH = 4.6f;
            kit.Use(m.metal);
            kit.Cylinder(p, 0.17f, 0.55f, 10, 1f);
            kit.Cylinder(p + Vector3.up * 0.55f, 0.075f, poleH - 0.55f, 8, 1f);

            float armLen = Mathf.Abs(roadSide) > 0 ? 0.95f : 0.35f;
            Vector3 head = p + new Vector3(0f, poleH, roadSide * armLen);
            kit.Box(new Vector3(p.x, poleH - 0.05f, p.z + roadSide * armLen * 0.5f),
                    new Vector3(0.09f, 0.09f, armLen), 1f);
            // 灯头：上面一个矮筒 + 下面一圈外扩的罩沿，比一个方盒子像路灯
            kit.Cylinder(head + Vector3.down * 0.04f, 0.135f, 0.16f, 10, 1f);
            kit.Cylinder(head + Vector3.down * 0.075f, 0.255f, 0.045f, 12, 1f, true);

            // 灯头下表面：加色发光片
            if (m.glow != null)
            {
                kit.Use(m.glow);
                // 别把发光片做得和灯罩一样大、也别贴着罩口：
                // 从下面斜着看时它就是一块飘着的白板。往里收一点，让罩沿挡掉大半。
                float gr = 0.155f;
                Vector3 gc = head + Vector3.down * 0.055f;
                kit.Quad(gc + new Vector3(-gr, 0f, -gr), gc + new Vector3(gr, 0f, -gr),
                         gc + new Vector3(gr, 0f, gr), gc + new Vector3(-gr, 0f, gr), 1f, Vector3.down);

                // 地面光斑
                // 主街两排灯的灯头伸在马路上方，光斑要贴沥青（0.012），不然悬在马路上 16 公分；
                // 伸进人行道的那一半自然被路缘挡住。横街的灯头就在人行道上，仍贴人行道。
                float poolY = (roadSide != 0 ? 0.012f : CurbHeight) + 0.014f;
                Vector3 gm = new Vector3(head.x, poolY, head.z);
                const float r = 2.4f;
                kit.Quad(gm + new Vector3(-r, 0f, -r), gm + new Vector3(r, 0f, -r),
                         gm + new Vector3(r, 0f, r), gm + new Vector3(-r, 0f, r), 5.4f, Vector3.up);
            }

            // 真实点光
            var lo = new GameObject("LampLight");
            lo.transform.SetParent(propRoot, false);
            lo.transform.position = head + Vector3.down * 0.12f;
            var li = lo.AddComponent<Light>();
            li.type = LightType.Point;
            li.range = 10f;
            li.intensity = 2.0f;
            li.color = new Color(1f, 0.70f, 0.40f);
            li.shadows = LightShadows.None;

            var col = new GameObject("LampCol");
            col.transform.SetParent(propRoot, false);
            col.transform.position = p + Vector3.up * 2.3f;
            var cap = col.AddComponent<CapsuleCollider>();
            cap.radius = 0.14f;
            cap.height = 4.6f;
        }

        // ═══════════════════════════════════════════════════════ 树木
        private static void BuildTrees(Transform parent, MatSet m, System.Random rng)
        {
            Mesh treeMesh = SRTreeFactory.GetMesh();
            if (treeMesh == null)
            {
                Debug.LogWarning("[SR] 树网格没导进来，跳过行道树");
                return;
            }

            var root = new GameObject("Trees");
            root.transform.SetParent(parent, false);

            var spots = new List<Vector3>();
            for (float x = XMin + 15f; x < XMax - 6f; x += TreeSpacing)
            {
                if (x > CrossX0 - 4f && x < CrossX1 + 4f) continue;
                spots.Add(new Vector3(x, CurbHeight, NorthFront - 1.5f));
            }
            for (float x = XMin + 23f; x < XMax - 6f; x += TreeSpacing)
            {
                if (x > CrossX0 - 4f && x < CrossX1 + 4f) continue;
                spots.Add(new Vector3(x, CurbHeight, -NorthFront + 1.5f));
            }

            int idx = 0;
            foreach (Vector3 p in spots)
            {
                _treeSpots.Add(p);
                var pit = new GameObject("TreePit");
                pit.transform.SetParent(root.transform, false);
                var pk = new MeshKit();
                pk.Use(m.granite);
                pk.Box(new Vector3(p.x, CurbHeight - 0.07f, p.z), new Vector3(1.4f, 0.14f, 1.4f), 1f);
                pk.Use(m.roof);
                pk.Quad(new Vector3(p.x - 0.56f, CurbHeight + 0.004f, p.z - 0.56f),
                        new Vector3(p.x + 0.56f, CurbHeight + 0.004f, p.z - 0.56f),
                        new Vector3(p.x + 0.56f, CurbHeight + 0.004f, p.z + 0.56f),
                        new Vector3(p.x - 0.56f, CurbHeight + 0.004f, p.z + 0.56f), 1f, Vector3.up);
                SaveMesh(pk.Apply(pit), "TreePit_" + idx);

                var t = new GameObject("Tree_" + idx);
                t.transform.SetParent(root.transform, false);
                t.transform.position = p + Vector3.down * 0.02f;
                t.transform.rotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                float scale = 4.1f + (float)rng.NextDouble() * 0.7f;
                t.transform.localScale = Vector3.one * scale;

                t.AddComponent<MeshFilter>().sharedMesh = treeMesh;
                var mr = t.AddComponent<MeshRenderer>();
                mr.sharedMaterial = m.tree;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

                // 胶囊体尺寸写在局部空间，会被 transform 的缩放乘一次
                var cap = t.AddComponent<CapsuleCollider>();
                cap.radius = 0.30f / scale;
                cap.height = 4.4f / scale;
                cap.center = new Vector3(0f, 2.2f / scale, 0f);

                idx++;
            }

            Debug.Log($"[SR] 行道树 {spots.Count} 棵，单棵 {treeMesh.triangles.Length / 3} 面");
        }

        // ═══════════════════════════════════════════════════════ 街具
        // 街具之间会互相插进对方身体（消防栓长在树坑里、报箱卡在路灯底座上），
        // 所以路灯和树生成时把位置记下来，摆小件之前先查一遍。
        private static readonly List<Vector3> _lampSpots = new List<Vector3>();
        private static readonly List<Vector3> _treeSpots = new List<Vector3>();
        private static int _openShops, _shutShops, _signIdx;

        private static void AddPropCollider(Transform parent, string name, Vector3 center, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = center;
            go.AddComponent<BoxCollider>().size = size;
        }

        private static bool InCrossing(float x) => x > CrossX0 - 1f && x < CrossX1 + 1f;

        private static bool Free(Vector3 p, float r)
        {
            foreach (var q in _lampSpots) if ((q - p).sqrMagnitude < r * r) return false;
            foreach (var q in _treeSpots) if ((q - p).sqrMagnitude < r * r) return false;
            return true;
        }

        private static void BuildProps(Transform parent, MatSet m, System.Random rng)
        {
            var kit = new MeshKit();

            // 后巷的木箱和垃圾箱是实心的：挡老鼠、也挡猫的视线（SRCatBot 的视线检查认任何碰撞体）。
            // 其余街具（长椅、垃圾桶、消防栓……）仍然只是外观。
            var propCols = new GameObject("PropColliders");
            propCols.transform.SetParent(parent, false);

            for (float x = XMin + 20f; x < XMax - 10f; x += 34f)
            {
                Bench(kit, m, new Vector3(x, CurbHeight, NorthFront - 0.8f), -1);
                Bench(kit, m, new Vector3(x + 15f, CurbHeight, -NorthFront + 0.8f), 1);
            }

            for (float x = XMin + 11f; x < XMax - 8f; x += 23f)
            {
                // 垃圾桶和路灯在同一条线上：先看那里空不空，路口横街的车道上也不放。
                var binN = new Vector3(x, CurbHeight, RoadHalf + 0.75f);
                var binS = new Vector3(x + 9f, CurbHeight, -RoadHalf - 0.75f);
                if (!InCrossing(binN.x) && Free(binN, 0.8f)) Bin(kit, m, binN);
                if (!InCrossing(binS.x) && Free(binS, 0.8f)) Bin(kit, m, binS);
            }

            for (int i = 0; i < 6; i++)
            {
                Bollard(kit, m, new Vector3(CrossX0 - 1.2f - i * 1.4f, CurbHeight, RoadHalf + 0.5f));
                Bollard(kit, m, new Vector3(CrossX1 + 1.2f + i * 1.4f, CurbHeight, -RoadHalf - 0.5f));
            }

            // 消防栓、报箱、井盖、雨水口 —— 有了这些，人行道才像「有人在维护」
            for (float x = XMin + 6f; x < XMax - 6f; x += 37f)
            {
                if (x > CrossX0 - 3f && x < CrossX1 + 3f) continue;
                var p = new Vector3(x, CurbHeight, RoadHalf + 0.55f);
                if (Free(p, 1.4f)) Hydrant(kit, m, p);
                var q = new Vector3(x + 18.5f, CurbHeight, -RoadHalf - 0.55f);
                if (Free(q, 1.4f)) Hydrant(kit, m, q);
            }
            for (float x = XMin + 24f; x < XMax - 8f; x += 29f)
            {
                if (x > CrossX0 - 3f && x < CrossX1 + 3f) continue;
                var p = new Vector3(x, CurbHeight, NorthFront - 0.55f);
                if (Free(p, 1.6f)) { NewsBox(kit, m, rng, p); NewsBox(kit, m, rng, p + new Vector3(0.52f, 0f, 0f)); }
            }
            for (float x = XMin + 9f; x < XMax - 6f; x += 26f)
            {
                Manhole(kit, m, new Vector3(x, 0f, (x * 0.37f) % 6f - 3f));
            }
            for (float x = XMin + 5f; x < XMax - 4f; x += 15f)
            {
                if (x > CrossX0 - 3f && x < CrossX1 + 3f) continue;
                Drain(kit, m, new Vector3(x, 0f, RoadHalf - 0.16f), -1);
                Drain(kit, m, new Vector3(x + 7.5f, 0f, -RoadHalf + 0.16f), 1);
            }

            for (float x = XMin + 9f; x < XMax - 6f; x += 21f)
            {
                if (x > CrossX0 - 2f && x < CrossX1 + 2f) continue;
                var dp = new Vector3(x, 0.05f, AlleyNear - 1.4f);
                Dumpster(kit, m, dp);
                // 一直落到地面：车轮下那 10 公分的缝不让老鼠钻，也不让猫从底下看穿。
                AddPropCollider(propCols.transform, "DumpsterCol", dp + new Vector3(0f, 0.615f, 0f), new Vector3(1.95f, 1.23f, 1.10f));
            }

            for (float x = XMin + 14f; x < XMax - 8f; x += 13f)
            {
                if (x > CrossX0 - 2f && x < CrossX1 + 2f) continue;
                // 后巷东头留给老鼠洞（x≈108）和它的两根拉杆。
                if (x > 100f) continue;
                kit.Use(m.wood);
                float s = 0.55f + (float)rng.NextDouble() * 0.3f;
                float az = Mathf.Lerp(AlleyFar + 1.8f, AlleyNear - 1.8f, (float)rng.NextDouble());
                kit.Box(new Vector3(x, 0.05f + s * 0.5f, az), new Vector3(s, s, s), 1.2f);
                AddPropCollider(propCols.transform, "CrateCol", new Vector3(x, 0.05f + s * 0.5f, az), new Vector3(s, s, s));
            }

            var go = new GameObject("Props");
            go.transform.SetParent(parent, false);
            SaveMesh(kit.Apply(go), "Props");
        }

        private static void Hydrant(MeshKit kit, MatSet m, Vector3 p)
        {
            kit.Use(m.cloth);
            kit.Cylinder(p, 0.13f, 0.62f, 10, 1f);
            kit.Cylinder(p + Vector3.up * 0.62f, 0.10f, 0.10f, 10, 1f);
            // 两侧出水口
            kit.CylinderX(p + new Vector3(0f, 0.42f, 0.1f), 0.055f, 0.10f, 6, 1f);
            kit.Use(m.metal);
            kit.Cylinder(p + Vector3.up * 0.70f, 0.055f, 0.07f, 8, 1f);
        }

        private static void NewsBox(MeshKit kit, MatSet m, System.Random rng, Vector3 p)
        {
            kit.Use(m.metal);
            kit.Box(p + new Vector3(0f, 0.52f, 0f), new Vector3(0.46f, 1.04f, 0.40f), 1f);
            // 彩色面板 + 玻璃窗
            kit.Use(rng.NextDouble() < 0.5 ? m.cloth : m.plasterGreen);
            kit.Box(p + new Vector3(0f, 0.62f, 0.21f), new Vector3(0.40f, 0.52f, 0.03f), 1f);
            kit.Use(m.glassDark);
            kit.Box(p + new Vector3(0f, 0.85f, 0.225f), new Vector3(0.26f, 0.20f, 0.02f), 1f);
            kit.Use(m.metal);
            kit.Box(p + new Vector3(0f, 0.10f, 0f), new Vector3(0.40f, 0.20f, 0.36f), 1f);
        }

        private static void Manhole(MeshKit kit, MatSet m, Vector3 p)
        {
            kit.Use(m.metal);
            kit.Cylinder(new Vector3(p.x, 0.016f, p.z), 0.34f, 0.014f, 14, 1f);
        }

        /// <summary>雨水口：路缘石上开一个凹槽，里面几根铁篦子。</summary>
        private static void Drain(MeshKit kit, MatSet m, Vector3 p, int roadSide)
        {
            kit.Use(m.interior);
            kit.Box(p + Vector3.up * 0.004f, new Vector3(0.92f, 0.02f, 0.34f), 1f);
            kit.Use(m.metal);
            for (int i = 0; i < 4; i++)
            {
                kit.Box(p + new Vector3(-0.33f + i * 0.22f, 0.026f, roadSide * 0.02f),
                        new Vector3(0.07f, 0.02f, 0.30f), 1f);
            }
        }

        private static void Bench(MeshKit kit, MatSet m, Vector3 p, int facing)
        {
            kit.Use(m.wood);
            kit.Box(p + new Vector3(0f, 0.42f, 0f), new Vector3(1.9f, 0.09f, 0.48f), 1f);
            kit.Box(p + new Vector3(0f, 0.78f, -facing * 0.20f), new Vector3(1.9f, 0.42f, 0.07f), 1f);
            kit.Use(m.metal);
            kit.Box(p + new Vector3(-0.8f, 0.20f, 0f), new Vector3(0.08f, 0.42f, 0.42f), 1f);
            kit.Box(p + new Vector3(0.8f, 0.20f, 0f), new Vector3(0.08f, 0.42f, 0.42f), 1f);
        }

        private static void Bin(MeshKit kit, MatSet m, Vector3 p)
        {
            kit.Use(m.metal);
            kit.Cylinder(p, 0.22f, 0.82f, 10, 1f);
            kit.Cylinder(p + Vector3.up * 0.82f, 0.245f, 0.08f, 10, 1f);
        }

        private static void Bollard(MeshKit kit, MatSet m, Vector3 p)
        {
            kit.Use(m.metal);
            kit.Cylinder(p, 0.09f, 0.85f, 8, 1f);
        }

        private static void Dumpster(MeshKit kit, MatSet m, Vector3 p)
        {
            kit.Use(m.metal);
            kit.Box(p + new Vector3(0f, 0.62f, 0f), new Vector3(1.9f, 1.05f, 1.05f), 1.4f);
            kit.Use(m.cloth);
            kit.Box(p + new Vector3(0f, 1.18f, 0f), new Vector3(1.95f, 0.10f, 1.10f), 1.2f);
            kit.Use(m.metal);
            kit.CylinderX(p + new Vector3(0f, 0.14f, 0.42f), 0.13f, 0.12f, 8, 1f);
            kit.CylinderX(p + new Vector3(0f, 0.14f, -0.42f), 0.13f, 0.12f, 8, 1f);
        }

        // ═══════════════════════════════════════════════════════ 工具
        private static void SaveMesh(Mesh mesh, string name)
        {
            if (mesh == null) return;
            mesh.name = name;
            string path = GenDir + "/" + name + ".asset";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(mesh, path);
        }

        private static void EnsureDir(string dir)
        {
            if (AssetDatabase.IsValidFolder(dir)) return;
            string parent = Path.GetDirectoryName(dir).Replace('\\', '/');
            string leaf = Path.GetFileName(dir);
            if (!AssetDatabase.IsValidFolder(parent)) AssetDatabase.CreateFolder("Assets/Art", "Block");
            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
