// @role 一键生成 Stray Rat 的 3 人联机场景与玩家预制体：小街区、合作门、3 块奶酪、出生点、网络对象。
// @calls SRGame SRRole SRMover SRRat SRCat SRCheese SRHud SRLeverGlow SRCatBot NetBootstrap NetConfig
// @tune StreetLength:float:20-60:街景背景沿 Z 方向的长度（米）

using System;
using System.Collections.Generic;
using System.IO;
using MPBlocks.Core;
using MPBlocks.Gameplay;
using MPBlocks.Sync;
using StrayRat;
using Unity.Netcode;
using Unity.Netcode.Components;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StrayRat.EditorTools
{
    /// <summary>
    /// 把 GameTwo 的猫/奶酪/街景搬进 MPBlocks 的联机框架，生成一个可玩的 1 猫 2 鼠场景。
    ///
    /// 用菜单而不是手写场景 YAML：场景由代码摆放，尺寸和引用都能在这里读、在这里改。
    /// 重复执行会覆盖 Assets/Scenes/StrayRat.unity 和 CMPlayer 预制体，NetConfig 只补字段。
    /// </summary>
    public static class SRBuild
    {
        private const string ArtRoot = "Assets/Art";
        private const string MatRoot = "Assets/Art/Materials";
        private const string PrefabDir = "Assets/Prefabs";
        private const string PlayerPrefabPath = PrefabDir + "/CMPlayer.prefab";
        private const string ScenePath = "Assets/Scenes/StrayRat.unity";
        private const string ConfigPath = "Assets/Settings/NetConfig.asset";
        private const string PrefabListPath = "Assets/DefaultNetworkPrefabs.asset";

        private const string CatModelPath = "Assets/Art/CatMouse/Models/Cat.obj";
        private const string CheeseModelPath = "Assets/Art/CatMouse/Models/Cheese.fbx";
        private const string BlockModelPath = "Assets/Art/Street/Block.fbx";
        private const string BuildingModelPath = "Assets/Art/Street/Building.fbx";
        // 整条街由 SRBlock 程序化生成（见 SRBlock.cs）。

        /// <summary>主菜单机位的看向点：店面前的人行道上空。</summary>
        public static readonly Vector3 MenuLook = new Vector3(58f, 7f, 3f);

        /// <summary>老鼠的眼高（米）。贴地看 —— 人行道 16 公分的路缘都比它膝盖高。</summary>
        public const float RatEyeHeight = 0.24f;

        /// <summary>猫的眼高（米）。只比老鼠高 7 公分，两个都还是「脚边的小动物」。</summary>
        public const float CatEyeHeight = 0.31f;

        private const string CatAlbedoPath = "Assets/Art/CatMouse/Textures/Cat_albedo.jpeg";
        private const string CatEyePath = "Assets/Art/CatMouse/Textures/Cat_albedo.png";
        private const string CheeseAlbedoPath = "Assets/Art/CatMouse/Textures/Cheese_albedo.png";
        private const string BuildingTexPath = "Assets/Art/Street/building 1.jpg";
        private const string ConcreteTexPath = "Assets/Art/Street/Concrete.png";

        /// <summary>拉杆颜色：关 = 亮橙（还微微发光，提示「来拉我」），开 = 暗橙。InteractToggle 开局按当前状态上一次色。</summary>
        private static readonly Color LeverOffColor = new Color(1.00f, 0.55f, 0.05f);
        private static readonly Color LeverOnColor = new Color(0.40f, 0.16f, 0.02f);

        /// <summary>关闭状态的微光（发光色）。只有「关」的时候亮，见 SRLeverGlow。</summary>
        private static readonly Color LeverOffGlow = new Color(1.00f, 0.48f, 0.06f);

        /// <summary>奶酪根节点离地面的高度（米）。浮动 ±6 公分时也不会啃进人行道。</summary>
        private const float CheeseLift = 0.14f;

        /// <summary>出生点离地面的高度（米）。</summary>
        private const float SpawnLift = 0.05f;

        private const string NomClipPath = "Assets/Art/CatMouse/Audio/nom.mp3";
        private const string RatRunClipPath = "Assets/Art/CatMouse/Audio/rat_running.mp3";
        private const string MeowClipPath = "Assets/Art/CatMouse/Audio/cat_meow.mp3";

        // 拉杆的两套摆法（BuildVault 算出来，WireGame 写进 SRGame）。
        private static Vector3 _leverSoloA, _leverSoloB, _leverCoopA, _leverCoopB;

        [MenuItem("Stray Rat/Build Scene (3P)", false, 1)]
        public static void Build()
        {
            EnsureFolders();

            Material groundMat = MakeMat("Ground", new Color(0.16f, 0.17f, 0.18f), ConcreteTexPath);
            Material wallMat = MakeMat("Wall", new Color(0.30f, 0.34f, 0.36f), ConcreteTexPath);
            Material crateMat = MakeMat("Crate", new Color(0.42f, 0.30f, 0.18f), null);
            Material bodyMat = MakeMat("RatBody", new Color(0.55f, 0.42f, 0.30f), null);
            Material catMat = MakeMat("CatBody", new Color(1f, 1f, 1f), CatAlbedoPath);
            Material catEyeMat = MakeMat("CatEye", new Color(0.9f, 0.85f, 0.3f), CatEyePath);
            Material cheeseMat = MakeMat("Cheese", new Color(1f, 0.85f, 0.3f), CheeseAlbedoPath);
            Material panelMat = MakeMat("DoorPanel", new Color(0.35f, 0.28f, 0.22f), null);
            Material leverMat = MakeMat("Lever", LeverOffColor, null);
            // 材质资源上先打开自发光：这样打包时 Standard 的发光变体会被保留，运行时 SRLeverGlow 才能开关它。
            leverMat.EnableKeyword("_EMISSION");
            leverMat.SetColor("_EmissionColor", LeverOffGlow);
            leverMat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            EditorUtility.SetDirty(leverMat);
            Material buildingMat = MakeMat("Building", new Color(0.75f, 0.75f, 0.75f), BuildingTexPath);
            Material blockMat = MakeMat("Block", new Color(0.7f, 0.7f, 0.7f), ConcreteTexPath);
            Material cheeseSpillMat = cheeseMat;

            GameObject playerPrefab = BuildPlayerPrefab(bodyMat, catMat, catEyeMat);
            RegisterPrefab(playerPrefab);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            SetupLighting();
            BuildGround(groundMat);
            // 整条街区（路面、人行道、连排楼房、路灯、行道树、街具）由 SRBlock 程序化生成。
            // 不再实例化 GameTwo 烘焙的那份街景：它是只有一层的薄壳，俯视就是个空盒子。
            SRBlock.Build(null);
            BuildBounds();
            GameObject doorObj = BuildVault(wallMat, panelMat, leverMat, out Interactable leverA, out Interactable leverB);
            BuildCheeses(cheeseMat, cheeseSpillMat);
            BuildSpawnPoints();
            SRCatBot catBot = BuildCatBot(catMat, catEyeMat);
            BuildMenuCamera();

            var netObj = BuildNetworkObjects(playerPrefab);
            GameObject gameObj = BuildGameObject();
            BuildHud();

            // 摆放顺序会影响 SerializedObject 的写入，场景对象都建完后再连线。
            WireVault(doorObj, leverA, leverB);
            WireGame(gameObj, leverA, leverB, catBot);

            ConfigureNetConfig(playerPrefab);
            ConfigurePrefabList(playerPrefab);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AddSceneToBuildSettings();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log("[SR] 场景已生成：" + ScenePath + "\n" +
                      "      下一步：打开它，按 Play 点「开局」，再启动另外两个实例用 -mp-client <IP> 加入。");
        }

        // ── 预制体 ─────────────────────────────────────────────────────
        private static GameObject BuildPlayerPrefab(Material bodyMat, Material catMat, Material catEyeMat)
        {
            var root = new GameObject("CMPlayer");

            // 尺寸全部按「老鼠」定：连头带身子 30 公分高。
            // CharacterController 也必须跟着缩 —— 否则「看是老鼠、碰撞是人」：
            // 鼠该钻得过去的缝它过不去，而且两个人互相看对方都是人形。
            var controller = root.AddComponent<CharacterController>();
            controller.radius = 0.11f;
            controller.height = 0.34f;
            controller.center = new Vector3(0f, 0.17f, 0f);
            controller.slopeLimit = 55f;
            // 人行道比马路高 16 公分（SRBlock.CurbHeight），抬腿余量留到 20 公分才上得去。
            controller.stepOffset = 0.20f;
            // 皮肤厚度默认 8 公分 —— 对这个身高来说是 3/4 个半径，整个人会被顶得离地 8 公分浮着走。
            // CharacterController 一般取半径的 10%。
            controller.skinWidth = 0.012f;
            controller.minMoveDistance = 0f;

            root.AddComponent<NetworkObject>();

            var sync = root.AddComponent<SyncedTransform>();
            SetEnum(sync, "authority", (int)MPAuthority.Owner);

            var role = root.AddComponent<SRRole>();
            var mover = root.AddComponent<SRMover>();
            root.AddComponent<SRRat>();
            root.AddComponent<SRCat>();

            // 老鼠身体：胶囊（默认胶囊高 2、半径 0.5，所以缩放乘二才是实际尺寸）
            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.name = "RatBody";
            UnityEngine.Object.DestroyImmediate(body.GetComponent<CapsuleCollider>());
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, 0.15f, 0f);
            body.transform.localScale = new Vector3(0.20f, 0.15f, 0.20f);
            body.GetComponent<Renderer>().sharedMaterial = bodyMat;

            // 猫身体：GameTwo 的模型，默认隐藏
            GameObject catVisual = new GameObject("CatBody");
            catVisual.transform.SetParent(root.transform, false);
            GameObject catModel = SpawnModelChild(CatModelPath, catVisual.transform);
            if (catModel != null)
            {
                AssignCatMaterials(catModel, catMat, catEyeMat);
                // 猫只比老鼠高一点（42 公分 vs 30 公分）—— 两者都还是「脚边的小动物」。
                // 用包围盒定高，别写死缩放：模型换了、单位变了都不会崩。
                FitToHeight(catModel, 0.42f);
                Bounds catB = WorldBounds(catModel);
                catModel.transform.position += Vector3.up * (-catB.min.y);
            }
            catVisual.SetActive(false);

            // 眼睛 / 相机。眼高不是常数：猫和老鼠不一样，由 SRRole 在分角色时改（见 SRMover.SetRoleEyeHeight）。
            var eye = new GameObject("Eye");
            eye.transform.SetParent(root.transform, false);
            eye.transform.localPosition = new Vector3(0f, RatEyeHeight, 0f);
            var cam = eye.AddComponent<Camera>();
            // 贴地看：近裁面再压一点，蹲在墙根时不至于把墙切掉。
            cam.nearClipPlane = 0.03f;
            cam.farClipPlane = 250f;
            // 老鼠的视野本来就宽，而且贴地时窄视角会把画面憋成一条缝。
            cam.fieldOfView = 72f;
            cam.enabled = false;
            eye.AddComponent<AudioListener>();

            SetRef(role, "ratBody", body);
            SetRef(role, "catBody", catVisual);
            SetRef(mover, "playerCamera", cam);
            SetRef(mover, "eye", eye.transform);
            SetFloat(mover, "ratEyeHeight", RatEyeHeight);
            SetFloat(mover, "catEyeHeight", CatEyeHeight);

            var catComp = root.GetComponent<SRCat>();
            var runClip = AssetDatabase.LoadAssetAtPath<AudioClip>(RatRunClipPath);
            if (runClip != null) SetRef(catComp, "footstepClip", runClip);

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
            UnityEngine.Object.DestroyImmediate(root);
            Debug.Log("[SR] 玩家预制体：" + PlayerPrefabPath);
            return saved;
        }

        private static GameObject SpawnModelChild(string path, Transform parent)
        {
            GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (asset == null)
            {
                Debug.LogWarning("[SR] 找不到模型：" + path);
                return null;
            }

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            instance.transform.SetParent(parent, false);
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;

            foreach (Collider c in instance.GetComponentsInChildren<Collider>(true))
            {
                UnityEngine.Object.DestroyImmediate(c);
            }

            return instance;
        }

        private static void AssignCatMaterials(GameObject cat, Material bodyMat, Material eyeMat)
        {
            foreach (Renderer r in cat.GetComponentsInChildren<Renderer>(true))
            {
                var mats = new Material[r.sharedMaterials.Length];
                for (int i = 0; i < mats.Length; i++) mats[i] = i == 1 ? eyeMat : bodyMat;
                r.sharedMaterials = mats;
            }
        }

        // ── 场景内容 ───────────────────────────────────────────────────
        private static void SetupLighting()
        {
            // 光照全部交给 SRDuskSetup：它同时管天空盒、太阳角度、三层环境光和雾。
            // 这里只留一行调用，避免「重新生成场景」把这套装扮冲掉、又要再手工调一次。
            SRDuskSetup.Apply(false);
        }

        private static void BuildMenuCamera()
        {
            // 场景里必须有一个「进局前」的相机。玩家预制体里的相机 spawn 后才启用，
            // 在那之前 Game 视图是 No cameras rendering，而开局按钮是 IMGUI 画的 ——
            // 没有相机连房间面板都不显示，就永远点不到开局。
            var go = new GameObject("MenuCamera");
            go.tag = "MainCamera";
            // 斜俯视全景：南边高处越过背街那一排看主街，店面在阳光里、后巷在阴影里。
            // 街道上贴地拍的机位会被店面雨棚挡住，高一点反而看得清整条街的纵深。
            go.transform.position = new Vector3(30f, 26f, -58f);
            go.transform.LookAt(new Vector3(SRBuild.MenuLook.x, SRBuild.MenuLook.y, SRBuild.MenuLook.z));

            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 60f;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 400f;
            // 必须清成天空盒：黄昏的一大半信息在天上，SolidColor 等于把天糊成一块灰板
            cam.clearFlags = CameraClearFlags.Skybox;

            go.AddComponent<AudioListener>();
            go.AddComponent<SRMenuCamera>();
        }

        private static void BuildGround(Material mat)
        {
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            // 地面是「街区之外」的兜底：铺满 600 米，把地平线交给雾。
            // 街区自身的地面（沥青、石板）由 SRBlock 铺在上面 1 厘米处。
            ground.transform.position = new Vector3(47f, 0f, -5f);
            ground.GetComponent<Renderer>().sharedMaterial = mat;
            SRDuskSetup.TuneGround();
        }

        /// <summary>世界边界：街区外面是空的，不挡一下玩家会一路跑到没地面的地方。</summary>
        private static void BuildBounds()
        {
            var root = new GameObject("Bounds");
            float cz = (SRBlock.CrossZNorth + SRBlock.CrossZSouth) * 0.5f;
            float dz = SRBlock.CrossZNorth - SRBlock.CrossZSouth;
            AddBoundary(root.transform, new Vector3(SRBlock.XMin - 0.6f, 4f, cz), new Vector3(0.6f, 8f, dz + 8f), "Bound_W");
            AddBoundary(root.transform, new Vector3(SRBlock.XMax + 0.6f, 4f, cz), new Vector3(0.6f, 8f, dz + 8f), "Bound_E");
            AddBoundary(root.transform, new Vector3((SRBlock.XMin + SRBlock.XMax) * 0.5f, 4f, SRBlock.CrossZNorth + 0.6f), new Vector3(SRBlock.XMax - SRBlock.XMin + 4f, 8f, 0.6f), "Bound_N");
            AddBoundary(root.transform, new Vector3((SRBlock.XMin + SRBlock.XMax) * 0.5f, 4f, SRBlock.CrossZSouth - 0.6f), new Vector3(SRBlock.XMax - SRBlock.XMin + 4f, 8f, 0.6f), "Bound_S");
        }

        private static void AddBoundary(Transform parent, Vector3 pos, Vector3 size, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.AddComponent<BoxCollider>().size = size;
        }

        private static GameObject BuildVault(Material wallMat, Material panelMat, Material leverMat,
            out Interactable leverA, out Interactable leverB)
        {
            // 5×5 的储物间，嵌在后巷南墙（南排 B 门口）：背面贴 z=-27 那排楼，
            // 门朝 +Z 开向后巷 —— 巷子里走过就能看见这道必须两个人一起开的门。
            // 后巷深 8 米（z -19..-27），储物间占 5 米，门前还留 3 米站人。
            Vector3 c = new Vector3(31f, 0f, -24.3f);
            const float half = 2.5f;

            Box("Vault_Back", new Vector3(c.x, 1.6f, c.z - half), new Vector3(half * 2f, 3.2f, 0.4f), wallMat);
            Box("Vault_Left", new Vector3(c.x - half, 1.6f, c.z), new Vector3(0.4f, 3.2f, half * 2f), wallMat);
            Box("Vault_Right", new Vector3(c.x + half, 1.6f, c.z), new Vector3(0.4f, 3.2f, half * 2f), wallMat);
            Box("Vault_FrontL", new Vector3(c.x - 1.7f, 1.6f, c.z + half), new Vector3(1.7f, 3.2f, 0.4f), wallMat);
            Box("Vault_FrontR", new Vector3(c.x + 1.7f, 1.6f, c.z + half), new Vector3(1.7f, 3.2f, 0.4f), wallMat);

            // 顶盖 + 压顶：没有屋顶的话，从楼上看下去又是一个敞口盒子 ——
            // 玩家最开始抱怨的就是这种「只有四面墙」的东西。
            Box("Vault_Roof", new Vector3(c.x, 3.35f, c.z),
                new Vector3(half * 2f + 0.30f, 0.30f, half * 2f + 0.30f), wallMat);
            Box("Vault_Cap", new Vector3(c.x, 3.10f, c.z + half + 0.04f),
                new Vector3(half * 2f + 0.22f, 0.22f, 0.52f), panelMat);
            Box("Vault_CapB", new Vector3(c.x - half - 0.04f, 3.10f, c.z),
                new Vector3(0.52f, 0.22f, half * 2f + 0.22f), panelMat);
            Box("Vault_CapR", new Vector3(c.x + half + 0.04f, 3.10f, c.z),
                new Vector3(0.52f, 0.22f, half * 2f + 0.22f), panelMat);

            // 门口一盏壁灯：把双人门从巷子的黑里挑出来
            Box("Vault_LampArm", new Vector3(c.x, 2.62f, c.z + half + 0.22f),
                new Vector3(0.12f, 0.12f, 0.34f), panelMat);
            var lampGo = new GameObject("Vault_LampLight");
            lampGo.transform.position = new Vector3(c.x, 2.52f, c.z + half + 0.55f);
            var lampLight = lampGo.AddComponent<Light>();
            lampLight.type = LightType.Point;
            lampLight.color = new Color(1f, 0.74f, 0.45f);
            lampLight.range = 7f;
            lampLight.intensity = 2.2f;
            lampLight.shadows = LightShadows.None;

            var door = new GameObject("Door");
            door.transform.position = new Vector3(c.x, 0f, c.z + half);
            door.AddComponent<NetworkObject>();
            door.AddComponent<CoopDoor>();
            door.AddComponent<SyncedBool>();

            GameObject panel = Box("Panel", new Vector3(0f, 1.6f, 0f), new Vector3(1.6f, 3.2f, 0.35f), panelMat);
            panel.transform.SetParent(door.transform, true);
            panel.transform.localPosition = new Vector3(0f, 1.6f, 0f);

            // 拉杆有两套摆法，两根都拉亮（2.5 秒内）门才开：
            // - 单人 / 只有一只老鼠：门前、门洞两侧（各贴着一段门墙，离墙面 0.7 米，相隔 3.4 米）；
            // - 联机且两只老鼠：储物间正面的两个外墙角（相隔约 6.2 米）。
            // 场景里先按单人摆，开局后由 SRGame 按模式挪（见 SRGame.ApplyLeverLayout）。
            float leverZ = c.z + half + 0.9f;
            _leverSoloA = SnapToSurface(new Vector3(c.x - 1.7f, 0f, leverZ), 0f);
            _leverSoloB = SnapToSurface(new Vector3(c.x + 1.7f, 0f, leverZ), 0f);
            _leverCoopA = SnapToSurface(new Vector3(c.x - half - 0.6f, 0f, c.z + half + 0.6f), 0f);
            _leverCoopB = SnapToSurface(new Vector3(c.x + half + 0.6f, 0f, c.z + half + 0.6f), 0f);
            leverA = BuildLever("Lever_A", _leverSoloA, leverMat);
            leverB = BuildLever("Lever_B", _leverSoloB, leverMat);

            return door;
        }

        private static Interactable BuildLever(string name, Vector3 position, Material mat)
        {
            var lever = new GameObject(name);
            // 先落地、再建拉杆自己的碰撞体，免得射线打到自己。
            lever.transform.position = SnapToSurface(position, 0f);
            lever.AddComponent<NetworkObject>();

            GameObject handle = Box("Handle", Vector3.zero, new Vector3(0.22f, 1.0f, 0.22f), mat);
            handle.transform.SetParent(lever.transform, false);
            handle.transform.localPosition = new Vector3(0f, 0.5f, 0f);

            var interactable = lever.AddComponent<Interactable>();
            SetString(interactable, "label", name);
            SetFloat(interactable, "maxDistance", 2.0f);

            var synced = lever.AddComponent<SyncedBool>();
            SetString(synced, "label", name + "On");

            var toggle = lever.AddComponent<InteractToggle>();
            SetString(toggle, "label", name);
            SetRef(toggle, "interactable", interactable);
            SetRef(toggle, "state", synced);
            SetRef(toggle, "targetRenderer", handle.GetComponent<Renderer>());
            SetColor(toggle, "offColor", LeverOffColor);
            SetColor(toggle, "onColor", LeverOnColor);

            var glow = lever.AddComponent<SRLeverGlow>();
            SetRef(glow, "state", synced);
            SetRef(glow, "targetRenderer", handle.GetComponent<Renderer>());
            SetColor(glow, "glowColor", LeverOffGlow);

            return interactable;
        }

        private static void BuildCheeses(Material cheeseMat, Material spill)
        {
            Vector3[] spots =
            {
                new Vector3(12f, 0.20f, -6.4f),     // 主街南侧店门前的人行道上
                new Vector3(72f, 0.10f, -23f),      // 后巷东段（只有老鼠会往那儿走）
                new Vector3(31f, 0.10f, -24.3f),    // 储物间里（要两人开门）
            };

            for (int i = 0; i < spots.Length; i++)
            {
                var cheese = new GameObject("Cheese_" + (i + 1));
                // 按实际地面落点摆，再抬 CheeseLift —— 手填的 y 跟不上人行道 / 石板的真实高度。
                cheese.transform.position = SnapToSurface(spots[i], CheeseLift);
                cheese.AddComponent<NetworkObject>();
                cheese.AddComponent<SRCheese>();

                GameObject visual = SpawnModelChild(CheeseModelPath, cheese.transform);
                if (visual != null)
                {
                    // 这块 FBX 导进来是「竖着站」的：厚度方向是 X、三角面躺在 YZ 平面里，
                    // 包围盒 0.15 x 0.34 x 0.23 —— 又高又窄，像一片立起来的三角板。
                    // 绕 Z 轴转 90°，厚度转到竖直方向，它才是一块平躺的奶酪。
                    visual.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                    // 转完以后「高」就是厚度：11 公分厚，摊开约 26 x 18 公分。
                    FitToHeight(visual, 0.11f);
                    ApplyMaterial(visual, cheeseMat);

                    // 模型的轴心不一定在脚底，缩完之后按包围盒把底面压到奶酪位置，
                    // 再抬起 5 公分：楔形奶酪的底不是完整平面，紧贴地面时斜边会啃进石板里。
                    Bounds b = WorldBounds(visual);
                    visual.transform.position += Vector3.up * (cheese.transform.position.y - b.min.y + 0.05f);
                }
                else
                {
                    GameObject cube = Box("Visual", Vector3.zero, new Vector3(0.26f, 0.11f, 0.18f), cheeseMat);
                    cube.transform.SetParent(cheese.transform, false);
                }

                // 光点压在奶酪上方一点：老鼠眼高只有 24 公分，灯吊太高就只剩一团悬在空中的亮斑。
                var glow = new GameObject("Glow");
                glow.transform.SetParent(cheese.transform, false);
                glow.transform.localPosition = new Vector3(0f, 0.19f, 0f);
                var lamp = glow.AddComponent<Light>();
                lamp.type = LightType.Point;
                lamp.range = 3.0f;
                lamp.intensity = 1.6f;
                lamp.color = new Color(1f, 0.85f, 0.35f);
            }
        }

        private static void BuildSpawnPoints()
        {
            // 三个出生点分别落在主街西段、路口、以及那块通往后巷的庭院里 —— 开局就散开
            MakeSpawn("SpawnPoint_1", new Vector3(-8f, 0.2f, -1.5f));
            MakeSpawn("SpawnPoint_2", new Vector3(52f, 0.2f, -1.5f));
            MakeSpawn("SpawnPoint_3", new Vector3(31f, 0.2f, -13f));
        }

        private static void MakeSpawn(string name, Vector3 position)
        {
            var go = new GameObject(name);
            go.transform.position = SnapToSurface(position, SpawnLift);
            go.AddComponent<PlayerSpawnPoint>();
        }

        private static void BuildCrates(Material mat)
        {
            // 全部避开了两栋楼的实际占地（x∈[±3.63, ±9.5] ∩ z∈[-2.5, 6.5]）——
            // 早先有两只箱子正好落在楼体内部，玩家既看不见也用不上。
            Vector3[] spots =
            {
                new Vector3(-2.6f, 0.4f, -4.0f), new Vector3(2.6f, 0.4f, -6.5f),
                new Vector3(-2.6f, 0.4f, 1.5f), new Vector3(2.6f, 0.4f, 3.5f),
                new Vector3(-2.8f, 0.4f, 7.6f), new Vector3(7.5f, 0.4f, -8.5f),
            };

            foreach (Vector3 spot in spots)
            {
                Box("Crate", spot, new Vector3(1.2f, 0.8f, 1.2f), mat);
            }
        }

        private static GameObject BuildNetworkObjects(GameObject playerPrefab)
        {
            var nmGo = new GameObject("NetworkManager");
            var nm = nmGo.AddComponent<NetworkManager>();
            var transport = nmGo.AddComponent<UnityTransport>();

            if (nm.NetworkConfig == null) nm.NetworkConfig = new NetworkConfig();
            nm.NetworkConfig.NetworkTransport = transport;
            ConfigureNetworkManager(nm);

            Debug.Log("[SR] NetworkManager 已建立，传输层用 UnityTransport（默认 7777）");

            var net = new GameObject("Net");
            var bootstrap = net.AddComponent<NetBootstrap>();
            var config = AssetDatabase.LoadAssetAtPath<NetConfig>(ConfigPath);
            SetRef(bootstrap, "config", config);
            SetBool(bootstrap, "createNetworkManagerIfMissing", true);
            SetBool(bootstrap, "autoStart", true);
            SetBool(bootstrap, "hostOnPlayInEditor", false); // 交给 HUD 的「开局」按钮
            net.AddComponent<MPBlocks.Diagnostics.NetDiag>();
            net.AddComponent<MPBlocks.Diagnostics.LatencySimulator>();

            return net;
        }

        /// <summary>把 DefaultNetworkPrefabs 挂到 NetworkManager 上，否则玩家物体在网络上注册不到。</summary>
        private static void ConfigureNetworkManager(NetworkManager nm)
        {
            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(PrefabListPath);
            if (list == null)
            {
                Debug.LogWarning("[SR] 找不到 DefaultNetworkPrefabs.asset：玩家预制体将无法被服务器生成。");
                return;
            }

            var so = new SerializedObject(nm);
            so.Update();

            var prefabs = so.FindProperty("NetworkConfig.Prefabs.NetworkPrefabsLists");
            if (prefabs == null)
            {
                Debug.LogWarning("[SR] 找不到 NetworkConfig.Prefabs.NetworkPrefabsLists 字段，请在 Inspector 里手动挂上预制体列表。");
                return;
            }

            prefabs.arraySize = 1;
            prefabs.GetArrayElementAtIndex(0).objectReferenceValue = list;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static GameObject BuildGameObject()
        {
            var go = new GameObject("Game");
            go.AddComponent<NetworkObject>();
            var game = go.AddComponent<SRGame>();

            // 房主当鼠 A：三个人进房时顺序是 房主=鼠A、客人1=鼠B、客人2=猫。
            // 想让房主当猫就勾 true（此时顺序反过来：房主=猫）。
            SetBool(game, "hostPlaysCat", false);
            // 被抓之后当 12 秒鬼魂：够它飘到奶酪旁边、给活着的同伴报一次点，也给了猫追第二只的时间。
            SetFloat(game, "ghostSeconds", 12f);
            SetFloat(game, "restartSeconds", 8f);

            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(NomClipPath);
            if (clip != null) SetRef(game, "cheeseClip", clip);

            return go;
        }

        private static void BuildHud()
        {
            var hud = new GameObject("HUD");
            hud.AddComponent<SRHud>();
        }

        // ── 连线 ───────────────────────────────────────────────────────
        private static void WireVault(GameObject door, Interactable leverA, Interactable leverB)
        {
            var coop = door.GetComponent<CoopDoor>();
            var isOpen = door.GetComponent<SyncedBool>();
            SetString(isOpen, "label", "DoorOpen");

            SetRef(coop, "isOpen", isOpen);
            SetInt(coop, "requiredLevers", 2);
            SetFloat(coop, "windowSeconds", 2.5f);
            SetBool(coop, "resetLeversOnTimeout", true);
            SetFloat(coop, "slideSeconds", 0.6f);

            var panel = door.transform.Find("Panel");
            if (panel != null) SetRef(coop, "doorPanel", panel);

            var so = new SerializedObject(coop);
            var levers = so.FindProperty("levers");
            levers.arraySize = 2;
            levers.GetArrayElementAtIndex(0).objectReferenceValue = leverA;
            levers.GetArrayElementAtIndex(1).objectReferenceValue = leverB;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void WireGame(GameObject game, Interactable leverA, Interactable leverB, SRCatBot catBot)
        {
            var sr = game.GetComponent<SRGame>();
            SetFloat(sr, "respawnSeconds", 2f);

            if (catBot != null) SetRef(sr, "catBot", catBot);
            if (leverA != null) SetRef(sr, "leverA", leverA.transform);
            if (leverB != null) SetRef(sr, "leverB", leverB.transform);
            SetVector3(sr, "leverSoloA", _leverSoloA);
            SetVector3(sr, "leverSoloB", _leverSoloB);
            SetVector3(sr, "leverCoopA", _leverCoopA);
            SetVector3(sr, "leverCoopB", _leverCoopB);
        }

        /// <summary>
        /// 单人模式的猫 bot：和玩家猫同一个模型、同样 42 公分高；沿后巷、贴着储物间门前来回走。
        /// 场景里默认隐藏，单人开局时 SRGame 才打开它。
        /// </summary>
        private static SRCatBot BuildCatBot(Material catMat, Material catEyeMat)
        {
            var root = new GameObject("CatBot");

            // 路线：后巷里、储物间门前那条 1.3 米宽的过道（z -20.3），x 27 → 60。
            // 起点在储物间西边，终点过了横街；两头都避开了后巷的垃圾箱。
            Vector3 a = SnapToSurface(new Vector3(27f, 0f, -20.3f), 0f);
            Vector3 b = SnapToSurface(new Vector3(60f, 0f, -20.3f), 0f);
            root.transform.position = a;
            root.transform.rotation = Quaternion.LookRotation(new Vector3(b.x - a.x, 0f, b.z - a.z).normalized);

            GameObject model = SpawnModelChild(CatModelPath, root.transform);
            if (model != null)
            {
                AssignCatMaterials(model, catMat, catEyeMat);
                FitToHeight(model, 0.42f);
                Bounds mb = WorldBounds(model);
                model.transform.position += Vector3.up * (root.transform.position.y - mb.min.y);
            }
            else
            {
                GameObject box = Box("Visual", Vector3.zero, new Vector3(0.22f, 0.30f, 0.50f), catMat);
                UnityEngine.Object.DestroyImmediate(box.GetComponent<Collider>());
                box.transform.SetParent(root.transform, false);
                box.transform.localPosition = new Vector3(0f, 0.15f, 0f);
            }

            var source = root.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.minDistance = 2f;
            source.maxDistance = 25f;
            source.rolloffMode = AudioRolloffMode.Linear;
            var meow = AssetDatabase.LoadAssetAtPath<AudioClip>(MeowClipPath);
            if (meow != null) source.clip = meow;

            var bot = root.AddComponent<SRCatBot>();
            SetRef(bot, "meow", source);
            var so = new SerializedObject(bot);
            var route = so.FindProperty("route");
            route.arraySize = 2;
            route.GetArrayElementAtIndex(0).vector3Value = a;
            route.GetArrayElementAtIndex(1).vector3Value = b;
            so.ApplyModifiedPropertiesWithoutUndo();

            root.SetActive(false);
            return bot;
        }

        private static void ConfigureNetConfig(GameObject playerPrefab)
        {
            var config = AssetDatabase.LoadAssetAtPath<NetConfig>(ConfigPath);
            if (config == null)
            {
                Debug.LogError("[SR] 找不到 " + ConfigPath + "，请先让 MPBlocks 生成一次模板工程。");
                return;
            }

            var so = new SerializedObject(config);
            so.FindProperty("maxPlayers").intValue = 3;
            so.FindProperty("gameId").stringValue = "stray-rat";
            so.FindProperty("playerPrefab").objectReferenceValue = playerPrefab;
            so.FindProperty("playerMovement").intValue = 0;
            so.FindProperty("scoreboardPrefab").objectReferenceValue = null;
            so.FindProperty("characterRoster").objectReferenceValue = null;
            var spawnables = so.FindProperty("spawnablePrefabs");
            if (spawnables != null) spawnables.arraySize = 0;
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(config);
            Debug.Log("[SR] NetConfig 已更新：maxPlayers=3，gameId=stray-rat，playerPrefab=CMPlayer");
        }

        private static void ConfigurePrefabList(GameObject playerPrefab)
        {
            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(PrefabListPath);
            if (list == null)
            {
                Debug.LogWarning("[SR] 找不到 DefaultNetworkPrefabs.asset，玩家预制体需要在 NetworkManager 上手动注册。");
                return;
            }

            bool present = false;
            foreach (NetworkPrefab entry in list.PrefabList)
            {
                if (entry != null && entry.Prefab == playerPrefab) present = true;
            }

            if (!present)
            {
                list.Add(new NetworkPrefab { Prefab = playerPrefab });
                EditorUtility.SetDirty(list);
                Debug.Log("[SR] 已把 CMPlayer 注册进 DefaultNetworkPrefabs");
            }
        }

        private static void AddSceneToBuildSettings()
        {
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            foreach (var s in scenes)
            {
                if (s.path == ScenePath) return;
            }

            scenes.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        private static void RegisterPrefab(GameObject prefab) => ConfigurePrefabList(prefab);

        // ── 小工具 ─────────────────────────────────────────────────────
        private static void EnsureFolders()
        {
            foreach (string dir in new[] { ArtRoot, MatRoot, PrefabDir, "Assets/Scenes", "Assets/Settings" })
            {
                if (AssetDatabase.IsValidFolder(dir)) continue;

                string parent = Path.GetDirectoryName(dir)?.Replace('\\', '/');
                string leaf = Path.GetFileName(dir);
                if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent)) EnsureFolders();
                AssetDatabase.CreateFolder(parent, leaf);
            }
        }

        private static Material MakeMat(string name, Color color, string texturePath)
        {
            string path = MatRoot + "/" + name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(mat, path);
            }

            mat.color = color;
            if (!string.IsNullOrEmpty(texturePath))
            {
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
                if (tex != null) mat.mainTexture = tex;
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static GameObject Box(string name, Vector3 position, Vector3 size, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.position = position;
            go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        private static void ApplyMaterial(GameObject root, Material mat)
        {
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                var mats = new Material[r.sharedMaterials.Length];
                for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                r.sharedMaterials = mats;
            }
        }

        private static void AddMeshColliders(GameObject root)
        {
            foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;

                var mc = r.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mf.sharedMesh;
            }
        }

        /// <summary>等比缩放到最大水平边 = target，并记录原始尺寸。</summary>
        private static void FitToSize(GameObject go, float target)
        {
            Bounds b = WorldBounds(go);
            float size = Mathf.Max(b.size.x, b.size.z);
            if (size <= 0.001f) return;

            go.transform.localScale *= target / size;
        }

        private static void FitToHeight(GameObject go, float target)
        {
            Bounds b = WorldBounds(go);
            if (b.size.y <= 0.001f) return;

            go.transform.localScale *= target / b.size.y;
        }

        /// <summary>把模型摆到 position，并让它的包围盒底面正好落在 position.y 上。</summary>
        private static void GroundAndPlace(GameObject go, Vector3 position, float yaw)
        {
            // 注意：这里必须是「相对位移」。早先写成 position.y - b.min.y 的绝对赋值，
            // 读到的是刚刚已经被抬起来之后的包围盒，于是把第一次修正原样抵消掉 ——
            // 楼会有一半埋在地下，而 XZ 看起来完全正常，很难发现。
            Bounds b = WorldBounds(go);
            go.transform.position = new Vector3(
                position.x,
                go.transform.position.y + (position.y - b.min.y),
                position.z);

            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

            // 绕 Y 轴转不会改变高度范围，但模型轴心不在中心时仍可能差一点，再校一次。
            b = WorldBounds(go);
            go.transform.position += Vector3.up * (position.y - b.min.y);
        }

        private static Bounds WorldBounds(GameObject go)
        {
            var renderers = go.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return new Bounds(go.transform.position, Vector3.zero);

            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
            return b;
        }

        private static void SetRef(UnityEngine.Object target, string field, UnityEngine.Object value)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(field);
            if (prop == null)
            {
                Debug.LogWarning("[SR] 字段不存在：" + target.GetType().Name + "." + field);
                return;
            }

            prop.objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetFloat(UnityEngine.Object target, string field, float value)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(field);
            if (prop == null) return;
            prop.floatValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetInt(UnityEngine.Object target, string field, int value)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(field);
            if (prop == null)
            {
                Debug.LogWarning("[SR] 字段不存在：" + target.GetType().Name + "." + field);
                return;
            }

            prop.intValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetBool(UnityEngine.Object target, string field, bool value)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(field);
            if (prop == null) return;
            prop.boolValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetString(UnityEngine.Object target, string field, string value)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(field);
            if (prop == null) return;
            prop.stringValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetVector3(UnityEngine.Object target, string field, Vector3 value)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(field);
            if (prop == null)
            {
                Debug.LogWarning("[SR] 字段不存在：" + target.GetType().Name + "." + field);
                return;
            }

            prop.vector3Value = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetColor(UnityEngine.Object target, string field, Color value)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(field);
            if (prop == null)
            {
                Debug.LogWarning("[SR] 字段不存在：" + target.GetType().Name + "." + field);
                return;
            }

            prop.colorValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// 从 p 正上方往下打一条射线，把 y 换成「最高的那块朝上的地面 + lift」。
        /// 只认非触发器、法线朝上的面；打不到就保留原来的 y。
        /// 射线起点固定在 0.8 米：高于所有路面/人行道，又低于储物间屋顶。
        /// </summary>
        private static Vector3 SnapToSurface(Vector3 p, float lift)
        {
            Physics.SyncTransforms();

            var origin = new Vector3(p.x, 0.8f, p.z);
            RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, 2f, ~0, QueryTriggerInteraction.Ignore);

            bool found = false;
            float best = float.NegativeInfinity;
            foreach (RaycastHit hit in hits)
            {
                if (hit.normal.y < 0.7f) continue;
                if (hit.point.y > best) { best = hit.point.y; found = true; }
            }

            if (!found)
            {
                Debug.LogWarning("[SR] 落地失败，保留原高度：" + p);
                return p;
            }

            return new Vector3(p.x, best + lift, p.z);
        }

        private static void SetEnum(UnityEngine.Object target, string field, int value)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(field);
            if (prop == null) return;
            prop.enumValueIndex = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
