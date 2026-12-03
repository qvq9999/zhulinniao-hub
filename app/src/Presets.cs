using System;
using System.Collections.Generic;

namespace ZhubHub
{
    internal static class EqOfficial
    {
        public static readonly int[] Freqs = { 30, 60, 120, 250, 500, 1000, 2000, 4000, 8000, 16000 };

        // 与官方 XearONE 面板上的刻度文案逐字一致
        public static readonly string[] Labels =
        {
            "31 Hz", "63 Hz", "125 Hz", "250 Hz", "500 Hz",
            "1 KHz", "2 KHz", "4 KHz", "8 KHz", "16 KHz"
        };

        public static readonly string[] Names =
        {
            "3A通用", "无畏契约", "三角洲烽火", "三角洲全面", "PUBG", "CS2",
            "CF", "APEX", "和平精英", "暗区突围", "永劫无间", "守望先锋"
        };

        // 官方 XearONE 实际加载的是 Configs\EQPreset.json 的 EQValues（已逐组在官方 UI 上点选核对）。
        // Configs\EQ2Preset.json 是另一套参数化数据，官方均衡器面板并不使用它。
        private static readonly double[][] Gains =
        {
            new double[] { 0, 1, 1, 2, 2, 3, 2, 1, 0, -1 },
            new double[] { -4, -3, -2, 0, 2, 4, 5, 3, 1, 0 },
            new double[] { -3, -2, 0, 3, 2, 4, 5, 3, 1, 0 },
            new double[] { -3, -2, -1, 4, 3, 5, 6, 4, 2, 0 },
            new double[] { -4, -3, -2, 0, 1, 2, 3, 4, 2, 1 },
            new double[] { -3, -2, 0, 1, 3, 5, 5, 4, 2, 0 },
            new double[] { -5, -4, -3, 0, 5, 6, 5, 3, 1, 0 },
            new double[] { -4, -3, 0, 3, 2, 5, 5, 3, 1, 0 },
            new double[] { -3, -2, 2, 0, 0, 3, 3, 2, -1, -4 },
            new double[] { -2, 0, 1, 3, 2, 4, 3, 2, 0, -1 },
            new double[] { -4, -4, 0, 2, 3, 4, 5, 4, 2, 0 },
            new double[] { -4, -3, 0, 4, 3, 5, 6, 4, 2, 0 }
        };

        public static int Count { get { return Names.Length; } }

        public static double[] GetAt(int index)
        {
            if (index < 0 || index >= Gains.Length) return new double[10];
            return (double[])Gains[index].Clone();
        }

        public static int IndexOf(string name)
        {
            for (int i = 0; i < Names.Length; i++) if (Names[i] == name) return i;
            return -1;
        }

        public static double[] Get(string name)
        {
            return GetAt(IndexOf(name));
        }

        /// <summary>按增益值反查预设序号，找不到返回 -1。</summary>
        public static int Match(double[] gains)
        {
            if (gains == null) return -1;
            for (int p = 0; p < Gains.Length; p++)
            {
                bool same = true;
                for (int i = 0; i < Gains[p].Length; i++)
                {
                    if (Math.Round(gains[i]) != Gains[p][i]) { same = false; break; }
                }
                if (same) return p;
            }
            return -1;
        }
    }
}
