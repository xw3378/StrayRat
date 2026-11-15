# Tunables

Generated from `@tune` headers by the menu `CGDD/Export Trace Docs`. Hand edits are overwritten on the next export.

| Script | Field | Type | Range | Default | Note |
| --- | --- | --- | --- | --- | --- |
| SRCat | CatchRange | float | 0.8-4 | — | 抓取判定距离（米） |
| SRCat | CatchCooldown | float | 0.3-5 | — | 两次抓取之间的冷却（秒） |
| SRCat | PingSeconds | float | 0.3-3 | — | 脚步声圆环停留时间（秒） |
| SRCat | PingMaxRadius | float | 0.5-4 | — | 圆环最大半径（米），越大越像「很远都听得见」 |
| SRCheese | BobHeight | float | 0-0.5 | — | 上下浮动幅度（米），纯本地表现 |
| SRCheese | SpinDegreesPerSecond | float | 0-180 | — | 自转速度（度/秒），让奶酪在暗处更显眼 |
| SRGame | GhostSeconds | float | 3-40 | — | 被抓后当鬼魂的时间（秒），同时也是猫「双杀」的时间窗 |
| SRGame | RestartSeconds | float | 2-30 | — | 回合结束后多久自动重开（秒） |
| SRHud | UiScale | float | 0.6-2 | — | 整体界面缩放（1 为 1080p 基准） |
| SRHud | ToastSeconds | float | 1-6 | — | 提示条停留时间（秒） |
| SRMover | RatSpeed | float | 2-8 | — | 老鼠移速（米/秒） |
| SRMover | CatSpeed | float | 2-9 | — | 猫移速（米/秒），略高于老鼠才有追逐压力 |
| SRMover | SprintMultiplier | float | 1-2.5 | — | 冲刺倍率，乘在基础移速上 |
| SRMover | GhostSpeedMultiplier | float | 0.5-2 | — | 被抓住后幽灵状态的移速倍率 |
| SRMover | LookSensitivity | float | 0.5-6 | — | 按住右键时的转视角灵敏度（度/像素） |
| SRMover | Gravity | float | -40--5 | — | 重力加速度（米/秒²） |
| SRRat | PickupRange | float | 0.5-4 | — | 收奶酪判定距离（米） |
| SRRat | InteractRange | float | 0.5-5 | — | 拉杆判定距离（米） |
| SRRat | SoundInterval | float | 0.2-2 | — | 脚步声上报间隔（秒），越小猫听得越勤 |
| SRRat | SoundHearRange | float | 5-40 | — | 猫能听见的范围（米），超出服务器不转发 |
| SRRat | SmellCooldown | float | 2-20 | — | 嗅觉冷却（秒） |
| SRRat | SmellSeconds | float | 0.5-3 | — | 气味线显示时间（秒） |
| SRRole | SprintMaxSeconds | float | 1-10 | — | 一次冲刺最长持续时间（秒） |
| SRRole | SprintRegenPerSecond | float | 0.1-5 | — | 耐力每秒恢复量（秒/秒），越小越难连续冲刺 |

