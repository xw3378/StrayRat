// @role 单人模式的关卡表：3 关街区 + 3 关冰箱，每关一行数字（奶酪数、猫 bot 数与速度视野、冰箱门节奏）。照 GameTwo 的 NbLevels 改写。
// @calls SRLevelDirector
// @tune StartHp:int:10-200:每关开局的血量
// @tune Damage:int:1-50:被抓 / 被门光照到扣多少血
// @tune InvulnSeconds:float:0-10:被抓后回起点的无敌秒数
// @tune DoorWarnSeconds:float:1-6:冰箱门开之前的预警秒数

namespace StrayRat
{
    /// <summary>一关 = 一组数字。街区读猫的那几列，冰箱读门的那两列。</summary>
    public struct SRLevelCfg
    {
        public string Name;       // HUD 上的名字，例如 "STREET 2"
        public bool Fridge;       // true = 在冰箱里（没有猫，威胁是门）
        public int Cheese;        // 这一关要收几块（必须和 SRBuild 里这一关的奶酪点数一致）
        public int Cats;          // 猫 bot 数量（街区）
        public float Patrol;      // 巡逻速度 m/s
        public float Chase;       // 追击速度 m/s
        public float Sight;       // 视野距离 m
        public float DoorGap;     // 两次开门之间隔多少秒（含预警）
        public float DoorOpen;    // 门开着多少秒
    }

    /// <summary>
    /// 速度这一列有依据：老鼠走 2.6、冲刺 3.9（SRMover）。
    /// 巡逻始终低于走路 ⇒ 正常走就能拉开；追击高于走路、始终低于冲刺 ⇒ 被盯上了必须冲刺才甩得掉。
    /// 第 3 关 3.1 仍低于 3.9，「冲刺一定能脱身」这条底线到最后一关都成立。
    ///
    /// 冰箱照 GameTwo：没有猫，门每隔 DoorGap 秒开一次（最后 3 秒是预警），
    /// 开门那一刻只判一次 —— 门口看得见你就扣血，躲在掩体后面就没事。
    /// </summary>
    public static class SRLevels
    {
        public const int StartHp = 50;
        public const int Damage = 10;
        public const float InvulnSeconds = 3f;
        public const float StartGraceSeconds = 2f;
        public const float DoorWarnSeconds = 3f;
        public const float PanelSeconds = 3f;
        public const float EscapeSeconds = 6f;

        /// <summary>街区最后一关（在这一关收齐奶酪是点亮老鼠洞，而不是直接过关）。</summary>
        public const int LastStreet = 2;

        private static readonly SRLevelCfg[] Table =
        {
            //        Name        Fridge  Cheese Cats  Patrol Chase  Sight  Gap    Open
            Street("STREET 1",            2,     1,    1.20f, 2.80f,  9f),
            Street("STREET 2",            3,     2,    1.30f, 2.95f, 10f),
            Street("STREET 3",            4,     3,    1.40f, 3.10f, 11f),
            Fridge("FRIDGE 1",            2,                                15f,   1.4f),
            Fridge("FRIDGE 2",            3,                                14f,   1.5f),
            Fridge("FRIDGE 3",            4,                                13f,   1.6f),
        };

        public static int Count => Table.Length;

        public static SRLevelCfg Get(int index)
        {
            if (index < 0) index = 0;
            if (index >= Table.Length) index = Table.Length - 1;
            return Table[index];
        }

        public static bool IsLast(int index) => index >= Table.Length - 1;

        /// <summary>HUD 用："STREET 2 / 3"、"FRIDGE 1 / 3"。</summary>
        public static string Label(int index) => Get(index).Name + " / 3";

        private static SRLevelCfg Street(string name, int cheese, int cats, float patrol, float chase, float sight)
        {
            return new SRLevelCfg
            {
                Name = name, Fridge = false, Cheese = cheese, Cats = cats,
                Patrol = patrol, Chase = chase, Sight = sight,
            };
        }

        private static SRLevelCfg Fridge(string name, int cheese, float gap, float open)
        {
            return new SRLevelCfg
            {
                Name = name, Fridge = true, Cheese = cheese, Cats = 0,
                DoorGap = gap, DoorOpen = open,
            };
        }
    }
}
