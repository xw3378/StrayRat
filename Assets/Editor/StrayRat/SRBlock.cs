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
        // 马路收窄到 6 米（原来 9.2）：玩家只有 34 厘米高，9 米宽的路在老鼠视角里是一片广场，
        // 两边的店招完全读不出来，从街这边跑到那边像横穿球场。
        // 现在 6 米 + 3.6 米人行道，站在一侧能看清对面的橱窗和门。
        public const float RoadHalf = 3.0f;
        public const float WalkWidth = 3.6f;
        public const float CurbHeight = 0.16f;
        public const float NorthFront = RoadHalf + WalkWidth;    // 6.6
        public const float SouthFront = -NorthFront;
        public const float AlleyNear = -19f;
        public const float AlleyFar = -27f;
        public const float AlleyFloorY = 0.05f;    // 后巷 + 庭院石板的高度
        public const float AlleyWalkWidth = 1.2f;  // 后巷两侧人行道的宽度（和主街一样高 CurbHeight）

        /// <summary>
        /// 后巷石板往北多铺到哪。南排 A 的楼从 z -6.6 起、深 10..13.2 米，所以后墙落在 z -16.6..-19.8 ——
        /// 好几栋的后墙（连同贴着它铺的 1.2 米人行道）比 AlleyNear（-19）更靠北，
        /// 人行道和石板之间就露出一条缝，看到的是下面那层兜底地面。
        /// 石板一直铺到 -16.2（比最浅的后墙再往楼里伸 0.4 米），压在楼底下的那一截看不见，缝就没了。
        /// </summary>
        public const float AlleyFloorNorth = SouthFront - 9.6f;   // -16.2

        /// <summary>
        /// 北排楼背后也铺一条后巷石板：北排楼从 z +6.6 起、深 9（超市 / 肉店）..13.2 米，后墙在 z +15.6..+19.8。
        /// 石板从 +15.2 铺起（压在楼底下的那一截看不见），往北铺到 +27 —— 和南边后巷差不多宽。
        /// </summary>
        public const float NorthAlleyNear = NorthFront + 8.6f;    // 15.2
        public const float NorthAlleyFar = 27f;
        public const float XMin = -26f;
        public const float XMax = 120f;
        public const float CrossX0 = 46f;
        public const float CrossX1 = 56f;
        public const float CrossZNorth = 30f;
        public const float CrossZSouth = -40f;
        public const float CrossWalkWidth = 3.5f;

        // 南排 A 的缺口：一块通往后巷的庭院（老鼠的后门）
        public static readonly Vector2 Court = new Vector2(27.5f, 34.5f);

        // 两间「能走进去」的店，位置写死：玩家要找得到，不能每次生成都换地方。
        public static readonly Vector2 Market = new Vector2(20f, 28.5f);
        public static readonly Vector2 Butcher = new Vector2(59.5f, 66f);

        public enum ShopKind { None, Market, Butcher }

        /// <summary>店里能吃的东西摆在哪。坐标在生成街区时算好，SRBuild 负责真的生成可拾取的食物。</summary>
        public struct ShopFoodSpot
        {
            public Vector3 Pos;
            public int Kind;        // 1 = 蔬果，2 = 生肉
        }

        public static readonly List<ShopFoodSpot> FoodSpots = new List<ShopFoodSpot>();

        /// <summary>
        /// 一樘自动平移门。静态部分（幕墙、门框、门机箱）并进合并网格里，
        /// 会动的两扇门只能交给 SRBuild 做成独立物体 —— 合并网格没法动。
        /// </summary>
        public struct SlidingDoorSpec
        {
            public Vector3 Center;   // 门洞中心（y = 玻璃下槛高度）
            public float Width;      // 门洞净宽
            public float Height;     // 门扇高
            public int Facing;       // -1 / +1，正面的法线方向
        }

        public static readonly List<SlidingDoorSpec> SlidingDoors = new List<SlidingDoorSpec>();

        /// <summary>
        /// 一间「可能被选成本关开门」的铺子。每间临街铺面（含超市 / 肉店）都登记一份，
        /// SRBuild 照着做门扇、猫挡和 SRStore；运行时每关只开其中 3 间（见 SRStore / SRGame）。
        /// </summary>
        public struct StoreSpec
        {
            public Vector3 DoorCenter;   // 门洞底边中点：x = 门中线，y = 店内地坪，z = 门扇平面
            public float DoorWidth;      // 门扇宽（超市 / 肉店 = 自动门净宽）
            public float DoorHeight;     // 门扇高
            public int Facing;           // 立面外法线的 z 符号（-1 北排 / +1 南排）
            public Vector3 Center;       // 店堂地面中点：奶酪 / 黏液瓶就放这里
            public Vector3 RoomMin;      // 店堂（一层）包围盒，用来判断「在店里」
            public Vector3 RoomMax;
            public bool AutoDoor;        // true = 超市 / 肉店那樘自动平移门
        }

        public static readonly List<StoreSpec> Stores = new List<StoreSpec>();

        /// <summary>临街铺子店内白墙（侧墙 / 后墙）的厚度。原来 0.30，减半。</summary>
        public const float ShopInnerWall = 0.15f;

        /// <summary>
        /// 店内白墙整体往屋里让的距离。让出这一层是为了不和「楼体外壳的 x0+0.02」和
        /// 「FacadeSide 那张零厚度侧立面」共面 —— 共面就会 z-fighting 闪。
        /// 视觉网格和碰撞体必须用同一个数，否则老鼠能看见自己陷进墙里 3 公分。
        /// </summary>
        public const float ShopShellInset = 0.03f;

        /// <summary>店内地坪高度（和人行道 0.16 只差 1.5 公分，门口不落差）。</summary>
        public const float ShopFloorY = 0.175f;

        // Storefront / ShopInside 把「门在哪」「店里哪些家具要挡人」交给 House 做碰撞用。
        private struct DoorInfo
        {
            public bool Valid;
            public float X, Width, Bottom, Height, PlaneZ;
        }

        private static DoorInfo _door;
        private static readonly List<(Vector3 c, Vector3 s)> _fixtures = new List<(Vector3 c, Vector3 s)>();

        /// <summary>SRBlock.Build 生成的那套材质。SRBuild 要拿它做会动的门扇，保证玻璃是同一份。</summary>
        public static MatSet LastMat;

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
            LastMat = m;
            var rng = new System.Random(20261109);
            _lampSpots.Clear();
            _treeSpots.Clear();
            AlleyBacks.Clear();
            FoodSpots.Clear();
            SlidingDoors.Clear();
            Stores.Clear();
            _openShops = 0;
            _signIdx = 0;

            BuildStreet(root.transform, m);
            BuildBuildings(root.transform, m, rng);
            BuildAlleyWalks(root.transform, m);
            BuildSkyline(root.transform, m);
            BuildLamps(root.transform, m);
            BuildTrees(root.transform, m, rng);
            BuildProps(root.transform, m, rng);

            Debug.Log($"[SR] 街区已生成（玻璃门面 {_openShops} 间，可被选中开门的店 {Stores.Count} 间，每关开 3 间）");
        }

        /// <summary>
        /// 只重烘「街区楼房」这一张网格：不碰材质、不动场景里别的东西。
        /// 改完 House / ShopShell / Facade* 之后用它单独更新 Buildings.asset，再存一次场景即可
        /// （SaveMesh 会重建 .asset，GUID 变，所以场景必须跟着重存）。
        /// 随机种子和 Build() 完全一致，楼栋划分与位置不会变，只有网格细节不同。
        /// </summary>
        public static void RebuildBuildings(Transform blockRoot)
        {
            Transform parent = blockRoot != null ? blockRoot : GameObject.Find("Block")?.transform;
            foreach (string n in new[] { "Buildings", "BuildingColliders" })
            {
                Transform old = parent != null ? parent.Find(n) : GameObject.Find(n)?.transform;
                if (old != null) Object.DestroyImmediate(old.gameObject);
            }

            MatSet m = MatSet.Create();
            LastMat = m;
            AlleyBacks.Clear();
            FoodSpots.Clear();
            SlidingDoors.Clear();
            Stores.Clear();
            _openShops = 0;
            _signIdx = 0;
            BuildBuildings(parent, m, new System.Random(20261109));
            Debug.Log($"[SR] 楼房网格已重烘（可开门店铺 {Stores.Count} 间）");
        }

        // ═══════════════════════════════════════════════════════ 材质
        public class MatSet
        {
            public Material asphalt, flagstone, granite, roof, marking;
            public Material brick, brickDark, plaster, plasterOchre, plasterGreen;
            public Material trim, metal, glassDark, glassLit, wood, interior, cloth, glow;
            public Material shopWall, shopFloor, shopCeil, bulb;
            // 可进入商店内部：白墙 / 白瓷砖 / 亮面地砖 / 冷白灯带 / 货架与商品色板
            public Material shopWallWhite, shopTile, shopCeilWhite, shopFloorGloss, shopPanel;
            public Material shopLight, shopRed, shopGreen, crateBlue, crateGreen, counterTop, shopWood;
            // 肉店柜台：深胡桃木基座 / 不锈钢台面 / 白色搪瓷托盘垫
            public Material butcherWood, steel, enamel;
            // 入口：玻璃幕墙 / 铝框 / 脚垫 / 价签 / 指示灯
            public Material shopGlass, shopAlu, shopMat, priceTag, ledGreen, glare, glareSoft;
            // 生肉：鲜肉（雪花纹）/ 腌肉（火腿香肠）/ 脂肪 / 骨头
            public Material meatRaw, meatCured, meatFat, meatBone;
            public Material signShopMarket, signShopButcher, pool;
            public Material[] product;
            // 果菜用的纯色（不能借用 product —— 那是包装印刷图，贴在苹果上就成了一颗带字的水果）
            public Material[] fruit;
            public Material[] signs;
            public Material signMarket, signButcher;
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
                s.shopWall = MakeDim("BlockShopWall", new Color(0.74f, 0.66f, 0.55f), new Color(0.34f, 0.27f, 0.18f));
                s.shopFloor = MakeDim("BlockShopFloor", new Color(0.52f, 0.45f, 0.38f), new Color(0.26f, 0.20f, 0.14f));
                s.shopCeil = MakeDim("BlockShopCeil", new Color(0.62f, 0.58f, 0.52f), new Color(0.28f, 0.24f, 0.19f));
                s.bulb = MakeDim("BlockBulb", new Color(0.10f, 0.09f, 0.08f), new Color(1.00f, 0.82f, 0.55f) * 1.05f);

                // ── 可进入商店的内部 ────────────────────────────────────────
                // 参考的是那种亮白超市：近白乳胶漆墙、冷白灯带、浅灰亮面地砖。
                // 三个表面都带一点自发光：店里只有四盏无阴影点光，墙角和货架背面
                // 靠实时光会是死黑，自发光托底才能撑出"灯全开着"的观感。
                s.shopWallWhite = MakeSurface("BlockShopWallWhite", null,
                    new Color(0.78f, 0.77f, 0.74f), new Color(0.20f, 0.195f, 0.185f), 0.18f);
                s.shopCeilWhite = MakeSurface("BlockShopCeilWhite", null,
                    new Color(0.80f, 0.80f, 0.78f), new Color(0.22f, 0.215f, 0.205f), 0.12f);
                s.shopFloorGloss = MakeSurface("BlockShopFloorGloss", "shop_floor",
                    new Color(0.78f, 0.78f, 0.76f), new Color(0.10f, 0.10f, 0.10f), 0.62f);
                s.shopTile = MakeSurface("BlockShopTile", "shop_tile",
                    new Color(0.92f, 0.91f, 0.88f), new Color(0.22f, 0.215f, 0.205f), 0.42f);
                s.shopPanel = MakeSurface("BlockShopPanel", null,
                    new Color(0.55f, 0.56f, 0.57f), new Color(0.08f, 0.08f, 0.08f), 0.35f);

                // 顶灯：冷白，亮到会溢出成一条灯带（HDR 值大于 1）
                s.shopLight = MakeSurface("BlockShopLight", null,
                    new Color(0.16f, 0.16f, 0.16f), new Color(1.00f, 0.99f, 0.94f) * 1.85f, 0.05f);

                s.shopRed = MakeSurface("BlockShopRed", null,
                    new Color(0.66f, 0.13f, 0.11f), new Color(0.10f, 0.015f, 0.012f), 0.30f);
                s.shopGreen = MakeSurface("BlockShopGreen", null,
                    new Color(0.10f, 0.32f, 0.19f), new Color(0.012f, 0.05f, 0.03f), 0.30f);
                s.crateBlue = MakeSurface("BlockCrateBlue", null,
                    new Color(0.13f, 0.34f, 0.52f), new Color(0.02f, 0.05f, 0.08f), 0.22f);
                s.crateGreen = MakeSurface("BlockCrateGreen", null,
                    new Color(0.17f, 0.44f, 0.27f), new Color(0.02f, 0.06f, 0.035f), 0.22f);
                s.counterTop = MakeSurface("BlockCounterTop", null,
                    new Color(0.86f, 0.85f, 0.82f), new Color(0.10f, 0.10f, 0.10f), 0.55f);
                // 店里用的浅木色：街上的 m.wood 是发黑的旧木，摆在暖光店里像堆煤。
                s.shopWood = MakeSurface("BlockShopWood", "shop_wood",
                    new Color(1.00f, 0.98f, 0.94f), new Color(0.14f, 0.115f, 0.08f), 0.24f);
                // 肉店柜台的深胡桃木：同一张 shop_wood 贴图，tint 压到三分之一亮度。
                // 超市用浅松木是对的，肉店再用浅松木就成了一块切菜板 —— 整间店最大的"假"来自这里。
                s.butcherWood = MakeSurface("BlockButcherWood", "shop_wood",
                    new Color(0.40f, 0.26f, 0.18f), new Color(0.055f, 0.032f, 0.020f), 0.34f);
                // 拉丝不锈钢：金属度太高在没有反射源时会变纯黑，用低金属 + 较高光滑度模拟。
                s.steel = MakeSurface("BlockSteel", null,
                    new Color(0.62f, 0.63f, 0.64f), new Color(0.075f, 0.075f, 0.075f), 0.68f);
                s.enamel = MakeSurface("BlockEnamel", null,
                    new Color(0.90f, 0.90f, 0.88f), new Color(0.11f, 0.11f, 0.105f), 0.46f);

                // 商品色板：货架上的盒子。饱和但要压一点明度，
                // 否则整排货架在冷白灯下会糊成一片糖果色噪点。
                Color[] palette =
                {
                    new Color(0.72f, 0.14f, 0.12f), new Color(0.88f, 0.48f, 0.10f),
                    new Color(0.86f, 0.72f, 0.16f), new Color(0.16f, 0.46f, 0.22f),
                    new Color(0.12f, 0.30f, 0.55f), new Color(0.84f, 0.80f, 0.70f),
                    new Color(0.10f, 0.44f, 0.44f), new Color(0.70f, 0.30f, 0.36f),
                };
                s.product = new Material[palette.Length];
                for (int i = 0; i < palette.Length; i++)
                {
                    // 商品现在有包装贴图了：色板上那 8 个颜色改用带标签的印刷图案。
                    // tint 必须是近白 —— 再乘一遍颜色，红罐头会变成黑罐头（贴图 × 底色）。
                    s.product[i] = MakeSurface("BlockProduct" + i, "prod" + i,
                        new Color(0.97f, 0.97f, 0.97f), palette[i] * 0.05f, 0.32f);
                }

                // 果菜色：苹果红 / 青苹果 / 橙 / 柠檬 / 土豆 / 卷心菜
                Color[] fruits =
                {
                    new Color(0.62f, 0.08f, 0.07f), new Color(0.34f, 0.52f, 0.14f),
                    new Color(0.85f, 0.40f, 0.04f), new Color(0.86f, 0.72f, 0.10f),
                    new Color(0.46f, 0.32f, 0.16f), new Color(0.52f, 0.66f, 0.30f),
                };
                s.fruit = new Material[fruits.Length];
                for (int i = 0; i < fruits.Length; i++)
                {
                    // 果皮给一点自发光的暖底托：店里只有四盏点光，纯受光的果子在货架阴影里会发黑。
                    s.fruit[i] = MakeSurface("BlockFruit" + i, null, fruits[i], fruits[i] * 0.16f, 0.55f);
                }

                // ── 入口玻璃幕墙 / 自动门 ──
                s.shopGlass = MakeGlass("BlockShopGlass");
                s.shopAlu = MakeSurface("BlockShopAlu", null,
                    new Color(0.66f, 0.67f, 0.68f), new Color(0.05f, 0.05f, 0.05f), 0.74f);
                s.shopMat = MakeSurface("BlockShopMat", "door_mat",
                    new Color(0.85f, 0.85f, 0.85f), new Color(0.02f, 0.02f, 0.02f), 0.12f);
                s.priceTag = MakeSurface("BlockPriceTag", "price_tag",
                    new Color(0.95f, 0.95f, 0.95f), new Color(0.06f, 0.06f, 0.06f), 0.35f);
                // 门机上那颗绿灯：门开时亮绿（SRAutoDoor 运行时切颜色），关着是暗绿。
                s.ledGreen = MakeSurface("BlockLedGreen", null,
                    new Color(0.10f, 0.22f, 0.10f), new Color(0.05f, 0.55f, 0.10f), 0.55f);

                // 玻璃上的反光条：一张斜向的白色柔光（Unlit/Transparent）。
                // 没有反射探针的工程里，这是让「透明玻璃」真的看得见唯一便宜的办法。
                // 分两档：小格玻璃门用满强度；超市/肉店那种 3 米宽的大玻璃用柔的那张，
                // 否则同一道斜带被拉到大玻璃上会变成两道很宽的白光，像磨砂。
                // 注意：Unlit/Transparent 没有 _Color 属性，给材质设颜色是空操作 ——
                // 要改强度只能换贴图，不能靠 _Color.a。
                s.glare = MakeGlare("BlockGlassGlare", "glass_glare");
                s.glareSoft = MakeGlare("BlockGlassGlareSoft", "glass_glare_soft");

                // ── 生肉 ──
                // 光泽压到 0.30：0.55 的肉在暖点光下会有一块很亮的镜面高光，
                // 看上去像一颗红番茄。真肉的湿亮是"一片"的，不是"一点"的。
                s.meatRaw = MakeSurface("BlockMeatRaw", "meat_marbled",
                    new Color(0.86f, 0.82f, 0.81f), new Color(0.085f, 0.016f, 0.012f), 0.30f);
                s.meatCured = MakeSurface("BlockMeatCured", "meat_cured",
                    new Color(0.86f, 0.80f, 0.78f), new Color(0.072f, 0.020f, 0.014f), 0.26f);
                s.meatFat = MakeSurface("BlockMeatFat", "meat_fat",
                    new Color(0.96f, 0.94f, 0.90f), new Color(0.10f, 0.09f, 0.08f), 0.40f);
                s.meatBone = MakeSurface("BlockMeatBone", "meat_fat",
                    new Color(0.86f, 0.82f, 0.74f), new Color(0.08f, 0.07f, 0.06f), 0.52f);

                // 店内吊牌：红底超市 / 墨绿底肉店
                s.signShopMarket = MakeBoard("BlockSignShopMarket", "sign_shop_market");
                s.signShopButcher = MakeBoard("BlockSignShopButcher", "sign_shop_butcher");

                // 地面反光：一张柔和的椭圆光斑，用无光照的半透明着色器贴在地砖上。
                // 没有 SSR 的情况下，这是最便宜也最像"亮面砖在反灯"的做法。
                s.pool = MakePool("BlockFloorPool");

                string[] signs = { "sign_noodle", "sign_pawn", "sign_liquor", "sign_arcade", "sign_laundry", "sign_tattoo" };
                s.signs = new Material[signs.Length];
                for (int i = 0; i < signs.Length; i++) s.signs[i] = MakeBoard("BlockSign_" + signs[i], signs[i]);

                // 两间可进入的店用自己的招牌：招牌上写的字就是唯一能告诉玩家「这家能进」的线索。
                s.signMarket = MakeBoard("BlockSign_sign_market", "sign_market");
                s.signButcher = MakeBoard("BlockSign_sign_butcher", "sign_butcher");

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

            /// <summary>店内表面：带一点自发光的 Standard 材质（比 MakeDim 多一个可控的光泽度）。</summary>
            private static Material MakeSurface(string name, string tex, Color albedo, Color emission, float smooth)
            {
                var mat = Make(name, tex, albedo, smooth, 0f, null, 1f);
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission);
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                EditorUtility.SetDirty(mat);
                return mat;
            }

            /// <summary>
            /// 地面光斑：无光照、只吃贴图 alpha 的透明面片。
            /// 不用 Sprites/Default 是因为它乘顶点色，而 MeshKit 的网格没有颜色通道；
            /// Unlit/Transparent 只认 _MainTex，行为确定。
            /// </summary>
            private static Material MakePool(string name)
            {
                string path = GenDir + "/" + name + ".mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null)
                {
                    mat = new Material(Shader.Find("Unlit/Transparent"));
                    AssetDatabase.CreateAsset(mat, path);
                }

                mat.shader = Shader.Find("Unlit/Transparent");
                mat.mainTexture = LoadTex("floor_pool");
                mat.renderQueue = 3000;
                EditorUtility.SetDirty(mat);
                return mat;
            }

            /// <summary>
            /// 真透明的玻璃（Standard 的 Transparent 模式）。
            ///
            /// 为什么不是 glassDark / glassLit：那两个是「不透明的深色/橙色板」——
            /// 上一版店面装玻璃之后，站在街上只看得到两块橙色亮板，店里什么都看不见，只好拆掉。
            /// 这里的 alpha 压到 0.14：玻璃本身几乎不挡光，读感全靠铝框 + 高光条 + 透过玻璃的店内亮度差。
            /// </summary>
            private static Material MakeGlass(string name)
            {
                string path = GenDir + "/" + name + ".mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null)
                {
                    mat = new Material(Shader.Find("Standard"));
                    AssetDatabase.CreateAsset(mat, path);
                }

                mat.shader = Shader.Find("Standard");
                mat.SetFloat("_Mode", 3f);                                   // 3 = Transparent
                mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.DisableKeyword("_ALPHATEST_ON");
                mat.EnableKeyword("_ALPHABLEND_ON");
                mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                mat.renderQueue = 3000;
                // 玻璃本体压得很暗（0.30 的暗青）+ alpha 0.46：
                // 纯靠 alpha 的「浅色玻璃」在亮白的店面前面等于不存在（白 + 24% 白 = 白）。
                // 0.34 那次就是这个问题 —— 街边铺子看着像根本没装玻璃的敞口。
                // 真玻璃之所以读得出来，一是它压暗了里面，二是它反射了一道天光 —— 见 glare。
                mat.SetColor("_Color", new Color(0.042f, 0.070f, 0.080f, 0.44f));
                mat.SetFloat("_Glossiness", 0.94f);
                mat.SetFloat("_Metallic", 0.02f);
                mat.mainTexture = null;
                mat.SetTexture("_BumpMap", null);
                mat.DisableKeyword("_NORMALMAP");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
                EditorUtility.SetDirty(mat);
                return mat;
            }

            /// <summary>玻璃反光条：Unlit/Transparent 的一张斜向柔光，叠在玻璃前面。</summary>
            private static Material MakeGlare(string name, string tex)
            {
                string path = GenDir + "/" + name + ".mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null)
                {
                    mat = new Material(Shader.Find("Unlit/Transparent"));
                    AssetDatabase.CreateAsset(mat, path);
                }

                mat.shader = Shader.Find("Unlit/Transparent");
                mat.mainTexture = LoadTex(tex);
                // 排在玻璃（3000）之后画，否则会被玻璃的混合压掉
                mat.renderQueue = 3050;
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
            string path = TexDir + "/" + name + ".png";
            var t = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (t == null)
            {
                // 刚生成的 PNG 在这一轮里可能还没被导入（AssetDatabase.Refresh 之后立刻 Load 也会拿到 null），
                // 不补这一步的话，材质会「静悄悄变成纯色」，画面看着像贴图丢了。
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                t = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            }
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
            // 北排楼背后的后巷石板（横街两边各一段，横街本身是沥青 + 人行道，让开）。
            kit.Quad(new Vector3(XMin, 0.05f, NorthAlleyNear), new Vector3(CrossX0 - CrossWalkWidth, 0.05f, NorthAlleyNear),
                     new Vector3(CrossX0 - CrossWalkWidth, 0.05f, NorthAlleyFar), new Vector3(XMin, 0.05f, NorthAlleyFar), 3f, Vector3.up);
            kit.Quad(new Vector3(CrossX1 + CrossWalkWidth, 0.05f, NorthAlleyNear), new Vector3(XMax, 0.05f, NorthAlleyNear),
                     new Vector3(XMax, 0.05f, NorthAlleyFar), new Vector3(CrossX1 + CrossWalkWidth, 0.05f, NorthAlleyFar), 3f, Vector3.up);

            // 后巷北边加宽到 AlleyFloorNorth：只铺有楼的那几段（庭院自己有地面、横街是沥青），
            // 不和别的地面重叠，就不会 z-fighting。
            foreach (Vector2 strip in AlleyWidenStrips())
            {
                kit.Quad(new Vector3(strip.x, 0.05f, AlleyNear), new Vector3(strip.y, 0.05f, AlleyNear),
                         new Vector3(strip.y, 0.05f, AlleyFloorNorth), new Vector3(strip.x, 0.05f, AlleyFloorNorth), 3f, Vector3.up);
            }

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
            foreach (Vector2 strip in AlleyWidenStrips())
                AddSlab(col.transform, strip.x, strip.y, AlleyNear, AlleyFloorNorth, AlleyFloorY);
            AddSlab(col.transform, XMin, CrossX0 - CrossWalkWidth, NorthAlleyNear, NorthAlleyFar, AlleyFloorY);
            AddSlab(col.transform, CrossX1 + CrossWalkWidth, XMax, NorthAlleyNear, NorthAlleyFar, AlleyFloorY);
        }

        /// <summary>后巷往北加宽的那几段 x 区间：南排 A 的三段楼（庭院、横街两侧让开）。</summary>
        private static IEnumerable<Vector2> AlleyWidenStrips()
        {
            yield return new Vector2(XMin, Court.x);
            yield return new Vector2(Court.y, CrossX0 - CrossWalkWidth);
            yield return new Vector2(CrossX1 + CrossWalkWidth, XMax);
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

        // ═══════════════════════════════════════════════════════ 后巷人行道
        /// <summary>南排 A 每栋楼的后墙：x = 起点 x，y = 终点 x，z = 后墙 z。House 生成时记录。</summary>
        public static readonly List<Vector3> AlleyBacks = new List<Vector3>();

        // 南侧（B 排门口）不铺人行道的两段：储物间（x 31 ± 2.5，墙厚 0.4）和老鼠洞（x 108）连同两根拉杆。
        private static readonly Vector2[] FarWalkGaps = { new Vector2(28.2f, 33.8f), new Vector2(103.5f, 112.5f) };

        /// <summary>
        /// x 区间 [xa, xb] 里南排 A 后墙最靠巷子的那个 z（楼越深越小）。没有楼（庭院、横街）时返回 AlleyNear。
        /// 垃圾箱、木箱都按这个往巷子里让，楼深楼浅都不会压进墙里或人行道上。
        /// </summary>
        public static float AlleyBackAt(float xa, float xb)
        {
            float z = AlleyNear;
            foreach (Vector3 b in AlleyBacks)
            {
                if (b.y <= xa || b.x >= xb) continue;
                z = Mathf.Min(z, b.z);
            }
            return z;
        }

        /// <summary>
        /// 后巷两侧的人行道：
        /// - 北侧沿南排 A 每栋楼的后墙铺 1.2 米（楼深楼浅各不相同，所以一栋一段，台阶跟着墙面错开）；
        /// - 南侧沿 B 排门口铺 1.2 米，横街两边、储物间、老鼠洞那几段让开。
        /// 和主街人行道同高（CurbHeight），老鼠、猫都能直接走上去。
        /// </summary>
        private static void BuildAlleyWalks(Transform parent, MatSet m)
        {
            var kit = new MeshKit();
            var col = new GameObject("AlleyWalkColliders");
            col.transform.SetParent(parent, false);

            foreach (Vector3 b in AlleyBacks)
            {
                float z1 = b.z;
                float z0 = b.z - AlleyWalkWidth;
                Sidewalk(kit, m, b.x, b.y, z0, z1);
                AddSlab(col.transform, b.x, b.y, z0, z1);
            }

            float fz0 = AlleyFar;
            float fz1 = AlleyFar + AlleyWalkWidth;
            FarWalk(kit, m, col.transform, XMin, CrossX0 - CrossWalkWidth, fz0, fz1);
            FarWalk(kit, m, col.transform, CrossX1 + CrossWalkWidth, XMax, fz0, fz1);

            var go = new GameObject("AlleyWalks");
            go.transform.SetParent(parent, false);
            SaveMesh(kit.Apply(go), "AlleyWalks");
        }

        private static void FarWalk(MeshKit kit, MatSet m, Transform col, float x0, float x1, float z0, float z1)
        {
            float start = x0;
            foreach (Vector2 gap in FarWalkGaps)
            {
                if (gap.y <= start || gap.x >= x1) continue;
                if (gap.x > start)
                {
                    Sidewalk(kit, m, start, gap.x, z0, z1);
                    AddSlab(col, start, gap.x, z0, z1);
                }
                start = Mathf.Max(start, gap.y);
            }

            if (x1 > start)
            {
                Sidewalk(kit, m, start, x1, z0, z1);
                AddSlab(col, start, x1, z0, z1);
            }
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
            // 中间两段留给「能走进去」的店：超市（20~28.5）和肉店（59.5~66）。
            // 它们不能用 House 生成 —— House 给整栋楼压一个实心 BoxCollider，门只能是画上去的。
            Row(kit, m, cols.transform, rng, XMin, Market.x, NorthFront, -1, false);
            ShopUnit(kit, m, cols.transform, Market.x, Market.y, NorthFront, -1, ShopKind.Market);
            Row(kit, m, cols.transform, rng, Market.y, CrossX0 - CrossWalkWidth, NorthFront, -1, false);

            ShopUnit(kit, m, cols.transform, Butcher.x, Butcher.y, NorthFront, -1, ShopKind.Butcher);
            Row(kit, m, cols.transform, rng, Butcher.y, XMax, NorthFront, -1, false);

            // 南排 A：立面朝 +Z，中间留庭院缺口
            Row(kit, m, cols.transform, rng, XMin, Court.x, SouthFront, 1, false);
            Row(kit, m, cols.transform, rng, Court.y, CrossX0 - CrossWalkWidth, SouthFront, 1, false);
            Row(kit, m, cols.transform, rng, CrossX1 + CrossWalkWidth, XMax, SouthFront, 1, false);

            // 后巷南排 B：立面朝 +Z，更矮更糙
            // 和南排 A 一样要给横街两侧的人行道让位：原来一直盖到 CrossX0 / CrossX1（车道边），
            // 楼直接压在人行道上 —— 后巷往南那一段横街看起来就「没有人行道」。
            Row(kit, m, cols.transform, rng, XMin, CrossX0 - CrossWalkWidth, AlleyFar, 1, true);
            Row(kit, m, cols.transform, rng, CrossX1 + CrossWalkWidth, XMax, AlleyFar, 1, true);

            var go = new GameObject("Buildings");
            go.transform.SetParent(parent, false);
            SaveMesh(kit.Apply(go), "Buildings");
        }

        // ═══════════════════════════════════════════════════════ 可进入的店
        /// <summary>一跨玻璃幕墙：玻璃面 + 1.6 米处一道横档（过宽再加一根竖梃）。</summary>
        private static void GlazeSpan(MeshKit kit, MatSet m, float xa, float xb,
                                     float y0, float y1, float z, Vector3 outN, Vector3 right)
        {
            if (xb - xa < 0.12f) return;

            kit.Use(m.shopGlass);
            Panel(kit, xa, xb, y0, y1, z, outN, 2.4f);

            // 一层斜向反光贴在玻璃外面 1.2 公分处（玻璃自己不发光，这层才是「看得见玻璃」的原因）
            Material gl = m.glareSoft != null ? m.glareSoft : m.glare;
            if (gl != null)
            {
                kit.Use(gl);
                float zg = z + outN.z * 0.012f;
                kit.QuadUv(new Vector3(xa, y0 + 0.04f, zg), new Vector3(xb, y0 + 0.04f, zg),
                           new Vector3(xb, y1 - 0.04f, zg), new Vector3(xa, y1 - 0.04f, zg),
                           new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f),
                           outN);
            }

            kit.Use(m.shopAlu);
            kit.Box(new Vector3((xa + xb) * 0.5f, 1.62f, z) + outN * 0.015f,
                    AxisSize(right, xb - xa - 0.06f, 0.05f, 0.09f), 1f);

            if (xb - xa > 2.6f)
            {
                kit.Box(new Vector3((xa + xb) * 0.5f, (y0 + y1) * 0.5f, z),
                        AxisSize(right, 0.06f, y1 - y0, 0.10f), 1f);
            }
        }

        /// <summary>一块实体碰撞。店内摆设（货架、柜台）既要看得见，也要真的挡人。</summary>
        private static void Solid(Transform parent, string name, Vector3 center, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = center;
            go.AddComponent<BoxCollider>().size = size;
        }

        /// <summary>
        /// 超市 / 肉店：门是真的洞，碰撞是三面墙 + 玻璃 + 楼上，所以玩家能走进去，但翻不了墙。
        ///
        /// 和 House 的差别只有三件事：
        ///   ① 前立面在中间留 1.7 米宽的洞，玻璃挡在洞两侧（有碰撞，走不过去）；
        ///   ② 不给整栋楼压一个实心盒子，改成七块：左墙 / 右墙 / 后墙 / 楼上 / 门楣 / 两块玻璃；
        ///   ③ 室内摆的是真货架和柜台，并且把「能吃的东西」的坐标登记的 FoodSpots，由 SRBuild 生成。
        /// </summary>
        private static void ShopUnit(MeshKit kit, MatSet m, Transform cols, float x0, float x1,
                                     float frontZ, int facing, ShopKind kind)
        {
            float w = x1 - x0;
            float cx = (x0 + x1) * 0.5f;
            const float groundH = 3.9f;
            const float floorH = 3.15f;
            const int floors = 2;
            const float depth = 9.0f;
            float H = groundH + (floors - 1) * floorH + 0.42f;

            Vector3 outN = new Vector3(0f, 0f, facing);
            Vector3 right = Vector3.Cross(Vector3.up, outN);
            float zBack = frontZ - facing * depth;
            float zc = (frontZ + zBack) * 0.5f;
            // 店铺单元夹在两栋普通楼之间：用 0.6 厘米的错位（普通楼是 0 / 1.2 厘米），永远不和邻居共面。
            const float zf = 0.006f;

            const float inset = 0.36f;
            float inHalf = (depth - inset * 2f) * 0.5f;
            float inFront = facing < 0 ? zc - inHalf : zc + inHalf;
            float inBack = facing < 0 ? zc + inHalf : zc - inHalf;
            float inward = -facing;                     // 从立面往屋里走的 z 方向
            float floorY = 0.175f;                      // 与人行道面（0.16）齐平，门口不落差

            Material wall = kind == ShopKind.Market ? m.plasterOchre : m.brick;
            Material shelfMat = kind == ShopKind.Market ? m.metal : m.wood;

            // ── 楼体 + 一层外壳 ──
            kit.Use(wall);
            kit.Box(new Vector3(cx, (H + groundH) * 0.5f, zc),
                    new Vector3(w - 0.04f, H - groundH, depth - inset * 2f), 2.4f);
            ShopShell(kit, m, x0, x1, inBack, inFront, groundH, facing);

            // ── 勒脚 / 檐口 / 女儿墙 / 屋面 ──
            kit.Use(m.granite);
            // 勒脚背面原来正好落在后墙上（z-fighting），前后都多凸出几公分。
            float plinthFront = frontZ + facing * (0.07f + zf);
            float plinthBack = zBack - facing * (0.07f + zf);
            float plinthZ = (plinthFront + plinthBack) * 0.5f;
            float plinthDepth = Mathf.Abs(plinthFront - plinthBack);
            kit.Box(new Vector3(x0 + 0.28f, 0.30f, plinthZ),
                    new Vector3(0.62f, 0.60f, plinthDepth), 2.2f);
            kit.Box(new Vector3(x1 - 0.28f, 0.30f, plinthZ),
                    new Vector3(0.62f, 0.60f, plinthDepth), 2.2f);

            // 檐口同理：背面原来贴着后墙最上面 32 公分，相邻两栋同高时正面、底面也重合。
            kit.Use(m.trim);
            float corniceFront = frontZ + facing * (0.20f + zf);
            float corniceBack = zBack - facing * (0.10f + zf);
            kit.Box(new Vector3(cx, H - 0.16f - zf, (corniceFront + corniceBack) * 0.5f),
                    new Vector3(w + 0.30f + zf * 2f, 0.32f, Mathf.Abs(corniceFront - corniceBack)), 1.6f);

            kit.Use(wall);
            kit.Box(new Vector3(cx, H + 0.26f, frontZ - facing * 0.15f), new Vector3(w, 0.52f, 0.30f), 2.4f);
            kit.Box(new Vector3(cx, H + 0.26f, zBack + facing * 0.15f), new Vector3(w, 0.52f, 0.30f), 2.4f);

            kit.Use(m.roof);
            kit.Quad(new Vector3(x0 + 0.28f, H + 0.012f, zBack + 0.28f),
                     new Vector3(x1 - 0.28f, H + 0.012f, zBack + 0.28f),
                     new Vector3(x1 - 0.28f, H + 0.012f, frontZ - 0.28f),
                     new Vector3(x0 + 0.28f, H + 0.012f, frontZ - 0.28f), 3.2f, Vector3.up);

            // ── 前立面：两垛 + 门楣 + 两侧玻璃 + 门套 ──
            const float pier = 0.5f;
            const float doorTop = 2.35f;

            kit.Use(wall);
            // 超市 / 肉店自己也要错开 6 毫米：它的墙垛和左右邻居的墙垛同样是同一块矩形，
            // 而邻居的错位是 0 / 1.2 厘米，只有这个 0.6 能保证两边都不重合。
            float fz = frontZ + facing * zf;
            Panel(kit, x0, x0 + pier, 0f, H, fz, outN, 2.4f);
            Panel(kit, x1 - pier, x1, 0f, H, fz, outN, 2.4f);
            Panel(kit, x0 + pier, x1 - pier, doorTop, groundH, fz, outN, 2.4f);

            // ── 门脸：玻璃幕墙 + 中间一樘自动平移门 ──
            //
            // 之前这里是「整跨敞开 + 两根细柱」，从街上看不出哪里是门，玩家走到门口也读不出
            // 「这里能进」；现在做成超市那种整片玻璃门脸，中间 2.4 米是感应平移门。
            //
            // 玻璃用真透明材质（MakeGlass，alpha 0.14），不再是不透明的橙色亮板 ——
            // 隔着马路照样看得见货架和灯，这才既像门又不挡里面。
            const float gSill = 0.26f;                  // 玻璃下槛（压在石材基座上）
            const float doorW = 2.4f;                   // 自动门净宽
            float gx0 = x0 + pier, gx1 = x1 - pier;
            float dx0 = cx - doorW * 0.5f, dx1 = cx + doorW * 0.5f;
            float glassZ = frontZ + outN.z * 0.02f;
            float inZ = frontZ + inward * 0.06f;        // 门扇轨道比幕墙再往里 6 公分

            // 石材基座：玻璃落在一道 10 公分的石台上，门洞处压到 3 公分（老鼠一脚跨过去）
            kit.Use(m.granite);
            if (dx0 - gx0 > 0.1f)
                kit.Box(new Vector3((gx0 + dx0) * 0.5f, 0.16f + 0.05f, glassZ),
                        AxisSize(right, dx0 - gx0, 0.10f, 0.22f), 1.5f);
            if (gx1 - dx1 > 0.1f)
                kit.Box(new Vector3((dx1 + gx1) * 0.5f, 0.16f + 0.05f, glassZ),
                        AxisSize(right, gx1 - dx1, 0.10f, 0.22f), 1.5f);
            kit.Box(new Vector3(cx, 0.095f, frontZ) + outN * 0.16f,
                    AxisSize(right, doorW, 0.19f, 0.44f), 1.5f);

            // 门口那 36 公分地面补片。
            // ShopShell 的地砖是从「进深 0.36 米」处起铺的（墙厚），门洞这一段原来没有面片 ——
            // 站在门外往里看，门槛后面就是一道黑洞（截图里那条横向黑带）。
            kit.Use(m.shopFloorGloss);
            kit.Quad(new Vector3(x0 + 0.3f, floorY + 0.002f, frontZ),
                     new Vector3(x1 - 0.3f, floorY + 0.002f, frontZ),
                     new Vector3(x1 - 0.3f, floorY + 0.002f, inFront + 0.02f),
                     new Vector3(x0 + 0.3f, floorY + 0.002f, inFront + 0.02f), 1.2f, Vector3.up);

            // 玻璃 + 竖梃 + 上亮子横档
            GlazeSpan(kit, m, gx0, dx0, gSill, doorTop, glassZ, outN, right);
            GlazeSpan(kit, m, dx1, gx1, gSill, doorTop, glassZ, outN, right);

            kit.Use(m.shopAlu);
            // 上下通长的铝槛
            kit.Box(new Vector3(cx, doorTop - 0.055f, glassZ) + outN * 0.03f,
                    AxisSize(right, gx1 - gx0, 0.11f, 0.16f), 1f);
            kit.Box(new Vector3(cx, gSill - 0.035f, glassZ) + outN * 0.03f,
                    AxisSize(right, gx1 - gx0, 0.07f, 0.14f), 1f);
            // 竖梃：两端 + 每侧各一根，门洞两侧加粗（那是门框）
            for (int i = 0; i < 4; i++)
            {
                float mx = i == 0 ? gx0 + 0.04f
                         : i == 1 ? dx0 - 0.04f
                         : i == 2 ? dx1 + 0.04f
                         : gx1 - 0.04f;
                kit.Box(new Vector3(mx, (gSill + doorTop) * 0.5f, glassZ),
                        AxisSize(right, 0.08f, doorTop - gSill, 0.15f), 1f);
            }

            // 门机箱：门楣下面那一条，自动门的「大脑」都挂在这里
            kit.Use(m.shopAlu);
            kit.Box(new Vector3(cx, doorTop - 0.20f, inZ),
                    AxisSize(right, doorW, 0.30f, 0.24f), 1f);
            // 传感器窗 + 指示灯
            kit.Use(m.interior);
            kit.Box(new Vector3(cx, doorTop - 0.30f, inZ) + outN * 0.10f,
                    AxisSize(right, 0.34f, 0.09f, 0.10f), 1f);
            kit.Use(m.ledGreen);
            kit.Box(new Vector3(cx + doorW * 0.30f, doorTop - 0.14f, inZ) + outN * 0.115f,
                    AxisSize(right, 0.09f, 0.035f, 0.03f), 1f);

            // 门里的地垫：进门第一眼的地面分界线
            kit.Use(m.shopMat);
            kit.Box(new Vector3(cx, floorY + 0.008f, inFront + inward * 0.55f),
                    new Vector3(doorW - 0.25f, 0.016f, 1.10f), 0.42f);

            // 门扇本身不在这里生成 —— 合并网格动不了。登记一下，SRBuild 会照着做两扇会滑的门。
            SlidingDoors.Add(new SlidingDoorSpec
            {
                Center = new Vector3(cx, gSill, inZ),
                Width = doorW,
                Height = doorTop - gSill - 0.10f,
                Facing = facing,
            });

            // 超市 / 肉店也进「每关 3 间」的抽签池。店堂中间摆满了货架，
            // 所以奶酪点放在进门那条通道上（蔬果台 / 柜台和第一排货架之间，离门 2.6 米）。
            Stores.Add(new StoreSpec
            {
                DoorCenter = new Vector3(cx, floorY, inZ),
                DoorWidth = doorW,
                DoorHeight = doorTop - gSill - 0.10f,
                Facing = facing,
                Center = new Vector3(cx, floorY, inFront + inward * 2.6f),
                RoomMin = new Vector3(x0 + 0.3f, 0f, Mathf.Min(inFront, inBack)),
                RoomMax = new Vector3(x1 - 0.3f, groundH, Mathf.Max(inFront, inBack)),
                AutoDoor = true,
            });

            // 楼上窗户
            var winRng = new System.Random(1200 + (int)x0);
            int bays = Mathf.Max(1, Mathf.RoundToInt((w - pier * 2f) / 2.7f));
            float bayW = (w - pier * 2f) / bays;
            float winW = Mathf.Min(1.30f, bayW * 0.60f);
            for (int f = 1; f < floors; f++)
            {
                float fy = groundH + (f - 1) * floorH;
                float fy1 = f == floors - 1 ? H : fy + floorH;
                for (int b = 0; b < bays; b++)
                {
                    float bx0 = x0 + pier + bayW * b;
                    float bxc = bx0 + bayW * 0.5f;
                    kit.Use(wall);
                    PanelHole(kit, bx0, bx0 + bayW, fy, fy1, bxc - winW * 0.5f, bxc + winW * 0.5f,
                              fy + 1.00f, fy + 2.65f, frontZ, outN, 2.4f);
                    WindowIn(kit, m, winRng, bxc, fy + 1.85f, frontZ, Vector3.right, winW, 1.70f, outN);
                }
            }

            // ── 招牌 ──
            kit.Use(m.trim);
            kit.Box(new Vector3(cx, groundH + 0.10f, frontZ) + outN * 0.03f,
                    AxisSize(right, w - 0.24f, 0.78f, 0.14f), 1f);

            kit.Use(kind == ShopKind.Market ? m.signMarket : m.signButcher);
            float sw = w - 0.44f, shh = 0.66f;
            Vector3 sc = new Vector3(cx, groundH + 0.10f, frontZ) + outN * 0.15f;
            Vector3 sr = Vector3.Cross(outN, Vector3.up);
            Vector3 sa = sc - sr * (sw * 0.5f) - Vector3.up * (shh * 0.5f);
            Vector3 sb = sc + sr * (sw * 0.5f) - Vector3.up * (shh * 0.5f);
            Vector3 scc = sc + sr * (sw * 0.5f) + Vector3.up * (shh * 0.5f);
            Vector3 sd = sc - sr * (sw * 0.5f) + Vector3.up * (shh * 0.5f);
            kit.QuadUv(sa, sb, scc, sd,
                       new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f), outN);

            // 肉店门口一块布雨棚
            if (kind == ShopKind.Butcher)
            {
                kit.Use(m.cloth);
                const float outLen = 1.15f, drop = 0.44f;
                float topY = doorTop + 0.62f;
                Vector3 p0 = new Vector3(x0 + 0.3f, topY, frontZ);
                Vector3 p1 = new Vector3(x1 - 0.3f, topY, frontZ);
                Vector3 p2 = new Vector3(x1 - 0.3f, topY - drop, frontZ) + outN * outLen;
                Vector3 p3 = new Vector3(x0 + 0.3f, topY - drop, frontZ) + outN * outLen;
                kit.Quad(p0, p1, p2, p3, 1f, Vector3.up);
                kit.Quad(p3, p2, p1, p0, 1f, Vector3.down);
                Vector3 v0 = p3 + Vector3.down * 0.18f, v1 = p2 + Vector3.down * 0.18f;
                kit.Quad(p3, p2, v1, v0, 1f, outN);
            }

            // ── 室内 ──
            BuildShopInterior(kit, m, cols, kind, x0, x1, cx, floorY, inFront, inward, shelfMat, wall);

            // 灯由 BuildShopInterior 里的 ShopLights 按过道布点，
            // 这里不再另加一盏中心灯 —— 多一盏就会把白墙打爆。

            // ── 碰撞：七块，门口留洞 ──
            const float t = 0.30f;
            float wallCY = groundH * 0.5f;
            float zcIn = (inFront + inBack) * 0.5f;
            float dIn = Mathf.Abs(inBack - inFront);

            Solid(cols, "Shop_" + kind + "_W", new Vector3(x0 + t * 0.5f, wallCY, zc), new Vector3(t, groundH, depth));
            Solid(cols, "Shop_" + kind + "_E", new Vector3(x1 - t * 0.5f, wallCY, zc), new Vector3(t, groundH, depth));
            Solid(cols, "Shop_" + kind + "_Back",
                new Vector3(cx, wallCY, inBack - facing * t * 0.5f), new Vector3(w - t * 2f, groundH, t));

            // 地板：外壳那一层地面只是一张面片，没有碰撞。
            // 拆掉整栋楼的实心盒子之后必须自己补一层，否则玩家一进门就掉进虚空。
            Solid(cols, "Shop_" + kind + "_Floor", new Vector3(cx, floorY - 0.25f, zc),
                new Vector3(w, 0.5f, depth));

            // 楼上整块（翻不进去）
            Solid(cols, "Shop_" + kind + "_Up", new Vector3(cx, (H + groundH) * 0.5f, zc),
                new Vector3(w, H - groundH, depth));
            // 玻璃幕墙：真的挡人（否则「门」就没有意义了），只留中间那道 2.4 米的门洞。
            // 门扇本身没有碰撞 —— 自动门万一没滑开，玩家也不该被关在外面。
            float gz = frontZ + outN.z * 0.02f;
            if (dx0 - (x0 + pier) > 0.1f)
            {
                Solid(cols, "Shop_" + kind + "_GlassW",
                    new Vector3(((x0 + pier) + dx0) * 0.5f, (0.16f + doorTop) * 0.5f, gz),
                    new Vector3(dx0 - (x0 + pier), doorTop - 0.16f, 0.12f));
            }
            if ((x1 - pier) - dx1 > 0.1f)
            {
                Solid(cols, "Shop_" + kind + "_GlassE",
                    new Vector3((dx1 + (x1 - pier)) * 0.5f, (0.16f + doorTop) * 0.5f, gz),
                    new Vector3((x1 - pier) - dx1, doorTop - 0.16f, 0.12f));
            }

            // 门楣
            Solid(cols, "Shop_" + kind + "_Lintel",
                new Vector3(cx, (doorTop + groundH) * 0.5f, frontZ - facing * 0.15f),
                new Vector3(w, groundH - doorTop, 0.3f));

            _ = zcIn;
            _ = dIn;
        }

        /// <summary>
        /// 店里的货架 / 柜台 / 挂钩 / 灯，以及「能吃的东西」的落点。
        /// 落点高度都压得很低（20~30 公分）：老鼠只有 34 厘米高，
        /// 摆在 90 公分高的台面上，玩家抬头也够不着，看上去就像「东西存在但拿不到」。
        /// </summary>
        private static void BuildShopInterior(MeshKit kit, MatSet m, Transform cols, ShopKind kind,
                                              float x0, float x1, float cx, float floorY,
                                              float inFront, float inward, Material shelfMat, Material wall)
        {
            float w = x1 - x0;
            float zc(float metres) => inFront + inward * metres;      // 从店门口往里多少米
            float ceilY = 3.86f;
            var rng = new System.Random(4100 + (int)(x0 * 3f));

            _ = shelfMat;
            _ = wall;

            if (kind == ShopKind.Market) BuildMarket(kit, m, cols, rng, x0, x1, cx, floorY, zc, ceilY);
            else BuildButcher(kit, m, cols, rng, x0, x1, cx, floorY, zc, ceilY, inward);
        }

        /// <summary>
        /// 超市：进门两座木台蔬果 → 三排双面货架 → 后墙一排货架，
        /// 中间吊一块红底"超市 SUPERMARKET"灯箱。
        /// 参考的是便利店/超市实拍：白顶白墙、长条冷白灯、货架塞满彩色包装。
        /// 货架上的商品是几百个小盒子 —— 店里"满"还是"空"，几乎全看这一项。
        /// </summary>
        private static void BuildMarket(MeshKit kit, MatSet m, Transform cols, System.Random rng,
                                        float x0, float x1, float cx, float floorY,
                                        System.Func<float, float> zc, float ceilY)
        {
            float w = x1 - x0;

            // ── 门口两座蔬果台，中间留 3 米宽的进店通道 ──
            ProduceIsland(kit, m, rng, x0 + 1.05f, cx - 1.50f, zc(1.9f), floorY, cols);
            ProduceIsland(kit, m, rng, cx + 1.50f, x1 - 1.05f, zc(1.9f), floorY, cols);

            // ── 三排双面货架 ──
            // 两端各留 1.35 米：侧过道要能过一只老鼠 + 一只木箱（0.5 米），
            // 货架铺满整跨的话，侧过道会被木箱彻底堵死，玩家进得去出不来。
            for (int i = 0; i < 3; i++)
            {
                AisleShelves(kit, m, rng, x0 + 1.35f, x1 - 1.35f,
                             zc(4.0f + i * 1.7f), floorY, cols);
            }

            // ── 过道边的矮木箱：老鼠真正够得着的"偷吃"点 ──
            // 高度只有 22 公分，比老鼠眼高略低，低头就能啃；摆在货架两端，不挡过道。
            float[] crateZ = { 2.9f, 6.4f };
            for (int side = 0; side < 2; side++)
            {
                float px = side == 0 ? x0 + 0.60f : x1 - 0.60f;
                for (int i = 0; i < crateZ.Length; i++)
                {
                    float pz = zc(crateZ[i]);
                    kit.Use(m.shopWood);
                    kit.Box(new Vector3(px, floorY + 0.10f, pz), new Vector3(0.50f, 0.20f, 0.50f), 1f);
                    kit.Use(m.product[3]);
                    kit.Box(new Vector3(px, floorY + 0.215f, pz), new Vector3(0.40f, 0.09f, 0.40f), 1f);
                    Solid(cols, "ShopCrate", new Vector3(px, floorY + 0.10f, pz), new Vector3(0.50f, 0.20f, 0.50f));

                    FoodSpots.Add(new ShopFoodSpot
                    {
                        Pos = new Vector3(px, floorY + 0.26f, pz),
                        Kind = 1,
                    });
                }
            }

            // ── 后墙货架：比中间矮一档，露出后面的白墙，纵深才读得出来 ──
            WallShelves(kit, m, rng, x0 + 0.55f, x1 - 0.55f, zc(8.02f), floorY, cols);

            // ── 红柱：参考图里那根包着红色灯箱布的柱子 ──
            for (int s = 0; s < 2; s++)
            {
                float px = s == 0 ? x0 + 0.47f : x1 - 0.47f;
                kit.Use(m.shopRed);
                kit.Box(new Vector3(px, floorY + 1.95f, zc(5.0f)), new Vector3(0.34f, 3.9f, 0.34f), 1.2f);
                Solid(cols, "ShopColumn", new Vector3(px, floorY + 1.95f, zc(5.0f)), new Vector3(0.34f, 3.9f, 0.34f));
            }

            // ── 吊牌 ──
            HangingBoard(kit, m, m.signShopMarket, cx, zc(3.0f), 2.35f,
                         Mathf.Min(3.5f, w - 1.6f), 0.98f, 1f, ceilY);

            // ── 挂在天花下的导向小牌（生鲜 / 日用），增加"分区"感 ──
            kit.Use(m.shopGreen);
            for (int i = 0; i < 2; i++)
            {
                float px = i == 0 ? x0 + 2.3f : x1 - 2.3f;
                kit.Box(new Vector3(px, 2.86f, zc(5.9f)), new Vector3(0.86f, 0.30f, 0.05f), 1f);
                kit.Use(m.metal);
                kit.Box(new Vector3(px, 3.44f, zc(5.9f)), new Vector3(0.02f, 0.86f, 0.02f), 1f);
                kit.Use(m.shopGreen);
            }

            // ── 灯：四盏点光分列两条过道 ──
            ShopLights(cols, new Vector3(x0 + 2.4f, 3.30f, zc(3.0f)), new Color(1f, 0.97f, 0.92f), 2.35f, 8.5f);
            ShopLights(cols, new Vector3(x1 - 2.4f, 3.30f, zc(3.0f)), new Color(1f, 0.97f, 0.92f), 2.35f, 8.5f);
            ShopLights(cols, new Vector3(x0 + 2.4f, 3.30f, zc(6.5f)), new Color(1f, 0.97f, 0.92f), 2.35f, 8.5f);
            ShopLights(cols, new Vector3(x1 - 2.4f, 3.30f, zc(6.5f)), new Color(1f, 0.97f, 0.92f), 2.15f, 8.5f);
        }

        /// <summary>
        /// 肉店：白瓷砖墙 + 绿色搪瓷灯罩 + 木柜台。
        /// 参考的是菜市场/熟食铺那一挂：瓷砖墙、暖光、木台、塑料筐。
        /// </summary>
        private static void BuildButcher(MeshKit kit, MatSet m, Transform cols, System.Random rng,
                                         float x0, float x1, float cx, float floorY,
                                         System.Func<float, float> zc, float ceilY, float inward)
        {
            float w = x1 - x0;

            // ── 墙面贴白瓷砖到 2.2 米（一层砖缝就够了，不用做整墙）──
            kit.Use(m.shopTile);
            Frame(kit, new Vector3(x0 + 0.31f, 1.12f, (zc(0.2f) + zc(8.0f)) * 0.5f),
                  Vector3.forward, Vector3.up, 7.8f, 2.2f, 0.4f, Vector3.right);
            Frame(kit, new Vector3(x1 - 0.31f, 1.12f, (zc(0.2f) + zc(8.0f)) * 0.5f),
                  Vector3.forward, Vector3.up, 7.8f, 2.2f, 0.4f, Vector3.left);
            Frame(kit, new Vector3(cx, 1.12f, zc(8.1f)), Vector3.right, Vector3.up,
                  w - 0.62f, 2.2f, 0.4f, new Vector3(0f, 0f, inward));

            // 瓷砖顶上一道绿色腰线
            kit.Use(m.shopGreen);
            Frame(kit, new Vector3(x0 + 0.32f, 2.26f, (zc(0.2f) + zc(8.0f)) * 0.5f),
                  Vector3.forward, Vector3.up, 7.8f, 0.12f, 1f, Vector3.right);
            Frame(kit, new Vector3(x1 - 0.32f, 2.26f, (zc(0.2f) + zc(8.0f)) * 0.5f),
                  Vector3.forward, Vector3.up, 7.8f, 0.12f, 1f, Vector3.left);

            // ── 右侧柜台：深胡桃木基座 + 白石台面 + 玻璃冷鲜柜 ──
            // 上一版是"浅松木大箱子 + 一块铁皮"，在暖光下整台柜子像一块切菜板，
            // 冷鲜柜的玻璃又因为没有任何框条，在浅色背景前等于不存在。
            float cz = zc(3.6f);
            float counterX = x1 - 1.05f;
            const float cw = 1.28f, cl = 3.4f;

            kit.Use(m.butcherWood);
            kit.Box(new Vector3(counterX, floorY + 0.45f, cz), new Vector3(cw, 0.90f, cl), 1.4f);

            // 正面竖向木条：一条一条压出"实木框板"的节奏，否则整面就是一块平板
            for (int i = 0; i < 9; i++)
            {
                float pz = cz - cl * 0.5f + 0.18f + i * (cl - 0.36f) / 8f;
                kit.Box(new Vector3(counterX - cw * 0.5f - 0.008f, floorY + 0.46f, pz),
                        new Vector3(0.018f, 0.72f, 0.11f), 0.6f);
            }

            // 底部不锈钢踢脚 + 台面前沿压边：两条亮线把木基座夹住，柜子才有"做过的"感觉
            kit.Use(m.steel);
            kit.Box(new Vector3(counterX - cw * 0.5f - 0.014f, floorY + 0.05f, cz),
                    new Vector3(0.034f, 0.10f, cl - 0.05f), 1f);
            kit.Use(m.counterTop);
            kit.Box(new Vector3(counterX, floorY + 0.925f, cz),
                    new Vector3(cw + 0.09f, 0.06f, cl + 0.09f), 1f);
            kit.Use(m.steel);
            kit.Box(new Vector3(counterX - cw * 0.5f - 0.045f, floorY + 0.918f, cz),
                    new Vector3(0.036f, 0.048f, cl + 0.09f), 1f);

            Solid(cols, "ShopCounter", new Vector3(counterX, floorY + 0.45f, cz), new Vector3(cw, 0.90f, cl));

            // 柜台前的低展示台：老鼠够得着的高度，食物放这上面
            kit.Use(m.butcherWood);
            kit.Box(new Vector3(counterX - 0.95f, floorY + 0.15f, cz), new Vector3(0.55f, 0.30f, 3.0f), 1f);
            Solid(cols, "ShopTray", new Vector3(counterX - 0.95f, floorY + 0.15f, cz), new Vector3(0.55f, 0.30f, 3.0f));
            // 台面用不锈钢（原来是白石，一条 3 米长的白板读成一张长椅）
            kit.Use(m.steel);
            kit.Box(new Vector3(counterX - 0.95f, floorY + 0.305f, cz), new Vector3(0.58f, 0.02f, 3.0f), 1f);
            // 前沿一条木压边，把钢台面框住
            kit.Use(m.butcherWood);
            kit.Box(new Vector3(counterX - 0.665f, floorY + 0.30f, cz), new Vector3(0.02f, 0.05f, 3.0f), 1f);

            // 台面上摆托盘：中间两块装饰件，两端留给可拾取的食物
            for (int t = -1; t <= 1; t += 2)
            {
                float tz = cz + t * 0.36f;
                kit.Use(m.steel);
                kit.Box(new Vector3(counterX - 0.95f, floorY + 0.322f, tz), new Vector3(0.42f, 0.014f, 0.46f), 1f);
                // 吸油纸
                kit.Use(m.counterTop);
                kit.Box(new Vector3(counterX - 0.95f, floorY + 0.331f, tz), new Vector3(0.34f, 0.006f, 0.38f), 1f);
                if (t < 0)
                {
                    // 一小段排骨 + 两枚切件
                    Steak(kit, m, new Vector3(counterX - 1.05f, floorY + 0.334f, tz - 0.06f), 0.075f, 0.026f);
                    Steak(kit, m, new Vector3(counterX - 0.86f, floorY + 0.334f, tz + 0.07f), 0.068f, 0.024f);
                }
                else
                {
                    // 一盘香肠：四个短节并排，用扁椭球做，两端才不是刀切的平口
                    kit.Use(m.meatCured);
                    for (int i = 0; i < 4; i++)
                        kit.Ellipsoid(new Vector3(counterX - 0.95f, floorY + 0.362f, tz - 0.12f + i * 0.083f),
                                      new Vector3(0.128f, 0.027f, 0.027f), 10, 5, 0.34f);
                }
                // 价签贴在展示台前沿的木面上，不立在台面上当一只白杯子
                kit.Use(m.priceTag);
                kit.Plate(new Vector3(counterX - 1.226f, floorY + 0.205f, tz),
                          new Vector3(0.006f, 0.05f, 0.11f), 0.11f, Vector3.left);
            }

            // ── 玻璃冷鲜柜：白搪瓷内胆 + 三只不锈钢托盘 + 码放整齐的切件 ──
            float caseY = floorY + 0.955f;

            // 内胆：比台面窄一圈，边缘露出白石台面，读成"嵌进台里的柜胆"
            kit.Use(m.enamel);
            kit.Box(new Vector3(counterX, caseY + 0.018f, cz), new Vector3(1.16f, 0.036f, 2.72f), 1f);
            // 柜胆后壁：给深红的肉一块灰底，否则白墙 + 白胆 + 红肉会糊成一片
            kit.Use(m.shopPanel);
            kit.Box(new Vector3(counterX + 0.56f, caseY + 0.26f, cz), new Vector3(0.02f, 0.46f, 2.72f), 1f);

            // 三只托盘：带翻边，肉放在里面才不会"浮在台面上"
            for (int t = 0; t < 3; t++)
            {
                float tz = cz - 0.90f + t * 0.90f;
                kit.Use(m.steel);
                kit.Box(new Vector3(counterX, caseY + 0.055f, tz), new Vector3(0.92f, 0.022f, 0.78f), 1f);
                kit.Box(new Vector3(counterX, caseY + 0.069f, tz - 0.39f), new Vector3(0.94f, 0.028f, 0.02f), 1f);
                kit.Box(new Vector3(counterX, caseY + 0.069f, tz + 0.39f), new Vector3(0.94f, 0.028f, 0.02f), 1f);
                kit.Box(new Vector3(counterX - 0.46f, caseY + 0.069f, tz), new Vector3(0.02f, 0.028f, 0.80f), 1f);
                kit.Box(new Vector3(counterX + 0.46f, caseY + 0.069f, tz), new Vector3(0.02f, 0.028f, 0.80f), 1f);

                // 每盘四片，两种直径错开码放 —— 整齐但不雷同
                for (int i = 0; i < 4; i++)
                {
                    float sx = counterX + (i % 2 == 0 ? -0.21f : 0.20f);
                    float sz = tz + (i < 2 ? -0.19f : 0.19f);
                    Steak(kit, m, new Vector3(sx, caseY + 0.083f, sz),
                          i % 3 == 0 ? 0.112f : 0.096f, 0.030f);
                }

                // 托盘前沿一张价签（贴在钢边上，正好在视线高度）
                kit.Use(m.priceTag);
                kit.Plate(new Vector3(counterX - 0.472f, caseY + 0.085f, tz),
                          new Vector3(0.008f, 0.05f, 0.15f), 0.15f, Vector3.left);
            }

            // 最里面一盘换成肉末：一整坨 + 一把木铲，形态和圆切件拉开差别
            kit.Use(m.meatRaw);
            for (int i = 0; i < 4; i++)
                kit.Ellipsoid(new Vector3(counterX + (i % 2 == 0 ? -0.12f : 0.11f),
                                          caseY + 0.105f,
                                          cz + 0.90f + (i < 2 ? -0.12f : 0.12f) + (i % 2) * 0.04f),
                              new Vector3(0.13f, 0.058f, 0.11f), 9, 6, 0.26f);

            // ── 玻璃：前 / 两端 / 顶，全部配铝框 ──
            // 没有框的玻璃在浅色墙前等于不存在，所以框比玻璃更重要。
            float gY0 = caseY + 0.036f;
            float gTop = caseY + 0.47f;
            float gy = (gY0 + gTop) * 0.5f;
            float gh = gTop - gY0;

            kit.Use(m.shopGlass);
            kit.Plate(new Vector3(counterX - 0.60f, gy, cz), new Vector3(0.02f, gh, 2.74f), 1f, Vector3.left);
            kit.Plate(new Vector3(counterX, gy, cz - 1.37f), new Vector3(1.22f, gh, 0.02f), 1f, Vector3.back);
            kit.Plate(new Vector3(counterX, gy, cz + 1.37f), new Vector3(1.22f, gh, 0.02f), 1f, Vector3.forward);
            // 顶玻璃：Plate 只支持竖直朝向，这里直接用 Quad 铺一片朝上的
            kit.Quad(new Vector3(counterX - 0.60f, gTop, cz - 1.37f),
                     new Vector3(counterX - 0.60f, gTop, cz + 1.37f),
                     new Vector3(counterX + 0.60f, gTop, cz + 1.37f),
                     new Vector3(counterX + 0.60f, gTop, cz - 1.37f),
                     1f, Vector3.up);

            // 铝框：四条立柱 + 上下横梁 + 顶部前沿的把手条
            kit.Use(m.shopAlu);
            float[] gx = { counterX - 0.60f, counterX + 0.60f };
            float[] gz = { cz - 1.37f, cz + 1.37f };
            for (int a = 0; a < 2; a++)
                for (int b = 0; b < 2; b++)
                    kit.Box(new Vector3(gx[a], gy, gz[b]), new Vector3(0.032f, gh + 0.02f, 0.032f), 1f);
            for (int b = 0; b < 2; b++)
            {
                kit.Box(new Vector3(counterX, gTop, gz[b]), new Vector3(1.24f, 0.03f, 0.034f), 1f);
                kit.Box(new Vector3(counterX, gY0, gz[b]), new Vector3(1.24f, 0.028f, 0.034f), 1f);
            }
            kit.Box(new Vector3(counterX - 0.60f, gTop, cz), new Vector3(0.034f, 0.03f, 2.78f), 1f);
            kit.Box(new Vector3(counterX - 0.60f, gY0 + 0.05f, cz), new Vector3(0.034f, 0.10f, 2.78f), 1f);
            kit.Box(new Vector3(counterX + 0.60f, gTop, cz), new Vector3(0.034f, 0.03f, 2.78f), 1f);

            // 柜内灯带：一条极窄的冷白条贴在顶框内侧，把切件打亮
            kit.Use(m.shopLight);
            kit.Box(new Vector3(counterX - 0.05f, gTop - 0.028f, cz), new Vector3(0.05f, 0.012f, 2.60f), 1f);

            // ── 挂钩横杆 + 垂下来的肉 ──
            // 杆子压到 2.02：原来在 2.30，贴着天花，老鼠抬头只看到几个黑点。
            float railZ = zc(6.6f);
            kit.Use(m.metal);
            kit.Box(new Vector3(cx, floorY + 2.06f, railZ), new Vector3(w - 1.5f, 0.06f, 0.06f), 1f);
            for (int i = 0; i < 6; i++)
            {
                float hx = Mathf.Lerp(x0 + 1.05f, x1 - 1.05f, i / 5f);
                float mz = railZ + (i % 2 == 0 ? -0.12f : 0.12f);
                HangingCut(kit, m, rng, new Vector3(hx, floorY + 2.02f, mz), i % 4);
            }

            // ── 中间低砧板：老鼠真正够得到的地方 ──
            float bz = zc(4.6f);
            kit.Use(m.butcherWood);
            kit.Box(new Vector3(cx - 1.0f, floorY + 0.16f, bz), new Vector3(1.3f, 0.32f, 1.0f), 1.2f);
            kit.Use(m.counterTop);
            kit.Box(new Vector3(cx - 1.0f, floorY + 0.325f, bz), new Vector3(1.34f, 0.02f, 1.04f), 1f);
            Solid(cols, "ShopBlock", new Vector3(cx - 1.0f, floorY + 0.16f, bz), new Vector3(1.3f, 0.32f, 1.0f));

            // 砧板旁边立一块厚圆木砧：直径 40 公分、厚 12 公分的老式剁肉墩
            kit.Use(m.butcherWood);
            kit.Cylinder(new Vector3(cx - 1.30f, floorY + 0.335f, bz - 0.34f), 0.20f, 0.12f, 14, 0.55f);

            // 砧板上：两片切好的肉 + 一把刀（老鼠够得着的那一层，FoodSpot 摆在中线上）
            Steak(kit, m, new Vector3(cx - 1.30f, floorY + 0.342f, bz + 0.30f), 0.10f, 0.034f);
            Steak(kit, m, new Vector3(cx - 1.02f, floorY + 0.342f, bz + 0.31f), 0.088f, 0.030f);
            kit.Use(m.metal);
            kit.Box(new Vector3(cx - 0.60f, floorY + 0.342f, bz - 0.30f), new Vector3(0.26f, 0.008f, 0.048f), 0.20f);
            kit.Use(m.interior);
            kit.Box(new Vector3(cx - 0.44f, floorY + 0.348f, bz - 0.30f), new Vector3(0.10f, 0.026f, 0.030f), 0.10f);

            // 砧板上两块 + 柜台前托盘上两块：四个够得着的高度
            FoodSpots.Add(new ShopFoodSpot { Pos = new Vector3(cx - 1.35f, floorY + 0.37f, bz), Kind = 2 });
            FoodSpots.Add(new ShopFoodSpot { Pos = new Vector3(cx - 0.70f, floorY + 0.37f, bz), Kind = 2 });
            FoodSpots.Add(new ShopFoodSpot { Pos = new Vector3(counterX - 0.95f, floorY + 0.34f, cz - 0.85f), Kind = 2 });
            FoodSpots.Add(new ShopFoodSpot { Pos = new Vector3(counterX - 0.95f, floorY + 0.34f, cz + 0.85f), Kind = 2 });

            // ── 靠墙堆的木箱 + 绿色塑料筐 ──
            kit.Use(m.shopWood);
            kit.Box(new Vector3(x0 + 0.95f, floorY + 0.24f, zc(6.0f)), new Vector3(0.66f, 0.48f, 0.66f), 1f);
            kit.Box(new Vector3(x0 + 0.95f, floorY + 0.66f, zc(6.0f)), new Vector3(0.52f, 0.36f, 0.52f), 1f);
            Solid(cols, "ShopCrate", new Vector3(x0 + 0.95f, floorY + 0.24f, zc(6.0f)),
                new Vector3(0.66f, 0.48f, 0.66f));

            kit.Use(m.crateGreen);
            kit.Box(new Vector3(x0 + 0.95f, floorY + 0.14f, zc(7.2f)), new Vector3(0.62f, 0.28f, 0.50f), 1f);
            kit.Use(m.crateBlue);
            kit.Box(new Vector3(x0 + 1.55f, floorY + 0.14f, zc(7.2f)), new Vector3(0.62f, 0.28f, 0.50f), 1f);
            // 筐里露出一点货
            kit.Use(m.product[3]);
            kit.Box(new Vector3(x0 + 0.95f, floorY + 0.30f, zc(7.2f)), new Vector3(0.46f, 0.10f, 0.36f), 1f);
            kit.Use(m.product[1]);
            kit.Box(new Vector3(x0 + 1.55f, floorY + 0.30f, zc(7.2f)), new Vector3(0.46f, 0.10f, 0.36f), 1f);

            // ── 绿色搪瓷吊灯 ×3 ──
            PendantLamp(kit, m, new Vector3(cx - 1.0f, 2.52f, zc(3.2f)), ceilY);
            PendantLamp(kit, m, new Vector3(cx + 0.9f, 2.52f, zc(5.4f)), ceilY);
            PendantLamp(kit, m, new Vector3(cx - 1.0f, 2.52f, zc(7.4f)), ceilY);

            // ── 吊牌 ──
            // 吊牌挂在 zc(4.6)：再往里就被第二盏绿灯（zc 5.4）挡住，
            // 再靠近门口就掉出视野上沿 —— 这个位置是"抬头能看到、又不挡挂肉"的那一点。
            HangingBoard(kit, m, m.signShopButcher, cx, zc(4.6f), 2.16f,
                         Mathf.Min(2.4f, w - 1.6f), 0.66f, 1f, ceilY);

            // ── 灯：暖光，和超市的冷白分开 ──
            ShopLights(cols, new Vector3(cx - 1.2f, 3.20f, zc(2.6f)), new Color(1f, 0.91f, 0.81f), 2.3f, 7.5f);
            ShopLights(cols, new Vector3(cx + 1.2f, 3.20f, zc(5.0f)), new Color(1f, 0.91f, 0.81f), 2.3f, 7.5f);
            ShopLights(cols, new Vector3(cx - 1.2f, 3.20f, zc(7.2f)), new Color(1f, 0.92f, 0.84f), 2.1f, 7.5f);
        }

        /// <summary>一片圆牛排：白脂肪边 + 红肉心（两个同轴圆柱，脂肪露成一圈）。</summary>
        private static void Steak(MeshKit kit, MatSet m, Vector3 p, float r, float h)
        {
            kit.Use(m.meatFat);
            kit.Cylinder(p, r, h * 0.6f, 12, 0.26f);
            kit.Use(m.meatRaw);
            kit.Cylinder(p + Vector3.up * (h * 0.6f), r * 0.86f, h, 12, 0.26f);
        }

        /// <summary>
        /// 挂杆上的一块肉：铁钩 + 一件形体。
        ///
        /// kind 0 火腿（整只带骨）/ 1 白条（扁长，边缘一条肥膘）/ 2 香肠串 / 3 排骨块。
        /// 四件的轮廓完全不同 —— 一排方块挂在一起会被读成「一排红砖」。
        /// </summary>
        private static void HangingCut(MeshKit kit, MatSet m, System.Random rng, Vector3 top, int kind)
        {
            // ── S 钩：竖杆 + 一小段横向弯钩，别再用一根光秃秃的直棍 ──
            kit.Use(m.metal);
            kit.Cylinder(top + Vector3.up * 0.02f, 0.010f, 0.13f, 6, 0.10f, false);
            kit.CylinderX(top + new Vector3(0.022f, -0.105f, 0f), 0.010f, 0.055f, 6, 0.08f);

            float y0 = top.y - 0.13f;
            switch (kind)
            {
                case 0:   // 火腿：上粗下细的两段椭球 + 露出的骨节，轮廓是个"葫芦腿"
                    kit.Use(m.meatCured);
                    kit.Ellipsoid(new Vector3(top.x, y0 - 0.155f, top.z),
                                  new Vector3(0.140f, 0.185f, 0.140f), 10, 6, 0.30f);
                    kit.Ellipsoid(new Vector3(top.x, y0 - 0.415f, top.z),
                                  new Vector3(0.098f, 0.150f, 0.098f), 10, 6, 0.30f);
                    // 骨节：一小段白骨头 + 端头圆球，火腿才"带骨"
                    kit.Use(m.meatBone);
                    kit.Cylinder(new Vector3(top.x, y0 - 0.055f, top.z), 0.028f, 0.075f, 8, 0.10f);
                    kit.Ellipsoid(new Vector3(top.x, y0 + 0.020f, top.z),
                                  new Vector3(0.030f, 0.026f, 0.030f), 8, 5, 0.10f);
                    break;

                case 1:   // 白条（半片猪）：扁椭球肉扇 + 一条横贯的肥膘 + 内侧露出的排骨
                    // 用方块时，正反两个大平面被同一张贴图铺满，读成一块布；
                    // 换成扁椭球后轮廓是圆的、侧面有明暗过渡，才有"一块肉"的体积。
                    kit.Use(m.meatRaw);
                    kit.Ellipsoid(new Vector3(top.x, y0 - 0.34f, top.z),
                                  new Vector3(0.175f, 0.335f, 0.072f), 14, 9, 0.40f);
                    // 肥膘必须贴在"肉最宽的那一段"，不是盖在顶端：
                    // 椭球顶端宽度趋近 0，罩一个同样宽的圆盘就会变成一顶白贝雷帽。
                    kit.Use(m.meatFat);
                    kit.Ellipsoid(new Vector3(top.x, y0 - 0.12f, top.z),
                                  new Vector3(0.140f, 0.032f, 0.078f), 14, 6, 0.22f);
                    // 内侧排骨：四段横向骨头，凸出肉面一点
                    kit.Use(m.meatBone);
                    for (int i = 0; i < 4; i++)
                        kit.CylinderX(new Vector3(top.x, y0 - 0.20f - i * 0.135f, top.z - 0.062f),
                                      0.013f, 0.26f, 6, 0.08f);
                    break;

                case 2:   // 香肠串：五节 + 上下扎口的棉线
                    kit.Use(m.meatCured);
                    for (int i = 0; i < 5; i++)
                        kit.Ellipsoid(new Vector3(top.x, y0 - 0.075f - i * 0.125f, top.z),
                                      new Vector3(0.054f, 0.070f, 0.054f), 8, 5, 0.14f);
                    kit.Use(m.counterTop);
                    for (int i = 0; i < 5; i++)
                        kit.Cylinder(new Vector3(top.x, y0 - 0.145f - i * 0.125f, top.z),
                                     0.012f, 0.014f, 6, 0.05f);
                    break;

                default:  // 排骨块：扁椭球厚肉 + 三根平行肋排，读成"整扇排骨"
                    kit.Use(m.meatRaw);
                    kit.Ellipsoid(new Vector3(top.x, y0 - 0.26f, top.z),
                                  new Vector3(0.165f, 0.245f, 0.062f), 13, 8, 0.36f);
                    kit.Use(m.meatFat);
                    kit.Ellipsoid(new Vector3(top.x, y0 - 0.07f, top.z),
                                  new Vector3(0.112f, 0.026f, 0.068f), 13, 5, 0.18f);
                    kit.Use(m.meatBone);
                    for (int i = 0; i < 3; i++)
                        kit.CylinderX(new Vector3(top.x, y0 - 0.12f - i * 0.135f, top.z + 0.058f),
                                      0.015f, 0.24f, 6, 0.08f);
                    break;
            }
            _ = rng;
        }


        /// <summary>
        /// 一排双面货架：中央背板 + 四层板 + 价签条 + 摆满的商品。
        ///
        /// 上一版商品是「纯色方块」：在 24 厘米眼高下，一整排就是一片糖果色拼贴，
        /// 近看每一件都是方盒子。现在每件都是真的器物 —— 易拉罐、瓶子、纸盒、立式袋、玻璃罐，
        /// 带包装贴图和金属件，同款连着摆 2~4 件（真实货架是「一个 SKU 一排」，不是随机撒色）。
        /// </summary>
        private static void AisleShelves(MeshKit kit, MatSet m, System.Random rng,
                                         float x0, float x1, float z, float floorY, Transform cols)
        {
            float w = x1 - x0;
            if (w < 1.2f) return;
            float cx = (x0 + x1) * 0.5f;
            const float depth = 0.86f;
            const float top = 1.46f;

            kit.Use(m.shopPanel);
            kit.Box(new Vector3(cx, floorY + 0.06f, z), new Vector3(w, 0.12f, depth), 1.2f);
            kit.Box(new Vector3(cx, floorY + top * 0.5f, z), new Vector3(w, top, 0.06f), 1.2f);
            kit.Box(new Vector3(x0 + 0.03f, floorY + top * 0.5f, z), new Vector3(0.06f, top, depth), 1f);
            kit.Box(new Vector3(x1 - 0.03f, floorY + top * 0.5f, z), new Vector3(0.06f, top, depth), 1f);
            // 顶沿一道深色压条，白色层板才有「边界」
            kit.Use(m.metal);
            kit.Box(new Vector3(cx, floorY + top + 0.02f, z), new Vector3(w, 0.04f, depth + 0.02f), 1f);

            Solid(cols, "ShopShelf", new Vector3(cx, floorY + top * 0.5f, z), new Vector3(w, top, depth));

            // 价签条单独一个材质，让每层有一条连续的亮线
            float[] levels = { 0.30f, 0.62f, 0.94f, 1.26f };
            for (int side = -1; side <= 1; side += 2)
            {
                for (int lv = 0; lv < levels.Length; lv++)
                {
                    float y = floorY + levels[lv];

                    // 层板用灰白钢板，不用 counterTop（0.86 的白）：
                    // 四层白板连在一起会被读成"四级台阶"，而不是货架。
                    kit.Use(m.shopPanel);
                    kit.Box(new Vector3(cx, y, z + side * depth * 0.26f),
                            new Vector3(w - 0.10f, 0.028f, depth * 0.44f), 1f);

                    // 价签条：白色塑料导轨，不发光（发光会被读成灯管）
                    kit.Use(m.counterTop);
                    kit.Box(new Vector3(cx, y - 0.014f, z + side * (depth * 0.5f - 0.008f)),
                            new Vector3(w - 0.14f, 0.062f, 0.014f), 1f);

                    // 每隔半米一张价签（贴图的 4×2 卡纸，任意裁切都像一张标签）
                    kit.Use(m.priceTag);
                    for (float px = cx - (w - 0.55f) * 0.5f; px <= cx + (w - 0.55f) * 0.5f; px += 0.62f)
                    {
                        kit.Plate(new Vector3(px, y - 0.016f, z + side * (depth * 0.5f + 0.002f)),
                                  new Vector3(0.135f, 0.05f, 0.008f), 0.135f,
                                  new Vector3(0f, 0f, side));
                    }

                    ProductRow(kit, m, rng, cx, w, y + 0.014f, z, side, depth);
                }
            }
        }

        /// <summary>包装贴图的「米/张」：约 10 公分一张标签，和真实罐/瓶的正面差不多大。</summary>
        private const float LabelTile = 0.105f;

        /// <summary>一层货架上摆商品：靠外一排给正面的眼睛看，靠里一排补满进深。</summary>
        private static void ProductRow(MeshKit kit, MatSet m, System.Random rng,
                                       float cx, float w, float y, float z, int side, float depth)
        {
            float half = (w - 0.46f) * 0.5f;
            for (int row = 0; row < 2; row++)
            {
                float rowZ = z + side * depth * (row == 0 ? 0.365f : 0.150f);

                // 后排垫一层 5 公分高的白色台阶：真实货架就是「后高前低」，
                // 平铺两排时从正面看只看得见一排，第二排全被吃掉。
                float baseY = y;
                if (row == 1)
                {
                    kit.Use(m.shopPanel);
                    kit.Box(new Vector3(cx, y + 0.025f, rowZ),
                            new Vector3(w - 0.14f, 0.05f, 0.14f), 1f);
                    baseY = y + 0.05f;
                }

                float x = cx - half;
                while (x < cx + half)
                {
                    // 一个 SKU 连续摆 2~4 件：真实货架从来不是随机配色
                    int kind = rng.Next(5);
                    Material pm = m.product[rng.Next(m.product.Length)];
                    int run = 2 + rng.Next(3);
                    float unit = kind == 2 ? 0.086f : kind == 3 ? 0.080f : 0.074f;
                    float gap = rng.NextDouble() < 0.5 ? 0.012f : 0.006f;

                    for (int k = 0; k < run && x < cx + half; k++)
                    {
                        // 缺货：整组缺比随机缺更像真的（一种商品卖光了）
                        if (row == 1 && k == 0 && rng.NextDouble() < 0.10) break;

                        float h = Mathf.Lerp(0.88f, 1.12f, (float)rng.NextDouble());
                        // 后排略矮一点，避免高瓶子顶到上一层板
                        if (row == 1) h *= 0.94f;
                        ProductAt(kit, m, kind, new Vector3(x + unit * 0.5f, baseY, rowZ), pm, h);
                        x += unit + gap;
                    }
                    x += 0.022f;
                }
            }
        }

        /// <summary>一件商品。kind: 0 易拉罐 / 1 瓶子 / 2 纸盒 / 3 立式袋 / 4 玻璃罐。</summary>
        private static void ProductAt(MeshKit kit, MatSet m, int kind, Vector3 at, Material label, float scale)
        {
            switch (kind)
            {
                case 0:  // 易拉罐：罐身 + 上下铝圈
                {
                    float r = 0.032f, h = 0.118f * scale;
                    kit.Use(label);
                    kit.Cylinder(at, r, h, 12, LabelTile, false);
                    kit.Use(m.metal);
                    kit.Cylinder(at + Vector3.up * (h - 0.004f), r * 1.02f, 0.005f, 12, 0.30f);
                    kit.Cylinder(at, r * 1.03f, 0.006f, 12, 0.30f, false);
                    break;
                }
                case 1:  // 瓶子：瓶身 + 收窄的颈 + 铝盖
                {
                    float r = 0.031f, body = 0.135f * scale, neck = 0.042f;
                    kit.Use(label);
                    kit.Cylinder(at, r, body, 10, LabelTile, false);
                    kit.Cylinder(at + Vector3.up * body, r * 0.62f, neck, 10, LabelTile, false);
                    kit.Use(m.shopAlu);
                    kit.Cylinder(at + Vector3.up * (body + neck), r * 0.70f, 0.022f, 10, 0.12f);
                    break;
                }
                case 2:  // 纸盒（利乐包）：盒身 + 顶部收口
                {
                    float bw = 0.070f, bh = 0.165f * scale, bd = 0.062f;
                    kit.Use(label);
                    kit.Box(at + new Vector3(0f, bh * 0.5f, 0f), new Vector3(bw, bh, bd), LabelTile);
                    // 顶部折口也用印刷面：整排白盖子会让货架读成"一排油漆罐"
                    kit.Box(at + new Vector3(0f, bh + 0.008f, 0f), new Vector3(bw * 0.66f, 0.016f, bd * 0.60f), LabelTile);
                    break;
                }
                case 3:  // 立式袋：袋身 + 顶部封边 + 底部折边
                {
                    float bw = 0.068f, bh = 0.150f * scale, bd = 0.048f;
                    kit.Use(label);
                    kit.Box(at + new Vector3(0f, bh * 0.5f, 0f), new Vector3(bw, bh, bd), LabelTile);
                    kit.Use(m.shopPanel);
                    kit.Box(at + new Vector3(0f, bh + 0.006f, 0f), new Vector3(bw * 1.06f, 0.014f, bd * 0.42f), 0.10f);
                    kit.Box(at + new Vector3(0f, 0.006f, 0f), new Vector3(bw * 0.98f, 0.012f, bd * 1.10f), 0.10f);
                    break;
                }
                default: // 玻璃罐：罐身 + 拧盖
                {
                    float r = 0.036f, h = 0.105f * scale;
                    kit.Use(label);
                    kit.Cylinder(at, r, h, 10, LabelTile, false);
                    // 拧盖用金属色（原来是白色，一排白盖子把整层读成油漆罐）
                    kit.Use(m.metal);
                    kit.Cylinder(at + Vector3.up * h, r * 1.00f, 0.024f, 10, 0.10f);
                    kit.Use(m.shopAlu);
                    kit.Cylinder(at + Vector3.up * (h + 0.024f), r * 0.96f, 0.008f, 10, 0.10f);
                    break;
                }
            }
        }

        /// <summary>后墙货架：三层，靠着墙，不参与碰撞（人已经走不到它后面）。</summary>
        private static void WallShelves(MeshKit kit, MatSet m, System.Random rng,
                                        float x0, float x1, float z, float floorY, Transform cols)
        {
            float w = x1 - x0;
            if (w < 1.2f) return;
            float cx = (x0 + x1) * 0.5f;

            kit.Use(m.shopPanel);
            kit.Box(new Vector3(cx, floorY + 0.35f, z), new Vector3(w, 0.70f, 0.34f), 1.2f);
            kit.Use(m.metal);
            kit.Box(new Vector3(cx, floorY + 0.71f, z), new Vector3(w, 0.03f, 0.36f), 1f);
            Solid(cols, "ShopShelf", new Vector3(cx, floorY + 0.35f, z), new Vector3(w, 0.70f, 0.34f));

            float[] levels = { 0.32f, 0.66f, 1.00f };
            for (int lv = 0; lv < levels.Length; lv++)
            {
                float y = floorY + levels[lv];
                kit.Use(m.counterTop);
                kit.Box(new Vector3(cx, y, z), new Vector3(w - 0.08f, 0.035f, 0.40f), 1f);

                // 靠墙那排：分两排摆，前面一排给眼睛、后面一排补进深
                for (int row = 0; row < 2; row++)
                {
                    float rowZ = z + (row == 0 ? 0.13f : 0.02f);
                    float x = cx - (w - 0.42f) * 0.5f;
                    while (x < cx + (w - 0.42f) * 0.5f)
                    {
                        int kind = rng.Next(5);
                        Material pm = m.product[rng.Next(m.product.Length)];
                        int run = 2 + rng.Next(3);
                        float unit = kind == 2 ? 0.086f : kind == 3 ? 0.080f : 0.074f;
                        for (int k = 0; k < run && x < cx + (w - 0.42f) * 0.5f; k++)
                        {
                            if (row == 1 && rng.NextDouble() < 0.12) break;
                            float h = Mathf.Lerp(0.86f, 1.10f, (float)rng.NextDouble());
                            ProductAt(kit, m, kind, new Vector3(x + unit * 0.5f, y + 0.018f, rowZ), pm, h);
                            x += unit + 0.008f;
                        }
                        x += 0.025f;
                    }
                }
            }
        }

        /// <summary>
        /// 入口的蔬果台：木箱 + 斜展示面 + 成堆的果子。
        /// 果子是按 3 个一组同色码放的 —— 随机撒色会变成彩纸屑。
        /// </summary>
        private static void ProduceIsland(MeshKit kit, MatSet m, System.Random rng,
                                          float xa, float xb, float z, float floorY, Transform cols)
        {
            float w = xb - xa;
            if (w < 0.8f) return;
            float cx = (xa + xb) * 0.5f;
            // 台面压到 0.36：老鼠眼高只有 0.54，原来 0.52 的台子把果子全挡在沿后面，
            // 从街上看就是两只棕箱子。现在果子露在沿口之上，一眼能看出是蔬果。
            const float h = 0.36f, d = 1.02f;

            kit.Use(m.shopWood);
            kit.Box(new Vector3(cx, floorY + h * 0.5f, z), new Vector3(w, h, d), 1.2f);
            Solid(cols, "ShopProduce", new Vector3(cx, floorY + h * 0.5f, z), new Vector3(w, h, d));

            kit.Use(m.shopWood);
            // 前挡板只做 10 公分高的踢脚：原来 18 公分高，正好把果子挡在沿口后面，
            // 从街上只看得见一排空木箱。
            kit.Box(new Vector3(cx, floorY + h + 0.05f, z - d * 0.5f + 0.045f), new Vector3(w, 0.10f, 0.05f), 1f);
            kit.Box(new Vector3(cx, floorY + h + 0.05f, z + d * 0.5f - 0.045f), new Vector3(w, 0.10f, 0.05f), 1f);

            kit.Use(m.counterTop);
            kit.Box(new Vector3(cx, floorY + h + 0.02f, z), new Vector3(w - 0.08f, 0.03f, d - 0.10f), 1f);

            // 分格竖板：把一条长台子切成几个「菜格」，同格同一种货
            kit.Use(m.shopWood);
            const float step = 0.62f;
            int bins = Mathf.Max(1, Mathf.RoundToInt((w - 0.16f) / step));
            for (int b = 1; b < bins; b++)
            {
                float bx = Mathf.Lerp(xa + 0.10f, xb - 0.10f, b / (float)bins);
                kit.Box(new Vector3(bx, floorY + h + 0.10f, z), new Vector3(0.035f, 0.20f, d - 0.10f), 1f);
            }

            // ── 果菜：椭球，一堆一堆地码（方块果子近看就是彩纸屑）──
            int kind = rng.Next(m.fruit.Length);
            for (int b = 0; b < bins; b++)
            {
                float bx0 = Mathf.Lerp(xa + 0.10f, xb - 0.10f, b / (float)bins);
                float bx1 = Mathf.Lerp(xa + 0.10f, xb - 0.10f, (b + 1) / (float)bins);
                kind = rng.Next(m.fruit.Length);
                kit.Use(m.fruit[kind]);

                int slots = Mathf.Max(1, Mathf.FloorToInt((bx1 - bx0 - 0.06f) / 0.085f));
                for (int c = 0; c < slots; c++)
                {
                    for (int r = 0; r < 3; r++)
                    {
                        float s = Mathf.Lerp(0.040f, 0.056f, (float)rng.NextDouble());
                        float fx = Mathf.Lerp(bx0 + 0.05f, bx1 - 0.05f, (c + 0.5f) / slots);
                        float fz = z + (r - 1f) * 0.26f;
                        float fy = floorY + h + 0.055f + s * 0.9f;
                        if (r == 2) fy += 0.02f;
                        kit.Ellipsoid(new Vector3(fx, fy, fz), new Vector3(s, s * 0.88f, s * 1.02f), 8, 5, 0.14f);
                        // 上层压一颗，堆出「满出来」的高度
                        if (rng.NextDouble() < 0.42)
                        {
                            float s2 = s * 0.86f;
                            kit.Ellipsoid(new Vector3(fx + 0.012f, fy + s * 1.55f, fz),
                                          new Vector3(s2, s2 * 0.88f, s2 * 1.02f), 8, 5, 0.14f);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 店内吊牌：两面都贴同样的图（正面给进店的人，背面给往回走的人），
        /// 上面两根细吊杆挂到天花板。
        /// </summary>
        private static void HangingBoard(MeshKit kit, MatSet m, Material face,
                                         float cx, float z, float y, float w, float h,
                                         float facingZ, float ceilY)
        {
            kit.Use(m.shopPanel);
            kit.Box(new Vector3(cx, y, z), new Vector3(w + 0.10f, h + 0.10f, 0.07f), 1f);

            float hw = w * 0.5f, hh = h * 0.5f;
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 nn = new Vector3(0f, 0f, facingZ * s);
                Vector3 c = new Vector3(cx, y, z) + nn * 0.045f;
                // 注意叉乘顺序：Cross(nn, up) 得到的"右"方向和站着看这块牌子的人的右手一致。
                // 写成 Cross(up, nn) 会让两面都左右翻 —— 招牌上的字会变成镜像。
                Vector3 r = Vector3.Cross(nn, Vector3.up);

                kit.Use(face);
                kit.QuadUv(c - r * hw - Vector3.up * hh, c + r * hw - Vector3.up * hh,
                           c + r * hw + Vector3.up * hh, c - r * hw + Vector3.up * hh,
                           new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f),
                           nn);
            }

            kit.Use(m.metal);
            float rodTop = ceilY - 0.02f;
            float rodH = Mathf.Max(0.05f, rodTop - (y + hh));
            kit.Box(new Vector3(cx - w * 0.34f, y + hh + rodH * 0.5f, z), new Vector3(0.03f, rodH, 0.03f), 1f);
            kit.Box(new Vector3(cx + w * 0.34f, y + hh + rodH * 0.5f, z), new Vector3(0.03f, rodH, 0.03f), 1f);
        }

        /// <summary>绿色搪瓷吊灯：三层递减的方盒近似灯罩，底面一块发光片。</summary>
        private static void PendantLamp(MeshKit kit, MatSet m, Vector3 p, float ceilY)
        {
            float top = p.y + 0.16f;
            kit.Use(m.metal);
            kit.Box(new Vector3(p.x, (top + ceilY) * 0.5f, p.z),
                    new Vector3(0.02f, Mathf.Max(0.05f, ceilY - top), 0.02f), 1f);

            kit.Use(m.shopGreen);
            kit.Box(new Vector3(p.x, p.y + 0.12f, p.z), new Vector3(0.48f, 0.09f, 0.48f), 1f);
            kit.Box(new Vector3(p.x, p.y + 0.045f, p.z), new Vector3(0.40f, 0.07f, 0.40f), 1f);

            kit.Use(m.shopLight);
            kit.Quad(new Vector3(p.x - 0.17f, p.y, p.z - 0.17f),
                     new Vector3(p.x + 0.17f, p.y, p.z - 0.17f),
                     new Vector3(p.x + 0.17f, p.y, p.z + 0.17f),
                     new Vector3(p.x - 0.17f, p.y, p.z + 0.17f),
                     1f, Vector3.down);
        }

        /// <summary>室内点光。没有阴影：四盏带阴影的点光在 WebGL 上的开销不值得。</summary>
        private static void ShopLights(Transform cols, Vector3 pos, Color color, float intensity, float range)
        {
            var go = new GameObject("ShopLight");
            go.transform.position = pos;
            go.transform.SetParent(cols, true);

            var lamp = go.AddComponent<Light>();
            lamp.type = LightType.Point;
            lamp.color = color;
            lamp.intensity = intensity;
            lamp.range = range;
            lamp.shadows = LightShadows.None;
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
                House(kit, m, colRoot, rng, cuts[i], cuts[i + 1], frontZ, facing, backRow, i);
            }
        }

        private static void House(MeshKit kit, MatSet m, Transform colRoot, System.Random rng,
                                  float x0, float x1, float frontZ, int facing, bool backRow, int index = 0)
        {
            // 防 z-fighting（两个面完全重合时，GPU 每帧随机挑一个画 → 走动时墙面闪烁、花纹乱跳）：
            // 相邻两栋楼的勒脚 / 檐口会左右各伸出几公分互相叠住，正面又在同一个平面上。
            // 隔一栋往外多推 1.2 厘米，相邻两栋就永远不共面。
            float zf = (index & 1) * 0.012f;
            float w = x1 - x0;
            float cx = (x0 + x1) * 0.5f;

            int floors = backRow ? 2 + rng.Next(2) : 2 + rng.Next(3);
            float groundH = backRow ? 3.4f : 3.9f;
            float floorH = backRow ? 3.0f : 3.15f;
            float depth = (backRow ? 9f : 10f) + (float)rng.NextDouble() * 3.2f;
            float H = groundH + (floors - 1) * floorH + 0.42f;

            float zBack = frontZ - facing * depth;
            float zc = (frontZ + zBack) * 0.5f;
            // 南排 A 的楼背朝后巷，进深各不相同：记下每栋的后墙，后巷人行道沿着它铺。
            if (!backRow && facing == 1 && Mathf.Approximately(frontZ, SouthFront))
            {
                AlleyBacks.Add(new Vector3(x0, x1, zBack));
            }
            Vector3 outN = new Vector3(0f, 0f, facing);
            Material wall = PickWall(m, rng, backRow);

            // 店面那一层要做成「真房间」：玻璃后面不能是一块背板，得看得出进深。
            // 所以楼体拆成「楼上实体 + 一层只剩三面墙」，一层的后墙/地面/天花由 ShopShell 补。
            // 临街的全部是铺面（统一透明玻璃幕墙）；后巷那一排是住宅，仍是砖墙 + 木门。
            bool shop = !backRow;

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
            // 原来勒脚的背面正好落在 zBack，和背立面那块墙完全重合 —— 后巷里每面后墙
            // 最下面 60 公分（正好是老鼠的视线高度）都在闪。现在前后都比墙面多凸出几公分。
            kit.Use(m.granite);
            float plinthFront = frontZ + facing * (0.07f + zf);
            float plinthBack = zBack - facing * (0.07f + zf);
            float plinthZ = (plinthFront + plinthBack) * 0.5f;
            float plinthDepth = Mathf.Abs(plinthFront - plinthBack);
            if (shop)
            {
                kit.Box(new Vector3(x0 + 0.28f, 0.30f, plinthZ),
                        new Vector3(0.62f, 0.60f, plinthDepth), 2.2f);
                kit.Box(new Vector3(x1 - 0.28f, 0.30f, plinthZ),
                        new Vector3(0.62f, 0.60f, plinthDepth), 2.2f);
                // 正面那条勒脚要在门口断开，等 FacadeFront 算出门的位置再画（见下面 ⑥ 之后）。
            }
            else
            {
                kit.Box(new Vector3(cx, 0.30f, plinthZ),
                        new Vector3(w + 0.07f + zf * 2f, 0.60f, plinthDepth), 2.2f);
            }

            // ② 檐口
            // 檐口同理：背面原来贴着后墙最上面 32 公分，相邻两栋同高时正面、底面也重合。
            kit.Use(m.trim);
            float corniceFront = frontZ + facing * (0.20f + zf);
            float corniceBack = zBack - facing * (0.10f + zf);
            kit.Box(new Vector3(cx, H - 0.16f - zf, (corniceFront + corniceBack) * 0.5f),
                    new Vector3(w + 0.30f + zf * 2f, 0.32f, Mathf.Abs(corniceFront - corniceBack)), 1.6f);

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
            _door = default;
            _fixtures.Clear();
            FacadeFront(kit, m, rng, wall, x0, x1, frontZ, facing, groundH, floorH, floors, H, shop, inBack, zf);

            // 店面正面的勒脚：门口断开一道，门落到地面上（原来整条 60 公分高的石台横在门底下，
            // 门是「画在勒脚上面的」—— 老鼠只有 34 公分高，看着是门，其实是一堵墙）。
            if (shop)
            {
                kit.Use(m.granite);
                float pz = frontZ + facing * 0.20f;
                if (_door.Valid)
                {
                    float gl = _door.X - _door.Width * 0.5f - 0.03f;
                    float gr = _door.X + _door.Width * 0.5f + 0.03f;
                    if (gl - x0 > 0.05f)
                        kit.Box(new Vector3((x0 + gl) * 0.5f, 0.30f, pz), new Vector3(gl - x0, 0.60f, 0.66f), 2.2f);
                    if (x1 - gr > 0.05f)
                        kit.Box(new Vector3((gr + x1) * 0.5f, 0.30f, pz), new Vector3(x1 - gr, 0.60f, 0.66f), 2.2f);
                }
                else
                {
                    kit.Box(new Vector3(cx, 0.30f, pz), new Vector3(w, 0.60f, 0.66f), 2.2f);
                }
            }
            FacadeSide(kit, m, rng, wall, x0, zBack, frontZ, H, groundH, floorH, floors, -1, zf);
            FacadeSide(kit, m, rng, wall, x1, zBack, frontZ, H, groundH, floorH, floors, 1, zf);
            FacadeBack(kit, m, rng, wall, x0, x1, zBack, facing, groundH, floorH, floors, H, zf);

            // ⑦ 落水管
            kit.Use(m.metal);
            kit.Cylinder(new Vector3(x0 + 0.24f, 0.6f, frontZ + facing * 0.09f), 0.07f, H - 0.7f, 6, 1f);
            kit.Cylinder(new Vector3(x1 - 0.24f, 0.6f, frontZ + facing * 0.09f), 0.07f, H - 0.7f, 6, 1f);

            // ⑧ 碰撞
            if (shop && _door.Valid)
            {
                StoreColliders(colRoot, x0, x1, frontZ, zBack, facing, groundH, H, inFront, inBack);
                return;
            }

            var col = new GameObject("House");
            col.transform.SetParent(colRoot, false);
            col.transform.position = new Vector3(cx, H * 0.5f, zc);
            col.AddComponent<BoxCollider>().size = new Vector3(w, H, depth);
        }

        /// <summary>
        /// 临街铺面的碰撞：不再是一整块实心盒子，而是「楼上实体 + 一层四面墙 + 地板 + 店里的家具」，
        /// 门口留出门洞。门洞本身由 SRBuild 生成的门扇（有碰撞）挡着 —— 只有被选中的店才会开。
        /// 同时把这间店登记进 Stores，供 SRBuild / SRStore 使用。
        /// </summary>
        private static void StoreColliders(Transform colRoot, float x0, float x1, float frontZ, float zBack,
                                           int facing, float groundH, float H, float inFront, float inBack)
        {
            const float t = ShopInnerWall;
            float w = x1 - x0;
            float cx = (x0 + x1) * 0.5f;
            float depth = Mathf.Abs(frontZ - zBack);
            float zc = (frontZ + zBack) * 0.5f;

            var col = new GameObject("StoreHouse");
            col.transform.SetParent(colRoot, false);
            Transform p = col.transform;

            // 楼上整块（翻不进去）
            Solid(p, "Up", new Vector3(cx, (H + groundH) * 0.5f, zc), new Vector3(w, H - groundH, depth));
            // 一层：两侧墙 + 后墙（后墙连同立面那 36 公分一起算）
            // 侧墙要和视觉网格一样往里让 ShopShellInset，否则看不到的那 3 公分就是「老鼠能钻进墙里」。
            const float eps = ShopShellInset;
            Solid(p, "W", new Vector3(x0 + eps + t * 0.5f, groundH * 0.5f, zc), new Vector3(t, groundH, depth));
            Solid(p, "E", new Vector3(x1 - eps - t * 0.5f, groundH * 0.5f, zc), new Vector3(t, groundH, depth));
            float backD = Mathf.Abs(inBack - zBack);
            Solid(p, "Back", new Vector3(cx, groundH * 0.5f, (inBack + zBack) * 0.5f), new Vector3(w, groundH, backD));

            // 正面：玻璃幕墙那一层（立面到店内墙面 36 公分），门口留洞，门上一道门楣
            float fz = (frontZ + inFront) * 0.5f;
            float fd = Mathf.Abs(frontZ - inFront);
            float dl = _door.X - _door.Width * 0.5f;
            float dr = _door.X + _door.Width * 0.5f;
            float doorTop = _door.Bottom + _door.Height;
            if (dl - x0 > 0.05f)
                Solid(p, "FrontW", new Vector3((x0 + dl) * 0.5f, groundH * 0.5f, fz), new Vector3(dl - x0, groundH, fd));
            if (x1 - dr > 0.05f)
                Solid(p, "FrontE", new Vector3((dr + x1) * 0.5f, groundH * 0.5f, fz), new Vector3(x1 - dr, groundH, fd));
            Solid(p, "Lintel", new Vector3(_door.X, (doorTop + groundH) * 0.5f, fz), new Vector3(dr - dl, groundH - doorTop, fd));

            // 地板：整栋楼一层 + 门口伸出去的那一段门槛（勒脚断口里，0.53 米）
            Solid(p, "Floor", new Vector3(cx, ShopFloorY - 0.25f, zc), new Vector3(w, 0.5f, depth));
            float zOut = frontZ + facing * 0.53f;
            Solid(p, "Threshold", new Vector3(_door.X, ShopFloorY - 0.25f, (frontZ + zOut) * 0.5f),
                  new Vector3(dr - dl + 0.06f, 0.5f, Mathf.Abs(zOut - frontZ)));

            // 店里的家具：货架 / 柜台 / 橱窗展台。进得去的店，里面的东西也必须真的挡人。
            foreach ((Vector3 c, Vector3 s) in _fixtures) Solid(p, "Fixture", c, s);

            float rz0 = Mathf.Min(inFront, inBack), rz1 = Mathf.Max(inFront, inBack);
            Stores.Add(new StoreSpec
            {
                DoorCenter = new Vector3(_door.X, ShopFloorY, _door.PlaneZ),
                DoorWidth = _door.Width,
                DoorHeight = _door.Height,
                Facing = facing,
                Center = new Vector3(cx, ShopFloorY, (inFront + inBack) * 0.5f),
                RoomMin = new Vector3(x0 + t, 0f, rz0),
                RoomMax = new Vector3(x1 - t, groundH, rz1),
                AutoDoor = false,
            });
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
                                        float groundH, float floorH, int floors, float H, bool shop, float inBack,
                                        float zf)
        {
            Vector3 outN = new Vector3(0f, 0f, facing);
            // 相邻两栋的墙垛恰好是同一块矩形：A 的是 [x1-0.5, x1]，B 的是 [x0, x0+0.5]，
            // 而 x0(B) == x1(A)、frontZ 又是同一个数 —— 两块面完全共面、同朝向，
            // 深度值一模一样，整条街每隔一栋就有一条 50 公分宽、11 米高的面在闪。
            // 隔一栋把整个正立面（连窗户、玻璃门、门洞）一起往外推 1.2 厘米，从此不共面。
            frontZ += facing * zf;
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
                                       float zBack, float frontZ, float H, float groundH, float floorH, int floors, int side,
                                       float zf)
        {
            Vector3 outN = new Vector3(side, 0f, 0f);
            // 和正立面同理：相邻两栋的侧立面是同一条 x 上的两块面，一起往外让 zf。
            xWall += side * zf;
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
                                       float groundH, float floorH, int floors, float H, float zf)
        {
            Vector3 outN = new Vector3(0f, 0f, -facing);
            // 后巷那排进深偶尔完全相同，后墙就会贴在同一张 z 上 —— 同样往外让 zf。
            zBack += outN.z * zf;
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
            // 内墙厚度：原来 0.30，和外面那层立面 / 楼体外壳叠得太多（叠住的面在闪），减半到 0.15。
            // StoreColliders 的侧墙碰撞用同一个数（ShopInnerWall），看到的墙和挡人的墙对得上。
            const float t = ShopInnerWall;
            float w = x1 - x0;
            float d = Mathf.Abs(zFront - zBack);
            if (d < 2f || w < 2f) return;
            float zc = (zBack + zFront) * 0.5f;
            float inwardSign = -facing;                 // 从门脸往屋里走的 z 方向

            // 墙：近白乳胶漆（参考图那种亮白店面）。
            // 店内只有四盏无阴影点光，墙角和货架背面靠实时照明一定是死黑，
            // 所以三个表面都带 0.1~0.2 的自发光托底 —— 看着像"灯全开着"。
            // 防 z-fighting（第二处，也是最难看的一处）：
            // 左右侧墙的外表面原来正好落在 x0 / x1 上 —— 和 FacadeSide 那张「零厚度侧立面」
            // 完全共面。两个面深度值一模一样，GPU 每帧按各自的插值误差随机挑一个画，
            // 于是整面一层山墙会一块块闪，斑块边界还会随视角抖动。
            // 让 3 公分：外表面退到立面背后，永远不可能再共面（也避开了楼体外壳的 x0+0.02），
            // 房间只窄 6 公分，进去看不出来。
            const float eps = ShopShellInset;
            float ix0 = x0 + t + eps;      // 店里真正看得见的左右墙面
            float ix1 = x1 - t - eps;

            kit.Use(m.shopWallWhite);
            kit.Box(new Vector3(x0 + eps + t * 0.5f, groundH * 0.5f, zc), new Vector3(t, groundH, d), 2f);
            kit.Box(new Vector3(x1 - eps - t * 0.5f, groundH * 0.5f, zc), new Vector3(t, groundH, d), 2f);
            kit.Box(new Vector3((x0 + x1) * 0.5f, groundH * 0.5f, zBack - facing * t * 0.5f),
                    new Vector3(w - t * 2f, groundH, t), 2f);

            // 地：浅灰亮面砖。tile=1.2 让砖缝每 1.2 米一道，走近能看出是砖不是塑料板。
            // 高度 0.175 而不是 0.03：人行道面在 0.16，原来店内地板比街面低 13 公分，
            // 一进门有个坑，而且从街上往里看先看到的是街道的石板，店里的砖根本露不出来。
            kit.Use(m.shopFloorGloss);
            kit.Quad(new Vector3(ix0, 0.175f, zBack), new Vector3(ix1, 0.175f, zBack),
                     new Vector3(ix1, 0.175f, zFront), new Vector3(ix0, 0.175f, zFront), 1.2f, Vector3.up);

            kit.Use(m.shopCeilWhite);
            kit.Quad(new Vector3(ix0, groundH - 0.02f, zBack), new Vector3(ix1, groundH - 0.02f, zBack),
                     new Vector3(ix1, groundH - 0.02f, zFront), new Vector3(ix0, groundH - 0.02f, zFront),
                     2f, Vector3.down);

            float cx = (x0 + x1) * 0.5f;

            // 结构梁：白色平顶没有梁就是一块无限大的白板，抬头没有尺度感。
            kit.Use(m.shopPanel);
            int bays = Mathf.Max(2, Mathf.RoundToInt(d / 2.3f));
            for (int i = 1; i < bays; i++)
            {
                float z = Mathf.Lerp(zFront, zBack, i / (float)bays);
                kit.Box(new Vector3(cx, groundH - 0.10f, z), new Vector3(ix1 - ix0, 0.20f, 0.14f), 2f);
            }

            // 灯带：沿 X 通长（货架和过道也都是沿 X 走的，灯要顺着过道压下来）。
            // 每一条下面再贴一张柔光斑，假装亮面地砖在反灯。
            int strips = Mathf.Max(3, Mathf.RoundToInt(d / 2.15f));
            float stripLen = Mathf.Max(1.6f, w - 1.15f);
            for (int i = 0; i < strips; i++)
            {
                float z = Mathf.Lerp(zFront + inwardSign * 1.15f, zBack - inwardSign * 1.15f, (i + 0.5f) / strips);

                kit.Use(m.metal);
                kit.Box(new Vector3(cx, groundH - 0.075f, z), new Vector3(stripLen + 0.14f, 0.075f, 0.30f), 1f);

                kit.Use(m.shopLight);
                kit.Quad(new Vector3(cx - stripLen * 0.5f, groundH - 0.118f, z - 0.095f),
                         new Vector3(cx + stripLen * 0.5f, groundH - 0.118f, z - 0.095f),
                         new Vector3(cx + stripLen * 0.5f, groundH - 0.118f, z + 0.095f),
                         new Vector3(cx - stripLen * 0.5f, groundH - 0.118f, z + 0.095f),
                         1f, Vector3.down);

                kit.Use(m.pool);
                float pw = stripLen * 0.92f, pd = 2.3f;
                kit.QuadUv(new Vector3(cx - pw * 0.5f, 0.045f, z - pd * 0.5f),
                           new Vector3(cx + pw * 0.5f, 0.045f, z - pd * 0.5f),
                           new Vector3(cx + pw * 0.5f, 0.045f, z + pd * 0.5f),
                           new Vector3(cx - pw * 0.5f, 0.045f, z + pd * 0.5f),
                           new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f),
                           Vector3.up);
            }

            // 踢脚：只要 14 公分。参考图里的白墙靠一条细踢脚"落地"，
            // 没有它，墙和地砖会糊成同一个面。
            const float skirt = 0.14f;
            float sd = d - 0.02f;
            kit.Use(m.shopPanel);
            Frame(kit, new Vector3(ix0 + 0.01f, skirt * 0.5f, zc), Vector3.forward, Vector3.up,
                  sd, skirt, 1f, Vector3.right);
            Frame(kit, new Vector3(ix1 - 0.01f, skirt * 0.5f, zc), Vector3.forward, Vector3.up,
                  sd, skirt, 1f, Vector3.left);
            Frame(kit, new Vector3((x0 + x1) * 0.5f, skirt * 0.5f, zBack + facing * 0.01f),
                  Vector3.right, Vector3.up, w - t * 2f, skirt, 1f, new Vector3(0f, 0f, facing));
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

            int bays = Mathf.Max(2, Mathf.RoundToInt(iw / 1.9f));
            float bayW = iw / bays;
            // 门放在中间那一格：放在最边上会和邻店的隔墙糊在一起，远看就"没有门"。
            int doorBay = bays >= 3 ? bays / 2 : (rng.NextDouble() < 0.5 ? 0 : bays - 1);

            // 门的尺寸 / 位置提前算：洞口底边、铝槛、店里的橱窗展台都要给门让路。
            // 门底落在店内地坪（0.175）上 —— 以前门底在玻璃下槛 0.62 米高处，
            // 底下是一整条 60 公分的石勒脚，门看着能进、其实老鼠根本够不着。
            float doorW = Mathf.Min(1.24f, bayW - 0.32f);
            float doorX = x0 + bayW * (doorBay + 0.5f);
            float doorBottom = ShopFloorY;
            float doorH = Mathf.Min(2.16f, y1 - 0.08f - doorBottom);
            float dz = zFront - outN.z * 0.075f;            // 门扇平面（往店里退）
            float gapL = doorX - doorW * 0.5f - 0.03f;      // 勒脚 / 下槛在门口断开的两端
            float gapR = doorX + doorW * 0.5f + 0.03f;

            // 洞口四壁（底边在门口断开）
            kit.Use(m.trim);
            Frame(kit, new Vector3(x0, cy, zFront) - outN * 0.17f, outN, up, 0.34f, hh, 2f, right);
            Frame(kit, new Vector3(x1, cy, zFront) - outN * 0.17f, outN, up, 0.34f, hh, 2f, -right);
            Frame(kit, new Vector3(cx, y1, zFront) - outN * 0.17f, right, outN, iw, 0.34f, 2f, -up);
            if (gapL - x0 > 0.02f)
                Frame(kit, new Vector3((x0 + gapL) * 0.5f, y0, zFront) - outN * 0.17f, right, outN, gapL - x0, 0.34f, 2f, up);
            if (x1 - gapR > 0.02f)
                Frame(kit, new Vector3((gapR + x1) * 0.5f, y0, zFront) - outN * 0.17f, right, outN, x1 - gapR, 0.34f, 2f, up);

            // 门洞落地那一段：墙厚里的两侧立面（勒脚断口内侧）+ 门槛石 + 门里一截地砖。
            // 不补的话，从门口斜着看能直接看进墙体里。
            float revealIn = zFront - outN.z * 0.13f;       // 勒脚内表面
            float revealBack = zFront - outN.z * 0.38f;     // 店内地砖起点再往里 2 公分
            float revealZ = (revealIn + revealBack) * 0.5f;
            float revealD = Mathf.Abs(revealIn - revealBack);
            kit.Use(m.granite);
            Frame(kit, new Vector3(gapL, y0 * 0.5f, revealZ), Vector3.forward, up, revealD, y0, 1.5f, Vector3.right);
            Frame(kit, new Vector3(gapR, y0 * 0.5f, revealZ), Vector3.forward, up, revealD, y0, 1.5f, Vector3.left);
            float sillOut = zFront + outN.z * 0.53f;
            kit.Box(new Vector3(doorX, (0.10f + ShopFloorY + 0.002f) * 0.5f, (sillOut + revealIn) * 0.5f),
                    AxisSize(right, gapR - gapL, ShopFloorY + 0.002f - 0.10f, Mathf.Abs(sillOut - revealIn)), 1.5f);
            kit.Use(m.shopFloorGloss);
            kit.Quad(new Vector3(gapL, ShopFloorY + 0.001f, revealIn), new Vector3(gapR, ShopFloorY + 0.001f, revealIn),
                     new Vector3(gapR, ShopFloorY + 0.001f, revealBack), new Vector3(gapL, ShopFloorY + 0.001f, revealBack),
                     1.2f, Vector3.up);

            // 玻璃后面永远是亮着的店堂：幕墙是透明的，里面要是一块黑的，玻璃就成了一面黑镜子。
            // （以前是 74% 营业、26% 挂暗玻璃；现在统一成透明幕墙，不再有暗玻璃挡脸的铺子。）
            _openShops++;
            ShopInside(kit, m, rng, x0, x1, zFront, zBack, outN, y0, y1, doorX, doorW);

            // ── 玻璃幕墙 ─────────────────────────────────────────────────
            // 和超市/肉店的入口用同一套做法（见 GlazeSpan）：透明玻璃 + 斜向反光 + 铝框。
            // 门扇不在这里画：它是 SRBuild 生成的独立物体（SRStore），平时关着、有碰撞；
            // 被抽中的那几间店才会虚掩 / 露出缺口，让老鼠钻进去。
            float gz = zFront + outN.z * 0.015f;
            for (int i = 0; i < bays; i++)
            {
                if (i == doorBay) continue;                 // 这一格留给门扇，单独画

                float gx0 = x0 + bayW * i + 0.025f;
                float gx1 = x0 + bayW * (i + 1) - 0.025f;

                kit.Use(m.shopGlass);
                Panel(kit, gx0, gx1, y0 + 0.07f, y1 - 0.07f, gz, outN, 2.4f);

                // 玻璃自己不发光，没有这层反光就只是一块脏色；反光贴玻璃外 1.5 公分。
                // 每格左右镜像一次：同一张斜带在连续几格里长得一模一样，走近会看出是贴图。
                if (m.glare != null)
                {
                    kit.Use(m.glare);
                    float zg = zFront + outN.z * 0.032f;
                    bool flip = (i & 1) == 1;
                    float u0 = flip ? 1f : 0f, u1 = flip ? 0f : 1f;
                    kit.QuadUv(new Vector3(gx0, y0 + 0.12f, zg), new Vector3(gx1, y0 + 0.12f, zg),
                               new Vector3(gx1, y1 - 0.12f, zg), new Vector3(gx0, y1 - 0.12f, zg),
                               new Vector2(u0, 0f), new Vector2(u1, 0f),
                               new Vector2(u1, 1f), new Vector2(u0, 1f), outN);
                }
            }

            // 铝框：底槛 / 顶槛 / 竖梃 / 上亮子横档（框比玻璃凸出 4 公分，正面才有一条金属亮边）
            kit.Use(m.shopAlu);
            // 底槛在门口断开（否则门洞里横着一根 60 公分高的铝条）
            if (gapL - x0 > 0.02f)
                kit.Box(new Vector3((x0 + gapL) * 0.5f, y0 + 0.035f, zFront), AxisSize(right, gapL - x0, 0.07f, 0.17f), 1f);
            if (x1 - gapR > 0.02f)
                kit.Box(new Vector3((gapR + x1) * 0.5f, y0 + 0.035f, zFront), AxisSize(right, x1 - gapR, 0.07f, 0.17f), 1f);
            kit.Box(new Vector3(cx, y1 - 0.035f, zFront), AxisSize(right, iw, 0.07f, 0.17f), 1f);
            for (int i = 0; i <= bays; i++)
            {
                float mx = Mathf.Clamp(x0 + bayW * i, x0 + 0.04f, x1 - 0.04f);
                kit.Box(new Vector3(mx, cy, zFront), AxisSize(right, 0.075f, hh, 0.19f), 1f);
            }
            kit.Box(new Vector3(cx, y1 - 0.50f, zFront), AxisSize(right, iw, 0.06f, 0.17f), 1f);

            // ── 玻璃门：凹进去 7 公分。门框在这里画，门扇交给 SRBuild（见上面「玻璃幕墙」的注释）──

            // 门框：两侧立梃 + 上槛，把这一格从"幕墙"读成"门"。
            // 用深色阳极氧化铝而不是浅色：白店堂前面一根浅灰框是没有轮廓的，
            // 深框 + 不锈钢拉手 + 门槛石，才在街上一眼认出"这是门"。
            kit.Use(m.metal);
            kit.Box(new Vector3(doorX - doorW * 0.5f, doorBottom + doorH * 0.5f, zFront + outN.z * 0.045f),
                    AxisSize(right, 0.055f, doorH + 0.05f, 0.21f), 1f);
            kit.Box(new Vector3(doorX + doorW * 0.5f, doorBottom + doorH * 0.5f, zFront + outN.z * 0.045f),
                    AxisSize(right, 0.055f, doorH + 0.05f, 0.21f), 1f);
            kit.Box(new Vector3(doorX, doorBottom + doorH + 0.035f, zFront + outN.z * 0.045f),
                    AxisSize(right, doorW + 0.11f, 0.07f, 0.21f), 1f);

            // 门那一格除了门洞都得有玻璃：两侧窄条 + 门上亮子（否则门框旁边是两个透风的洞）
            float bayX0 = x0 + bayW * doorBay;
            float bayX1 = bayX0 + bayW;
            kit.Use(m.shopGlass);
            Panel(kit, bayX0 + 0.025f, doorX - doorW * 0.5f - 0.02f, y0 + 0.07f, y1 - 0.07f, gz, outN, 2.4f);
            Panel(kit, doorX + doorW * 0.5f + 0.02f, bayX1 - 0.025f, y0 + 0.07f, y1 - 0.07f, gz, outN, 2.4f);
            Panel(kit, doorX - doorW * 0.5f - 0.02f, doorX + doorW * 0.5f + 0.02f,
                  doorBottom + doorH + 0.07f, y1 - 0.07f, gz, outN, 2.4f);

            // 门扇（玻璃 + 窄框 + 下踢脚 + 推杆 + 告示牌）由 SRBuild 照这份登记生成。
            _door = new DoorInfo
            {
                Valid = true,
                X = doorX,
                Width = doorW,
                Bottom = doorBottom,
                Height = doorH,
                PlaneZ = dz,
            };

            // 门外脚垫（门槛石在上面「门洞落地」那一段，和勒脚断口一起画）
            kit.Use(m.shopMat);
            kit.Box(new Vector3(doorX, CurbHeight + 0.007f, zFront + outN.z * 0.88f),
                    AxisSize(right, doorW - 0.18f, 0.014f, 0.66f), 0.42f);

            _ = iw;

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
                                       Vector3 outN, float y0, float y1, float doorX, float doorW)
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
                // 货架板向外伸到 0.40 进深，碰撞按 0.62 算（背板 + 板子）
                _fixtures.Add((new Vector3(ux, 0.92f, backZ + outN.z * 0.12f), new Vector3(unitW - 0.12f, 1.80f, 0.60f)));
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
            // 窄铺子里 2 米长的柜台可能正好横在门后（离门 1.2 米，和橱窗展台之间只剩 13 公分），
            // 老鼠一进门就被堵死。门后留不出 0.6 米的通道就把柜台挪到店的另一头。
            {
                float c0 = counterX - 1.03f, c1 = counterX + 1.03f;
                float d0 = doorX - doorW * 0.5f, d1 = doorX + doorW * 0.5f;
                float overlap = Mathf.Max(0f, Mathf.Min(c1, d1) - Mathf.Max(c0, d0));
                if (doorW - overlap < 0.6f)
                    counterX = doorX > x0 + w * 0.5f ? x0 + 1.15f : x1 - 1.15f;
            }
            kit.Use(m.wood);
            kit.Box(new Vector3(counterX, 0.50f, counterZ), new Vector3(2.0f, 1.00f, 0.62f), 1.2f);
            _fixtures.Add((new Vector3(counterX, 0.50f, counterZ), new Vector3(2.06f, 1.04f, 0.68f)));
            kit.Use(m.trim);
            kit.Box(new Vector3(counterX, 1.02f, counterZ), new Vector3(2.06f, 0.05f, 0.68f), 1f);

            // 橱窗展台：紧贴玻璃的一排低台。
            // 没有它，透明玻璃后面只剩一间空白的白墙房间，远看就"没装修的毛坯"。
            // 原来中间固定留 1.8 米，但门不一定在正中（偶数格 / 只有两格时门偏到一边），
            // 展台会正好堵在门后。现在按门的实际位置让出一条通道（门宽 + 两边各 0.45 米）。
            // 随机数的取用顺序和以前一模一样（先按原范围算件数、每件照常取数），
            // 这样整条街其余的随机布局不会因为这里而全部变样。
            float lane0 = doorX - doorW * 0.5f - 0.45f;
            float lane1 = doorX + doorW * 0.5f + 0.45f;
            float displayZ = zFront - outN.z * 0.78f;
            for (int side = 0; side < 2; side++)
            {
                float ax0 = side == 0 ? x0 + 0.45f : x0 + w * 0.5f + 0.90f;
                float ax1 = side == 0 ? x0 + w * 0.5f - 0.90f : x1 - 0.45f;
                if (ax1 - ax0 < 0.75f) continue;

                // 让开门后通道：通道在展台的哪一边就从哪一边截掉
                float bx0 = ax0, bx1 = ax1;
                if (lane1 > bx0 && lane0 < bx1)
                {
                    if (lane0 - bx0 >= bx1 - lane1) bx1 = lane0;
                    else bx0 = lane1;
                }
                bool draw = bx1 - bx0 >= 0.5f;

                if (draw)
                {
                    kit.Use(m.shopPanel);
                    kit.Box(new Vector3((bx0 + bx1) * 0.5f, 0.46f, displayZ),
                            new Vector3(bx1 - bx0, 0.92f, 0.60f), 1.3f);
                    kit.Use(m.trim);
                    kit.Box(new Vector3((bx0 + bx1) * 0.5f, 0.94f, displayZ),
                            new Vector3(bx1 - bx0 + 0.06f, 0.05f, 0.66f), 1f);
                    _fixtures.Add((new Vector3((bx0 + bx1) * 0.5f, 0.48f, displayZ), new Vector3(bx1 - bx0 + 0.06f, 0.96f, 0.66f)));
                }

                // 台面上一排样品（沿用货架那套纯色，别把包装贴图糊到 12 厘米的盒子上）
                int n = Mathf.Clamp(Mathf.RoundToInt((ax1 - ax0) / 0.42f), 1, 6);
                for (int g = 0; g < n; g++)
                {
                    float gt = n == 1 ? 0.5f : g / (float)(n - 1);
                    float gh = 0.16f + (float)rng.NextDouble() * 0.16f;
                    // 橱窗里摆的是"商品"，用包装色板；纯色板那几个灰盒子远看像一排水泥墩
                    Material pm = m.product != null && m.product.Length > 0
                        ? m.product[rng.Next(m.product.Length)]
                        : goods[rng.Next(goods.Length)];
                    float jz = ((float)rng.NextDouble() - 0.5f) * 0.16f;
                    float gw = 0.15f + (float)rng.NextDouble() * 0.09f;
                    if (!draw) continue;

                    float gx = Mathf.Lerp(bx0 + 0.16f, bx1 - 0.16f, gt);
                    kit.Use(pm);
                    kit.Box(new Vector3(gx, 0.965f + gh * 0.5f, displayZ + jz),
                            new Vector3(gw, gh, 0.20f), 1f);
                }
            }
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
        /// <summary>
        /// 井盖位置（和 SRBuild.SewerHoleA / SewerHoleB 的 x 保持一致）。
        /// 树坑正好种在 x=16 上，会把井盖和蒸汽整个挡在树干后面 —— 一眼看过去根本不知道那儿有个入口。
        /// </summary>
        private static bool BlocksManhole(float x) => Mathf.Abs(x - 16f) < 3f || Mathf.Abs(x - 66f) < 3f;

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
                if (BlocksManhole(x)) continue;
                if (InShopFront(x, 2.2f)) continue;      // 树冠会把店门口整个盖住
                spots.Add(new Vector3(x, CurbHeight, NorthFront - 1.5f));
            }
            for (float x = XMin + 23f; x < XMax - 6f; x += TreeSpacing)
            {
                if (x > CrossX0 - 4f && x < CrossX1 + 4f) continue;
                if (BlocksManhole(x)) continue;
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
        private static int _openShops, _signIdx;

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

        /// <summary>
        /// 这个 x 是不是压在「能走进去的店」的门脸上。
        /// 门口不放长椅、报箱、垃圾桶 —— 这几样正好有 1 米高，摆在门口就是一堵墙。
        /// </summary>
        private static bool InShopFront(float x, float pad)
        {
            return (x > Market.x - pad && x < Market.y + pad)
                || (x > Butcher.x - pad && x < Butcher.y + pad);
        }

        private static void BuildProps(Transform parent, MatSet m, System.Random rng)        {
            var kit = new MeshKit();

            // 后巷的木箱和垃圾箱是实心的：挡老鼠、也挡猫的视线（SRCatBot 的视线检查认任何碰撞体）。
            // 其余街具（长椅、垃圾桶、消防栓……）仍然只是外观。
            var propCols = new GameObject("PropColliders");
            propCols.transform.SetParent(parent, false);

            for (float x = XMin + 20f; x < XMax - 10f; x += 34f)
            {
                // 长椅固定落在 x = -6 / 28 / 62 / 96，其中 28 和 62 正好压在超市和肉店的门脸上：
                // 椅背高 1 米、正对店门，玩家走到门口看到的就是「一道挡在门前的木墙」。
                // 这两处必须让开 —— 门口一平米内不放任何街具。
                if (!InShopFront(x, 1.8f)) Bench(kit, m, new Vector3(x, CurbHeight, NorthFront - 0.8f), -1);
                if (!InShopFront(x + 15f, 1.8f)) Bench(kit, m, new Vector3(x + 15f, CurbHeight, -NorthFront + 0.8f), 1);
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
                if (Free(p, 1.6f) && !InShopFront(x, 2.0f)) { NewsBox(kit, m, rng, p); NewsBox(kit, m, rng, p + new Vector3(0.52f, 0f, 0f)); }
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
                // 垃圾箱摆在北侧人行道的路缘外面（巷子地面上），背后就是人行道和楼的后墙：
                // 老鼠可以沿人行道钻到箱子后面，从巷子中间看过去被箱子整个挡住。
                float back = AlleyBackAt(x - 1.0f, x + 1.0f);
                var dp = new Vector3(x, 0.05f, back - AlleyWalkWidth - 0.6f);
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
                // 只放在两条人行道之间的巷子路面上，离路缘再留 30 公分。
                float azMin = AlleyFar + AlleyWalkWidth + 0.3f + s * 0.5f;
                float azMax = AlleyBackAt(x - s, x + s) - AlleyWalkWidth - 0.3f - s * 0.5f;
                float az = Mathf.Lerp(azMin, Mathf.Max(azMin, azMax), (float)rng.NextDouble());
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
