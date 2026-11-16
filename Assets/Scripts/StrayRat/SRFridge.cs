// @role 冰箱场景的引用和门的表现：出生点、门轴、门外那盏强光、判定「被门光看见」用的点。开关门的节奏由 SRLevelDirector 驱动。
// @calls SRLevelDirector
// @tune OpenAngle:float:30-150:门开到多少度
// @tune SwingSeconds:float:0.1-2:开 / 关门要多久（秒）
// @tune LightIntensity:float:0-20:门开着时门外那盏灯的亮度

using UnityEngine;

namespace StrayRat
{
    /// <summary>
    /// 灰盒阶段的冰箱：一间带三层架板和坡道的屋子，门在 +Z 一侧。
    /// 这里只放「东西在哪」和「门怎么动」；什么时候开、开了扣不扣血都在 SRLevelDirector。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SRFridge : MonoBehaviour
    {
        [Tooltip("老鼠进冰箱的落点（朝向用它的 Y 轴角度）。")]
        [SerializeField] private Transform spawn;

        [Tooltip("门轴（门板是它的子物体）。")]
        [SerializeField] private Transform doorHinge;

        [Tooltip("门外的强光，门开着时亮。")]
        [SerializeField] private Light doorLight;

        [Tooltip("判定「门口看不看得见老鼠」的起点（门洞中间、门外一点）。")]
        [SerializeField] private Transform doorEye;

        [Tooltip("门开到多少度。")]
        [SerializeField] private float openAngle = 100f;

        [Tooltip("开 / 关门要多久（秒）。")]
        [SerializeField] private float swingSeconds = 0.35f;

        [Tooltip("门开着时门外那盏灯的亮度。")]
        [SerializeField] private float lightIntensity = 9f;

        private float _open;      // 0 = 关，1 = 开
        private bool _wantOpen;

        public Vector3 SpawnPosition => spawn != null ? spawn.position : transform.position;
        public float SpawnYaw => spawn != null ? spawn.eulerAngles.y : 180f;
        public Vector3 DoorEye => doorEye != null ? doorEye.position : transform.position;
        public bool IsOpen => _wantOpen;

        public void SetDoor(bool open) => _wantOpen = open;

        /// <summary>立刻关门（换关时用，不播动画）。</summary>
        public void SnapClosed()
        {
            _wantOpen = false;
            _open = 0f;
            Apply();
        }

        private void Update()
        {
            float target = _wantOpen ? 1f : 0f;
            if (Mathf.Approximately(_open, target)) return;
            float step = swingSeconds <= 0f ? 1f : Time.deltaTime / swingSeconds;
            _open = Mathf.MoveTowards(_open, target, step);
            Apply();
        }

        private void Apply()
        {
            if (doorHinge != null) doorHinge.localRotation = Quaternion.Euler(0f, -openAngle * _open, 0f);
            if (doorLight != null)
            {
                doorLight.intensity = lightIntensity * _open;
                doorLight.enabled = _open > 0.01f;
            }
        }
    }
}
