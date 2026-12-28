using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MateLite.Core {
    public sealed class CpuCoreGroup {
        public int CoreIndex;
        public byte EfficiencyClass;
        public List<int> LogicalIds = new List<int>();
    }

    public sealed class CpuTopologyInfo {
        public string BrandName = "Unknown CPU";
        public int PhysicalCores;
        public int LogicalProcessors;
        public bool IsHybrid;
        public int[] IsolatedLogicalIds = new int[0];
        public uint[] IsolatedCpuSetIds = new uint[0];
        public ulong IsolatedAffinityMask;
        public ulong AllCoresAffinityMask;
        public string StrategySummary = "";
        public string IsolatedRangeLabel = "";
    }

    public static class CpuTopology {
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetLogicalProcessorInformationEx(int relationshipType, IntPtr buffer, ref uint returnLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetSystemCpuSetInformation(IntPtr information, uint bufferLength, out uint returnedLength, IntPtr process, uint flags);

        [StructLayout(LayoutKind.Sequential)]
        struct GROUP_AFFINITY {
            public UIntPtr Mask;
            public ushort Group;
            public ushort Reserved0;
            public ushort Reserved1;
            public ushort Reserved2;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct SYSTEM_CPU_SET_INFORMATION_HEAD {
            public uint Size;
            public int Type;
            public uint Id;
            public ushort Group;
            public byte LogicalProcessorIndex;
            public byte CoreIndex;
            public byte LastLevelCacheIndex;
            public byte NumaNodeIndex;
            public byte EfficiencyClass;
            public byte AllFlags;
            public uint Reserved;
            public ulong AllocationTag;
        }

        public static CpuTopologyInfo Detect() {
            var info = new CpuTopologyInfo();
            info.LogicalProcessors = Environment.ProcessorCount;
            info.BrandName = ReadBrandName();

            var cores = QueryPhysicalCores();
            info.PhysicalCores = cores.Count > 0 ? cores.Count : Math.Max(1, info.LogicalProcessors / 2);

            // Detect hybrid architecture (Intel P-core vs E-core via EfficiencyClass)
            var classes = cores.Select(c => c.EfficiencyClass).Distinct().OrderBy(x => x).ToArray();
            info.IsHybrid = classes.Length > 1;

            List<int> isolatedLogical = new List<int>();
            if (info.IsHybrid) {
                byte eClass = classes[0]; // Lowest EfficiencyClass = E-Cores
                foreach (var c in cores.Where(x => x.EfficiencyClass == eClass)) {
                    isolatedLogical.AddRange(c.LogicalIds);
                }
                info.StrategySummary = string.Format("混合大小核架构 · 自动隔离至 {0} 个效能核 (E-Core)", isolatedLogical.Count);
            } else if (cores.Count > 0) {
                // Uniform architecture (e.g., AMD Ryzen 7 5800X3D 8C/16T):
                // Isolate background streaming UI/VTS to the last N physical cores so primary cores & cache stay clean for games.
                int bgCoreCount = cores.Count >= 12 ? 3 : (cores.Count >= 6 ? 2 : 1);
                var bgCores = cores.Skip(Math.Max(1, cores.Count - bgCoreCount)).ToList();
                foreach (var c in bgCores) {
                    isolatedLogical.AddRange(c.LogicalIds);
                }
                info.StrategySummary = string.Format("全大核 {0}C/{1}T · 隔离至末 {2} 物理核，前 {3} 核专供游戏与缓存",
                    cores.Count, info.LogicalProcessors, bgCores.Count, cores.Count - bgCores.Count);
            } else {
                // Fallback if Win32 topology query failed
                int n = Math.Min(64, info.LogicalProcessors);
                int take = n >= 12 ? 4 : (n >= 6 ? 2 : 1);
                for (int i = n - take; i < n; i++) isolatedLogical.Add(i);
                info.StrategySummary = string.Format("{0} 线程 · 隔离至末尾 {1} 个逻辑核", n, take);
            }

            isolatedLogical = isolatedLogical.Distinct().Where(i => i >= 0 && i < 64).OrderBy(i => i).ToList();
            info.IsolatedLogicalIds = isolatedLogical.ToArray();

            ulong mask = 0;
            foreach (int id in isolatedLogical) mask |= (1UL << id);
            info.IsolatedAffinityMask = mask;

            int cap = Math.Min(64, info.LogicalProcessors);
            info.AllCoresAffinityMask = cap >= 64 ? ulong.MaxValue : ((1UL << cap) - 1UL);

            info.IsolatedCpuSetIds = MapLogicalToCpuSetIds(info.IsolatedLogicalIds);
            if (info.IsolatedLogicalIds.Length > 0) {
                info.IsolatedRangeLabel = string.Format("逻辑核 {0}–{1}（共 {2} 线程）",
                    info.IsolatedLogicalIds.First(), info.IsolatedLogicalIds.Last(), info.IsolatedLogicalIds.Length);
            } else {
                info.IsolatedRangeLabel = "未分配";
            }
            return info;
        }

        static string ReadBrandName() {
            try {
                using (var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0")) {
                    if (key != null) {
                        var v = key.GetValue("ProcessorNameString") as string;
                        if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
                    }
                }
            } catch { }
            return "Unknown CPU";
        }

        static List<CpuCoreGroup> QueryPhysicalCores() {
            var result = new List<CpuCoreGroup>();
            try {
                uint len = 0;
                GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref len);
                if (len == 0) return result;
                IntPtr buf = Marshal.AllocHGlobal((int)len);
                try {
                    if (!GetLogicalProcessorInformationEx(0, buf, ref len)) return result;
                    long offset = 0;
                    int coreIdx = 0;
                    while (offset < len) {
                        IntPtr entry = new IntPtr(buf.ToInt64() + offset);
                        int rel = Marshal.ReadInt32(entry, 0);
                        int size = Marshal.ReadInt32(entry, 4);
                        if (size <= 0) break;
                        if (rel == 0) {
                            // PROCESSOR_RELATIONSHIP starts at offset 8:
                            // byte Flags (8), byte EfficiencyClass (9), byte[20] Reserved (10..29), ushort GroupCount (30), GROUP_AFFINITY GroupMask[1] (32)
                            byte eff = Marshal.ReadByte(entry, 9);
                            ushort groupCount = (ushort)Marshal.ReadInt16(entry, 30);
                            if (groupCount >= 1) {
                                var ga = (GROUP_AFFINITY)Marshal.PtrToStructure(new IntPtr(entry.ToInt64() + 32), typeof(GROUP_AFFINITY));
                                if (ga.Group == 0) {
                                    ulong m = ga.Mask.ToUInt64();
                                    var g = new CpuCoreGroup { CoreIndex = coreIdx++, EfficiencyClass = eff };
                                    for (int bit = 0; bit < 64; bit++) {
                                        if ((m & (1UL << bit)) != 0) g.LogicalIds.Add(bit);
                                    }
                                    if (g.LogicalIds.Count > 0) result.Add(g);
                                }
                            }
                        }
                        offset += size;
                    }
                } finally {
                    Marshal.FreeHGlobal(buf);
                }
            } catch { }
            return result;
        }

        static uint[] MapLogicalToCpuSetIds(int[] logicalIds) {
            var ids = new List<uint>();
            var wanted = new HashSet<int>(logicalIds);
            try {
                uint len;
                GetSystemCpuSetInformation(IntPtr.Zero, 0, out len, IntPtr.Zero, 0);
                if (len == 0) return ids.ToArray();
                IntPtr buf = Marshal.AllocHGlobal((int)len);
                try {
                    if (!GetSystemCpuSetInformation(buf, len, out len, IntPtr.Zero, 0)) return ids.ToArray();
                    long offset = 0;
                    while (offset < len) {
                        IntPtr ptr = new IntPtr(buf.ToInt64() + offset);
                        var head = (SYSTEM_CPU_SET_INFORMATION_HEAD)Marshal.PtrToStructure(ptr, typeof(SYSTEM_CPU_SET_INFORMATION_HEAD));
                        if (head.Size == 0) break;
                        if (head.Type == 0 && head.Group == 0 && wanted.Contains(head.LogicalProcessorIndex)) {
                            ids.Add(head.Id);
                        }
                        offset += head.Size;
                    }
                } finally {
                    Marshal.FreeHGlobal(buf);
                }
            } catch { }
            return ids.ToArray();
        }
    }
}
