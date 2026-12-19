using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace KspRustAccel
{
    [HarmonyPatch(typeof(Part))]
    internal static class PartPhysicsTopologyPatch
    {
        [HarmonyPostfix]
        [HarmonyPatch("PromoteToPhysicalPart")]
        private static void PromotePostfix() => MassStatsPatch.BumpGlobalTopologyEpoch();

        [HarmonyPostfix]
        [HarmonyPatch("DemoteToPhysicslessPart")]
        private static void DemotePostfix() => MassStatsPatch.BumpGlobalTopologyEpoch();
    }

    [HarmonyPatch(typeof(FlightIntegrator))]
    internal static class MassStatsPatch
    {
        private static readonly AccessTools.FieldRef<FlightIntegrator, int> PartCountRef =
            AccessTools.FieldRefAccess<FlightIntegrator, int>("partCount");

        private static readonly AccessTools.FieldRef<FlightIntegrator, double> CacheShcRef =
            AccessTools.FieldRefAccess<FlightIntegrator, double>("cacheStandardSpecificHeatCapacity");

        private static readonly AccessTools.FieldRef<DictionaryValueList<int, PartResource>, List<PartResource>> DictListRef =
            AccessTools.FieldRefAccess<DictionaryValueList<int, PartResource>, List<PartResource>>("list");

        private sealed class CachedMassVessel
        {
            public int GraphVersion = 1;
            public int BuiltGraphVersion = -1;
            public int BuiltGlobalEpoch = -1;
            public int Count;
            public bool Valid;

            public Part[] Parts = new Part[256];
            public Rigidbody[] CachedRbs = new Rigidbody[256];
            public Rigidbody[] CachedServoRbs = new Rigidbody[256];
            public byte[] HasRb = new byte[256];
            public byte[] HasServoRb = new byte[256];
            public float[] MinMass = new float[256];
            public float[] MinRbMass = new float[256];

            public bool[] UnpackedApplied = new bool[256];
            public float[] LastRbMass = new float[256];
            public float[] LastComX = new float[256];
            public float[] LastComY = new float[256];
            public float[] LastComZ = new float[256];

            public List<PartResource>[] ResLists = new List<PartResource>[256];
            public int[] ResStarts = new int[256];
            public int[] ResCounts = new int[256];
            public PartResource[] FlatResources = new PartResource[512];
            public float[] ResDensities = new float[512];
            public float[] ResShcs = new float[512];
            public double[] ResAmounts = new double[512];
            public int TotalResources;

            public int[] PlChildStarts = new int[256];
            public int[] PlChildCounts = new int[256];
            public uint[] PlChildren = new uint[256];
            public int TotalPlChildren;
        }

        private static readonly ConditionalWeakTable<FlightIntegrator, CachedMassVessel> VesselCache =
            new ConditionalWeakTable<FlightIntegrator, CachedMassVessel>();

        private static readonly Dictionary<Part, int> TempPartIndex = new Dictionary<Part, int>(256);

        private static NativeMassStats.MassPartInput[] _inBuf = new NativeMassStats.MassPartInput[256];
        private static NativeMassStats.MassPartOutput[] _outBuf = new NativeMassStats.MassPartOutput[256];
        private static uint[] _dirtyIdxBuf = new uint[256];

        private static int _globalTopologyEpoch = 1;
        private static AccelMode _mode = AccelMode.Off;
        private static bool _profilerEnabled = true;
        private static int _shadowLogLimit = 20;
        private static int _shadowMismatchCount;
        private static bool _rustFaultLogged;

        public static void Configure(AccelConfig config)
        {
            _mode = config.MassStatsMode;
            _profilerEnabled = config.ProfilerEnabled;
            _shadowLogLimit = config.ShadowLogLimit;
        }

        public static void BumpGlobalTopologyEpoch()
        {
            Interlocked.Increment(ref _globalTopologyEpoch);
        }

        [HarmonyPostfix]
        [HarmonyPatch("Setup")]
        private static void SetupPostfix(FlightIntegrator __instance)
        {
            CachedMassVessel cache = VesselCache.GetOrCreateValue(__instance);
            unchecked
            {
                cache.GraphVersion++;
            }
            cache.Valid = false;
        }

        [HarmonyPostfix]
        [HarmonyPatch("UpdateThermalGraph")]
        private static void UpdateThermalGraphPostfix(FlightIntegrator __instance)
        {
            CachedMassVessel cache = VesselCache.GetOrCreateValue(__instance);
            unchecked
            {
                cache.GraphVersion++;
            }
            cache.Valid = false;
        }

        [HarmonyPrefix]
        [HarmonyPatch("UpdateMassStats")]
        private static bool UpdateMassStatsPrefix(FlightIntegrator __instance, out long __state)
        {
            __state = _profilerEnabled ? Stopwatch.GetTimestamp() : 0;
            if (_mode != AccelMode.Rust) return true;

            try
            {
                if (TryRunRust(__instance))
                {
                    Record(__state, isRust: true);
                    return false;
                }
                return true;
            }
            catch (MissingReferenceException)
            {
                CachedMassVessel cache = VesselCache.GetOrCreateValue(__instance);
                cache.Valid = false;
                return true;
            }
            catch (Exception ex)
            {
                if (!_rustFaultLogged)
                {
                    _rustFaultLogged = true;
                    UnityEngine.Debug.LogError($"[KspRustAccel] Rust UpdateMassStats failed, falling back to Stock: {ex}");
                }
                CachedMassVessel cache = VesselCache.GetOrCreateValue(__instance);
                cache.Valid = false;
                return true;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch("UpdateMassStats")]
        private static void UpdateMassStatsPostfix(FlightIntegrator __instance, bool __runOriginal, long __state)
        {
            if (!__runOriginal) return;
            Record(__state, isRust: false);

            if (_mode != AccelMode.Shadow) return;
            RunShadow(__instance);
        }

        private static bool TryRunRust(FlightIntegrator fi)
        {
            int count = PartCountRef(fi);
            List<Part> parts = fi.Vessel?.parts;
            if (parts == null || count <= 0 || parts.Count < count)
            {
                return count == 0;
            }

            CachedMassVessel cache = VesselCache.GetOrCreateValue(fi);
            int globalEpoch = Volatile.Read(ref _globalTopologyEpoch);
            if (!cache.Valid ||
                cache.BuiltGraphVersion != cache.GraphVersion ||
                cache.BuiltGlobalEpoch != globalEpoch ||
                cache.Count != count)
            {
                RebuildTopology(parts, count, cache, globalEpoch);
            }

            EnsureIoBuffers(count);

            if (!PackInputs(parts, count, cache, forceSyncAll: false))
            {
                RebuildTopology(parts, count, cache, globalEpoch);
                if (!PackInputs(parts, count, cache, forceSyncAll: false))
                {
                    return false;
                }
            }

            var p = new NativeMassStats.MassStatsParams
            {
                CacheStandardSpecificHeatCapacity = CacheShcRef(fi)
            };

            int status = NativeMassStats.Update(
                ref p,
                _inBuf,
                count,
                cache.ResAmounts,
                cache.ResDensities,
                cache.ResShcs,
                cache.TotalResources,
                cache.PlChildren,
                cache.TotalPlChildren,
                _outBuf,
                _dirtyIdxBuf,
                out int dirtyCount);

            if (status != 0)
            {
                return false;
            }

            for (int i = 0; i < count; i++)
            {
                Part part = cache.Parts[i];
                NativeMassStats.MassPartOutput o = _outBuf[i];
                part.resourceMass = o.ResourceMass;
                part.resourceThermalMass = o.ResourceThermalMass;
                part.skinThermalMass = o.SkinThermalMass;
                part.skinThermalMassRecip = o.SkinThermalMassRecip;
                part.thermalMass = o.ThermalMass;
                part.thermalMassReciprocal = o.ThermalMassReciprocal;
                part.physicsMass = o.PhysicsMass;
            }

            for (int d = 0; d < dirtyCount; d++)
            {
                int idx = (int)_dirtyIdxBuf[d];
                Part part = cache.Parts[idx];
                NativeMassStats.MassPartOutput o = _outBuf[idx];
                byte flags = o.DirtyFlags;
                Rigidbody rb = cache.CachedRbs[idx];

                if ((flags & NativeMassStats.DirtyServoMass) != 0)
                {
                    float half = o.RbMass / 2f;
                    rb.mass = half;
                    cache.CachedServoRbs[idx].mass = half;
                }
                else if ((flags & NativeMassStats.DirtyRbMass) != 0)
                {
                    rb.mass = o.RbMass;
                    cache.LastRbMass[idx] = o.RbMass;
                }

                if ((flags & NativeMassStats.DirtyCom) != 0)
                {
                    Vector3 com = part.CoMOffset;
                    rb.centerOfMass = com;
                    cache.LastComX[idx] = com.x;
                    cache.LastComY[idx] = com.y;
                    cache.LastComZ[idx] = com.z;
                }

                cache.UnpackedApplied[idx] = true;
            }

            return true;
        }

        private static bool PackInputs(List<Part> parts, int count, CachedMassVessel cache, bool forceSyncAll)
        {
            for (int i = 0; i < count; i++)
            {
                Part part = parts[i];
                if (!ReferenceEquals(part, cache.Parts[i]) ||
                    !ReferenceEquals(part.rb, cache.CachedRbs[i]) ||
                    !ReferenceEquals(part.servoRb, cache.CachedServoRbs[i]))
                {
                    return false;
                }

                DictionaryValueList<int, PartResource> dict = part.Resources?.dict;
                List<PartResource> resList = dict != null ? DictListRef(dict) : null;
                int resCount = cache.ResCounts[i];
                if (!ReferenceEquals(resList, cache.ResLists[i]) ||
                    (resList != null ? resList.Count : 0) != resCount)
                {
                    return false;
                }

                int resStart = cache.ResStarts[i];
                for (int k = 0; k < resCount; k++)
                {
                    PartResource pr = resList[k];
                    int rIdx = resStart + k;
                    if (!ReferenceEquals(pr, cache.FlatResources[rIdx]))
                    {
                        return false;
                    }
                    cache.ResAmounts[rIdx] = pr.amount;
                }

                byte flags = 0;
                if (cache.HasRb[i] != 0) flags |= NativeMassStats.FlagHasRb;
                if (cache.HasServoRb[i] != 0) flags |= NativeMassStats.FlagHasServoRb;
                if (part.packed)
                {
                    flags |= NativeMassStats.FlagPacked;
                    if (!forceSyncAll)
                    {
                        cache.UnpackedApplied[i] = false;
                    }
                }
                else if (forceSyncAll || !cache.UnpackedApplied[i])
                {
                    flags |= NativeMassStats.FlagForceSync;
                }

                Vector3 com = part.CoMOffset;
                _inBuf[i] = new NativeMassStats.MassPartInput
                {
                    ThermalMassModifier = part.thermalMassModifier,
                    SkinMassPerArea = part.skinMassPerArea,
                    SkinThermalMassModifier = part.skinThermalMassModifier,
                    RadiativeArea = part.radiativeArea,
                    Mass = part.mass,
                    MinMass = cache.MinMass[i],
                    MinRbMass = cache.MinRbMass[i],
                    PrevRbMass = cache.LastRbMass[i],
                    ComX = com.x,
                    ComY = com.y,
                    ComZ = com.z,
                    PrevComX = cache.LastComX[i],
                    PrevComY = cache.LastComY[i],
                    PrevComZ = cache.LastComZ[i],
                    ResStart = (uint)resStart,
                    ResCount = (uint)resCount,
                    PlChildStart = (uint)cache.PlChildStarts[i],
                    PlChildCount = (uint)cache.PlChildCounts[i],
                    Flags = flags
                };
            }

            return true;
        }

        private static void RebuildTopology(List<Part> parts, int count, CachedMassVessel cache, int globalEpoch)
        {
            if (cache.Parts.Length < count)
            {
                int cap = Math.Max(count, cache.Parts.Length * 2);
                cache.Parts = new Part[cap];
                cache.CachedRbs = new Rigidbody[cap];
                cache.CachedServoRbs = new Rigidbody[cap];
                cache.HasRb = new byte[cap];
                cache.HasServoRb = new byte[cap];
                cache.MinMass = new float[cap];
                cache.MinRbMass = new float[cap];
                cache.UnpackedApplied = new bool[cap];
                cache.LastRbMass = new float[cap];
                cache.LastComX = new float[cap];
                cache.LastComY = new float[cap];
                cache.LastComZ = new float[cap];
                cache.ResLists = new List<PartResource>[cap];
                cache.ResStarts = new int[cap];
                cache.ResCounts = new int[cap];
                cache.PlChildStarts = new int[cap];
                cache.PlChildCounts = new int[cap];
            }

            TempPartIndex.Clear();
            int resPos = 0;

            for (int i = 0; i < count; i++)
            {
                Part part = parts[i];
                cache.Parts[i] = part;
                TempPartIndex[part] = i;

                Rigidbody rb = part.rb;
                Rigidbody servoRb = part.servoRb;
                cache.CachedRbs[i] = rb;
                cache.CachedServoRbs[i] = servoRb;
                cache.HasRb[i] = rb != null ? (byte)1 : (byte)0;
                cache.HasServoRb[i] = servoRb != null ? (byte)1 : (byte)0;

                AvailablePart info = part.partInfo;
                cache.MinMass[i] = info != null ? info.MinimumMass : 0f;
                cache.MinRbMass[i] = info != null ? info.MinimumRBMass : 0f;
                cache.UnpackedApplied[i] = false;

                DictionaryValueList<int, PartResource> dict = part.Resources?.dict;
                List<PartResource> resList = dict != null ? DictListRef(dict) : null;
                cache.ResLists[i] = resList;
                cache.ResStarts[i] = resPos;
                int rc = resList != null ? resList.Count : 0;
                cache.ResCounts[i] = rc;

                if (rc > 0)
                {
                    if (resPos + rc > cache.FlatResources.Length)
                    {
                        int newCap = Math.Max(resPos + rc, cache.FlatResources.Length * 2);
                        Array.Resize(ref cache.FlatResources, newCap);
                        Array.Resize(ref cache.ResDensities, newCap);
                        Array.Resize(ref cache.ResShcs, newCap);
                        Array.Resize(ref cache.ResAmounts, newCap);
                    }
                    for (int k = 0; k < rc; k++)
                    {
                        PartResource pr = resList[k];
                        cache.FlatResources[resPos] = pr;
                        PartResourceDefinition def = pr.info;
                        cache.ResDensities[resPos] = def != null ? def.density : 0f;
                        cache.ResShcs[resPos] = def != null ? def.specificHeatCapacity : 0f;
                        cache.ResAmounts[resPos] = pr.amount;
                        resPos++;
                    }
                }
            }

            int plPos = 0;
            for (int i = 0; i < count; i++)
            {
                Part part = cache.Parts[i];
                cache.PlChildStarts[i] = plPos;
                int written = 0;
                List<Part> children = part.children;
                if (children != null && children.Count > 0)
                {
                    // Reverse order matches FlightIntegrator.GetPhysicslessChildMass IL.
                    for (int c = children.Count - 1; c >= 0; c--)
                    {
                        Part child = children[c];
                        if (child != null && child.rb == null && TempPartIndex.TryGetValue(child, out int childIdx))
                        {
                            if (plPos >= cache.PlChildren.Length)
                            {
                                Array.Resize(ref cache.PlChildren, Math.Max(plPos + 1, cache.PlChildren.Length * 2));
                            }
                            cache.PlChildren[plPos++] = (uint)childIdx;
                            written++;
                        }
                    }
                }
                cache.PlChildCounts[i] = written;
            }

            cache.TotalResources = resPos;
            cache.TotalPlChildren = plPos;
            cache.Count = count;
            cache.BuiltGraphVersion = cache.GraphVersion;
            cache.BuiltGlobalEpoch = globalEpoch;
            cache.Valid = true;
        }

        private static void RunShadow(FlightIntegrator fi)
        {
            try
            {
                int count = PartCountRef(fi);
                List<Part> parts = fi.Vessel?.parts;
                if (parts == null || count <= 0 || parts.Count < count) return;

                var tempCache = new CachedMassVessel();
                RebuildTopology(parts, count, tempCache, Volatile.Read(ref _globalTopologyEpoch));
                EnsureIoBuffers(count);
                if (!PackInputs(parts, count, tempCache, forceSyncAll: true)) return;

                var p = new NativeMassStats.MassStatsParams
                {
                    CacheStandardSpecificHeatCapacity = CacheShcRef(fi)
                };

                int status = NativeMassStats.Update(
                    ref p,
                    _inBuf,
                    count,
                    tempCache.ResAmounts,
                    tempCache.ResDensities,
                    tempCache.ResShcs,
                    tempCache.TotalResources,
                    tempCache.PlChildren,
                    tempCache.TotalPlChildren,
                    _outBuf,
                    _dirtyIdxBuf,
                    out _);

                if (status != 0) return;

                for (int i = 0; i < count; i++)
                {
                    Part part = parts[i];
                    NativeMassStats.MassPartOutput o = _outBuf[i];
                    if (!Approx(part.resourceMass, o.ResourceMass) ||
                        !Approx(part.resourceThermalMass, o.ResourceThermalMass) ||
                        !Approx(part.skinThermalMass, o.SkinThermalMass) ||
                        !Approx(part.skinThermalMassRecip, o.SkinThermalMassRecip) ||
                        !Approx(part.thermalMass, o.ThermalMass) ||
                        !Approx(part.thermalMassReciprocal, o.ThermalMassReciprocal) ||
                        !Approx(part.physicsMass, o.PhysicsMass))
                    {
                        if (_shadowMismatchCount < _shadowLogLimit)
                        {
                            _shadowMismatchCount++;
                            UnityEngine.Debug.LogError(
                                $"[KspRustAccel][Shadow] UpdateMassStats mismatch part[{i}] '{part.name}': " +
                                $"phys=({part.physicsMass:G8} vs {o.PhysicsMass:G8}) " +
                                $"tm=({part.thermalMass:G8} vs {o.ThermalMass:G8}) " +
                                $"rm=({part.resourceMass:G8} vs {o.ResourceMass:G8})");
                        }
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                if (_shadowMismatchCount < _shadowLogLimit)
                {
                    _shadowMismatchCount++;
                    UnityEngine.Debug.LogError($"[KspRustAccel][Shadow] MassStats exception: {ex}");
                }
            }
        }

        private static void EnsureIoBuffers(int count)
        {
            if (_inBuf.Length < count)
            {
                int newLen = Math.Max(count, _inBuf.Length * 2);
                _inBuf = new NativeMassStats.MassPartInput[newLen];
                _outBuf = new NativeMassStats.MassPartOutput[newLen];
                _dirtyIdxBuf = new uint[newLen];
            }
        }

        private static bool Approx(double a, double b)
        {
            double d = Math.Abs(a - b);
            return d <= Math.Max(1e-6, 1e-6 * Math.Abs(a));
        }

        private static void Record(long startTicks, bool isRust)
        {
            if (!_profilerEnabled || startTicks <= 0) return;
            long elapsed = Stopwatch.GetTimestamp() - startTicks;
            RuntimeProfiler.Record(MetricId.FiUpdateMassStats, elapsed);
            RuntimeProfiler.Record(isRust ? MetricId.FiUpdateMassStatsRust : MetricId.FiUpdateMassStatsStock, elapsed);
        }
    }
}
