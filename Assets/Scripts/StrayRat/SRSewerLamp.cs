// @role 下水道的旧灯：亮度轻微抖动，像接触不良的荧光灯。纯表现。
// @tune Flicker:float:0-1:抖动幅度（0 = 恒亮）

using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 下水道里唯一的光源是几盏快坏掉的灯。轻微的不稳定比恒亮更有「地下」的感觉，
    /// 但幅度必须小 —— 老鼠眼高只有 24 厘米，光一晃整个画面都在抖。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Light))]
    public sealed class SRSewerLamp : MonoBehaviour
    {
        [SerializeField] private float flicker = 0.12f;
        [SerializeField] private float speed = 7.5f;

        private Light _light;
        private float _baseIntensity;
        private float _phase;

        private void Awake()
        {
            _light = GetComponent<Light>();
            _baseIntensity = _light.intensity;
            _phase = Random.Range(0f, 100f);
        }

        private void Update()
        {
            float noise = Mathf.PerlinNoise(_phase, Time.time * speed) - 0.5f;
            float dip = Mathf.Sin(Time.time * speed * 2.3f + _phase) * 0.35f;
            _light.intensity = _baseIntensity * (1f + (noise + dip) * flicker);
        }
    }
}
