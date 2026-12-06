// @role 一键生成 Stray Rat 的 3 人联机场景与玩家预制体：小街区、合作门、3 块奶酪、出生点、网络对象。
// @calls SRGame SRRole SRMover SRRat SRCat SRCheese SRHud SRLeverGlow SRCatBot SRLevelDirector SRMouseHole SRFridge SRRatAnim NetBootstrap NetConfig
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
using UnityEditor.Animations;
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

        // 带骨骼、带一段跑动循环的老鼠（从 rat-animated/source/RAT.zip 里解出来的）。
        private const string RatModelPath = "Assets/Art/rat-animated/source/RAT.fbx";
        // 只有一个 "Run" 状态的 Animator 控制器：RAT.fbx 的 clip 是 Generic（不是 legacy），
        // 塞不进 Animation 组件，只能走 Animator。
        private const string RatControllerPath = "Assets/Art/rat-animated/RatRun.controller";
        private const string RatColPath = "Assets/Art/rat-animated/textures/Rat_COL.png";
        private const string RatNrmPath = "Assets/Art/rat-animated/textures/Rat_NRM.png";
        /// <summary>模型导进来鼻子朝 +X；转这么多度让它朝 +Z（角色的前方）。如果在游戏里看到老鼠倒着跑，改成 90。</summary>
        private const float RatModelYaw = -90f;
        /// <summary>老鼠从鼻尖到尾巴尖的长度（米）。身子约占 6 成，所以身长 ≈ 0.3 米，和碰撞胶囊对得上。</summary>
        private const float RatModelLength = 0.48f;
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

        /// <summary>拉杆颜色：关 = 亮紫（还发一点暖光，提示「来拉我」），开 = 暗紫。InteractToggle 开局按当前状态上一次色。</summary>
        // 颜色取自 b5149dc「change lever colors」里在场景上手调的紫色 —— 写在这里，重建场景才不会被冲掉。
        private static readonly Color LeverOffColor = new Color(0.79597867f, 0.20188677f, 1.00f);
        private static readonly Color LeverOnColor = new Color(0.29693106f, 0.069668874f, 0.3886792f);

        /// <summary>关闭状态的微光（发光色）。只有「关」的时候亮，见 SRLeverGlow。</summary>
        private static readonly Color LeverOffGlow = new Color(1.00f, 0.8842658f, 0.51886785f);

        /// <summary>
        /// 奶酪根节点离地面的高度（米）。根节点 = 奶酪的**底面**，所以这里只留 3 毫米：
        /// 贴地能透一点光，又不至于陷进石板。以前是 0.14（再叠 0.05 的对齐余量 = 浮空 19 公分），
        /// 从老鼠的 24 公分眼高看过去，那是一块悬在半空的黄板子。
        /// </summary>
        private const float CheeseLift = 0.003f;

        /// <summary>出生点离地面的高度（米）。</summary>
        private const float SpawnLift = 0.05f;

        private const string NomClipPath = "Assets/Art/CatMouse/Audio/nom.mp3";
        private const string RatRunClipPath = "Assets/Art/CatMouse/Audio/rat_running.mp3";
        private const string MeowClipPath = "Assets/Art/CatMouse/Audio/cat_meow.mp3";

        // ── 单人关卡 ──
        // 奶酪的 levelMask：第 i 位 = 单人第 i 关（街区 0..2、冰箱 3..5），第 6 位 = 联机。
        private const int L1 = 1 << 0, L2 = 1 << 1, L3 = 1 << 2, F1 = 1 << 3, F2 = 1 << 4, F3 = 1 << 5, MP = 1 << 6;
        // 联机后几回合才加进来的奶酪点（SRGame.MultiplayerExtraBit）
        private const int MPX = 1 << 7;
        /// <summary>联机每回合都上场的两块额外奶酪（SRGame.BonusCheeseBit）：两只老鼠的出生点旁边各一块。</summary>
        private const int MPB = 1 << 8;

        /// <summary>冰箱灰盒建在街区东边很远的地方（相机远裁面 250 米，街区里看不见它）。</summary>
        private static readonly Vector3 FridgeOrigin = new Vector3(600f, 0f, 0f);

        /// <summary>后巷东头的老鼠洞：洞口贴在南排 B 的背墙（z = -27）上。</summary>
        private static readonly Vector3 MouseHolePos = new Vector3(108f, 0f, -27f);

        // ── 下水道 ──
        // 主街路面下面 3 米，一条东西向的排水管廊。两个井盖分别在东西两头，
        // 奶酪窝在中间偏北的凹室里 —— 于是「捡到奶酪 → 下井 → 走一段 → 存好 → 再上来」是一整条路线。
        private const float SewerFloorY = -3.0f;
        private const float SewerCeilY = -1.05f;
        private const float SewerInnerHalf = 2.6f;
        private const float SewerXMin = 5f;
        private const float SewerXMax = 77f;
        private const float SewerStashX = 41f;
        private const string SewerWaterPath = "Assets/Art/Water/SewerWater.png";
        private const string SewerLoopPath = "Assets/Audio/Sewer_WaterLoop.wav";
        private const string SewerDripPath = "Assets/Audio/Sewer_Drip.wav";
        private const string SteamTexPath = "Assets/Art/Block/Tex/steam2.png";

        /// <summary>两个井盖的 XZ：一个在西段（靠近奶酪 1），一个在东段（靠近后巷）。</summary>
        private static readonly Vector2 SewerHoleA = new Vector2(16f, 1.8f);
        private static readonly Vector2 SewerHoleB = new Vector2(66f, -1.8f);

        // 两道「要两根拉杆才开」的门后面（储物间 / 老鼠洞闸门）能放奶酪的点（BuildGateFood 算出来，WireGame 写进 SRGame）。
        private static Vector3[] _gateCheeseSpots = new Vector3[0];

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

            // 下水道：湿混凝土、更暗的地面、锈铁，以及一层半透明的水。
            Material sewerWallMat = MakeMat("SewerWall", new Color(0.19f, 0.21f, 0.20f), ConcreteTexPath);
            Material sewerFloorMat = MakeMat("SewerFloor", new Color(0.10f, 0.11f, 0.10f), ConcreteTexPath);
            Material sewerMetalMat = MakeMat("SewerMetal", new Color(0.17f, 0.18f, 0.19f), null);
            Material sewerWaterMat = MakeWaterMat("SewerWater", SewerWaterPath);

            EnsureRatModelImport();
            GameObject playerPrefab = BuildPlayerPrefab(bodyMat, catMat, catEyeMat, cheeseMat);
            RegisterPrefab(playerPrefab);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            SetupLighting();
            BuildGround(groundMat);
            // 整条街区（路面、人行道、连排楼房、路灯、行道树、街具）由 SRBlock 程序化生成。
            // 不再实例化 GameTwo 烘焙的那份街景：它是只有一层的薄壳，俯视就是个空盒子。
            SRBlock.Build(null);
            BuildAutoDoors();
            BuildStores();
            BuildShopFood();
            BuildBounds();
            BuildSewer(sewerWallMat, sewerFloorMat, sewerMetalMat, sewerWaterMat, cheeseMat);
            GameObject doorObj = BuildVault(wallMat, panelMat, leverMat, out Interactable leverA, out Interactable leverB);
            GameObject gateObj = BuildMouseHole(wallMat, panelMat, leverMat, out Interactable leverC, out Interactable leverD);
            BuildGateFood();
            BuildFridge();
            BuildCheeses(cheeseMat, cheeseSpillMat);
            BuildSpawnPoints();
            BuildCatBots(catMat, catEyeMat);
            BuildMenuCamera();

            var netObj = BuildNetworkObjects(playerPrefab);
            GameObject gameObj = BuildGameObject();
            BuildHud();

            // 摆放顺序会影响 SerializedObject 的写入，场景对象都建完后再连线。
            WireVault(doorObj, leverA, leverB);
            WireCoopDoor(gateObj, "GateOpen", leverC, leverD, new Vector3(0f, 1.1f, 0f));
            WireGame(gameObj, leverA, leverB);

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
        private static GameObject BuildPlayerPrefab(Material bodyMat, Material catMat, Material catEyeMat,
            Material cheeseMat)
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

            // 老鼠身体：rat-animated 的骨骼模型 + 跑动循环；找不到模型时退回原来的胶囊。
            GameObject body = BuildRatBody(root.transform, bodyMat);

            // 猫身体：GameTwo 的静态模型 + 程序化生成的 4 根腿骨（Cat.obj 本身没有骨骼），默认隐藏
            GameObject catVisual = BuildCatBody(root.transform, catMat, catEyeMat);
            catVisual.SetActive(false);

            // 叼在嘴边的奶酪：只在别人的屏幕上出现 —— 自己的第一人称看不到自己，
            // 所以「我手上有货」这件事交给 HUD 的文字提示。
            GameObject carryVisual = SpawnModelChild(CheeseModelPath, root.transform);
            if (carryVisual != null)
            {
                carryVisual.name = "CarryCheese";
                carryVisual.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                FitToHeight(carryVisual, 0.10f);
                ApplyMaterial(carryVisual, cheeseMat);
                carryVisual.transform.localPosition = new Vector3(0f, 0.17f, 0.19f);
                carryVisual.SetActive(false);
            }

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
            SetRef(role, "carryVisual", carryVisual);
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

        /// <summary>
        /// RAT.fbx 的导入设置：保持 Generic rig（它的 clip 不是 legacy，改 Legacy 也不会变）、
        /// 唯一那段动画设成循环；法线贴图标成 Normal map。设置没变就不重新导入。
        /// </summary>
        private static void EnsureRatModelImport()
        {
            var normal = AssetImporter.GetAtPath(RatNrmPath) as TextureImporter;
            if (normal != null && normal.textureType != TextureImporterType.NormalMap)
            {
                normal.textureType = TextureImporterType.NormalMap;
                normal.SaveAndReimport();
            }

            var model = AssetImporter.GetAtPath(RatModelPath) as ModelImporter;
            if (model == null)
            {
                Debug.LogWarning("[SR] 找不到 " + RatModelPath + "（RAT.zip 解压了吗？）—— 老鼠先用胶囊。");
                return;
            }

            bool dirty = false;

            // 不要改成 Legacy：这个 FBX 的 skinning 只能按 Generic 导入，
            // 强制 Legacy 后 clip.legacy 仍然是 false，模型根也不会长出 Animation 组件。
            if (model.animationType != ModelImporterAnimationType.Generic)
            {
                model.animationType = ModelImporterAnimationType.Generic;
                dirty = true;
            }
            if (model.materialImportMode != ModelImporterMaterialImportMode.None)
            {
                model.materialImportMode = ModelImporterMaterialImportMode.None;   // 材质由下面 BuildRatBody 给
                dirty = true;
            }

            // avatarSetup 默认是 NoAvatar：没有 Avatar，Generic 的 clip 一根骨头都驱动不了，
            // 表现就是「模型在、腿不动」。必须让导入器按这份骨骼建一个。
            if (model.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel)
            {
                model.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                dirty = true;
            }

            // 循环只能写在 clipAnimations 上：只在内存里改 AnimationClip.wrapMode 保存不下来，
            // 下次导入又变成「播一次就定在最后一帧」。
            bool looped = model.clipAnimations != null && model.clipAnimations.Length > 0;
            if (looped)
            {
                foreach (ModelImporterClipAnimation c in model.clipAnimations)
                {
                    if (!c.loopTime || c.wrapMode != WrapMode.Loop) { looped = false; break; }
                }
            }
            if (!looped)
            {
                ModelImporterClipAnimation[] clips = model.defaultClipAnimations;
                if (clips != null && clips.Length > 0)
                {
                    foreach (ModelImporterClipAnimation clip in clips)
                    {
                        clip.loopTime = true;
                        clip.wrapMode = WrapMode.Loop;
                    }
                    model.clipAnimations = clips;
                    dirty = true;
                }
            }

            if (dirty) model.SaveAndReimport();
        }

        /// <summary>从模型文件里按名字取一段动画。</summary>
        private static AnimationClip FindClip(string modelPath, string clipName)
        {
            foreach (UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(modelPath))
            {
                if (o is AnimationClip clip && clip.name == clipName) return clip;
            }
            // 叫别的名字也行，只要不是 Unity 自动生成的 __preview__ 预览剪辑。
            foreach (UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(modelPath))
            {
                if (o is AnimationClip clip && !clip.name.StartsWith("__preview__")) return clip;
            }
            return null;
        }

        /// <summary>从模型文件里取导入器生成的 Avatar（Generic rig 的动画靠它驱动骨骼）。</summary>
        private static Avatar FindAvatar(string modelPath)
        {
            foreach (UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(modelPath))
            {
                if (o is Avatar avatar) return avatar;
            }
            return null;
        }

        /// <summary>
        /// 生成/刷新那个只有一个 "Run" 状态的控制器。重复执行时先清空旧状态，
        /// 免得每跑一次 SRBuild 就多叠一份。
        /// </summary>
        private static RuntimeAnimatorController EnsureRatController(AnimationClip clip)
        {
            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(RatControllerPath);
            if (controller == null)
            {
                controller = AnimatorController.CreateAnimatorControllerAtPath(RatControllerPath);
            }
            if (controller == null)
            {
                Debug.LogWarning("[SR] 建不出 AnimatorController：" + RatControllerPath);
                return null;
            }

            AnimatorStateMachine sm = controller.layers[0].stateMachine;
            ChildAnimatorState[] old = sm.states;
            for (int i = old.Length - 1; i >= 0; i--)
            {
                sm.RemoveState(old[i].state);
            }

            AnimatorState state = sm.AddState("Run");
            state.motion = clip;
            state.speed = 1f;
            sm.defaultState = state;

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            return controller;
        }

        private static GameObject BuildRatBody(Transform parent, Material fallbackMat)
        {
            var body = new GameObject("RatBody");
            body.transform.SetParent(parent, false);

            GameObject model = SpawnModelChild(RatModelPath, body.transform);
            if (model == null)
            {
                // 胶囊（默认胶囊高 2、半径 0.5，所以缩放乘二才是实际尺寸）
                GameObject capsule = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                capsule.name = "Capsule";
                UnityEngine.Object.DestroyImmediate(capsule.GetComponent<CapsuleCollider>());
                capsule.transform.SetParent(body.transform, false);
                capsule.transform.localPosition = new Vector3(0f, 0.15f, 0f);
                capsule.transform.localScale = new Vector3(0.20f, 0.15f, 0.20f);
                capsule.GetComponent<Renderer>().sharedMaterial = fallbackMat;
                return body;
            }

            Material ratMat = MakeMat("RatModel", Color.white, RatColPath);
            var nrm = AssetDatabase.LoadAssetAtPath<Texture2D>(RatNrmPath);
            if (nrm != null)
            {
                ratMat.SetTexture("_BumpMap", nrm);
                ratMat.EnableKeyword("_NORMALMAP");
            }
            ratMat.SetFloat("_Glossiness", 0.25f);
            EditorUtility.SetDirty(ratMat);
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                // 导入时关了材质，槽位可能是 0 个：至少给一个。
                int slots = Mathf.Max(1, r.sharedMaterials.Length);
                var mats = new Material[slots];
                for (int i = 0; i < slots; i++) mats[i] = ratMat;
                r.sharedMaterials = mats;
            }

            foreach (SkinnedMeshRenderer smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                // 第一人称贴地走，包围盒小，别让它在镜头边缘被提前剔掉。
                smr.updateWhenOffscreen = true;
            }

            // 接上 RAT.fbx 自带的跑动循环（13 根骨骼）。clip 是 Generic，只能走 Animator；
            // SRRatAnim 拿到 Animator 后会按实际移动速度调 speed，站住就停回第一帧。
            AnimationClip runClip = FindClip(RatModelPath, "Scene");
            if (runClip != null)
            {
                RuntimeAnimatorController controller = EnsureRatController(runClip);
                if (controller != null)
                {
                    Animator animator = model.GetComponent<Animator>();
                    if (animator == null) animator = model.AddComponent<Animator>();
                    animator.avatar = FindAvatar(RatModelPath);
                    animator.runtimeAnimatorController = controller;
                    animator.applyRootMotion = false;
                    // 老鼠很小，相机一转就可能落在视锥外被剔除 —— 常驻动画更稳。
                    animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                }
            }
            else
            {
                Debug.LogWarning("[SR] RAT.fbx 里没找到名为 Scene 的动画，老鼠会是个不会动的小雕像。");
            }

            // 朝向 → 按长度定大小 → 水平居中 → 脚底贴地。
            model.transform.localRotation = Quaternion.Euler(0f, RatModelYaw, 0f);
            Bounds b = WorldBounds(model);
            float span = Mathf.Max(b.size.x, b.size.z);
            if (span > 0.001f) model.transform.localScale *= RatModelLength / span;
            b = WorldBounds(model);
            Vector3 origin = body.transform.position;
            model.transform.position += new Vector3(origin.x - b.center.x, origin.y - b.min.y, origin.z - b.center.z);

            body.AddComponent<SRRatAnim>();
            return body;
        }

        /// <summary>猫：实例化静态模型 → 定高贴地 → 加一套程序化腿骨。</summary>
        private static GameObject BuildCatBody(Transform parent, Material bodyMat, Material eyeMat)
        {
            var holder = new GameObject("CatBody");
            holder.transform.SetParent(parent, false);

            GameObject model = SpawnModelChild(CatModelPath, holder.transform);
            if (model == null)
            {
                Debug.LogWarning("[SR] 找不到猫模型：" + CatModelPath + " —— 猫会是个空壳。");
                return holder;
            }

            AssignCatMaterials(model, bodyMat, eyeMat);

            // 猫只比老鼠高一点（42 公分 vs 30 公分）—— 两者都还是「脚边的小动物」。
            // 用包围盒定高，别写死缩放：模型换了、单位变了都不会崩。
            FitToHeight(model, 0.42f);
            Bounds catB = WorldBounds(model);
            model.transform.position += Vector3.up * (-catB.min.y);

            RigCat(model, holder);
            return holder;
        }

        /// <summary>
        /// Cat.obj 是 203 个碎片、身体和腿连在一个连通块里的静态网格，切不出四条腿，
        /// 也没有骨骼可继承。这里按「越往下越像腿」做一次平滑蒙皮：
        /// 下方顶点按离哪个腿根最近分到 4 根骨，往上逐渐还给根骨 —— 连续的权重不会把网格撕开。
        /// </summary>
        private static void RigCat(GameObject model, GameObject holder)
        {
            MeshFilter mf = model.GetComponentInChildren<MeshFilter>(true);
            if (mf == null)
            {
                Debug.LogWarning("[SR] 猫模型上没有 MeshFilter，跳过蒙皮。");
                return;
            }

            MeshRenderer mr = mf.GetComponent<MeshRenderer>();
            Material[] mats = mr != null ? mr.sharedMaterials : null;
            Mesh source = mf.sharedMesh;
            if (source == null) return;

            // Cat.obj 的脸朝 +Z，而角色前进方向是 -Z（老鼠模型正好相反，所以它不用转）。
            // 不转的话猫会倒着跑 —— 相机在正后方看到的是它的脸。
            FaceForward180(model);

            // 顶点要读出来算权重，而且 bindposes 必须写到网格上 —— 复制一份，别污染资产。
            Mesh skinned = UnityEngine.Object.Instantiate(source);
            skinned.name = source.name + "_rigged";

            // 必须落成资产文件：预制体不能引用运行时临时对象，
            // 否则保存后 sharedMesh 会被清成 null —— 猫会站着不动，腿骨也全是空的。
            string rigPath = Path.GetDirectoryName(CatModelPath).Replace('\\', '/') + "/CatRigged.asset";
            AssetDatabase.DeleteAsset(rigPath);
            AssetDatabase.CreateAsset(skinned, rigPath);

            Vector3[] verts = skinned.vertices;
            Bounds b = skinned.bounds;

            // 腿大约占最下面 37% 的高度（量过 Cat.obj：腿到 0.15，全身 0.49）。
            float legTop = Mathf.Lerp(b.min.y, b.max.y, 0.37f);
            float span = Mathf.Max(0.001f, legTop - b.min.y);

            float side = Mathf.Max(0.02f, b.extents.x * 0.65f);
            float frontZ = Mathf.Lerp(b.center.z, b.max.z, 0.55f);
            float backZ = Mathf.Lerp(b.min.z, b.center.z, 0.62f);

            Transform meshTf = mf.transform;

            var boneRoot = new GameObject("CatRig").transform;
            boneRoot.SetParent(meshTf, false);
            boneRoot.localPosition = Vector3.zero;
            boneRoot.localRotation = Quaternion.identity;

            var legs = new Transform[4];
            string[] names = { "LegFL", "LegFR", "LegBL", "LegBR" };
            Vector3[] pivots =
            {
                new Vector3(-side, legTop, frontZ),
                new Vector3(side, legTop, frontZ),
                new Vector3(-side, legTop, backZ),
                new Vector3(side, legTop, backZ),
            };
            for (int i = 0; i < 4; i++)
            {
                var go = new GameObject(names[i]);
                go.transform.SetParent(boneRoot, false);
                go.transform.localPosition = pivots[i];
                legs[i] = go.transform;
            }

            var bones = new Transform[5];
            bones[0] = boneRoot;                       // 0 = 躯干
            for (int i = 0; i < 4; i++) bones[i + 1] = legs[i];

            var weights = new BoneWeight[verts.Length];
            for (int v = 0; v < verts.Length; v++)
            {
                Vector3 p = verts[v];
                float h = Mathf.Clamp01((legTop - p.y) / span);

                if (h <= 0.001f)
                {
                    weights[v].boneIndex0 = 0;
                    weights[v].weight0 = 1f;
                    continue;
                }

                int best = 0;
                float bestD = float.MaxValue;
                for (int i = 0; i < 4; i++)
                {
                    float dx = p.x - pivots[i].x;
                    float dz = p.z - pivots[i].z;
                    float d = dx * dx + dz * dz;
                    if (d < bestD) { bestD = d; best = i; }
                }

                // 到脚底最多交 90% 给腿骨，剩下的留在躯干上 —— 全给会让接缝处出现折痕。
                float w = Mathf.SmoothStep(0f, 0.9f, h);
                weights[v].boneIndex0 = best + 1;
                weights[v].weight0 = w;
                weights[v].boneIndex1 = 0;
                weights[v].weight1 = 1f - w;
            }

            skinned.boneWeights = weights;

            var smr = mf.gameObject.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = skinned;
            smr.bones = bones;
            smr.rootBone = boneRoot;
            if (mats != null) smr.sharedMaterials = mats;
            smr.updateWhenOffscreen = true;
            // WebGL 的 skin 权重上限按项目设置走，2 根骨足够而且最稳。
            smr.quality = SkinQuality.Bone2;

            var bindposes = new Matrix4x4[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                bindposes[i] = bones[i].worldToLocalMatrix * meshTf.localToWorldMatrix;
            }
            skinned.bindposes = bindposes;
            EditorUtility.SetDirty(skinned);

            // 原来的静态渲染组件留着会和蒙皮重叠出双份。
            UnityEngine.Object.DestroyImmediate(mf);
            if (mr != null) UnityEngine.Object.DestroyImmediate(mr);

            var anim = holder.GetComponent<SRCatAnim>();
            if (anim == null) anim = holder.AddComponent<SRCatAnim>();
            anim.Bind(legs);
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

            // 横街两边的空气墙：横街一路通到 z +30 / -40，可是两侧的楼只有十来米深 ——
            // 走到楼背后就是街区外面那片空地（没有楼、没有路面）。沿横街人行道外沿各立一道墙：
            //   北段：主街北侧立面（z +6.6）到北头（z +30）；
            //   南段：后巷南边（z -27）到南头（z -40）。主街到后巷那一段（z -6.6 .. -27）两边是楼 + 后巷入口，不能挡。
            float xw = SRBlock.CrossX0 - SRBlock.CrossWalkWidth - 0.3f;
            float xe = SRBlock.CrossX1 + SRBlock.CrossWalkWidth + 0.3f;
            float n0 = SRBlock.NorthFront, n1 = SRBlock.CrossZNorth;
            float s0 = SRBlock.CrossZSouth, s1 = SRBlock.AlleyFar;
            AddBoundary(root.transform, new Vector3(xw, 4f, (n0 + n1) * 0.5f), new Vector3(0.6f, 8f, n1 - n0), "Bound_CrossNW");
            AddBoundary(root.transform, new Vector3(xe, 4f, (n0 + n1) * 0.5f), new Vector3(0.6f, 8f, n1 - n0), "Bound_CrossNE");
            AddBoundary(root.transform, new Vector3(xw, 4f, (s0 + s1) * 0.5f), new Vector3(0.6f, 8f, s1 - s0), "Bound_CrossSW");
            AddBoundary(root.transform, new Vector3(xe, 4f, (s0 + s1) * 0.5f), new Vector3(0.6f, 8f, s1 - s0), "Bound_CrossSE");

            // 楼背后的兜底：北排楼背后那条后巷石板的北沿（z +27），南排 B 最深到 z ≈ -39.2。
            // 万一哪里还有缝能挤到楼后面去，这两道墙把石板外面的空地封住（横街本身让开）。
            float backN = SRBlock.NorthAlleyFar + 0.3f;
            float backS = SRBlock.AlleyFar - 12.6f;
            AddBoundary(root.transform, new Vector3((SRBlock.XMin + xw) * 0.5f, 4f, backN), new Vector3(xw - SRBlock.XMin, 8f, 0.6f), "Bound_BackNW");
            AddBoundary(root.transform, new Vector3((xe + SRBlock.XMax) * 0.5f, 4f, backN), new Vector3(SRBlock.XMax - xe, 8f, 0.6f), "Bound_BackNE");
            AddBoundary(root.transform, new Vector3((SRBlock.XMin + xw) * 0.5f, 4f, backS), new Vector3(xw - SRBlock.XMin, 8f, 0.6f), "Bound_BackSW");
            AddBoundary(root.transform, new Vector3((xe + SRBlock.XMax) * 0.5f, 4f, backS), new Vector3(SRBlock.XMax - xe, 8f, 0.6f), "Bound_BackSE");
        }

        private static void AddBoundary(Transform parent, Vector3 pos, Vector3 size, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.AddComponent<BoxCollider>().size = size;
        }

        // ── 下水道 ─────────────────────────────────────────────────────
        /// <summary>
        /// 路面下 3 米的排水管廊：两个井盖、两道梯子、中间凹室里的奶酪窝、一层流动的水、几盏快坏的灯。
        ///
        /// 为什么用「按 E 传送」而不是真的挖一个洞、放一架要爬的梯子：玩家只有 34 厘米高，
        /// 一条 3 米深的梯子要爬十几秒；而且「猫进不来」会变成「梯子上堵人」的物理问题。
        /// 落点固定在梯脚，规则最简单：井盖是老鼠的，猫没有 E。
        /// </summary>
        private static void BuildSewer(Material wallMat, Material floorMat, Material metalMat,
            Material waterMat, Material cheeseMat)
        {
            var root = new GameObject("Sewer");
            root.AddComponent<SRSewerAtmosphere>();

            // 井盖要比管道里的铁件亮一档：黄昏的路面上，一块和沥青同色的圆盘等于不存在。
            Material manholeMat = MakeMat("ManholeMetal", new Color(0.34f, 0.36f, 0.37f), null);
            manholeMat.SetFloat("_Metallic", 0.55f);
            manholeMat.SetFloat("_Glossiness", 0.62f);
            EditorUtility.SetDirty(manholeMat);

            float length = SewerXMax - SewerXMin;
            float centerX = (SewerXMin + SewerXMax) * 0.5f;
            float wallHeight = SewerCeilY - SewerFloorY;
            float wallCenterY = (SewerFloorY + SewerCeilY) * 0.5f;
            float halfWidth = SewerInnerHalf;
            float ceilCenterY = SewerCeilY + 0.15f;

            // ── 壳：地面 / 水面 / 两侧墙 / 端墙 ──
            Box("Sewer_Floor", new Vector3(centerX, SewerFloorY - 0.15f, 0f),
                new Vector3(length, 0.3f, halfWidth * 2f + 0.8f), floorMat);

            GameObject water = GameObject.CreatePrimitive(PrimitiveType.Plane);
            water.name = "Sewer_Water";
            UnityEngine.Object.DestroyImmediate(water.GetComponent<Collider>());
            water.transform.position = new Vector3(centerX, SewerFloorY + 0.06f, 0f);
            water.transform.localScale = new Vector3(length / 10f, 1f, halfWidth * 2f / 10f);
            water.GetComponent<Renderer>().sharedMaterial = waterMat;
            water.AddComponent<SRSewerWater>();

            // 北墙在奶酪窝那里断开 3.6 米，其余照常 —— 凹室是这条墙上的一个缺口。
            const float stashHalf = 1.8f;
            float stashLeft = SewerStashX - stashHalf;
            float stashRight = SewerStashX + stashHalf;
            float wallZ = halfWidth + 0.2f;

            Box("Sewer_WallN_W", new Vector3((SewerXMin + stashLeft) * 0.5f, wallCenterY, wallZ),
                new Vector3(stashLeft - SewerXMin, wallHeight, 0.4f), wallMat);
            Box("Sewer_WallN_E", new Vector3((stashRight + SewerXMax) * 0.5f, wallCenterY, wallZ),
                new Vector3(SewerXMax - stashRight, wallHeight, 0.4f), wallMat);
            Box("Sewer_WallS", new Vector3(centerX, wallCenterY, -wallZ),
                new Vector3(length, wallHeight, 0.4f), wallMat);
            Box("Sewer_EndW", new Vector3(SewerXMin - 0.2f, wallCenterY, 0f),
                new Vector3(0.4f, wallHeight, halfWidth * 2f + 0.8f), wallMat);
            Box("Sewer_EndE", new Vector3(SewerXMax + 0.2f, wallCenterY, 0f),
                new Vector3(0.4f, wallHeight, halfWidth * 2f + 0.8f), wallMat);

            // ── 顶板：两个井口处各留一个 1.24 x 1.10 的方孔 ──
            float holeHalfX = 0.62f;
            float holeHalfZ = 0.55f;
            CeilingSlab(SewerXMin, SewerHoleA.x - holeHalfX, ceilCenterY, halfWidth, wallMat);
            CeilingSlab(SewerHoleA.x + holeHalfX, SewerHoleB.x - holeHalfX, ceilCenterY, halfWidth, wallMat);
            CeilingSlab(SewerHoleB.x + holeHalfX, SewerXMax, ceilCenterY, halfWidth, wallMat);
            CeilingAroundHole(SewerHoleA, holeHalfX, holeHalfZ, ceilCenterY, halfWidth, wallMat);
            CeilingAroundHole(SewerHoleB, holeHalfX, holeHalfZ, ceilCenterY, halfWidth, wallMat);

            // ── 加固肋：每 6 米一道横梁 + 两侧壁柱，避免一条 72 米的长方体读成走廊 ──
            for (float x = SewerXMin + 6f; x < SewerXMax - 2f; x += 6f)
            {
                // 凹室开口这一段不能有肋：x = 41 那根正好会立在窝的正中间，把窝堵死。
                if (x > stashLeft - 0.7f && x < stashRight + 0.7f) continue;

                Box("Sewer_Rib", new Vector3(x, SewerCeilY - 0.10f, 0f),
                    new Vector3(0.34f, 0.28f, halfWidth * 2f), wallMat);
                Box("Sewer_PilasterN", new Vector3(x, wallCenterY, halfWidth - 0.16f),
                    new Vector3(0.34f, wallHeight, 0.3f), wallMat);
                Box("Sewer_PilasterS", new Vector3(x, wallCenterY, -halfWidth + 0.16f),
                    new Vector3(0.34f, wallHeight, 0.3f), wallMat);
            }

            // ── 沿墙的旧管道（没有碰撞，纯粹是剪影）──
            AddPipe("Sewer_PipeN", new Vector3(centerX, SewerCeilY + 0.12f, halfWidth - 0.22f),
                length - 2f, 0.11f, metalMat);
            AddPipe("Sewer_PipeS", new Vector3(centerX, SewerCeilY + 0.30f, -halfWidth + 0.22f),
                length - 6f, 0.07f, metalMat);

            // ── 凹室（奶酪窝）：3.6 米宽、2.6 米深，地面比水面高一点，是干的 ──
            float alcoveFront = halfWidth;
            float alcoveBack = halfWidth + 2.6f;
            Box("Sewer_Alcove_W", new Vector3(stashLeft, wallCenterY, alcoveFront + 1.3f),
                new Vector3(0.4f, wallHeight, 2.6f), wallMat);
            Box("Sewer_Alcove_E", new Vector3(stashRight, wallCenterY, alcoveFront + 1.3f),
                new Vector3(0.4f, wallHeight, 2.6f), wallMat);
            Box("Sewer_Alcove_Back", new Vector3(SewerStashX, wallCenterY, alcoveBack + 0.2f),
                new Vector3(stashHalf * 2f + 0.8f, wallHeight, 0.4f), wallMat);
            Box("Sewer_Alcove_Ceil", new Vector3(SewerStashX, ceilCenterY, alcoveFront + 1.4f),
                new Vector3(stashHalf * 2f + 0.8f, 0.3f, 2.8f), wallMat);
            Box("Sewer_Alcove_Floor", new Vector3(SewerStashX, SewerFloorY - 0.15f, alcoveFront + 1.4f),
                new Vector3(stashHalf * 2f, 0.3f, 2.8f), floorMat);

            // 托盘只有 6 公分：老鼠眼高 0.24，只比它高 0.18 —— 站在水道里正好「略微俯视」这个窝。
            // 抬高到 30 公分那版是错的：台沿高过眼睛，整个窝被自己挡住。
            float platformTop = SewerFloorY + 0.06f;
            float platformZ = alcoveFront + 1.15f;

            Box("Sewer_StashPlatform", new Vector3(SewerStashX, SewerFloorY + 0.03f, platformZ),
                new Vector3(2.4f, 0.06f, 1.4f), metalMat);

            // 窝底：一块脏毯子。空窝的时候也要一眼看出「这里是存东西的地方」。
            // 用带红的脏棕：比墙暖，跟亮黄的奶酪分得开，又不像纯黑那样把窝吃掉。
            Material nestMat = MakeMat("SewerNest", new Color(0.28f, 0.15f, 0.09f), null);
            float nestZ = platformZ - 0.10f;
            float matTop = platformTop + 0.03f;
            float rimY = platformTop + 0.035f;

            Box("Sewer_NestMat", new Vector3(SewerStashX, platformTop + 0.015f, nestZ),
                new Vector3(1.8f, 0.03f, 1.05f), nestMat);

            // 一圈 7 公分的矮边：远看就是个「窝」，又低到不会挡住窝里的东西。
            Box("Sewer_NestRimN", new Vector3(SewerStashX, rimY, nestZ + 0.565f),
                new Vector3(1.96f, 0.07f, 0.08f), nestMat);
            Box("Sewer_NestRimS", new Vector3(SewerStashX, rimY, nestZ - 0.565f),
                new Vector3(1.96f, 0.07f, 0.08f), nestMat);
            Box("Sewer_NestRimW", new Vector3(SewerStashX - 0.94f, rimY, nestZ),
                new Vector3(0.08f, 0.07f, 1.05f), nestMat);
            Box("Sewer_NestRimE", new Vector3(SewerStashX + 0.94f, rimY, nestZ),
                new Vector3(0.08f, 0.07f, 1.05f), nestMat);

            // 窝里一盏很近的小点光：只负责把毯子照亮一点，别把背后的墙打成一块光斑。
            var nestLightGo = new GameObject("Sewer_NestLight");
            nestLightGo.transform.position = new Vector3(SewerStashX, matTop + 0.42f, nestZ + 0.30f);
            var nestLight = nestLightGo.AddComponent<Light>();
            nestLight.type = LightType.Point;
            nestLight.color = new Color(1f, 0.84f, 0.56f);
            nestLight.intensity = 0.5f;
            nestLight.range = 1.9f;
            nestLight.shadows = LightShadows.None;

            // 从顶棚打下来的一小束聚光：在窝里画出一块干净的光斑，奶酪在里面才有轮廓。
            // 点光源照在背后的墙上只会糊成一团亮，反而把奶酪吃掉 —— 聚光只照该照的地方。
            var pileSpotGo = new GameObject("Sewer_StashSpot");
            pileSpotGo.transform.position = new Vector3(SewerStashX, SewerCeilY - 0.12f, nestZ);
            pileSpotGo.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            var pileSpot = pileSpotGo.AddComponent<Light>();
            pileSpot.type = LightType.Spot;
            pileSpot.color = new Color(1f, 0.87f, 0.64f);
            pileSpot.intensity = 4.2f;
            pileSpot.range = 6f;
            pileSpot.spotAngle = 48f;
            pileSpot.shadows = LightShadows.None;

            // ── 井盖与梯子 ──
            BuildManhole(SewerHoleA, 0, "A", wallMat, manholeMat);
            BuildManhole(SewerHoleB, 1, "B", wallMat, manholeMat);

            // ── 灯：一路暗绿，井口一束冷光，窝里一盏暖光 ──
            Color lampColor = new Color(0.60f, 0.84f, 0.73f);
            bool flicker = false;
            for (float x = SewerXMin + 6f; x < SewerXMax; x += 10f)
            {
                var lampGo = new GameObject("Sewer_Lamp");
                lampGo.transform.position = new Vector3(x, SewerCeilY - 0.22f, 0f);
                var lamp = lampGo.AddComponent<Light>();
                lamp.type = LightType.Point;
                lamp.color = lampColor;
                lamp.intensity = 1.45f;
                lamp.range = 9.5f;
                lamp.shadows = LightShadows.None;
                if (flicker) lampGo.AddComponent<SRSewerLamp>();
                flicker = !flicker;

                // 灯罩：只有剪影，不参与碰撞。
                GameObject shade = Box("Sewer_LampShade", new Vector3(x, SewerCeilY - 0.10f, 0f),
                    new Vector3(0.46f, 0.10f, 0.46f), metalMat);
                UnityEngine.Object.DestroyImmediate(shade.GetComponent<Collider>());
            }

            foreach (Vector2 hole in new[] { SewerHoleA, SewerHoleB })
            {
                var spotGo = new GameObject("Sewer_ShaftLight");
                spotGo.transform.position = new Vector3(hole.x, SewerCeilY - 0.05f, hole.y);
                spotGo.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                var spot = spotGo.AddComponent<Light>();
                spot.type = LightType.Spot;
                spot.color = new Color(0.72f, 0.86f, 1f);
                spot.intensity = 2.4f;
                spot.range = 7f;
                spot.spotAngle = 70f;
                spot.shadows = LightShadows.None;
            }

            var stashLightGo = new GameObject("Sewer_StashLight");
            stashLightGo.transform.position = new Vector3(SewerStashX, SewerCeilY - 0.25f, alcoveFront + 0.45f);
            var stashLight = stashLightGo.AddComponent<Light>();
            stashLight.type = LightType.Point;
            stashLight.color = new Color(1f, 0.74f, 0.42f);
            stashLight.intensity = 0.65f;
            stashLight.range = 4.5f;
            stashLight.shadows = LightShadows.None;

            // ── 奶酪窝 ──
            var stashGo = new GameObject("Sewer_CheeseStash");
            // 原点就落在毯子表面（matTop），奶酪堆在局部坐标里 y=0 就是「贴着窝底」。
            stashGo.transform.position = new Vector3(SewerStashX, matTop, nestZ);
            stashGo.AddComponent<NetworkObject>();
            var stash = stashGo.AddComponent<SRCheeseStash>();

            var pileRoot = new GameObject("Pile");
            pileRoot.transform.SetParent(stashGo.transform, false);

            // 6 块站着的三角奶酪：底下四块、上面两块，攒得越多这一堆越高。
            // 为什么不让它们平躺堆叠 —— 老鼠的眼高只有 0.24，平躺的奶酪在这个角度只看得到一条边，
            // 立起来让三角形正面朝向窝口，才是一眼能认出来的「一块奶酪」；
            // 而叠到第二层之后，堆头会高过眼睛，在暗墙上就是一个亮黄的剪影，隔着半个管廊也看得见。
            Vector3[] pile =
            {
                new Vector3(-0.48f, 0.00f, 0.06f), new Vector3(-0.16f, 0.00f, 0.00f),
                new Vector3(0.16f, 0.00f, 0.00f),  new Vector3(0.48f, 0.00f, 0.06f),
                new Vector3(-0.30f, 0.22f, 0.04f), new Vector3(0.30f, 0.22f, 0.04f),
            };

            for (int i = 0; i < pile.Length; i++)
            {
                GameObject wedge = SpawnModelChild(CheeseModelPath, pileRoot.transform);
                if (wedge == null) break;

                wedge.name = "StoredCheese_" + i;

                // 这块 FBX 本身是「竖着站」的（厚度在 X 轴、三角面躺在 YZ 平面）。
                // 绕 Y 转 90° 把三角面转向窝口，再各偏一点角度，免得六块像复印出来的。
                wedge.transform.localRotation = Quaternion.Euler(0f, 90f + i * 17f, 0f);
                FitToHeight(wedge, 0.24f);
                ApplyMaterial(wedge, cheeseMat);

                // 关键：FitToHeight 只改缩放，模型的枢轴多半在包围盒中心 ——
                // 直接 localPosition = pile[i] 会把每块奶酪埋掉一半。
                // 所以先摆到目标点，再按包围盒把底面对齐到毯子表面。
                wedge.transform.localPosition = pile[i];
                Bounds wb = WorldBounds(wedge);
                wedge.transform.position += Vector3.up * (matTop + pile[i].y - wb.min.y);

                wedge.SetActive(false);
            }

            // 窝边的杂物：一个木箱 + 一块斜靠的板，让凹室不像一个空的收纳盒。
            // 放在台子的后侧靠边 —— 摆在侧面会正好挡住最左边那块奶酪。
            Box("Sewer_StashCrate", new Vector3(SewerStashX - 1.02f, platformTop + 0.27f, platformZ + 0.42f),
                new Vector3(0.54f, 0.54f, 0.54f), metalMat);
            GameObject plank = Box("Sewer_StashPlank", new Vector3(SewerStashX + 1.02f, platformTop + 0.50f, platformZ + 0.46f),
                new Vector3(1.1f, 0.08f, 0.6f), metalMat);
            plank.transform.rotation = Quaternion.Euler(0f, 18f, 62f);

            SetRef(stash, "pileRoot", pileRoot.transform);
            SetRef(stash, "glow", stashLight);

            // ── 水声：两头各一个 3D 循环源，走近才听得见 ──
            AudioClip loop = AssetDatabase.LoadAssetAtPath<AudioClip>(SewerLoopPath);
            if (loop != null)
            {
                AddWaterAudio("Sewer_WaterLoop_A", new Vector3(SewerXMin + 16f, SewerFloorY + 0.5f, 0f), loop);
                AddWaterAudio("Sewer_WaterLoop_B", new Vector3(SewerXMax - 16f, SewerFloorY + 0.5f, 0f), loop);
            }
            else
            {
                Debug.LogWarning("[SR] 找不到水流声：" + SewerLoopPath);
            }

            // ── 水里的漂浮物：几块木板/碎砖，给水面一点尺度感 ──
            var random = new System.Random(4242);
            for (int i = 0; i < 7; i++)
            {
                float x = Mathf.Lerp(SewerXMin + 4f, SewerXMax - 6f, (float)random.NextDouble());
                float z = Mathf.Lerp(-halfWidth + 0.8f, halfWidth - 0.8f, (float)random.NextDouble());
                GameObject debris = Box("Sewer_Debris", new Vector3(x, SewerFloorY + 0.10f, z),
                    new Vector3(0.5f + (float)random.NextDouble() * 0.5f, 0.06f, 0.22f), metalMat);
                debris.transform.rotation = Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f);
            }

            // ── 真实感：水线苔痕 / 管卡 / 阀门 / 吊缆 / 滴水 ──
            // 一条 72 米的长方体走廊，只靠灯和一张水面贴图是骗不了人的：
            // 差的是「用过的痕迹」—— 水泡过的墙脚、锈、抱箍、乱拉的线、一直在滴的水。
            Material mossMat = MakeMat("SewerMoss", new Color(0.11f, 0.16f, 0.10f), null);
            Material rustMat = MakeMat("SewerRust", new Color(0.29f, 0.17f, 0.09f), null);
            Material wireMat = MakeMat("SewerWire", new Color(0.05f, 0.05f, 0.06f), null);

            AddSewerGrime(halfWidth, wallCenterY, mossMat, rustMat);
            AddSewerPipeFittings(halfWidth, wallCenterY, metalMat, rustMat);
            AddSewerCables(wireMat);
            AddSewerDrips(mossMat, metalMat, random);

            // ── 井盖上的蒸汽 ──
            // 这是玩家在街上唯一能「看见」下水道的地方：一团一直往上冒的白汽。
            // 没有它，井盖只是路面上一块圆铁片，没人会想到按 E。
            Material steamMat = MakeSteamMat();
            if (steamMat != null)
            {
                BuildManholeSteam(SewerHoleA, steamMat);
                BuildManholeSteam(SewerHoleB, steamMat);
            }

            // ── 滴水声：随机在管廊里响一声 ──
            // 循环水声是「一直在流」，滴水才是「这地方有顶、有水、很深」。
            AudioClip dripClip = AssetDatabase.LoadAssetAtPath<AudioClip>(SewerDripPath);
            if (dripClip != null)
            {
                var dripGo = new GameObject("Sewer_Drip");
                var dripSrc = dripGo.AddComponent<AudioSource>();
                dripSrc.clip = dripClip;
                dripSrc.spatialBlend = 1f;
                dripSrc.rolloffMode = AudioRolloffMode.Linear;
                dripSrc.minDistance = 2f;
                dripSrc.maxDistance = 24f;
                dripSrc.volume = 0.6f;
                dripSrc.playOnAwake = false;
                dripGo.AddComponent<SRSewerDrip>().Configure(dripSrc);
            }
            else
            {
                Debug.LogWarning("[SR] 找不到滴水声：" + SewerDripPath);
            }
        }

        /// <summary>墙脚的湿痕与锈迹：让「水有多高」看得出来，也让墙不再是一块干净的板。</summary>
        private static void AddSewerGrime(float halfWidth, float wallCenterY, Material moss, Material rust)
        {
            // 水线：贴着墙脚一条深色带子。
            foreach (int side in new[] { -1, 1 })
            {
                Box("Sewer_WaterLine",
                    new Vector3((SewerXMin + SewerXMax) * 0.5f, SewerFloorY + 0.11f, side * (halfWidth - 0.05f)),
                    new Vector3(SewerXMax - SewerXMin - 1.2f, 0.26f, 0.06f), moss);
            }

            // 不规则的污渍块：一块笔直的色带比没有更假，所以位置、高度、宽度都随机。
            var rng = new System.Random(2025);
            for (float x = SewerXMin + 3f; x < SewerXMax - 3f; x += 4.2f)
            {
                int side = rng.Next(2) == 0 ? -1 : 1;
                float z = side * (halfWidth - 0.055f);
                float h = 0.30f + (float)rng.NextDouble() * 0.95f;

                Box("Sewer_Grime", new Vector3(x + (float)rng.NextDouble() * 1.6f, SewerFloorY + 0.10f + h * 0.5f, z),
                    new Vector3(0.7f + (float)rng.NextDouble() * 1.5f, h, 0.05f), moss);

                // 锈：偶尔一条从上面淌下来的。
                if (rng.Next(3) != 0) continue;
                Box("Sewer_RustStreak", new Vector3(x, wallCenterY + 0.22f, z),
                    new Vector3(0.13f, 1.7f, 0.05f), rust);
            }
        }

        /// <summary>管卡与阀门：给顶上的管道一点「是被人装上去的」的证据。</summary>
        private static void AddSewerPipeFittings(float halfWidth, float wallCenterY, Material metal, Material rust)
        {
            for (float x = SewerXMin + 3f; x < SewerXMax - 2f; x += 3f)
            {
                Box("Sewer_PipeClamp", new Vector3(x, SewerCeilY + 0.05f, halfWidth - 0.22f),
                    new Vector3(0.10f, 0.22f, 0.28f), metal);
            }

            for (int i = 0; i < 2; i++)
            {
                float x = SewerXMin + 18f + i * 26f;
                Box("Sewer_ValveStem", new Vector3(x, wallCenterY - 0.55f, halfWidth - 0.18f),
                    new Vector3(0.07f, 0.34f, 0.26f), rust);

                GameObject wheel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                wheel.name = "Sewer_ValveWheel";
                UnityEngine.Object.DestroyImmediate(wheel.GetComponent<Collider>());
                wheel.transform.position = new Vector3(x, wallCenterY - 0.55f, halfWidth - 0.36f);
                wheel.transform.rotation = Quaternion.Euler(90f, 0f, 0f);   // 圆柱默认沿 Y，转成轮面朝向管廊
                wheel.transform.localScale = new Vector3(0.44f, 0.035f, 0.44f);
                wheel.GetComponent<Renderer>().sharedMaterial = rust;
            }
        }

        /// <summary>顶上乱拉的线缆。只看剪影，不参与碰撞。</summary>
        private static void AddSewerCables(Material wire)
        {
            for (int i = 0; i < 3; i++)
            {
                float z = -1.0f + i * 1.0f;
                float y = SewerCeilY - 0.10f - (i == 1 ? 0.05f : 0f);

                for (float x = SewerXMin + 2f; x < SewerXMax - 2f; x += 6f)
                {
                    Box("Sewer_Cable", new Vector3(x + 3f, y, z), new Vector3(6f, 0.035f, 0.035f), wire);
                }
            }
        }

        /// <summary>几处一直在滴的水：一根几乎看不见的细流 + 水面一圈涟漪。</summary>
        private static void AddSewerDrips(Material moss, Material metal, System.Random rng)
        {
            float top = SewerCeilY - 0.02f;
            float bottom = SewerFloorY + 0.07f;

            for (int i = 0; i < 5; i++)
            {
                float x = Mathf.Lerp(SewerXMin + 8f, SewerXMax - 8f, (float)rng.NextDouble());
                float z = Mathf.Lerp(-1.6f, 1.6f, (float)rng.NextDouble());

                Box("Sewer_DripStream", new Vector3(x, (top + bottom) * 0.5f, z),
                    new Vector3(0.02f, top - bottom, 0.02f), metal);

                GameObject ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                ring.name = "Sewer_Ripple";
                UnityEngine.Object.DestroyImmediate(ring.GetComponent<Collider>());
                ring.transform.position = new Vector3(x, SewerFloorY + 0.075f, z);
                ring.transform.localScale = new Vector3(0.6f, 0.004f, 0.6f);
                ring.GetComponent<Renderer>().sharedMaterial = moss;
            }
        }

        private static Material MakeSteamMat()
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(SteamTexPath);
            if (tex == null)
            {
                Debug.LogWarning("[SR] 找不到蒸汽贴图：" + SteamTexPath);
                return null;
            }

            string path = MatRoot + "/ManholeSteam.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Shader shader = Shader.Find("Legacy Shaders/Particles/Alpha Blended");
                if (shader == null) shader = Shader.Find("Particles/Standard Unlit");
                if (shader == null) shader = Shader.Find("Sprites/Default");
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }

            mat.mainTexture = tex;
            // Legacy 粒子着色器里 _TintColor 默认是 0.5 的"中性灰"，
            // 只设 mat.color（Standard 的 _Color）对它是无效的 —— 这就是之前蒸汽一直发灰的原因。
            mat.SetColor("_TintColor", new Color(0.96f, 0.98f, 1.00f, 0.92f));
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>
        /// 井盖蒸汽：两层。
        ///   底层（Base）—— 贴着铁篦子的一小团翻滚白汽，短命、慢、亮，负责"这里在冒东西"；
        ///   上层（Plume）—— 从井口慢慢升起的细柱，长命、变大、变淡，负责"它一直在漏气"。
        /// 只做一层时，要么底部太稀看不见，要么整根柱子像一根白棍子。
        /// </summary>
        private static void BuildManholeSteam(Vector2 hole, Material mat)
        {
            Vector3 basePos = new Vector3(hole.x, 0.06f, hole.y);

            // ── 上层：升腾的汽柱 ──
            var go = new GameObject("Sewer_Steam_" + hole.x.ToString("F0"));
            go.transform.position = basePos;

            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.duration = 6f;
            main.loop = true;
            main.playOnAwake = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(3.8f, 6.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.46f, 0.88f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.52f, 0.96f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new Color(1f, 1f, 1f, 1f);
            main.gravityModifier = -0.03f;               // 负重力：自己往上飘
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 170;

            var emission = ps.emission;
            emission.rateOverTime = 17f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 13f;
            shape.radius = 0.28f;
            shape.rotation = new Vector3(-90f, 0f, 0f);

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.55f), new Keyframe(0.35f, 1.05f), new Keyframe(1f, 2.60f)));

            var color = ps.colorOverLifetime;
            color.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.34f, 0.14f),
                        new GradientAlphaKey(0.22f, 0.55f), new GradientAlphaKey(0f, 1f) });
            color.color = new ParticleSystem.MinMaxGradient(grad);

            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-0.45f, 0.45f);

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.52f;
            noise.frequency = 0.26f;
            noise.scrollSpeed = 0.34f;

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sharedMaterial = mat;
            renderer.sortingFudge = -4f;

            // ── 底层：井口那一小团翻滚的汽 ──
            var lowGo = new GameObject("Sewer_SteamBase_" + hole.x.ToString("F0"));
            lowGo.transform.SetParent(go.transform, false);
            lowGo.transform.position = basePos + Vector3.up * 0.05f;

            var low = lowGo.AddComponent<ParticleSystem>();
            low.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var lm = low.main;
            lm.duration = 4f;
            lm.loop = true;
            lm.playOnAwake = true;
            lm.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 2.1f);
            lm.startSpeed = new ParticleSystem.MinMaxCurve(0.10f, 0.30f);
            lm.startSize = new ParticleSystem.MinMaxCurve(0.34f, 0.62f);
            lm.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            lm.startColor = new Color(1f, 1f, 1f, 1f);
            lm.gravityModifier = -0.04f;
            lm.simulationSpace = ParticleSystemSimulationSpace.World;
            lm.maxParticles = 60;

            var le = low.emission;
            le.rateOverTime = 12f;

            var ls = low.shape;
            ls.shapeType = ParticleSystemShapeType.Cone;
            ls.angle = 38f;
            ls.radius = 0.30f;
            ls.rotation = new Vector3(-90f, 0f, 0f);

            var lsize = low.sizeOverLifetime;
            lsize.enabled = true;
            lsize.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.5f), new Keyframe(0.4f, 1.0f), new Keyframe(1f, 1.55f)));

            var lcolor = low.colorOverLifetime;
            lcolor.enabled = true;
            var lgrad = new Gradient();
            lgrad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.30f, 0.18f), new GradientAlphaKey(0f, 1f) });
            lcolor.color = new ParticleSystem.MinMaxGradient(lgrad);

            var lr = lowGo.GetComponent<ParticleSystemRenderer>();
            lr.renderMode = ParticleSystemRenderMode.Billboard;
            lr.sharedMaterial = mat;
            lr.sortingFudge = -5f;
        }

        private static void CeilingSlab(float x0, float x1, float y, float halfWidth, Material mat)
        {
            if (x1 - x0 < 0.05f) return;

            Box("Sewer_Ceiling", new Vector3((x0 + x1) * 0.5f, y, 0f),
                new Vector3(x1 - x0, 0.3f, halfWidth * 2f + 0.8f), mat);
        }

        private static void CeilingAroundHole(Vector2 hole, float halfX, float halfZ, float y, float halfWidth,
            Material mat)
        {
            float zNorthEdge = halfWidth;
            float zSouthEdge = -halfWidth;

            float north0 = hole.y + halfZ;
            float south1 = hole.y - halfZ;

            if (zNorthEdge - north0 > 0.05f)
            {
                Box("Sewer_Ceiling_N", new Vector3(hole.x, y, (north0 + zNorthEdge) * 0.5f),
                    new Vector3(halfX * 2f, 0.3f, zNorthEdge - north0), mat);
            }

            if (south1 - zSouthEdge > 0.05f)
            {
                Box("Sewer_Ceiling_S", new Vector3(hole.x, y, (zSouthEdge + south1) * 0.5f),
                    new Vector3(halfX * 2f, 0.3f, south1 - zSouthEdge), mat);
            }
        }

        private static void AddPipe(string name, Vector3 position, float length, float radius, Material mat)
        {
            GameObject pipe = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pipe.name = name;
            UnityEngine.Object.DestroyImmediate(pipe.GetComponent<Collider>());
            pipe.transform.position = position;
            pipe.transform.rotation = Quaternion.Euler(0f, 0f, 90f);   // 圆柱默认沿 Y，转 90° 变成沿 X
            pipe.transform.localScale = new Vector3(radius, length * 0.5f, radius);
            pipe.GetComponent<Renderer>().sharedMaterial = mat;
        }

        /// <summary>井盖（街道上）与梯子（下水道里）成对出现，传送互为反向。</summary>
        private static void BuildManhole(Vector2 hole, int index, string letter, Material wallMat, Material metalMat)
        {
            // 井口竖井：从顶板孔一直通到街面，四面薄墙挡住外面的天光。
            // 高度 = 顶板底（-1.05）到街面（0.05），所以中心在两者中间。
            float shaftCenterY = (SewerCeilY + 0.05f) * 0.5f;

            Box("Sewer_ShaftW", new Vector3(hole.x - 0.67f, shaftCenterY, hole.y),
                new Vector3(0.1f, -SewerCeilY + 0.05f, 1.22f), wallMat);
            Box("Sewer_ShaftE", new Vector3(hole.x + 0.67f, shaftCenterY, hole.y),
                new Vector3(0.1f, -SewerCeilY + 0.05f, 1.22f), wallMat);
            Box("Sewer_ShaftN", new Vector3(hole.x, shaftCenterY, hole.y + 0.60f),
                new Vector3(1.24f, -SewerCeilY + 0.05f, 0.1f), wallMat);
            Box("Sewer_ShaftS", new Vector3(hole.x, shaftCenterY, hole.y - 0.60f),
                new Vector3(1.24f, -SewerCeilY + 0.05f, 0.1f), wallMat);

            // 梯子：两根立杆 + 八级横档，贴在南侧井壁（老鼠看得见「怎么上去」）。
            float ladderZ = hole.y - 0.46f;
            float ladderBottom = SewerFloorY + 0.05f;
            float ladderTop = -0.12f;
            float ladderHeight = ladderTop - ladderBottom;

            Box("Sewer_LadderRailL", new Vector3(hole.x - 0.34f, ladderBottom + ladderHeight * 0.5f, ladderZ),
                new Vector3(0.06f, ladderHeight, 0.06f), metalMat);
            Box("Sewer_LadderRailR", new Vector3(hole.x + 0.34f, ladderBottom + ladderHeight * 0.5f, ladderZ),
                new Vector3(0.06f, ladderHeight, 0.06f), metalMat);

            for (float y = ladderBottom + 0.25f; y < ladderTop; y += 0.33f)
            {
                Box("Sewer_LadderRung", new Vector3(hole.x, y, ladderZ),
                    new Vector3(0.74f, 0.05f, 0.06f), metalMat);
            }

            // 街面上的井盖：一个压扁的圆柱 + 一圈底座。它同时是「按 E 下去」的交互点。
            GameObject ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.name = "Sewer_ManholeRing";
            ring.transform.position = new Vector3(hole.x, 0.012f, hole.y);
            ring.transform.localScale = new Vector3(1.54f, 0.012f, 1.54f);
            ring.GetComponent<Renderer>().sharedMaterial = metalMat;
            UnityEngine.Object.DestroyImmediate(ring.GetComponent<Collider>());

            GameObject cover = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cover.name = "Sewer_ManholeCover_" + letter;
            cover.transform.position = new Vector3(hole.x, 0.048f, hole.y);
            cover.transform.localScale = new Vector3(1.3f, 0.035f, 1.3f);
            cover.GetComponent<Renderer>().sharedMaterial = metalMat;
            UnityEngine.Object.DestroyImmediate(cover.GetComponent<Collider>());

            var down = cover.AddComponent<SRManhole>();
            SetInt(down, "id", index);
            SetString(down, "label", "Manhole_" + letter);
            SetVector3(down, "targetPosition",
                new Vector3(hole.x, SewerFloorY + 0.12f, hole.y > 0f ? hole.y - 1.6f : hole.y + 1.6f));
            SetFloat(down, "targetYaw", hole.y > 0f ? 270f : 90f);
            SetFloat(down, "radius", 0.95f);
            SetBool(down, "ratsOnly", true);
            SetBool(down, "isExit", false);

            // 梯脚：按 E 回到街面，落点在井盖旁边（不是井盖上，免得一上来又提示下去）。
            var ladder = new GameObject("Sewer_LadderPoint_" + letter);
            ladder.transform.position = new Vector3(hole.x, SewerFloorY + 0.1f, ladderZ);
            var up = ladder.AddComponent<SRManhole>();
            SetInt(up, "id", index + 10);
            SetString(up, "label", "Ladder_" + letter);
            SetVector3(up, "targetPosition", new Vector3(hole.x + 1.35f, 0.12f, hole.y));
            SetFloat(up, "targetYaw", 90f);
            SetFloat(up, "radius", 0.85f);
            SetBool(up, "ratsOnly", true);
            SetBool(up, "isExit", true);

            // 井盖边一盏很弱的路灯反射：黄昏时能在路面上找到这两个圆。
            var glowGo = new GameObject("Sewer_ManholeGlow");
            glowGo.transform.position = new Vector3(hole.x, 0.55f, hole.y);
            var glow = glowGo.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.color = new Color(1f, 0.72f, 0.42f);
            glow.intensity = 0.55f;
            glow.range = 3.4f;
            glow.shadows = LightShadows.None;
        }

        private static void AddWaterAudio(string name, Vector3 position, AudioClip clip)
        {
            var go = new GameObject(name);
            go.transform.position = position;

            var source = go.AddComponent<AudioSource>();
            source.clip = clip;
            source.loop = true;
            source.playOnAwake = true;
            source.spatialBlend = 1f;
            source.volume = 0.55f;
            source.minDistance = 2f;
            source.maxDistance = 34f;
            source.rolloffMode = AudioRolloffMode.Logarithmic;
            source.dopplerLevel = 0f;
        }

        private static Material MakeWaterMat(string name, string texturePath)
        {
            string path = MatRoot + "/" + name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(mat, path);
            }

            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            if (tex != null) mat.mainTexture = tex;

            // Standard 的 Fade 模式：半透明、不写深度，水面才透出下面的地面。
            mat.SetFloat("_Mode", 3f);
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetInt("_ZWrite", 0);
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.EnableKeyword("_ALPHABLEND_ON");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.renderQueue = 3000;

            // 颜色不能太亮：贴地的相机看出去，水面占了下半屏，太亮就变成一层发光的雾。
            // 高光也要收一收，否则 72 米长的水面会把天空盒糊成一片奶白。
            mat.color = new Color(0.30f, 0.52f, 0.48f, 0.55f);
            mat.SetFloat("_Glossiness", 0.55f);
            mat.SetFloat("_Metallic", 0.0f);
            mat.mainTextureScale = new Vector2(16f, 3f);
            EditorUtility.SetDirty(mat);
            return mat;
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

        /// <summary>
        /// 后巷东头的老鼠洞（街区第 3 关的出口）。灰盒版：
        /// - 背墙上一块黑色的洞 + 一圈边框（亮起时发光）+ 洞里一盏暖光；
        /// - 洞前一个 2 米宽、1.5 米深的小凹槽（两侧矮墙 1 米高，老鼠翻不过去）；
        /// - 凹槽口一道闸门（CoopDoor），两根拉杆分站凹槽两侧、相隔 4.8 米，2.5 秒内都拉亮才开 ——
        ///   和储物间同一个谜题，但 CatBot_2 的巡逻线就在旁边，拉杆的时候得盯着猫。
        /// 闸门和拉杆在联机里也在（只是装饰），洞口只在单人第 3 关收齐奶酪后才亮。
        /// </summary>
        private static GameObject BuildMouseHole(Material wallMat, Material panelMat, Material leverMat,
            out Interactable leverC, out Interactable leverD)
        {
            Vector3 c = MouseHolePos;
            float floorY = SRBlock.AlleyFloorY;
            const float alcoveDepth = 1.5f;
            const float alcoveHalf = 1.0f;
            float gateZ = c.z + alcoveDepth;

            var root = new GameObject("MouseHole");
            root.transform.position = new Vector3(c.x, floorY, c.z + 0.35f);
            var hole = root.AddComponent<SRMouseHole>();

            Material dark = MakeMat("MouseHoleDark", new Color(0.02f, 0.02f, 0.02f), null);
            Material rimMat = MakeMat("MouseHoleRim", new Color(0.55f, 0.35f, 0.15f), null);
            rimMat.EnableKeyword("_EMISSION");
            rimMat.SetColor("_EmissionColor", Color.black);
            rimMat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            EditorUtility.SetDirty(rimMat);

            // 边框在后、黑洞在前：从巷子里看就是「一圈亮边里的一个黑洞」。
            GameObject rim = Box("MouseHole_Rim", new Vector3(c.x, floorY + 0.30f, c.z + 0.02f), new Vector3(0.80f, 0.60f, 0.04f), rimMat);
            UnityEngine.Object.DestroyImmediate(rim.GetComponent<Collider>());
            rim.transform.SetParent(root.transform, true);
            GameObject black = Box("MouseHole_Dark", new Vector3(c.x, floorY + 0.25f, c.z + 0.05f), new Vector3(0.56f, 0.46f, 0.04f), dark);
            UnityEngine.Object.DestroyImmediate(black.GetComponent<Collider>());
            black.transform.SetParent(root.transform, true);

            var lightGo = new GameObject("MouseHole_Light");
            lightGo.transform.SetParent(root.transform, false);
            lightGo.transform.position = new Vector3(c.x, floorY + 0.35f, c.z + 0.45f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.66f, 0.30f);
            light.range = 4f;
            light.intensity = 3f;
            light.shadows = LightShadows.None;

            SetRef(hole, "rim", rim.GetComponent<Renderer>());
            SetRef(hole, "glow", light);

            // 凹槽两侧的矮墙
            Box("MouseHole_WallL", new Vector3(c.x - alcoveHalf - 0.1f, floorY + 0.5f, c.z + alcoveDepth * 0.5f),
                new Vector3(0.2f, 1.0f, alcoveDepth), wallMat);
            Box("MouseHole_WallR", new Vector3(c.x + alcoveHalf + 0.1f, floorY + 0.5f, c.z + alcoveDepth * 0.5f),
                new Vector3(0.2f, 1.0f, alcoveDepth), wallMat);

            // 闸门：和储物间一样的 CoopDoor，门板 1 米高、往上滑 1.1 米
            var gate = new GameObject("Gate");
            gate.transform.position = new Vector3(c.x, floorY, gateZ);
            gate.AddComponent<NetworkObject>();
            gate.AddComponent<CoopDoor>();
            gate.AddComponent<SyncedBool>();

            GameObject panel = Box("Panel", Vector3.zero, new Vector3(alcoveHalf * 2f, 1.0f, 0.12f), panelMat);
            panel.transform.SetParent(gate.transform, false);
            panel.transform.localPosition = new Vector3(0f, 0.5f, 0f);

            // 拉杆分站凹槽两侧、往巷子里探出 0.9 米
            leverC = BuildLever("Lever_C", new Vector3(c.x - 2.4f, 0f, gateZ + 0.9f), leverMat);
            leverD = BuildLever("Lever_D", new Vector3(c.x + 2.4f, 0f, gateZ + 0.9f), leverMat);
            return gate;
        }

        /// <summary>
        /// 冰箱（灰盒）：12 × 10 米、2.4 米高的屋子，门在 +Z 一侧。
        ///   地面 y 0 ─ 整个屋子；
        ///   一层架 y 0.6 ─ 后面 4 米（z -5..-1），坡道在左边（x -4）；
        ///   二层架 y 1.2 ─ 最后 2 米（z -5..-3），坡道在右边（x +4）。
        /// 掩体都是 0.5 米高（比老鼠 0.34 高）：门开的那一下，躲在它们背后门光就照不到你。
        /// 门洞里有一层「挡人不挡光」的空气墙（Ignore Raycast 层）：门开着也跑不出去。
        /// </summary>
        private static void BuildFridge()
        {
            Vector3 o = FridgeOrigin;
            const float halfW = 6f, halfD = 5f, height = 2.4f;
            const float doorHalf = 1.5f, doorH = 2.0f;

            Material wall = MakeMat("FridgeWall", new Color(0.86f, 0.90f, 0.93f), null);
            Material shelf = MakeMat("FridgeShelf", new Color(0.70f, 0.80f, 0.86f), null);
            Material cover = MakeMat("FridgeCover", new Color(0.82f, 0.45f, 0.32f), null);
            Material doorMat = MakeMat("FridgeDoor", new Color(0.93f, 0.94f, 0.95f), null);

            var root = new GameObject("Fridge");
            root.transform.position = o;
            var fridge = root.AddComponent<SRFridge>();

            GameObject Part(string name, Vector3 local, Vector3 size, Material mat)
            {
                GameObject go = Box(name, o + local, size, mat);
                go.transform.SetParent(root.transform, true);
                return go;
            }

            // 外壳
            Part("Floor", new Vector3(0f, -0.05f, 0f), new Vector3(halfW * 2f, 0.1f, halfD * 2f), wall);
            Part("Roof", new Vector3(0f, height + 0.05f, 0f), new Vector3(halfW * 2f, 0.1f, halfD * 2f), wall);
            Part("Back", new Vector3(0f, height * 0.5f, -halfD - 0.1f), new Vector3(halfW * 2f, height, 0.2f), wall);
            Part("Left", new Vector3(-halfW - 0.1f, height * 0.5f, 0f), new Vector3(0.2f, height, halfD * 2f), wall);
            Part("Right", new Vector3(halfW + 0.1f, height * 0.5f, 0f), new Vector3(0.2f, height, halfD * 2f), wall);
            float sideW = halfW - doorHalf;
            Part("FrontL", new Vector3(-doorHalf - sideW * 0.5f, height * 0.5f, halfD + 0.1f), new Vector3(sideW, height, 0.2f), wall);
            Part("FrontR", new Vector3(doorHalf + sideW * 0.5f, height * 0.5f, halfD + 0.1f), new Vector3(sideW, height, 0.2f), wall);
            Part("FrontTop", new Vector3(0f, doorH + (height - doorH) * 0.5f, halfD + 0.1f), new Vector3(doorHalf * 2f, height - doorH, 0.2f), wall);

            // 门洞空气墙：挡老鼠，不挡门光判定（Ignore Raycast 层不在 DefaultRaycastLayers 里）
            var air = new GameObject("DoorwayBlocker");
            air.transform.SetParent(root.transform, false);
            air.transform.position = o + new Vector3(0f, doorH * 0.5f, halfD + 0.1f);
            air.layer = 2;
            air.AddComponent<BoxCollider>().size = new Vector3(doorHalf * 2f, doorH, 0.2f);

            // 架板（下面是空的：老鼠可以钻到架子底下）
            Part("Shelf1", new Vector3(0f, 0.55f, -3f), new Vector3(halfW * 2f, 0.1f, 4f), shelf);
            Part("Shelf2", new Vector3(0f, 1.15f, -4f), new Vector3(halfW * 2f, 0.1f, 2f), shelf);

            // 坡道：地面 → 一层架前沿（z -1）；一层架 → 二层架前沿（z -3）
            Ramp(root.transform, o + new Vector3(-4f, 0f, 2f), o + new Vector3(-4f, 0.6f, -1f), 1.6f, shelf);
            Ramp(root.transform, o + new Vector3(4f, 0.6f, -1f), o + new Vector3(4f, 1.2f, -3f), 1.6f, shelf);

            // 掩体：0.7 × 0.5 × 0.5，散开摆，别贴同一面墙
            Vector3 coverSize = new Vector3(0.7f, 0.5f, 0.5f);
            Part("Cover_F1", new Vector3(-2f, 0.25f, 1.2f), coverSize, cover);
            Part("Cover_F2", new Vector3(2f, 0.25f, 3.0f), coverSize, cover);
            Part("Cover_F3", new Vector3(0.5f, 0.25f, 0.0f), coverSize, cover);
            Part("Cover_S1a", new Vector3(-1.5f, 0.85f, -1.8f), coverSize, cover);
            Part("Cover_S1b", new Vector3(1.0f, 0.85f, -1.6f), coverSize, cover);
            Part("Cover_S2", new Vector3(-2f, 1.45f, -3.6f), coverSize, cover);

            // 冷光：屋里常亮两盏淡蓝的点光（不然灰盒里一片黑）
            for (int i = 0; i < 2; i++)
            {
                var lamp = new GameObject("FridgeLamp_" + i);
                lamp.transform.SetParent(root.transform, false);
                lamp.transform.position = o + new Vector3(i == 0 ? -3f : 3f, height - 0.3f, -1f);
                var l = lamp.AddComponent<Light>();
                l.type = LightType.Point;
                l.color = new Color(0.78f, 0.88f, 1f);
                l.range = 9f;
                l.intensity = 1.2f;
                l.shadows = LightShadows.None;
            }

            // 门：门轴在门洞左边，门板往外开
            var hinge = new GameObject("DoorHinge");
            hinge.transform.SetParent(root.transform, false);
            hinge.transform.position = o + new Vector3(-doorHalf, 0f, halfD + 0.25f);
            GameObject door = Box("DoorPanel", Vector3.zero, new Vector3(doorHalf * 2f, doorH, 0.1f), doorMat);
            door.transform.SetParent(hinge.transform, false);
            door.transform.localPosition = new Vector3(doorHalf, doorH * 0.5f, 0f);
            // 门板也放 Ignore Raycast：开门判定的那一帧门板还没转开，别让它把门光挡住。挡人照样挡。
            door.layer = 2;

            // 门外的强光：门开着才亮，从门口往里照
            var lightGo = new GameObject("DoorLight");
            lightGo.transform.SetParent(root.transform, false);
            lightGo.transform.position = o + new Vector3(0f, 1.6f, halfD + 1.5f);
            lightGo.transform.rotation = Quaternion.LookRotation(new Vector3(0f, -0.25f, -1f));
            var doorLight = lightGo.AddComponent<Light>();
            doorLight.type = LightType.Spot;
            doorLight.color = new Color(1f, 0.97f, 0.88f);
            doorLight.range = 16f;
            doorLight.spotAngle = 95f;
            doorLight.intensity = 0f;
            doorLight.shadows = LightShadows.Hard;
            doorLight.enabled = false;

            // 判定点：门洞中间、门外 0.5 米、1 米高
            var eye = new GameObject("DoorEye");
            eye.transform.SetParent(root.transform, false);
            eye.transform.position = o + new Vector3(0f, 1.0f, halfD + 0.5f);

            // 出生点：门里 1.2 米、面朝里面（-Z）
            var spawn = new GameObject("FridgeSpawn");
            spawn.transform.SetParent(root.transform, false);
            spawn.transform.position = o + new Vector3(0f, 0.05f, halfD - 1.2f);
            spawn.transform.rotation = Quaternion.Euler(0f, 180f, 0f);

            SetRef(fridge, "spawn", spawn.transform);
            SetRef(fridge, "doorHinge", hinge.transform);
            SetRef(fridge, "doorLight", doorLight);
            SetRef(fridge, "doorEye", eye.transform);
        }

        /// <summary>从 low 斜着铺到 high 的一块坡道（顶面正好经过两个端点）。</summary>
        private static void Ramp(Transform parent, Vector3 low, Vector3 high, float width, Material mat)
        {
            const float thick = 0.1f;
            Vector3 run = high - low;
            float length = run.magnitude;
            Quaternion rot = Quaternion.LookRotation(run.normalized, Vector3.up);
            Vector3 center = (low + high) * 0.5f - rot * Vector3.up * (thick * 0.5f);

            GameObject go = Box("Ramp", center, new Vector3(width, thick, length + 0.1f), mat);
            go.transform.rotation = rot;
            go.transform.SetParent(parent, true);
        }

        /// <summary>
        /// 两樘自动感应平移门。静态的门框 / 玻璃幕墙 / 门机箱在 SRBlock 的合并网格里，
        /// 这里只做「会动的两扇」：铝框 + 玻璃 + 前缘密封条，由 SRAutoDoor 按玩家距离平移。
        ///
        /// 门扇一律**不挂碰撞体** —— 自动门万一没滑开，玩家也不该被锁在门外。
        /// </summary>
        private static readonly List<SRAutoDoor> _autoDoors = new List<SRAutoDoor>();

        private static void BuildAutoDoors()
        {
            _autoDoors.Clear();
            if (SRBlock.SlidingDoors.Count == 0) return;
            SRBlock.MatSet set = SRBlock.LastMat;
            if (set == null || set.shopGlass == null || set.shopAlu == null)
            {
                Debug.LogWarning("[SR] 缺店门材质，自动门没生成");
                return;
            }

            var root = new GameObject("AutoDoors");

            foreach (SRBlock.SlidingDoorSpec spec in SRBlock.SlidingDoors)
            {
                var doorGo = new GameObject("AutoDoor");
                doorGo.transform.SetParent(root.transform, false);
                doorGo.transform.position = spec.Center;

                // 两扇略重叠 2 公分：关严时中间不留缝
                float leafW = spec.Width * 0.5f + 0.02f;
                float h = spec.Height;

                // lead 指的是「收口朝哪一侧」（本地 X 方向）：左扇的收口在 +X，右扇在 -X。
                // 原来两边写反了 —— 窄边框跑到外沿、中缝反而各留 4.5 公分宽框，
                // 关上门看起来就是门中间杵着一根 9 公分的柱子。
                GameObject left = BuildDoorLeaf(doorGo.transform, "LeafL",
                    new Vector3(-leafW * 0.5f, h * 0.5f, 0f), leafW, h, set, 1f);
                GameObject right = BuildDoorLeaf(doorGo.transform, "LeafR",
                    new Vector3(leafW * 0.5f, h * 0.5f, 0f), leafW, h, set, -1f);

                var door = doorGo.AddComponent<SRAutoDoor>();
                door.leftLeaf = left.transform;
                door.rightLeaf = right.transform;
                door.travel = leafW - 0.04f;
                door.halfWidth = spec.Width * 0.5f + 0.9f;
                door.openRadius = 3.2f;
                // 先锁着：没被 SRStore 抽中的店，门不开（SRStore 运行时会再写一遍）
                door.locked = true;
                door.ratsOnly = true;
                _autoDoors.Add(door);
            }

            Debug.Log("[SR] 自动门 " + SRBlock.SlidingDoors.Count + " 樘");
        }

        /// <summary>
        /// 每间可被抽中的铺子一个 SRStore（编号 = SRBlock.Stores 的下标，所有机器一致）。
        ///   · 临街铺子：一扇有碰撞的玻璃门扇（门轴在左边），SRStore 按这一关的抽签把它
        ///     关死 / 虚掩（奶酪店）/ 藏掉最下面那块踢脚和玻璃（黏液店，露出一道老鼠高的缺口）；
        ///   · 超市 / 肉店：接管 BuildAutoDoors 做的自动门，再加整樘挡板和「只开一条缝」时的两块挡板；
        ///   · 两种都有一道门外的猫挡（只挡猫，老鼠的控制器运行时对它 IgnoreCollision）。
        /// </summary>
        private static void BuildStores()
        {
            if (SRBlock.Stores.Count == 0)
            {
                Debug.LogWarning("[SR] 没有可进入的店：SRBlock 没登记 Stores？");
                return;
            }

            SRBlock.MatSet set = SRBlock.LastMat;
            var root = new GameObject("Stores");

            for (int i = 0; i < SRBlock.Stores.Count; i++)
            {
                SRBlock.StoreSpec spec = SRBlock.Stores[i];
                Vector3 outN = new Vector3(0f, 0f, spec.Facing);

                // 根节点在门洞底边中点，本地 +Z = 朝街（门外），本地 +X = 立面的「右」
                var go = new GameObject("Store_" + i + (spec.AutoDoor ? "_Auto" : ""));
                go.transform.SetParent(root.transform, false);
                go.transform.SetPositionAndRotation(spec.DoorCenter, Quaternion.LookRotation(outN, Vector3.up));

                var store = go.AddComponent<SRStore>();
                SetInt(store, "storeId", i);
                SetFloat(store, "doorWidth", spec.DoorWidth);
                SetFloat(store, "doorHeight", spec.DoorHeight);
                SetVector3(store, "center", spec.Center);
                SetVector3(store, "roomMin", spec.RoomMin);
                SetVector3(store, "roomMax", spec.RoomMax);

                // 猫挡：从立面那一层往外 25 公分厚，比门洞两边各宽 20 公分，贴着墙的碰撞，猫没缝可钻。
                // 本地 z：临街店的门扇平面在立面里 7.5 公分，自动门在 6 公分 + 玻璃挡板 8 公分。
                float faceOut = spec.AutoDoor ? 0.14f : 0.075f;
                var bar = new GameObject("CatBar");
                bar.transform.SetParent(go.transform, false);
                bar.transform.localPosition = new Vector3(0f, 1.2f, faceOut + 0.125f);
                var barCol = bar.AddComponent<BoxCollider>();
                barCol.size = new Vector3(spec.DoorWidth + 0.40f, 2.4f, 0.25f);
                SetRef(store, "catBar", barCol);

                if (spec.AutoDoor) BuildStoreAutoDoor(go, store, spec);
                else BuildStoreLeaf(go, store, spec, set);
            }

            Debug.Log("[SR] 可进入的店 " + SRBlock.Stores.Count + " 间（每关抽 3 间开门）");
        }

        /// <summary>临街铺子的玻璃门扇：门轴在本地 -X 那一边，门扇向店里转（绕 +Y）。</summary>
        private static void BuildStoreLeaf(GameObject go, SRStore store, SRBlock.StoreSpec spec, SRBlock.MatSet set)
        {
            float w = spec.DoorWidth;
            float h = spec.DoorHeight;
            const float crack = 0.42f;      // 和 SRStore.crackHeight 一致：黏液店露出的缺口顶

            Material metal = set != null && set.metal != null ? set.metal : null;
            Material glass = set != null ? set.shopGlass : null;
            Material steel = set != null && set.steel != null ? set.steel : metal;
            Material glare = set != null ? (set.glare != null ? set.glare : set.glareSoft) : null;

            var hinge = new GameObject("Hinge");
            hinge.transform.SetParent(go.transform, false);
            hinge.transform.localPosition = new Vector3(-w * 0.5f, 0f, 0f);

            var leaf = new GameObject("Leaf");
            leaf.transform.SetParent(hinge.transform, false);
            Transform l = leaf.transform;

            // 四边窄框 + 中横档（和 SRBlock 原来烤进网格的那扇一个样，只是现在能动）
            Part(l, "StileL", new Vector3(0.025f, h * 0.5f, 0f), new Vector3(0.05f, h, 0.05f), metal);
            Part(l, "StileR", new Vector3(w - 0.025f, h * 0.5f, 0f), new Vector3(0.05f, h, 0.05f), metal);
            Part(l, "TopRail", new Vector3(w * 0.5f, h - 0.03f, 0f), new Vector3(w - 0.04f, 0.06f, 0.05f), metal);
            Part(l, "MidRail", new Vector3(w * 0.5f, crack + 0.02f, 0f), new Vector3(w - 0.04f, 0.04f, 0.05f), metal);
            GameObject kick = Part(l, "Kick", new Vector3(w * 0.5f, 0.08f, 0f), new Vector3(w - 0.04f, 0.16f, 0.05f), metal);

            // 玻璃分上下两块：黏液店把下面那块（连同踢脚）藏掉，看着像被砸掉了一角
            GameObject low = Part(l, "GlassLow", new Vector3(w * 0.5f, (0.16f + crack) * 0.5f, 0f),
                                  new Vector3(w - 0.10f, crack - 0.16f, 0.012f), glass);
            float gy0 = crack + 0.04f, gy1 = h - 0.05f;
            Part(l, "Glass", new Vector3(w * 0.5f, (gy0 + gy1) * 0.5f, 0f),
                 new Vector3(w - 0.10f, gy1 - gy0, 0.012f), glass);
            if (glare != null)
                Part(l, "Glare", new Vector3(w * 0.5f, (gy0 + gy1) * 0.5f, 0.008f),
                     new Vector3(w - 0.12f, gy1 - gy0 - 0.04f, 0.002f), glare);

            // 横向推杆 + 告示牌（朝街那一面）
            float barW = w * 0.62f;
            Part(l, "PushBar", new Vector3(w * 0.5f, 1.04f, 0.058f), new Vector3(barW, 0.036f, 0.036f), steel);
            Part(l, "PushBarL", new Vector3(w * 0.5f - barW * 0.42f, 1.04f, 0.030f), new Vector3(0.036f, 0.036f, 0.070f), steel);
            Part(l, "PushBarR", new Vector3(w * 0.5f + barW * 0.42f, 1.04f, 0.030f), new Vector3(0.036f, 0.036f, 0.070f), steel);
            if (set != null && set.priceTag != null)
                Part(l, "Notice", new Vector3(w * 0.72f, 1.46f, 0.025f), new Vector3(0.13f, 0.09f, 0.006f), set.priceTag);

            var leafCol = leaf.AddComponent<BoxCollider>();
            leafCol.center = new Vector3(w * 0.5f, h * 0.5f, 0f);
            leafCol.size = new Vector3(w, h, 0.06f);

            // 黏液店门里地上的碎玻璃（很小、很暗：只是给走到门口的老鼠一点「这里破了」的线索）
            var shards = new GameObject("Shards");
            shards.transform.SetParent(go.transform, false);
            Vector3[] at = { new Vector3(-w * 0.05f, 0.004f, -0.28f), new Vector3(w * 0.18f, 0.004f, -0.45f),
                             new Vector3(w * 0.34f, 0.004f, -0.20f), new Vector3(w * 0.08f, 0.004f, 0.18f) };
            for (int k = 0; k < at.Length; k++)
            {
                GameObject bit = Part(shards.transform, "Shard", at[k],
                                      new Vector3(0.10f - k * 0.015f, 0.006f, 0.06f + k * 0.01f),
                                      k % 2 == 0 ? glass : (glare != null ? glare : glass));
                bit.transform.localRotation = Quaternion.Euler(0f, 23f + k * 47f, 0f);
            }
            shards.SetActive(false);

            SetRef(store, "hinge", hinge.transform);
            SetRef(store, "kick", kick);
            SetRef(store, "lowerGlass", low);
            SetRef(store, "shards", shards);
            SetRef(store, "leafCollider", leafCol);
        }

        /// <summary>超市 / 肉店：接管最近的那樘自动门，加整樘挡板 + 两块「只开一条缝」的挡板。</summary>
        private static void BuildStoreAutoDoor(GameObject go, SRStore store, SRBlock.StoreSpec spec)
        {
            SRAutoDoor best = null;
            float bestD = 2f;
            foreach (SRAutoDoor d in _autoDoors)
            {
                if (d == null) continue;
                Vector3 a = d.transform.position, b = spec.DoorCenter;
                float dist = new Vector2(a.x - b.x, a.z - b.z).magnitude;
                if (dist < bestD) { bestD = dist; best = d; }
            }
            if (best == null) Debug.LogWarning("[SR] " + go.name + " 找不到自己的自动门");
            SetRef(store, "autoDoor", best);

            float w = spec.DoorWidth;
            float h = spec.DoorHeight + 0.3f;
            BoxCollider Plate(string name)
            {
                var p = new GameObject(name);
                p.transform.SetParent(go.transform, false);
                var c = p.AddComponent<BoxCollider>();
                c.center = new Vector3(0f, h * 0.5f, 0f);
                c.size = new Vector3(w, h, 0.10f);
                return c;
            }

            BoxCollider block = Plate("DoorBlock");
            // 两块挡板的位置 / 宽度由 SRStore 按 jamGap 运行时算，这里给个占位
            BoxCollider jamL = Plate("DoorJamL");
            BoxCollider jamR = Plate("DoorJamR");
            jamL.enabled = false;
            jamR.enabled = false;

            SetRef(store, "autoBlock", block);
            SetRef(store, "autoJamL", jamL);
            SetRef(store, "autoJamR", jamR);
        }

        /// <summary>一扇门：玻璃 + 铝框 + 收口密封条。lead = 收口所在的本地 X 方向（+1 右 / -1 左）。</summary>
        private static GameObject BuildDoorLeaf(Transform parent, string name, Vector3 localPos,
                                                float w, float h, SRBlock.MatSet set, float lead)
        {
            var leaf = new GameObject(name);
            leaf.transform.SetParent(parent, false);
            leaf.transform.localPosition = localPos;

            // 玻璃
            Part(leaf.transform, "Glass", Vector3.zero,
                 new Vector3(w - 0.055f, h - 0.055f, 0.012f), set.shopGlass);
            // 玻璃上的斜向反光（和固定幕墙同一张图）：不然两扇透明门就是两根空框
            // 两扇门合起来 3 米宽、2.6 米高，用满强度会变成两道很宽的白光 —— 和 GlazeSpan 一样走柔的那档。
            Material doorGlare = set.glareSoft != null ? set.glareSoft : set.glare;
            if (doorGlare != null)
                Part(leaf.transform, "Glare", new Vector3(0f, 0f, -0.008f),
                     new Vector3(w - 0.075f, h - 0.075f, 0.002f), doorGlare);
            // 四边铝框
            // 上下横框 5 公分；外侧竖框 4.5 公分；**对开那一侧只做 2.4 公分**。
            // 原来四边都是 5 公分，两扇合上时中间就是一根 10 公分的灰柱子 —— 关着门看像门被堵住了。
            float bar = 0.05f;
            float outer = 0.045f;
            float leadBar = 0.024f;
            Part(leaf.transform, "FrameTop", new Vector3(0f, h * 0.5f - bar * 0.5f, 0f),
                 new Vector3(w, bar, 0.045f), set.shopAlu);
            Part(leaf.transform, "FrameBottom", new Vector3(0f, -h * 0.5f + bar * 0.5f, 0f),
                 new Vector3(w, bar, 0.045f), set.shopAlu);
            Part(leaf.transform, "FrameOut", new Vector3(-lead * (w * 0.5f - outer * 0.5f), 0f, 0f),
                 new Vector3(outer, h, 0.045f), set.shopAlu);
            Part(leaf.transform, "FrameLead", new Vector3(lead * (w * 0.5f - leadBar * 0.5f), 0f, 0f),
                 new Vector3(leadBar, h, 0.042f), set.shopAlu);
            // 收口那一侧一道橡皮密封条（细，但正对着看就是一条黑线，门才像门）
            Part(leaf.transform, "Seal", new Vector3(lead * (w * 0.5f - 0.010f), 0f, 0f),
                 new Vector3(0.014f, h - 0.09f, 0.052f), set.shopMat);

            return leaf;
        }

        private static GameObject Part(Transform parent, string name, Vector3 localPos,
                                       Vector3 size, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        /// <summary>
        /// 商店里能吃的东西：坐标由 SRBlock 在生成超市 / 肉店时登记，这里只负责让它们真的存在。
        /// 每一块都是独立的 NetworkObject —— 吃掉状态要同步，谁先抢到谁回耐力。
        /// </summary>
        private static void BuildShopFood()
        {
            if (SRBlock.FoodSpots.Count == 0)
            {
                Debug.LogWarning("[SR] 没有商店食物点：SRBlock 里两间店没生成？");
                return;
            }

            var root = new GameObject("ShopFood");
            Material produceMat = MakeMat("FoodProduce", new Color(0.52f, 0.70f, 0.28f), null);
            Material meatMat = MakeMat("FoodMeat", new Color(0.78f, 0.34f, 0.30f), null);
            Material boneMat = MakeMat("FoodBone", new Color(0.92f, 0.89f, 0.80f), null);

            // 一点自发光：店里本来就没有实时光，纯反照率的食物会糊成一团深色，
            // 而"看得见才敢走进去拿"。
            Emissive(produceMat, new Color(0.06f, 0.10f, 0.03f));
            Emissive(meatMat, new Color(0.12f, 0.04f, 0.04f));
            Emissive(boneMat, new Color(0.05f, 0.05f, 0.04f));

            // 有贴图的肉/果菜材质（SRBlock 建店时已经做好）：方块红肉在老鼠眼里就是一块红砖，
            // 这里优先用带花纹的那套。
            SRBlock.MatSet set = SRBlock.LastMat;
            Material meatTex = set != null && set.meatRaw != null ? set.meatRaw : meatMat;
            Material fatTex = set != null && set.meatFat != null ? set.meatFat : boneMat;
            Material boneTex = set != null && set.meatBone != null ? set.meatBone : boneMat;

            int index = 0;
            foreach (SRBlock.ShopFoodSpot spot in SRBlock.FoodSpots)
            {
                var go = new GameObject("ShopFood_" + index);
                go.transform.SetParent(root.transform, false);
                go.transform.position = spot.Pos;
                go.AddComponent<NetworkObject>();

                var food = go.AddComponent<SRFood>();
                SetInt(food, "kind", spot.Kind);

                GameObject visual = spot.Kind == SRFood.KindMeat
                    ? BuildMeatVisual(meatTex, fatTex, boneTex, index)
                    : BuildProduceVisual(produceMat, set, index);

                visual.name = "Visual";
                visual.transform.SetParent(go.transform, false);
                visual.transform.localPosition = Vector3.zero;
                visual.transform.localRotation = Quaternion.Euler(0f, index * 53f, 0f);

                SetRef(food, "visual", visual);
                index++;
            }

            Debug.Log("[SR] 商店食物 " + index + " 份");
        }

        /// <summary>
        /// 两道双拉杆门后面各摆一份补耐力的食物（和超市里同一种）：储物间（棚子）里、老鼠洞闸门后的凹槽里。
        /// 同时记下两处「也许会放奶酪」的点 —— 每回合由 SRGame 随机决定第三块奶酪放不放进其中一道门后。
        /// 必须在 BuildVault / BuildMouseHole 之后调用：落地射线要打到它们的地面。
        /// </summary>
        private static void BuildGateFood()
        {
            var root = new GameObject("GateFood");
            Material produceMat = MakeMat("FoodProduce", new Color(0.52f, 0.70f, 0.28f), null);
            Emissive(produceMat, new Color(0.06f, 0.10f, 0.03f));
            SRBlock.MatSet set = SRBlock.LastMat;

            // 储物间中心 (31, -24.3)，内净 4.6 × 4.6；老鼠洞凹槽 x 107..109、z -27..-25.5（洞口在 z -27 的墙上）。
            Vector3[] food =
            {
                new Vector3(29.6f, 0f, -25.4f),     // 储物间左后角
                new Vector3(107.3f, 0f, -26.0f),    // 老鼠洞凹槽左侧（离洞口 0.9 米，不会误钻进洞）
            };
            Vector3[] cheese =
            {
                new Vector3(31.6f, 0f, -24.0f),     // 储物间中间偏右
                new Vector3(108.7f, 0f, -26.0f),    // 老鼠洞凹槽右侧
            };

            for (int i = 0; i < food.Length; i++)
            {
                var go = new GameObject("GateFood_" + i);
                go.transform.SetParent(root.transform, false);
                go.transform.position = SnapToSurface(food[i], 0.002f);
                go.AddComponent<NetworkObject>();

                var comp = go.AddComponent<SRFood>();
                SetInt(comp, "kind", SRFood.KindSnack);

                GameObject visual = BuildProduceVisual(produceMat, set, i * 3 + 1);
                visual.name = "Visual";
                visual.transform.SetParent(go.transform, false);
                visual.transform.localPosition = Vector3.zero;
                visual.transform.localRotation = Quaternion.Euler(0f, i * 71f, 0f);
                SetRef(comp, "visual", visual);
            }

            _gateCheeseSpots = new Vector3[cheese.Length];
            for (int i = 0; i < cheese.Length; i++) _gateCheeseSpots[i] = SnapToSurface(cheese[i], CheeseLift);

            Debug.Log("[SR] 门后食物 " + food.Length + " 份，门后奶酪候选点 " + _gateCheeseSpots.Length + " 个");
        }

        private static GameObject BuildProduceVisual(Material fallback, SRBlock.MatSet set, int index)
        {
            var root = new GameObject("Produce");
            Material mat = fallback;

            // 有果菜色板就用它：绿卷心菜 / 红苹果 / 橙子按序轮换，一堆里不会全是同一个颜色。
            if (set != null && set.fruit != null && set.fruit.Length > 0)
                mat = set.fruit[index % set.fruit.Length];

            var body = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            body.name = "Body";
            body.transform.SetParent(root.transform, false);
            body.transform.localScale = new Vector3(0.19f, 0.17f, 0.19f);
            body.transform.localPosition = new Vector3(0f, 0.085f, 0f);
            UnityEngine.Object.DestroyImmediate(body.GetComponent<Collider>());
            body.GetComponent<Renderer>().sharedMaterial = mat;

            // 两颗一组，看着像"一把菜"而不是一颗球
            if (index % 2 == 0)
            {
                var extra = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                extra.name = "Extra";
                extra.transform.SetParent(root.transform, false);
                extra.transform.localScale = new Vector3(0.14f, 0.13f, 0.14f);
                extra.transform.localPosition = new Vector3(0.15f, 0.065f, 0.03f);
                UnityEngine.Object.DestroyImmediate(extra.GetComponent<Collider>());
                extra.GetComponent<Renderer>().sharedMaterial = mat;
            }

            return root;
        }

        /// <summary>
        /// 一片切肉：扁椭球肉 + 下面露一圈白色脂肪 + 一根骨头。
        ///
        /// 原来是 26×13×20 公分的方块 —— 老鼠视角下那就是一块红砖，
        /// 而它正好摆在玩家够得着的地方，是整个肉店里被看得最仔细的物体。
        /// </summary>
        private static GameObject BuildMeatVisual(Material meat, Material fat, Material bone, int index)
        {
            var root = new GameObject("Meat");

            // 脂肪边：压扁的白圆柱，比肉大一圈，从下面露出来
            var fatGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            fatGo.name = "Fat";
            fatGo.transform.SetParent(root.transform, false);
            fatGo.transform.localScale = new Vector3(0.276f, 0.010f, 0.228f);
            fatGo.transform.localPosition = new Vector3(0f, 0.020f, 0f);
            UnityEngine.Object.DestroyImmediate(fatGo.GetComponent<Collider>());
            fatGo.GetComponent<Renderer>().sharedMaterial = fat;

            // 肉：扁圆柱（一片切好的牛排），比脂肪小一圈 —— 脂肪只在边缘露出细细一条
            // 之前这里用的是压扁的球体，球顶是个圆穹 → 一块红饼扣在白盘上，读成汉堡。
            var body = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            body.name = "Body";
            body.transform.SetParent(root.transform, false);
            body.transform.localScale = new Vector3(0.252f, 0.023f, 0.206f);
            body.transform.localPosition = new Vector3(0f, 0.043f, 0f);
            body.transform.localRotation = Quaternion.Euler(0f, index * 37f, 0f);
            UnityEngine.Object.DestroyImmediate(body.GetComponent<Collider>());
            body.GetComponent<Renderer>().sharedMaterial = meat;

            // 骨头：横躺在肉片边上，一半压在肉下面，露出来的才是骨节
            var boneGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            boneGo.name = "Bone";
            boneGo.transform.SetParent(root.transform, false);
            boneGo.transform.localScale = new Vector3(0.026f, 0.062f, 0.026f);
            boneGo.transform.localPosition = new Vector3(0.088f, 0.030f, -0.030f);
            boneGo.transform.localRotation = Quaternion.Euler(0f, index * 37f + 18f, 82f);
            UnityEngine.Object.DestroyImmediate(boneGo.GetComponent<Collider>());
            boneGo.GetComponent<Renderer>().sharedMaterial = bone;

            return root;
        }

        private static void Emissive(Material mat, Color color)
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", color);
            EditorUtility.SetDirty(mat);
        }

        /// <summary>
        /// 「接触阴影」用的材质：一张径向渐变的黑色柔片，Unlit + 透明。
        ///
        /// 为什么需要它：奶酪是贴地的（底面离地 3 毫米），但这一关的光照是傍晚低角度，
        /// 点光又不投影 —— 没有影子，一块靠在地上的黄板子在巷子里照样读成「飘着」。
        /// 一张贴地的柔片比开实时点光阴影便宜得多，也不会在低分辨率下糊成一圈锯齿。
        /// 注意：Unlit/Transparent 没有 _Color，浓度只能靠贴图本身的 alpha（见 cheese_shadow.png）。
        /// </summary>
        private static Material CheeseShadowMat()
        {
            const string texPath = "Assets/Art/Block/Tex/cheese_shadow.png";
            string path = MatRoot + "/CheeseShadow.mat";

            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Unlit/Transparent"));
                AssetDatabase.CreateAsset(mat, path);
            }

            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (tex == null)
            {
                AssetDatabase.ImportAsset(texPath, ImportAssetOptions.ForceSynchronousImport);
                tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            }
            if (tex != null) mat.mainTexture = tex;

            // 地面是 2000 档的不透明几何：排在它之后画，否则整片柔光会被地面盖掉
            mat.renderQueue = 3005;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void BuildCheeses(Material cheeseMat, Material spill)
        {
            Material shadowMat = CheeseShadowMat();
            // 所有奶酪点 + 它们在哪些局上场（levelMask）。每关的数量必须和 SRLevels 表一致：
            //   街区 1 = 2 块、街区 2 = 3 块、街区 3 = 4 块；冰箱 1/2/3 = 2/3/4 块；
            //   联机第 1 回合 = 联机位那 3 块，之后每回合多 2 块（先借街区关的点，再用 Cheese_9..14）。
            Vector3 f = FridgeOrigin;
            var spots = new List<(string name, Vector3 pos, int mask, float originY)>
            {
                ("Cheese_1", new Vector3(12f, 0f, -5.4f),   L1 | MP, 0.8f),       // 主街南侧店门前
                ("Cheese_2", new Vector3(72f, 0f, -23f),    L2 | L3 | MP, 0.8f),  // 后巷东段
                ("Cheese_3", new Vector3(31f, 0f, -24.3f),  L3 | MP, 0.8f),       // 储物间里（要开门）
                ("Cheese_4", new Vector3(-5f, 0f, 5.6f),    L1, 0.8f),            // 主街北侧人行道西头
                ("Cheese_5", new Vector3(44.2f, 0f, 18f),   L2, 0.8f),            // 横街北段西侧人行道
                ("Cheese_6", new Vector3(29f, 0f, -15f),    L2, 0.8f),            // 庭院
                ("Cheese_7", new Vector3(90f, 0f, 5.6f),    L3, 0.8f),            // 主街北侧人行道东段
                ("Cheese_8", new Vector3(96f, 0f, -25.5f),  L3, 0.8f),            // 后巷东头、老鼠洞前

                // 联机加点：第 4 回合起（3 → 5 → 7 用完 Cheese_1..8 之后）每回合多两块，最多 14 块
                ("Cheese_9",  new Vector3(105f, 0f, 4.8f),  MPX, 0.8f),          // 主街北侧人行道最东头
                ("Cheese_10", new Vector3(-20f, 0f, -4.8f), MPX, 0.8f),          // 主街南侧人行道最西头
                ("Cheese_11", new Vector3(57.8f, 0f, -33f), MPX, 0.8f),          // 横街南段东侧人行道（后巷以南）
                ("Cheese_12", new Vector3(33f, 0f, -11f),   MPX, 0.8f),          // 庭院东边
                ("Cheese_13", new Vector3(-8f, 0f, -23.5f), MPX, 0.8f),          // 后巷西段路面
                ("Cheese_14", new Vector3(57.8f, 0f, 24f),  MPX, 0.8f),          // 横街北段东侧人行道

                // 联机每回合都有的两块（叠在上面那套之外）：挨着两只老鼠的出生点（出生时脸朝 +Z）。
                ("BonusCheese_1", new Vector3(-6.8f, 0f, 0.8f),  MPB, 0.8f),     // 鼠 A 出生点右前方
                ("BonusCheese_2", new Vector3(53.2f, 0f, 0.8f),  MPB, 0.8f),     // 鼠 B 出生点右前方

                // 冰箱：y = 那一层的板顶，射线从板顶上方 0.4 米往下找。
                ("Food_1", f + new Vector3(-5f, 0f, 0.5f),    F1, 0.4f),               // 地面
                ("Food_2", f + new Vector3(-5f, 0.6f, -2.5f), F1 | F3, 1.0f),          // 一层架
                ("Food_3", f + new Vector3(4f, 0f, 3.5f),     F2 | F3, 0.4f),          // 地面，离门最近
                ("Food_4", f + new Vector3(2.5f, 0.6f, -2f),  F2, 1.0f),               // 一层架
                ("Food_5", f + new Vector3(5f, 1.2f, -4f),    F2 | F3, 1.6f),          // 二层架
                ("Food_6", f + new Vector3(-0.5f, 1.2f, -4.2f), F3, 1.6f),             // 二层架
            };

            for (int i = 0; i < spots.Count; i++)
            {
                var spot = spots[i];
                var cheese = new GameObject(spot.name);
                // 按实际地面落点摆，再抬 CheeseLift —— 手填的 y 跟不上人行道 / 石板的真实高度。
                cheese.transform.position = SnapToSurface(spot.pos, CheeseLift, spot.originY);
                cheese.AddComponent<NetworkObject>();
                var cheeseComp = cheese.AddComponent<SRCheese>();
                SetInt(cheeseComp, "levelMask", spot.mask);
                // 上下浮动关掉：奶酪要「放在地上」。醒目程度靠自转 + 头顶那盏点光，
                // 不靠浮空 —— 浮起来的奶酪在鼠眼里就是一块飘着的黄板子。
                SetFloat(cheeseComp, "bobHeight", 0f);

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

                    // 模型的轴心不一定在脚底，缩完之后按包围盒把**底面**压到奶酪根节点上。
                    // 根节点已经抬了 CheeseLift（3 毫米），这里再额外加任何余量都会变成浮空 ——
                    // 之前这里写的 +0.05 就是「奶酪悬在石板上面」的直接原因。
                    Bounds b = WorldBounds(visual);
                    visual.transform.position += Vector3.up * (cheese.transform.position.y - b.min.y);

                    // 贴地的一片接触阴影：让「放在地上」这件事在画面上成立。
                    // 必须加在底面对齐之后 —— 它也会被 WorldBounds 收进去，先加会把对齐算错。
                    var shadow = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    shadow.name = "ContactShadow";
                    shadow.transform.SetParent(cheese.transform, false);
                    shadow.transform.localPosition = new Vector3(0f, 0.004f, 0f);
                    shadow.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    shadow.transform.localScale = new Vector3(0.34f, 0.26f, 1f);
                    UnityEngine.Object.DestroyImmediate(shadow.GetComponent<Collider>());
                    shadow.GetComponent<Renderer>().sharedMaterial = shadowMat;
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
            // 单人关卡流程（联机时不工作）。和 SRGame 在同一个物体上，SRGame 用 GetComponent 找它。
            go.AddComponent<SRLevelDirector>();

            // 房主当鼠 A：三个人进房时顺序是 房主=鼠A、客人1=鼠B、客人2=猫。
            // 想让房主当猫就勾 true（此时顺序反过来：房主=猫）。
            SetBool(game, "hostPlaysCat", false);
            // 被抓之后当 12 秒鬼魂：够它飘到奶酪旁边、给活着的同伴报一次点，也给了猫追第二只的时间。
            SetFloat(game, "ghostSeconds", 12f);
            SetFloat(game, "continueDelay", 1.5f);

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
            WireCoopDoor(door, "DoorOpen", leverA, leverB, new Vector3(0f, 3.4f, 0f));
        }

        /// <summary>两根拉杆、2.5 秒内都拉亮才开的门（储物间门和老鼠洞闸门共用）。</summary>
        private static void WireCoopDoor(GameObject door, string openLabel, Interactable leverA, Interactable leverB, Vector3 openOffset)
        {
            var coop = door.GetComponent<CoopDoor>();
            var isOpen = door.GetComponent<SyncedBool>();
            SetString(isOpen, "label", openLabel);
            SetVector3(coop, "openOffset", openOffset);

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

        private static void WireGame(GameObject game, Interactable leverA, Interactable leverB)
        {
            var sr = game.GetComponent<SRGame>();
            SetFloat(sr, "respawnSeconds", 2f);
            if (leverA != null) SetRef(sr, "leverA", leverA.transform);
            if (leverB != null) SetRef(sr, "leverB", leverB.transform);
            SetVector3(sr, "leverSoloA", _leverSoloA);
            SetVector3(sr, "leverSoloB", _leverSoloB);
            SetVector3(sr, "leverCoopA", _leverCoopA);
            SetVector3(sr, "leverCoopB", _leverCoopB);

            var so = new SerializedObject(sr);
            var spots = so.FindProperty("gateCheeseSpots");
            if (spots != null)
            {
                spots.arraySize = _gateCheeseSpots.Length;
                for (int i = 0; i < _gateCheeseSpots.Length; i++) spots.GetArrayElementAtIndex(i).vector3Value = _gateCheeseSpots[i];
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        /// <summary>
        /// 单人模式的猫 bot：和玩家猫同一个模型、同样 42 公分高；沿后巷、贴着储物间门前来回走。
        /// 场景里默认隐藏，单人开局时 SRGame 才打开它。
        /// </summary>
        /// <summary>
        /// 三只猫 bot，按名字排序 = 关卡里打开的先后（街区 1 只开 CatBot_0，街区 3 三只全开）。
        /// </summary>
        private static void BuildCatBots(Material catMat, Material catEyeMat)
        {
            // 0：后巷西段、储物间门前那条 1.3 米宽的过道（z -20.3），x 27 → 60。
            BuildCatBot("CatBot_0", new Vector3(27f, 0f, -20.3f), new Vector3(60f, 0f, -20.3f), catMat, catEyeMat);
            // 1：主街北侧人行道（路灯和行道树之间，z 6.3），x 5 → 45。起点背对老鼠出生点。
            BuildCatBot("CatBot_1", new Vector3(5f, 0f, 6.3f), new Vector3(45f, 0f, 6.3f), catMat, catEyeMat);
            // 2：后巷东段，守着老鼠洞那头（z -22.5），x 66 → 100。
            BuildCatBot("CatBot_2", new Vector3(66f, 0f, -22.5f), new Vector3(100f, 0f, -22.5f), catMat, catEyeMat);
        }

        private static SRCatBot BuildCatBot(string name, Vector3 from, Vector3 to, Material catMat, Material catEyeMat)
        {
            var root = new GameObject(name);

            Vector3 a = SnapToSurface(from, 0f);
            Vector3 b = SnapToSurface(to, 0f);
            root.transform.position = a;
            root.transform.rotation = Quaternion.LookRotation(new Vector3(b.x - a.x, 0f, b.z - a.z).normalized);

            GameObject model = SpawnModelChild(CatModelPath, root.transform);
            if (model != null)
            {
                AssignCatMaterials(model, catMat, catEyeMat);
                FitToHeight(model, 0.42f);
                Bounds mb = WorldBounds(model);
                model.transform.position += Vector3.up * (root.transform.position.y - mb.min.y);
                // 机器人猫的位移由 SRCatBot 驱动，腿由同一套程序化骨骼按位移摆动。
                RigCat(model, root);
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

        /// <summary>
        /// 把模型原地转 180°（绕 Y）。猫模型的脸朝 +Z，而角色前进方向是 -Z。
        /// 绕自身枢轴转会把身体甩到一边（枢轴不在网格中心），所以转完按包围盒把 XZ 拉回去。
        /// </summary>
        private static void FaceForward180(GameObject model)
        {
            Bounds before = WorldBounds(model);
            Vector3 centerBefore = before.center;

            model.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

            Bounds after = WorldBounds(model);
            model.transform.position += new Vector3(
                centerBefore.x - after.center.x, 0f, centerBefore.z - after.center.z);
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
        private static Vector3 SnapToSurface(Vector3 p, float lift, float originY = 0.8f)
        {
            Physics.SyncTransforms();

            var origin = new Vector3(p.x, originY, p.z);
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
