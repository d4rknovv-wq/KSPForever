using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Scripting;

namespace KspRustAccel
{
    internal static class GcAndEngineTuner
    {
        private static bool _applied;

        public static void Apply(AccelConfig config)
        {
            if (_applied || config == null) return;
            _applied = true;

            try
            {
                if (config.GcHeapPaddingMb > 0)
                {
                    int blocks = Math.Min(config.GcHeapPaddingMb, 1024);
                    var temp = new List<byte[]>(blocks);
                    for (int i = 0; i < blocks; i++)
                    {
                        temp.Add(new byte[1024 * 1024]);
                    }
                    temp.Clear();
                }

                bool isInc = GarbageCollector.isIncremental;
                if (isInc && config.GcIncrementalSliceMs > 0)
                {
                    GarbageCollector.incrementalTimeSliceNanoseconds =
                        (ulong)config.GcIncrementalSliceMs * 1_000_000UL;
                }

                long managedMb = GC.GetTotalMemory(false) / (1024L * 1024L);
                Debug.Log(
                    $"[KspRustAccel] GC tuner applied (HeapPad={config.GcHeapPaddingMb}MB, Incremental={isInc}, Slice={config.GcIncrementalSliceMs}ms, ManagedMem={managedMb}MB).");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[KspRustAccel] GC tuner warning: {ex.Message}");
            }
        }
    }
}
