# Tunables

Generated from `@tune` headers by the menu `CGDD/Export Trace Docs`. Hand edits are overwritten on the next export.

| Script | Field | Type | Range | Default | Note |
| --- | --- | --- | --- | --- | --- |
| SRCat | CatchRange | float | 0.8-4 | — | 抓取判定距离（米） |
| SRCat | CatchCooldown | float | 0.3-5 | — | 两次抓取之间的冷却（秒） |
| SRCat | PingSeconds | float | 0.3-3 | — | 脚步声圆环停留时间（秒） |
| SRCat | PingMaxRadius | float | 0.5-4 | — | 圆环最大半径（米），越大越像「很远都听得见」 |
| SRCatAnim | ReferenceSpeed | float | 0.5-6 | — | 步频按 1 倍速对应的移动速度（米/秒） |
| SRCatAnim | MaxPlaybackRate | float | 0.5-4 | — | 步频最快几倍 |
| SRCatAnim | StopSpeed | float | 0-0.5 | — | 低于这个速度算站住（米/秒） |
| SRCatAnim | StrideDegrees | float | 5-45 | — | 单腿前后摆动的最大角度（度） |
| SRCatBot | Speed | float | 0.3-3 | — | 巡逻步速（米/秒） |
| SRCatBot | ChaseSpeed | float | 1-5 | — | 追击速度（米/秒），低于老鼠冲刺 3.9 |
| SRCatBot | SightDist | float | 3-25 | — | 视野距离（米） |
| SRCatBot | SightDot | float | -1-1 | — | 视野锥宽度（与朝向夹角余弦下限；0.35 ≈ 140° 总视角） |
| SRCatBot | SightClose | float | 0-6 | — | 这个距离以内不看朝向也能察觉（米） |
| SRCatBot | CatchDist | float | 0.3-3 | — | 多近算抓住（米） |
| SRCatBot | LoseSeconds | float | 0.5-10 | — | 看不见多久就放弃追击（秒） |
| SRCheese | BobHeight | float | 0-0.5 | — | 上下浮动幅度（米），纯本地表现 |
| SRCheese | SpinDegreesPerSecond | float | 0-180 | — | 自转速度（度/秒），让奶酪在暗处更显眼 |
| SRCheeseStash | StoreRadius | float | 1-4 | — | 老鼠站在多近能把奶酪放下（米） |
| SRCheeseStash | StartingPile | int | 0-6 | — | 窝里一开局就摆着几块奶酪（纯装饰，不计分） |
| SRFridge | OpenAngle | float | 30-150 | — | 门开到多少度 |
| SRFridge | SwingSeconds | float | 0.1-2 | — | 开 / 关门要多久（秒） |
| SRFridge | LightIntensity | float | 0-20 | — | 门开着时门外那盏灯的亮度 |
| SRGame | GhostSeconds | float | 3-40 | — | 只在 RespawnGhosts 打开时有用：当鬼魂多久后重生（秒） |
| SRGame | ContinueDelay | float | 0-5 | — | 回合结束后多久 CONTINUE 按钮才能按（秒），防止结束那一下正在点鼠标的人误触 |
| SRGame | GateCheeseChance | float | 0-1 | — | 联机每回合第三块奶酪放进某道双拉杆门后（储物间 / 老鼠洞闸门）的概率，否则放在后巷的空地上 |
| SRHud | UiScale | float | 0.6-2 | — | 整体界面缩放（1 为 1080p 基准） |
| SRHud | ToastSeconds | float | 1-6 | — | 没有顶部任务框时（还没分到角色）屏幕中间提示条的停留时间（秒） |
| SRHud | AlertSeconds | float | 1-12 | — | 提示在顶部任务框里闪现、停留多久再恢复成任务（秒） |
| SRHud | SqueakMapSeconds | float | 0.5-6 | — | 吱一声后小地图稳定显示多久（秒），之后闪一下（约 0.45 秒）消失 |
| SRLevels | StartHp | int | 10-200 | 50 | 每关开局的血量 |
| SRLevels | Damage | int | 1-50 | 10 | 被抓 / 被门光照到扣多少血 |
| SRLevels | InvulnSeconds | float | 0-10 | 3 | 被抓后回起点的无敌秒数 |
| SRLevels | DoorWarnSeconds | float | 1-6 | 3 | 冰箱门开之前的预警秒数 |
| SRManhole | Radius | float | 0.6-3 | — | 站在多近算够得着（米） |
| SRMouseHole | EnterRadius | float | 0.2-2 | — | 老鼠离洞口多近算「钻进去」（米） |
| SRMover | RatSpeed | float | 2-8 | — | 老鼠移速（米/秒） |
| SRMover | CatSpeed | float | 2-9 | — | 猫移速（米/秒），略高于老鼠才有追逐压力 |
| SRMover | SprintMultiplier | float | 1-2.5 | — | 猫的冲刺倍率，乘在猫的基础移速上 |
| SRMover | RatSprintVsCat | float | 0.8-2 | — | 老鼠冲刺速度 = 猫冲刺速度 × 这个倍数（1.3 = 快 30%） |
| SRMover | RatAcceleration | float | 4-60 | — | 老鼠加速度（米/秒²），越大起步、急停、急转越利落 |
| SRMover | CatAcceleration | float | 4-60 | — | 猫加速度（米/秒²），比老鼠小，急转时会被甩开 |
| SRMover | CatTurnMultiplier | float | 0.3-1 | — | 猫转视角的速度倍率（老鼠为 1），越小猫转身越慢 |
| SRMover | GhostSpeedMultiplier | float | 0.5-2 | — | 被抓住后幽灵状态的移速倍率 |
| SRMover | LookSensitivity | float | 0.5-6 | — | 按住右键时的转视角灵敏度（度/像素） |
| SRMover | Gravity | float | -40--5 | — | 重力加速度（米/秒²） |
| SRMover | RatRadius | float | 0.05-0.2 | — | 老鼠碰撞半径（米）。比店门虚掩的缝窄，钻得进去 |
| SRMover | RatHeight | float | 0.2-0.4 | — | 老鼠碰撞高度（米）。比黏液店门底下的缺口矮 |
| SRMover | CatRadius | float | 0.12-0.35 | — | 猫碰撞半径（米）。比店门的缝宽，挤不进去 |
| SRMover | CatHeight | float | 0.35-0.8 | — | 猫碰撞高度（米）。比黏液店门底下的缺口高 |
| SRPigeons | WalkRadius | float | 0.2-2 | — | 走路时离鸽群边缘多近会惊飞（米） |
| SRPigeons | SprintRadius | float | 0.5-4 | — | 冲刺时离鸽群边缘多近会惊飞（米） |
| SRPigeons | ReturnSeconds | float | 5-60 | — | 惊飞之后多久飞回来（秒） |
| SRPigeons | CooSeconds | float | 0.5-8 | — | 惊飞时咕咕叫放多久（秒，PigeonCoo 原片 8 秒） |
| SRPigeons | BotHearRange | float | 3-40 | — | 单人时多远以内的猫 bot 会过来查看（米，还要视线畅通） |
| SRPigeons | ModelHeight | float | 0.1-0.5 | — | 鸽子模型站着时有多高（米；老鼠 0.30） |
| SRRat | PickupRange | float | 0.5-4 | — | 收奶酪判定距离（米） |
| SRRat | InteractRange | float | 0.5-5 | — | 拉杆判定距离（米） |
| SRRat | SoundInterval | float | 0.2-2 | — | 脚步声上报间隔（秒），越小猫听得越勤 |
| SRRat | SoundHearRange | float | 5-40 | — | 猫能听见的范围（米），超出服务器不转发 |
| SRRat | SmellCooldown | float | 2-20 | — | 嗅觉冷却（秒） |
| SRRat | SmellSeconds | float | 0.5-3 | — | 气味线显示时间（秒） |
| SRRat | TrailScreenHeight | float | 0.05-0.5 | — | 气味线起点在屏幕上的高度（0 底 1 顶），起点贴地在脚前 |
| SRRat | SqueakCooldown | float | 1-20 | — | 吱一声（左键雷达）的冷却（秒） |
| SRRatAnim | ReferenceSpeed | float | 0.5-6 | — | 动画按 1 倍速播放时对应的移动速度（米/秒） |
| SRRatAnim | MaxPlaybackRate | float | 0.5-4 | — | 动画最快放几倍速 |
| SRRatAnim | StopSpeed | float | 0-0.5 | — | 低于这个速度算站住（米/秒） |
| SRRatAnim | IdleBlendSpeed | float | 1-30 | — | 跑姿和站姿之间切换有多快（越大越快） |
| SRRole | SprintMaxSeconds | float | 1-10 | — | 猫一次冲刺最长持续时间（秒） |
| SRRole | RatStaminaMultiplier | float | 0.3-1.5 | — | 老鼠耐力上限 = 猫的 × 这个值（0.7 = 少 30%） |
| SRRole | StaminaPerSnack | int | 0-100 | — | 每吃一份补耐力的食物，耐力上限多加几点（界面上满格是 100 点），每回合清零 |
| SRRole | GhostAlpha | float | 0.05-0.8 | — | 别人看到的鬼魂老鼠有多不透明（越小越透明） |
| SRRole | SprintRegenPerSecond | float | 0.1-5 | — | 耐力每秒恢复量（秒/秒），越小越难连续冲刺 |
| SRSewerAtmosphere | AmbientInside | float | 0-1 | — | 地下时的环境光强度 |
| SRSewerAtmosphere | FogInside | float | 0-0.2 | — | 地下时的雾浓度（指数平方） |
| SRSewerAtmosphere | BlendSeconds | float | 0.1-3 | — | 进出的过渡时间（秒） |
| SRSewerLamp | Flicker | float | 0-1 | — | 抖动幅度（0 = 恒亮） |
| SRSewerWater | ScrollX | float | 0-0.5 | — | 贴图每秒沿 X 滚动的比例 |
| SRSewerWater | BobHeight | float | 0-0.05 | — | 水面上下起伏幅度（米） |
| SRSpill | SpillRadius | float | 0.5-5 | — | 黏液半径（米），也是猫被黏住的判定范围 |
| SRSpill | StuckSeconds | float | 0.5-6 | — | 猫被黏住多久（秒） |
| SRSpill | SpillLifetime | float | 1-30 | — | 没被踩到时黏液在地上留多久（秒） |
| SRSpill | PickupRange | float | 0.3-2 | — | 老鼠离瓶子多近自动捡起（米） |
| SRStore | AjarAngle | float | 10-45 | — | 奶酪店的门虚掩多少度（32° ≈ 老鼠能过、猫过不去） |
| SRStore | JamWidth | float | 0.2-0.6 | — | 超市 / 肉店被抽中时自动门只开多宽（米） |
| SRStorePuzzle | SprayGap | float | 3-10 | — | 喷雾两次之间隔多少秒（三档：7 / 5.5 / 4.5） |
| SRStorePuzzle | SprayWarn | float | 1-4 | — | 喷之前预警多少秒（三档：2.5 / 2 / 1.5） |
| SRStorePuzzle | SprayLeadIn | float | 0-2 | — | 喷雾声比真正喷出提前多少秒开始（秒） |
| SRStorePuzzle | SprayTail | float | 0-2 | — | 喷完之后喷雾声再持续多少秒（秒） |
| SRStorePuzzle | AlarmVolume | float | 0-1 | — | 喷雾预警（红灯闪）时警报声的音量 |
| SRStorePuzzle | LeverWindow | float | 2-12 | — | 两根拉杆要在多少秒内都拉下（秒） |
| SRStorePuzzle | ClatterCooldown | float | 0.5-6 | — | 易拉罐响一次之后多久才会再响（秒） |
| SRStorePuzzle | GuardPaceSeconds | float | 2-30 | — | 看门猫在店门口来回踱多久（秒） |

