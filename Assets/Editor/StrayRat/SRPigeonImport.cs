// @role 鸽子模型（Resources/StrayRat/Pigeon/Pigeon.fbx）的导入设置 + 生成 PigeonMat 材质（底色 + 法线贴图）：Legacy 动画，把原模型那一条 90 秒的长动画切成几段（走 / 啄食 / 发呆 / 起飞 / 扑翅 / 滑翔 / 落地），法线贴图标成 NormalMap。SRPigeons 运行时按名字播。
// @usedby SRPigeons
//
// 模型来源：网上找的「Realistic Animated Rock Pigeon」（glb），在 Blender 里减面到 6k 三角、贴图缩到 1024、导出成 FBX。
// 原动画 24 fps、0..2176 帧；下面的帧号是逐帧比对骨骼姿态找出来的「首尾最接近」的循环段。

using UnityEditor;
using UnityEngine;

namespace StrayRat.EditorTools
{
    public sealed class SRPigeonImport : AssetPostprocessor
    {
        private const string Folder = "Assets/Resources/StrayRat/Pigeon/";

        private struct Clip
        {
            public string Name;
            public int First, Last;
            public bool Loop;
            public Clip(string name, int first, int last, bool loop) { Name = name; First = first; Last = last; Loop = loop; }
        }

        private static readonly Clip[] Clips =
        {
            new Clip("Walk", 19, 45, true),       // 原地迈步（0~3 秒那段里首尾最接近的一个周期）
            new Clip("TakeOff", 72, 100, false),  // 起飞
            new Clip("Fly", 109, 125, true),      // 扑翅（一个周期 16 帧）
            new Clip("Glide", 200, 280, true),    // 张开翅膀滑翔
            new Clip("Land", 440, 482, false),    // 落地
            new Clip("Peck", 508, 696, true),     // 低头啄食
            new Clip("Idle", 837, 985, true),     // 东张西望
        };

        private void OnPreprocessModel()
        {
            if (!assetPath.StartsWith(Folder) || !assetPath.EndsWith(".fbx")) return;
            var mi = (ModelImporter)assetImporter;
            mi.globalScale = 1f;
            mi.useFileScale = true;
            mi.importCameras = false;
            mi.importLights = false;
            mi.importBlendShapes = false;
            mi.animationType = ModelImporterAnimationType.Legacy;
            mi.importAnimation = true;
            mi.animationCompression = ModelImporterAnimationCompression.KeyframeReduction;
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;

            var list = new ModelImporterClipAnimation[Clips.Length];
            for (int i = 0; i < Clips.Length; i++)
            {
                Clip c = Clips[i];
                list[i] = new ModelImporterClipAnimation
                {
                    name = c.Name,
                    takeName = mi.defaultClipAnimations.Length > 0 ? mi.defaultClipAnimations[0].takeName : c.Name,
                    firstFrame = c.First,
                    lastFrame = c.Last,
                    loopTime = c.Loop,
                    wrapMode = c.Loop ? WrapMode.Loop : WrapMode.ClampForever,
                };
            }
            mi.clipAnimations = list;
        }

        // 鸽子咕咕叫是立体声：3D 音源要单声道才听得出方向
        private void OnPreprocessAudio()
        {
            if (!assetPath.EndsWith("StrayRat/PigeonCoo.mp3") && !assetPath.EndsWith("StrayRat/PigeonFlap.mp3")) return;
            ((AudioImporter)assetImporter).forceToMono = true;
        }

        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Folder)) return;
            var ti = (TextureImporter)assetImporter;
            ti.maxTextureSize = 1024;
            if (assetPath.EndsWith("PigeonNormal.png")) ti.textureType = TextureImporterType.NormalMap;
        }

        // FBX 自带的材质（Import via MaterialDescription）在这个工程里贴图会丢 —— 不靠它：
        // 自己建一个 PigeonMat（Standard：底色贴图 + 法线贴图，哑光），SRPigeons 运行时把它套到每只鸽子上。
        private const string MatPath = Folder + "PigeonMat.mat";

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            foreach (string p in imported)
            {
                if (p.StartsWith(Folder) && !p.EndsWith(".mat"))
                {
                    EditorApplication.delayCall -= EnsureMaterial;
                    EditorApplication.delayCall += EnsureMaterial;
                    return;
                }
            }
        }

        [MenuItem("Stray Rat/Rebuild Pigeon Material", false, 41)]
        private static void EnsureMaterial()
        {
            var diffuse = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "PigeonDiffuse.png");
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "PigeonNormal.png");
            if (diffuse == null) return;

            var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            bool created = mat == null;
            if (created) mat = new Material(Shader.Find("Standard")) { name = "PigeonMat" };

            mat.SetTexture("_MainTex", diffuse);
            mat.SetColor("_Color", Color.white);
            if (normal != null)
            {
                mat.SetTexture("_BumpMap", normal);
                mat.SetFloat("_BumpScale", 1f);
                mat.EnableKeyword("_NORMALMAP");
            }
            mat.SetFloat("_Glossiness", 0.18f);
            mat.SetFloat("_Metallic", 0f);

            if (created) AssetDatabase.CreateAsset(mat, MatPath);
            else EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            Debug.Log("[SR] 鸽子材质 " + (created ? "已生成" : "已更新") + "：" + MatPath);
        }

        /// <summary>如果鸽子没动 / 没贴图（模型比这个脚本先导入了），点这里重新导入一次。</summary>
        [MenuItem("Stray Rat/Reimport Pigeon Model", false, 40)]
        private static void Reimport()
        {
            foreach (string f in new[] { "PigeonNormal.png", "PigeonDiffuse.png", "PigeonAORough.png", "Pigeon.fbx" })
            {
                string p = Folder + f;
                if (AssetDatabase.LoadMainAssetAtPath(p) != null) AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceUpdate);
            }
            EnsureMaterial();
            Debug.Log("[SR] 鸽子模型已重新导入");
        }
    }
}
