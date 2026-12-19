using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace KspRustAccel
{
    internal enum MetricId
    {
        ConfigNodeLoad = 0,
        ConfigNodeLoadRust = 1,
        ConfigNodeLoadStock = 2,
        ConfigNodeParse = 3,
        FlightIntegratorFixedUpdate = 4,
        FiUpdateMassStats = 5,
        FiUpdateMassStatsRust = 6,
        FiUpdateMassStatsStock = 7,
        FiDragCubeSetup = 8,
        FiDragCubeSetupRust = 9,
        FiDragCubeSetupStock = 10,
        FiUpdateOcclusion = 11,
        FiUpdateOcclusionConv = 12,
        FiUpdateOcclusionConvRust = 13,
        FiUpdateOcclusionConvStock = 14,
        FiUpdateOcclusionSolar = 15,
        FiUpdateOcclusionSolarRust = 16,
        FiUpdateOcclusionSolarStock = 17,
        FiUpdateOcclusionBody = 18,
        FiUpdateOcclusionBodyRust = 19,
        FiUpdateOcclusionBodyStock = 20,
        FiUpdateThermodynamics = 21,
        FiUpdateThermodynamicsRust = 22,
        FiUpdateThermodynamicsStock = 23,
        ThermalIntegrationPass = 24,
        ThermalIntegrationPassRust = 25,
        ThermalIntegrationPassStock = 26,
        UpdateConduction = 27,
        UpdateConductionRust = 28,
        UpdateConductionStock = 29,
        UpdateRadiation = 30,
        UpdateConvection = 31,
        FiIntegrate = 32,
        FiIntegrateRust = 33,
        FiIntegrateStock = 34,
        FiUpdateAerodynamics = 35,
        FiUpdateAerodynamicsRust = 36,
        FiUpdateAerodynamicsStock = 37,
        DragCubeSetDrag = 38,
        DragCubeAddSurfaceDrag = 39,
        DragCubeAddSurfaceDragRust = 40,
        DragCubeAddSurfaceDragStock = 41,
        OrbitUpdateFromUT = 42,
        OrbitUpdateFromUTRust = 43,
        OrbitUpdateFromUTStock = 44,
        OrbitUpdateFixed = 45,
        OrbitUpdateFixedRust = 46,
        OrbitUpdateFixedStock = 47,
        VesselPhysStats = 48,
        VesselPhysStatsRust = 49,
        VesselPhysStatsStock = 50,
        PartBuoyancyFixed = 51,
        PartBuoyancyFixedRust = 52,
        PartBuoyancyFixedStock = 53,
        PqsBuildNormals = 54,
        PqsUpdateEdgeNormals = 55,
        PatchedConicsCalcPatch = 56,
        OrbitSolveClosest = 57,
        OrbitSolveSoi = 58,
        PartSetProcessReq = 59,
        PartSetConnectedRes = 60,
        ModLiftSurfaceFixed = 61,
        ModCtrlSurfaceFixed = 62,
        Count = 63
    }

    internal struct MetricSnapshot
    {
        public string Name;
        public long Calls;
        public double TotalMs;
        public double MaxMs;
        public long RecentCalls;
        public double RecentMs;
    }

    internal static class RuntimeProfiler
    {
        private struct MetricSlot
        {
            public string Name;
            public long Calls;
            public long TotalTicks;
            public long MaxTicks;
            public long RecentCalls;
            public long RecentTicks;
        }

        private static readonly MetricSlot[] Slots = new MetricSlot[(int)MetricId.Count];
        private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;

        static RuntimeProfiler()
        {
            Slots[(int)MetricId.ConfigNodeLoad].Name = "ConfigNode.Load";
            Slots[(int)MetricId.ConfigNodeLoadRust].Name = "  -> Rust";
            Slots[(int)MetricId.ConfigNodeLoadStock].Name = "  -> Stock";
            Slots[(int)MetricId.ConfigNodeParse].Name = "ConfigNode.Parse";
            Slots[(int)MetricId.FlightIntegratorFixedUpdate].Name = "FlightIntegrator.FixedUpdate";
            Slots[(int)MetricId.FiUpdateMassStats].Name = "  FI.UpdateMassStats";
            Slots[(int)MetricId.FiUpdateMassStatsRust].Name = "    -> Rust";
            Slots[(int)MetricId.FiUpdateMassStatsStock].Name = "    -> Stock";
            Slots[(int)MetricId.FiDragCubeSetup].Name = "  FI.DragCubeSetupAeroStats";
            Slots[(int)MetricId.FiDragCubeSetupRust].Name = "    -> Rust";
            Slots[(int)MetricId.FiDragCubeSetupStock].Name = "    -> Stock";
            Slots[(int)MetricId.FiUpdateOcclusion].Name = "  FI.UpdateOcclusion";
            Slots[(int)MetricId.FiUpdateOcclusionConv].Name = "    Occ.Convection";
            Slots[(int)MetricId.FiUpdateOcclusionConvRust].Name = "      -> Rust";
            Slots[(int)MetricId.FiUpdateOcclusionConvStock].Name = "      -> Stock";
            Slots[(int)MetricId.FiUpdateOcclusionSolar].Name = "    Occ.Solar";
            Slots[(int)MetricId.FiUpdateOcclusionSolarRust].Name = "      -> Rust";
            Slots[(int)MetricId.FiUpdateOcclusionSolarStock].Name = "      -> Stock";
            Slots[(int)MetricId.FiUpdateOcclusionBody].Name = "    Occ.Body";
            Slots[(int)MetricId.FiUpdateOcclusionBodyRust].Name = "      -> Rust";
            Slots[(int)MetricId.FiUpdateOcclusionBodyStock].Name = "      -> Stock";
            Slots[(int)MetricId.FiUpdateThermodynamics].Name = "  FI.UpdateThermodynamics";
            Slots[(int)MetricId.FiUpdateThermodynamicsRust].Name = "    -> Rust";
            Slots[(int)MetricId.FiUpdateThermodynamicsStock].Name = "    -> Stock";
            Slots[(int)MetricId.ThermalIntegrationPass].Name = "    ThermalIntegrationPass";
            Slots[(int)MetricId.ThermalIntegrationPassRust].Name = "      -> Rust";
            Slots[(int)MetricId.ThermalIntegrationPassStock].Name = "      -> Stock";
            Slots[(int)MetricId.UpdateConduction].Name = "    UpdateConduction";
            Slots[(int)MetricId.UpdateConductionRust].Name = "      -> Rust";
            Slots[(int)MetricId.UpdateConductionStock].Name = "      -> Stock";
            Slots[(int)MetricId.UpdateRadiation].Name = "    UpdateRadiation";
            Slots[(int)MetricId.UpdateConvection].Name = "    UpdateConvection";
            Slots[(int)MetricId.FiIntegrate].Name = "  FI.Integrate(Part)";
            Slots[(int)MetricId.FiIntegrateRust].Name = "    -> Rust";
            Slots[(int)MetricId.FiIntegrateStock].Name = "    -> Stock";
            Slots[(int)MetricId.FiUpdateAerodynamics].Name = "  FI.UpdateAerodynamics";
            Slots[(int)MetricId.FiUpdateAerodynamicsRust].Name = "    -> Rust";
            Slots[(int)MetricId.FiUpdateAerodynamicsStock].Name = "    -> Stock";
            Slots[(int)MetricId.DragCubeSetDrag].Name = "DragCubeList.SetDrag";
            Slots[(int)MetricId.DragCubeAddSurfaceDrag].Name = "DragCube.AddSurfaceDrag";
            Slots[(int)MetricId.DragCubeAddSurfaceDragRust].Name = "  -> Rust";
            Slots[(int)MetricId.DragCubeAddSurfaceDragStock].Name = "  -> Stock";
            Slots[(int)MetricId.OrbitUpdateFromUT].Name = "Orbit.UpdateFromUT";
            Slots[(int)MetricId.OrbitUpdateFromUTRust].Name = "  -> Rust";
            Slots[(int)MetricId.OrbitUpdateFromUTStock].Name = "  -> Stock";
            Slots[(int)MetricId.OrbitUpdateFixed].Name = "Orbit.UpdateFromFixedVec";
            Slots[(int)MetricId.OrbitUpdateFixedRust].Name = "  -> Rust";
            Slots[(int)MetricId.OrbitUpdateFixedStock].Name = "  -> Stock";
            Slots[(int)MetricId.VesselPhysStats].Name = "Vessel.CalcPhysicsStats";
            Slots[(int)MetricId.VesselPhysStatsRust].Name = "  -> Rust";
            Slots[(int)MetricId.VesselPhysStatsStock].Name = "  -> Stock";
            Slots[(int)MetricId.PartBuoyancyFixed].Name = "PartBuoyancy.FixedUpdate";
            Slots[(int)MetricId.PartBuoyancyFixedRust].Name = "  -> Rust";
            Slots[(int)MetricId.PartBuoyancyFixedStock].Name = "  -> Stock";
            Slots[(int)MetricId.PqsBuildNormals].Name = "PQS.BuildNormals";
            Slots[(int)MetricId.PqsUpdateEdgeNormals].Name = "PQS.UpdateEdgeNormals";
            Slots[(int)MetricId.PatchedConicsCalcPatch].Name = "PatchedConics.CalcPatch";
            Slots[(int)MetricId.OrbitSolveClosest].Name = "Orbit.SolveClosestApproach";
            Slots[(int)MetricId.OrbitSolveSoi].Name = "Orbit.SolveSOI_BSP";
            Slots[(int)MetricId.PartSetProcessReq].Name = "PartSet.ProcessRequest";
            Slots[(int)MetricId.PartSetConnectedRes].Name = "PartSet.GetConnectedRes";
            Slots[(int)MetricId.ModLiftSurfaceFixed].Name = "ModuleLiftingSurface.FU";
            Slots[(int)MetricId.ModCtrlSurfaceFixed].Name = "ModuleControlSurface.FU";
        }

        public static void Record(MetricId id, long elapsedTicks)
        {
            if (elapsedTicks < 0) return;
            int idx = (int)id;
            Interlocked.Increment(ref Slots[idx].Calls);
            Interlocked.Add(ref Slots[idx].TotalTicks, elapsedTicks);
            Interlocked.Increment(ref Slots[idx].RecentCalls);
            Interlocked.Add(ref Slots[idx].RecentTicks, elapsedTicks);

            long prevMax = Volatile.Read(ref Slots[idx].MaxTicks);
            while (elapsedTicks > prevMax)
            {
                long observed = Interlocked.CompareExchange(ref Slots[idx].MaxTicks, elapsedTicks, prevMax);
                if (observed == prevMax) break;
                prevMax = observed;
            }
        }

        public static void CaptureAndResetRecent(MetricSnapshot[] dest)
        {
            for (int i = 0; i < (int)MetricId.Count; i++)
            {
                long calls = Interlocked.Read(ref Slots[i].Calls);
                long totalTicks = Interlocked.Read(ref Slots[i].TotalTicks);
                long maxTicks = Volatile.Read(ref Slots[i].MaxTicks);
                long recentCalls = Interlocked.Exchange(ref Slots[i].RecentCalls, 0);
                long recentTicks = Interlocked.Exchange(ref Slots[i].RecentTicks, 0);

                dest[i] = new MetricSnapshot
                {
                    Name = Slots[i].Name,
                    Calls = calls,
                    TotalMs = totalTicks * TicksToMs,
                    MaxMs = maxTicks * TicksToMs,
                    RecentCalls = recentCalls,
                    RecentMs = recentTicks * TicksToMs
                };
            }
        }

        public static void ResetAll()
        {
            for (int i = 0; i < (int)MetricId.Count; i++)
            {
                Interlocked.Exchange(ref Slots[i].Calls, 0);
                Interlocked.Exchange(ref Slots[i].TotalTicks, 0);
                Interlocked.Exchange(ref Slots[i].MaxTicks, 0);
                Interlocked.Exchange(ref Slots[i].RecentCalls, 0);
                Interlocked.Exchange(ref Slots[i].RecentTicks, 0);
            }
        }

        public static void ExportCsv(string csvPath)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Subsystem,Calls,TotalMs,AvgMs,MaxMs");
            for (int i = 0; i < (int)MetricId.Count; i++)
            {
                long calls = Interlocked.Read(ref Slots[i].Calls);
                double totalMs = Interlocked.Read(ref Slots[i].TotalTicks) * TicksToMs;
                double maxMs = Volatile.Read(ref Slots[i].MaxTicks) * TicksToMs;
                double avgMs = calls > 0 ? totalMs / calls : 0.0;
                sb.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "\"{0}\",{1},{2:F4},{3:F4},{4:F4}{5}",
                    Slots[i].Name.Trim(),
                    calls,
                    totalMs,
                    avgMs,
                    maxMs,
                    Environment.NewLine);
            }
            File.WriteAllText(csvPath, sb.ToString(), Encoding.UTF8);
        }
    }
}
