// @role 把「黄昏」这件事在运行时兜住：相机一律按天空盒清屏 + 挂全屏调色，缺天空盒就自己搭一个。
// @calls SRGrade.cs, Assets/Resources/StrayRat/DuskSky.shader
// @usedby 运行时自动（RuntimeInitializeOnLoadMethod），场景里无需挂任何东西
//
// 为什么不在场景里摆一个组件：玩家相机来自 CMPlayer 预制体，是进局后才 spawn 的，
// 菜单机位又是另一台 —— 两台的 Clear Flags / 调色必须同时正确。放在这里按帧巡检，
// 就不必去改预制体，也不会因为「场景被 SRBuild 重生成」而丢掉。
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StrayRat
{
    public static class SRDusk
    {
        private static SRDuskHost _host;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot()
        {
            // 每次 Play 都会走到这里；掉进新场景时 sceneLoaded 再兜一次。
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;

            if (_host == null)
            {
                var go = new GameObject("SRDusk");
                Object.DontDestroyOnLoad(go);
                _host = go.AddComponent<SRDuskHost>();
            }

            EnsureSkybox();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            EnsureSkybox();
            _host?.Refresh();
        }

        /// <summary>EnsureSkybox 只在「场景里没配天空盒」时兜底，不覆盖美术调好的值。</summary>
        public static void EnsureSkybox()
        {
            if (RenderSettings.skybox != null) return;

            Shader shader = Resources.Load<Shader>("StrayRat/DuskSky");
            if (shader == null) return;

            var mat = new Material(shader) { hideFlags = HideFlags.DontSave };
            RenderSettings.skybox = mat;
            Debug.Log("[SR] 场景没有天空盒，已用 StrayRat/DuskSky 兜底");
        }
    }
}
