using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace StrayRat
{
    /// <summary>批量录制用的虚拟输入（只在录制副本里存在）。</summary>
    public static class SRGifDrive
    {
        public static bool Active;
        public static float MoveX;
        public static float MoveY;
        public static bool Sprint;
        public static float Yaw;
    }
}
