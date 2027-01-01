using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MateLite.Core {
    public sealed class CpuCoreGroup {
        public int CoreIndex;
        public ushort ProcessorGroup;
        public byte EfficiencyClass;
        public bool IsIsolated;
        public List<int> LogicalIds = new List<int>();
    }

    public sealed class CpuTopologyInfo {
        public string BrandName = "Unknown CPU";
        public int PhysicalCores;
        public int LogicalProcessors;
        public int ProcessorGroupCount = 1;
        public bool IsHybrid;
        public int LastLevelCacheDomains;
        // LLC domains are a conservative eligibility hint, not a CCD count.
        public bool SupportsLive2DExperiment {
            get {
                return IsolatedCpuSetIds.Length > 0 && (IsHybrid ||
                    (BrandName.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0 &&
                     LastLevelCacheDomains > 1 && PhysicalCores > 8));
            }
        }
        public List<CpuCoreGroup> CoreGroups = new List<CpuCoreGroup>();
        public int[] IsolatedLogicalIds = new int[0];
        public uint[] IsolatedCpuSetIds = new uint[0];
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
            info.BrandName = ReadBrandName();

            var cores = QueryPhysicalCores();
            info.CoreGroups = cores;
            if (cores.Count > 0) {
                info.PhysicalCores = cores.Count;
                info.LogicalProcessors = cores.Sum(c => c.LogicalIds.Count);
                info.ProcessorGroupCount = cores.Select(c => c.ProcessorGroup).Distinct().Count();
            } else {
                info.LogicalProcessors = Environment.ProcessorCount;
                info.PhysicalCores = Math.Max(1, info.LogicalProcessors / 2);
                int tpc = Math.Max(1, info.LogicalProcessors / info.PhysicalCores);
                for (int c = 0; c < info.PhysicalCores; c++) {
                    var g = new CpuCoreGroup { CoreIndex = c, ProcessorGroup = 0, EfficiencyClass = 0 };
                    for (int t = 0; t < tpc && c * tpc + t < info.LogicalProcessors; t++) g.LogicalIds.Add(c * tpc + t);
                    cores.Add(g);
                }
            }

            var classes = cores.Select(c => c.EfficiencyClass).Distinct().OrderBy(x => x).ToArray();
            info.IsHybrid = classes.Length > 1;

            var isoPairs = new HashSet<Tuple<ushort, int>>();
            if (info.IsHybrid) {
                byte eClass = classes[0];
                int eCores = 0;
                foreach (var c in cores) {
                    if (c.EfficiencyClass == eClass) {
                        c.IsIsolated = true;
                        eCores++;
                        foreach (int lid in c.LogicalIds) isoPairs.Add(Tuple.Create(c.ProcessorGroup, lid));
                    }
                }
                info.StrategySummary = string.Format("{0} 核 {1} 线程 · 实验范围为 {2} 颗效能核",
                    info.PhysicalCores, info.LogicalProcessors, eCores);
            } else {
                int bgCoreCount = cores.Count >= 12 ? 3 : (cores.Count >= 6 ? 2 : 1);
                int startIdx = Math.Max(1, cores.Count - bgCoreCount);
                for (int i = startIdx; i < cores.Count; i++) {
                    cores[i].IsIsolated = true;
                    foreach (int lid in cores[i].LogicalIds) isoPairs.Add(Tuple.Create(cores[i].ProcessorGroup, lid));
                }
                info.StrategySummary = string.Format("{0} 核 {1} 线程 · 实验范围为末 {2} 颗物理核",
                    info.PhysicalCores, info.LogicalProcessors, cores.Count - startIdx);
            }

            info.IsolatedLogicalIds = cores.Where(c => c.IsIsolated)
                .SelectMany(c => c.LogicalIds.Select(l => c.ProcessorGroup * 64 + l))
                .Distinct().OrderBy(x => x).ToArray();

            info.IsolatedCpuSetIds = MapPairsToCpuSetIds(isoPairs, out info.LastLevelCacheDomains);
            info.IsolatedRangeLabel = FormatCoreIdRanges(info.IsolatedLogicalIds);
            return info;
        }

        /// <summary>
        /// Accurately formats non-contiguous logical core IDs (fixes 低-04).
        /// </summary>
        public static string FormatCoreIdRanges(int[] sortedIds) {
            if (sortedIds == null || sortedIds.Length == 0) return "未分配";
            var parts = new List<string>();
            int start = sortedIds[0], prev = sortedIds[0];
            for (int i = 1; i < sortedIds.Length; i++) {
                if (sortedIds[i] == prev + 1) {
                    prev = sortedIds[i];
                } else {
                    parts.Add(start == prev ? start.ToString() : start + "–" + prev);
                    start = prev = sortedIds[i];
                }
            }
            parts.Add(start == prev ? start.ToString() : start + "–" + prev);
            return string.Format("逻辑核 {0}（共 {1} 线程）", string.Join(", ", parts), sortedIds.Length);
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
                            byte eff = Marshal.ReadByte(entry, 9);
                            ushort groupCount = (ushort)Marshal.ReadInt16(entry, 30);
                            if (groupCount >= 1) {
                                var ga = (GROUP_AFFINITY)Marshal.PtrToStructure(new IntPtr(entry.ToInt64() + 32), typeof(GROUP_AFFINITY));
                                ulong m = ga.Mask.ToUInt64();
                                var g = new CpuCoreGroup { CoreIndex = coreIdx++, ProcessorGroup = ga.Group, EfficiencyClass = eff };
                                for (int bit = 0; bit < 64; bit++) {
                                    if ((m & (1UL << bit)) != 0) g.LogicalIds.Add(bit);
                                }
                                if (g.LogicalIds.Count > 0) result.Add(g);
                            }
                        }
                        offset += size;
                    }
                } finally { Marshal.FreeHGlobal(buf); }
            } catch { }
            return result;
        }

        static uint[] MapPairsToCpuSetIds(HashSet<Tuple<ushort, int>> pairs, out int cacheCount) {
            var ids = new List<uint>();
            var caches = new HashSet<Tuple<ushort, byte>>();
            cacheCount = 0;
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
                        if (head.Type == 0) {
                            caches.Add(Tuple.Create(head.Group, head.LastLevelCacheIndex));
                            if (pairs.Contains(Tuple.Create(head.Group, (int)head.LogicalProcessorIndex))) ids.Add(head.Id);
                        }
                        offset += head.Size;
                    }
                    if (offset == len) cacheCount = caches.Count;
                } finally { Marshal.FreeHGlobal(buf); }
            } catch { }
            return ids.ToArray();
        }
    }
}
