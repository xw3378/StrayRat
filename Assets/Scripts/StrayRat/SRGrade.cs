// @role 全屏黄昏调色（暖高光 / 冷暗部 / 暗角 / 极淡颗粒），挂在每台相机上。
// @calls Assets/Resources/StrayRat/DuskGrade.shader
// @usedby SRDusk.cs
// 工程用的是内置渲染管线且没装后处理包，所以这层只能自己写；
// UI 是 IMGUI 画的（OnGUI 在相机之后绘制），不受这里影响，HUD 不会被压暗。
using UnityEngine;

namespace StrayRat
{
    [RequireComponent(typeof(Camera))]
    [DisallowMultipleComponent]
    public class SRGrade : MonoBehaviour
    {
        private static Material _mat;
        private static bool _shaderMissingLogged;

        private void OnRenderImage(RenderTexture src, RenderTexture dst)
        {
            if (_mat == null)
            {
                Shader shader = Resources.Load<Shader>("StrayRat/DuskGrade");
                if (shader == null)
                {
                    if (!_shaderMissingLogged)
                    {
                        _shaderMissingLogged = true;
                        Debug.LogWarning("[SR] 找不到 Resources/StrayRat/DuskGrade.shader，跳过调色");
                    }
                    Graphics.Blit(src, dst);
                    return;
                }

                _mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            }

            Graphics.Blit(src, dst, _mat);
        }
    }
}
