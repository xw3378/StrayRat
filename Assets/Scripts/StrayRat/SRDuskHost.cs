// @role 挂在 SRDusk 建出来的常驻对象上，按 0.5 秒巡检一次相机：新 spawn 的玩家相机也能立刻拿到天空盒和调色。
// @usedby SRDusk.cs（运行时创建，不进场景、不落盘）
using UnityEngine;

namespace StrayRat
{
    public class SRDuskHost : MonoBehaviour
    {
        private float _timer;

        private void Update()
        {
            _timer -= Time.unscaledDeltaTime;
            if (_timer > 0f) return;
            _timer = 0.5f;
            Refresh();
        }

        public void Refresh()
        {
            bool hasSky = RenderSettings.skybox != null;

            foreach (Camera cam in Camera.allCameras)
            {
                if (cam == null) continue;

                // Clear Flags 是 SolidColor 的相机永远看不到天空，而「黄昏」一大半在天上
                if (hasSky && cam.clearFlags == CameraClearFlags.SolidColor)
                {
                    cam.clearFlags = CameraClearFlags.Skybox;
                }

                if (cam.GetComponent<SRGrade>() == null)
                {
                    cam.gameObject.AddComponent<SRGrade>();
                }
            }
        }
    }
}
