using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using KspRustAccel;

namespace KspRustBench
{
    internal static class Program
    {
        private static readonly string KspRoot = @"d:\SteamLibrary\steamapps\common\Kerbal Space Program";
        private static readonly string ManagedDir = Path.Combine(KspRoot, "KSP_x64_Data", "Managed");

        private delegate ConfigNode LoadFromStringArrayDelegate(string[] cfgData, bool bypassLocalization);

        private static LoadFromStringArrayDelegate _stockLoadFromStringArray;

        private static int Main(string[] args)
        {
            AssemblyLoadContext.Default.Resolving += (ctx, name) =>
            {
                string candidate = Path.Combine(ManagedDir, name.Name + ".dll");
                return File.Exists(candidate) ? ctx.LoadFromAssemblyPath(candidate) : null;
            };

            bool dragOnly = args.Length > 0 && string.Equals(args[0], "--drag-only", StringComparison.OrdinalIgnoreCase);
            bool occOnly = args.Length > 0 && string.Equals(args[0], "--occlusion-only", StringComparison.OrdinalIgnoreCase);
            bool condOnly = args.Length > 0 && string.Equals(args[0], "--conduction-only", StringComparison.OrdinalIgnoreCase);
            bool massOnly = args.Length > 0 && string.Equals(args[0], "--mass-only", StringComparison.OrdinalIgnoreCase);
            bool occConvOnly = args.Length > 0 && string.Equals(args[0], "--occ-conv-only", StringComparison.OrdinalIgnoreCase);
            bool orbitOnly = args.Length > 0 && string.Equals(args[0], "--orbit-only", StringComparison.OrdinalIgnoreCase);
            bool thermalPassOnly = args.Length > 0 && string.Equals(args[0], "--thermal-pass-only", StringComparison.OrdinalIgnoreCase);
            bool aeroStatsOnly = args.Length > 0 && string.Equals(args[0], "--aero-stats-only", StringComparison.OrdinalIgnoreCase);
            bool thermoFullOnly = args.Length > 0 && string.Equals(args[0], "--thermo-full-only", StringComparison.OrdinalIgnoreCase);
            bool vesselStatsOnly = args.Length > 0 && string.Equals(args[0], "--vessel-stats-only", StringComparison.OrdinalIgnoreCase);
            bool orbitFixedOnly = args.Length > 0 && string.Equals(args[0], "--orbit-fixed-only", StringComparison.OrdinalIgnoreCase);
            bool aeroIntegrateOnly = args.Length > 0 && string.Equals(args[0], "--aero-integrate-only", StringComparison.OrdinalIgnoreCase);
            bool pqsOnly = args.Length > 0 && string.Equals(args[0], "--pqs-only", StringComparison.OrdinalIgnoreCase);
            return Run(dragOnly, occOnly, condOnly, massOnly, occConvOnly, orbitOnly, thermalPassOnly, aeroStatsOnly, thermoFullOnly, vesselStatsOnly, orbitFixedOnly, aeroIntegrateOnly, pqsOnly);
        }

        private static int Run(
            bool dragOnly,
            bool occOnly,
            bool condOnly,
            bool massOnly,
            bool occConvOnly,
            bool orbitOnly,
            bool thermalPassOnly,
            bool aeroStatsOnly,
            bool thermoFullOnly,
            bool vesselStatsOnly,
            bool orbitFixedOnly,
            bool aeroIntegrateOnly,
            bool pqsOnly)
        {
            MethodInfo mi = typeof(ConfigNode).GetMethod(
                "LoadFromStringArray",
                BindingFlags.NonPublic | BindingFlags.Static,
                null,
                new[] { typeof(string[]), typeof(bool) },
                null);
            if (mi == null)
            {
                Console.Error.WriteLine("ERROR: Could not find ConfigNode.LoadFromStringArray(string[], bool)");
                return 2;
            }
            _stockLoadFromStringArray = (LoadFromStringArrayDelegate)Delegate.CreateDelegate(
                typeof(LoadFromStringArrayDelegate), mi);

            NativeConfigNode.EnsureLoaded();
            NativeDragCube.EnsureLoaded();
            NativeOcclusion.EnsureLoaded();
            NativeConduction.EnsureLoaded();
            NativeMassStats.EnsureLoaded();
            NativeOrbit.EnsureLoaded();
            NativeAeroStats.EnsureLoaded();
            NativeVesselStats.EnsureLoaded();

            bool runAll = !dragOnly && !occOnly && !condOnly && !massOnly && !occConvOnly && !orbitOnly && !thermalPassOnly && !aeroStatsOnly && !thermoFullOnly && !vesselStatsOnly && !orbitFixedOnly && !aeroIntegrateOnly && !pqsOnly;

            if (runAll)
            {
                int cfgRc = RunConfigNodeSuite();
                if (cfgRc != 0) return cfgRc;
            }

            if (runAll || dragOnly)
            {
                int dragRc = RunDragCubeSuite();
                if (dragRc != 0) return dragRc;
                if (dragOnly) return 0;
            }

            if (runAll || occOnly)
            {
                int occRc = RunOcclusionSuite();
                if (occRc != 0) return occRc;
                if (occOnly) return 0;
            }

            if (runAll || condOnly)
            {
                int condRc = RunConductionSuite();
                if (condRc != 0) return condRc;
                if (condOnly) return 0;
            }

            if (runAll || massOnly)
            {
                int massRc = RunMassStatsSuite();
                if (massRc != 0) return massRc;
                if (massOnly) return 0;
            }

            if (runAll || occConvOnly)
            {
                int convRc = RunOccConvectionSuite();
                if (convRc != 0) return convRc;
                if (occConvOnly) return 0;
            }

            if (runAll || orbitOnly)
            {
                int orbRc = RunOrbitSuite();
                if (orbRc != 0) return orbRc;
                if (orbitOnly) return 0;
            }

            if (runAll || thermalPassOnly)
            {
                int tpRc = RunThermalPassSuite();
                if (tpRc != 0) return tpRc;
                if (thermalPassOnly) return 0;
            }

            if (runAll || aeroStatsOnly)
            {
                int asRc = RunAeroStatsSuite();
                if (asRc != 0) return asRc;
                if (aeroStatsOnly) return 0;
            }

            if (runAll || thermoFullOnly)
            {
                int tfRc = RunThermoFullSuite();
                if (tfRc != 0) return tfRc;
                if (thermoFullOnly) return 0;
            }

            if (runAll || vesselStatsOnly)
            {
                int vsRc = RunVesselStatsSuite();
                if (vsRc != 0) return vsRc;
                if (vesselStatsOnly) return 0;
            }

            if (runAll || orbitFixedOnly)
            {
                int ofRc = RunOrbitFixedVecSuite();
                if (ofRc != 0) return ofRc;
                if (orbitFixedOnly) return 0;
            }

            if (runAll || aeroIntegrateOnly)
            {
                int aiRc = RunAeroIntegrateSuite();
                if (aiRc != 0) return aiRc;
                if (aeroIntegrateOnly) return 0;
            }

            if (runAll || pqsOnly)
            {
                return RunPqsNormalsSuite();
            }

            return 0;
        }

        private static int RunConfigNodeSuite()
        {
            var cfgFiles = new List<string>();
            string gameData = Path.Combine(KspRoot, "GameData");
            if (Directory.Exists(gameData))
            {
                cfgFiles.AddRange(Directory.GetFiles(gameData, "*.cfg", SearchOption.AllDirectories));
            }
            foreach (string rootCfg in new[] { "PartDatabase.cfg", "Physics.cfg" })
            {
                string p = Path.Combine(KspRoot, rootCfg);
                if (File.Exists(p)) cfgFiles.Add(p);
            }

            var sfsFiles = new List<string>();
            string savesDir = Path.Combine(KspRoot, "saves");
            if (Directory.Exists(savesDir))
            {
                sfsFiles.AddRange(Directory.GetFiles(savesDir, "*.sfs", SearchOption.AllDirectories));
            }

            var allFiles = new List<string>(cfgFiles.Count + sfsFiles.Count);
            allFiles.AddRange(cfgFiles);
            allFiles.AddRange(sfsFiles);

            Console.WriteLine($"Discovered {cfgFiles.Count} .cfg files and {sfsFiles.Count} .sfs files ({allFiles.Count} total).");
            Console.WriteLine("Running 100% parity verification against Stock KSP ConfigNode...");

            int mismatches = 0;
            foreach (string file in allFiles)
            {
                string[] lines = File.ReadAllLines(file);
                ConfigNode stock = lines.Length == 0 ? null : _stockLoadFromStringArray(lines, true);
                ConfigNode rust = NativeConfigNode.LoadFile(file);

                if (!CompareTrees(stock, rust, out string diff))
                {
                    mismatches++;
                    Console.Error.WriteLine($"MISMATCH in '{file}': {diff}");
                    if (mismatches >= 20)
                    {
                        Console.Error.WriteLine("Aborting after 20 mismatches.");
                        break;
                    }
                }
            }

            if (mismatches > 0)
            {
                Console.Error.WriteLine($"PARITY FAILED: {mismatches} mismatched file(s).");
                return 1;
            }

            Console.WriteLine($"PARITY PASSED: {allFiles.Count} / {allFiles.Count} files matched 100% identically!");
            Console.WriteLine();
            return 0;
        }

        private static unsafe int RunDragCubeSuite()
        {
            string physicsPath = Path.Combine(KspRoot, "Physics.cfg");
            ConfigNode physicsRoot = NativeConfigNode.LoadFile(physicsPath)
                ?? throw new InvalidOperationException("Failed to load Physics.cfg");

            NativeDragCube.NativeKeyframe[] tail = ParseCurve(physicsRoot.GetNode("DRAG_TAIL"));
            NativeDragCube.NativeKeyframe[] surf = ParseCurve(physicsRoot.GetNode("DRAG_SURFACE"));
            NativeDragCube.NativeKeyframe[] tip = ParseCurve(physicsRoot.GetNode("DRAG_TIP"));
            NativeDragCube.NativeKeyframe[] mult = ParseCurve(physicsRoot.GetNode("DRAG_MULTIPLIER"));
            NativeDragCube.NativeKeyframe[] cd = ParseCurve(physicsRoot.GetNode("DRAG_CD"));
            NativeDragCube.NativeKeyframe[] cdPower = ParseCurve(physicsRoot.GetNode("DRAG_CD_POWER"));

            ConfigNode liftCurves = physicsRoot.GetNode("LIFTING_SURFACE_CURVES");
            ConfigNode bodyLift = liftCurves?.GetNode("LIFTING_SURFACE", "name", "BodyLift");
            NativeDragCube.NativeKeyframe[] lift = ParseCurve(bodyLift?.GetNode("lift"));

            var curves8 = new[] { tail, surf, tip, mult, cd, cdPower, mult, lift };
            uint curveId = NativeDragCube.RegisterCurves(curves8);
            if (curveId == 0)
            {
                Console.Error.WriteLine("ERROR: ksp_drag_register_curves returned 0");
                return 2;
            }

            const int paritySamples = 100_000;
            var rng = new Random(42);
            float maxErr = 0.0f;
            float[] specialWDrag = { 0.0f, 0.005f, 0.01f, 0.5f, 1.0f, 1.5f };

            for (int s = 0; s < paritySamples; s++)
            {
                float dx = (float)(rng.NextDouble() * 2.0 - 1.0);
                float dy = (float)(rng.NextDouble() * 2.0 - 1.0);
                float dz = (float)(rng.NextDouble() * 2.0 - 1.0);
                float len = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                if (len < 1e-4f) { dx = 0f; dy = 1f; dz = 0f; len = 1f; }
                dx /= len; dy /= len; dz /= len;

                float mach = (s % 50 == 0) ? 0.0f : (float)(rng.NextDouble() * 26.0);
                var input = new NativeDragCube.DragInput
                {
                    DirX = dx,
                    DirY = dy,
                    DirZ = dz,
                    Mach = mach
                };

                bool zeroArea = (s % 97 == 0);
                for (int f = 0; f < 6; f++)
                {
                    input.AreaOccluded[f] = zeroArea ? 0.0f : (float)(rng.NextDouble() * 4.0);
                    input.WeightedDrag[f] = (s % 10 == 0)
                        ? specialWDrag[(s + f) % specialWDrag.Length]
                        : (float)(rng.NextDouble() * 1.4);
                    input.WeightedDepth[f] = (float)(rng.NextDouble() * 5.0);
                }

                NativeDragCube.DragOutput refOut = EvalReference(curves8, ref input);
                int rc = NativeDragCube.EvalSurface(curveId, ref input, out NativeDragCube.DragOutput rustOut);
                if (rc != 0)
                {
                    Console.Error.WriteLine($"ERROR: ksp_drag_eval_surface returned {rc} at sample {s}");
                    return 1;
                }

                float relErr = MaxRelDiff(ref refOut, ref rustOut, out float absErr);
                if (absErr > maxErr) maxErr = absErr;
                if (relErr > 1e-5f)
                {
                    Console.Error.WriteLine($"DRAGCUBE MISMATCH at sample {s}: absErr={absErr}, relErr={relErr}");
                    return 1;
                }
            }

            Console.WriteLine($"DRAGCUBE PARITY PASSED: {paritySamples:N0} / {paritySamples:N0} samples matched (max abs error = {maxErr:E3})!");

            // Benchmark: 10,000 vessel ticks x 150 parts = 1,500,000 calls (shared Mach per tick)
            const int ticks = 10_000;
            const int partsPerTick = 150;
            var testInputs = new NativeDragCube.DragInput[partsPerTick];
            for (int i = 0; i < partsPerTick; i++)
            {
                testInputs[i] = new NativeDragCube.DragInput
                {
                    DirX = 0.25f,
                    DirY = 0.90f,
                    DirZ = -0.357f,
                    Mach = 1.2f
                };
                for (int f = 0; f < 6; f++)
                {
                    testInputs[i].AreaOccluded[f] = 1.15f;
                    testInputs[i].WeightedDrag[f] = 0.45f;
                    testInputs[i].WeightedDepth[f] = 0.85f;
                }
            }

            // Warmup
            for (int i = 0; i < partsPerTick; i++)
            {
                EvalReference(curves8, ref testInputs[i]);
                NativeDragCube.EvalSurface(curveId, ref testInputs[i], out _);
            }

            double sinkRef = 0;
            var swRef = Stopwatch.StartNew();
            for (int t = 0; t < ticks; t++)
            {
                float mach = 0.1f + (t % 200) * 0.05f;
                for (int p = 0; p < partsPerTick; p++)
                {
                    testInputs[p].Mach = mach;
                    var o = EvalReference(curves8, ref testInputs[p]);
                    sinkRef += o.AreaDrag;
                }
            }
            swRef.Stop();

            double sinkRust = 0;
            var swRust = Stopwatch.StartNew();
            for (int t = 0; t < ticks; t++)
            {
                float mach = 0.1f + (t % 200) * 0.05f;
                for (int p = 0; p < partsPerTick; p++)
                {
                    testInputs[p].Mach = mach;
                    NativeDragCube.EvalSurface(curveId, ref testInputs[p], out var o);
                    sinkRust += o.AreaDrag;
                }
            }
            swRust.Stop();

            double refMs = swRef.Elapsed.TotalMilliseconds;
            double rustMs = swRust.Elapsed.TotalMilliseconds;
            double calls = (double)ticks * partsPerTick;
            Console.WriteLine();
            Console.WriteLine($"=== Benchmark: DragCube Surface Eval ({ticks:N0} ticks x {partsPerTick} parts = {calls:N0} calls) ===");
            Console.WriteLine($"  C# Reference (per-face curves): {refMs,8:F2} ms ({refMs * 1e6 / calls,6:F1} ns/call, sink={sinkRef:F1})");
            Console.WriteLine($"  Rust Accel (Mach-cached FFI)  : {rustMs,8:F2} ms ({rustMs * 1e6 / calls,6:F1} ns/call, sink={sinkRust:F1})");
            Console.WriteLine($"  Speedup                       : {refMs / Math.Max(rustMs, 0.001),7:F2}x");
            return 0;
        }

        private static NativeDragCube.NativeKeyframe[] ParseCurve(ConfigNode node)
        {
            if (node == null) throw new InvalidOperationException("Missing curve node in Physics.cfg");
            string[] vals = node.GetValues("key");
            var keys = new NativeDragCube.NativeKeyframe[vals.Length];
            for (int i = 0; i < vals.Length; i++)
            {
                string[] parts = vals[i].Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                keys[i] = new NativeDragCube.NativeKeyframe
                {
                    Time = float.Parse(parts[0], CultureInfo.InvariantCulture),
                    Value = float.Parse(parts[1], CultureInfo.InvariantCulture),
                    InTangent = parts.Length > 2 ? float.Parse(parts[2], CultureInfo.InvariantCulture) : 0f,
                    OutTangent = parts.Length > 3 ? float.Parse(parts[3], CultureInfo.InvariantCulture) : 0f,
                };
            }
            return keys;
        }

        private static float EvalCurveRef(NativeDragCube.NativeKeyframe[] keys, float t)
        {
            if (keys.Length == 0) return 0f;
            if (keys.Length == 1 || t <= keys[0].Time) return keys[0].Value;
            int last = keys.Length - 1;
            if (t >= keys[last].Time) return keys[last].Value;

            int seg = last - 1;
            for (int i = 0; i < last; i++)
            {
                if (t < keys[i + 1].Time) { seg = i; break; }
            }

            var k0 = keys[seg];
            var k1 = keys[seg + 1];
            float dt = k1.Time - k0.Time;
            if (dt <= 0f || float.IsInfinity(k0.OutTangent) || float.IsInfinity(k1.InTangent))
                return k0.Value;

            float u = (t - k0.Time) / dt;
            float u2 = u * u;
            float u3 = u2 * u;
            float m0 = k0.OutTangent * dt;
            float m1 = k1.InTangent * dt;
            return (2f * u3 - 3f * u2 + 1f) * k0.Value
                 + (u3 - 2f * u2 + u) * m0
                 + (-2f * u3 + 3f * u2) * k1.Value
                 + (u3 - u2) * m1;
        }

        private static unsafe NativeDragCube.DragOutput EvalReference(NativeDragCube.NativeKeyframe[][] c, ref NativeDragCube.DragInput inp)
        {
            float[] dots = { inp.DirX, -inp.DirX, inp.DirY, -inp.DirY, inp.DirZ, -inp.DirZ };
            float[,] negFaces =
            {
                { -1f, 0f, 0f }, { 1f, 0f, 0f },
                { 0f, -1f, 0f }, { 0f, 1f, 0f },
                { 0f, 0f, -1f }, { 0f, 0f, 1f }
            };

            var o = new NativeDragCube.DragOutput();
            float dotSum = 0f;

            for (int i = 0; i < 6; i++)
            {
                float dot = dots[i];
                float dn = (dot + 1f) * 0.5f;
                float surf = EvalCurveRef(c[1], inp.Mach);
                float sm = EvalCurveRef(c[3], inp.Mach);
                float dcv = dn <= 0.5f
                    ? (EvalCurveRef(c[0], inp.Mach) + (surf - EvalCurveRef(c[0], inp.Mach)) * Math.Clamp(dn * 2f, 0f, 1f)) * sm
                    : (surf + (EvalCurveRef(c[2], inp.Mach) - surf) * Math.Clamp((dn - 0.5f) * 2f, 0f, 1f)) * sm;

                float occ = inp.AreaOccluded[i];
                float fa = occ * dcv;
                float wd = inp.WeightedDrag[i];
                o.Area += fa;
                float cd = wd < 1f ? MathF.Pow(EvalCurveRef(c[4], wd), EvalCurveRef(c[5], inp.Mach)) : wd;
                o.AreaDrag += fa * cd;
                o.CrossSectionalArea += occ * Math.Clamp(dot, 0f, 1f);
                float taper = (wd < 1f && wd > 0.01f) ? 1f / wd : 1f;
                o.ExposedArea += (fa / EvalCurveRef(c[6], inp.Mach)) * taper;

                if (dot > 0f)
                {
                    dotSum += dot;
                    float lv = EvalCurveRef(c[7], dot);
                    if (!float.IsNaN(lv))
                    {
                        float s = dot * occ * wd * lv;
                        o.LiftX += negFaces[i, 0] * s;
                        o.LiftY += negFaces[i, 1] * s;
                        o.LiftZ += negFaces[i, 2] * s;
                    }
                    o.Depth += dot * inp.WeightedDepth[i];
                    o.TaperDot += dot * taper;
                }
            }

            if (dotSum > 0f)
            {
                float inv = 1f / dotSum;
                o.Depth *= inv;
                o.TaperDot *= inv;
            }
            if (o.Area > 0f)
            {
                o.DragCoeff = o.AreaDrag / o.Area;
                o.AreaDrag = o.Area * o.DragCoeff;
            }
            else
            {
                o.AreaDrag = 0f;
                o.DragCoeff = 0f;
            }
            return o;
        }

        private static float MaxRelDiff(ref NativeDragCube.DragOutput a, ref NativeDragCube.DragOutput b, out float maxAbs)
        {
            float abs = 0f;
            float rel = 0f;
            CheckDiff(a.LiftX, b.LiftX, ref abs, ref rel);
            CheckDiff(a.LiftY, b.LiftY, ref abs, ref rel);
            CheckDiff(a.LiftZ, b.LiftZ, ref abs, ref rel);
            CheckDiff(a.Area, b.Area, ref abs, ref rel);
            CheckDiff(a.AreaDrag, b.AreaDrag, ref abs, ref rel);
            CheckDiff(a.Depth, b.Depth, ref abs, ref rel);
            CheckDiff(a.CrossSectionalArea, b.CrossSectionalArea, ref abs, ref rel);
            CheckDiff(a.ExposedArea, b.ExposedArea, ref abs, ref rel);
            CheckDiff(a.DragCoeff, b.DragCoeff, ref abs, ref rel);
            CheckDiff(a.TaperDot, b.TaperDot, ref abs, ref rel);
            maxAbs = abs;
            return rel;
        }

        private static void CheckDiff(float a, float b, ref float maxAbs, ref float maxRel)
        {
            float d = MathF.Abs(a - b);
            if (d > maxAbs) maxAbs = d;
            float denom = MathF.Max(1.0f, MathF.Max(MathF.Abs(a), MathF.Abs(b)));
            float r = d / denom;
            if (r > maxRel) maxRel = r;
        }

        private sealed class StockOccPart
        {
            public double MaxDot;
            public float MinX, MinY, MaxX, MaxY;
            public float ExtX, ExtY, CenterX, CenterY;
        }

        private sealed class StockOccluder
        {
            public float ExtX, ExtY, NegCx, NegCy;
        }

        private static int RunOcclusionSuite()
        {
            var rng = new Random(1337);
            const int vesselCount = 1000;
            long totalParts = 0;
            double maxErr = 0.0;

            var parts = new NativeOcclusion.PartBoxInput[200];
            var rustOut = new double[200];
            var stockOut = new double[200];

            for (int v = 0; v < vesselCount; v++)
            {
                int n = (v == 0) ? 1 : (v == 1 ? 2 : 1 + rng.Next(200));
                totalParts += n;

                float dx, dy, dz;
                if (v == 2) { dx = 0f; dy = 1f; dz = 0f; }
                else if (v == 3) { dx = 0f; dy = -1f; dz = 0f; }
                else
                {
                    dx = (float)(rng.NextDouble() * 2.0 - 1.0);
                    dy = (float)(rng.NextDouble() * 2.0 - 1.0);
                    dz = (float)(rng.NextDouble() * 2.0 - 1.0);
                    float dlen = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (dlen < 1e-4f) { dx = 0f; dy = 1f; dz = 0f; dlen = 1f; }
                    dx /= dlen; dy /= dlen; dz /= dlen;
                }

                FromToRotationUp(dx, dy, dz, out float qx, out float qy, out float qz, out float qw);
                var op = new NativeOcclusion.OcclusionParams
                {
                    DirX = dx, DirY = dy, DirZ = dz,
                    Qx = qx, Qy = qy, Qz = qz, Qw = qw
                };

                for (int i = 0; i < n; i++)
                {
                    // Random unit quaternion rotation -> 3x3 matrix + random translation
                    float u1 = (float)(rng.NextDouble() * 2.0 - 1.0);
                    float u2 = (float)(rng.NextDouble() * 2.0 - 1.0);
                    float u3 = (float)(rng.NextDouble() * 2.0 - 1.0);
                    float u4 = (float)(rng.NextDouble() * 2.0 - 1.0);
                    float ql = MathF.Sqrt(u1 * u1 + u2 * u2 + u3 * u3 + u4 * u4);
                    if (ql < 1e-4f) { u1 = 0; u2 = 0; u3 = 0; u4 = 1; ql = 1; }
                    float rx = u1 / ql, ry = u2 / ql, rz = u3 / ql, rw = u4 / ql;

                    float xx = rx * rx, yy = ry * ry, zz = rz * rz;
                    float xy = rx * ry, xz = rx * rz, yz = ry * rz;
                    float wx = rw * rx, wy = rw * ry, wz = rw * rz;

                    parts[i] = new NativeOcclusion.PartBoxInput
                    {
                        M00 = 1f - 2f * (yy + zz), M01 = 2f * (xy - wz), M02 = 2f * (xz + wy),
                        M03 = (float)(rng.NextDouble() * 20.0 - 10.0),
                        M10 = 2f * (xy + wz), M11 = 1f - 2f * (xx + zz), M12 = 2f * (yz - wx),
                        M13 = (float)(rng.NextDouble() * 20.0 - 10.0),
                        M20 = 2f * (xz - wy), M21 = 2f * (yz + wx), M22 = 1f - 2f * (xx + yy),
                        M23 = (float)(rng.NextDouble() * 20.0 - 10.0),
                        WcX = (float)(rng.NextDouble() * 0.4 - 0.2),
                        WcY = (float)(rng.NextDouble() * 0.4 - 0.2),
                        WcZ = (float)(rng.NextDouble() * 0.4 - 0.2),
                        WsX = (i == 0 && v == 4) ? 0f : (float)(0.2 + rng.NextDouble() * 3.5),
                        WsY = (i == 0 && v == 4) ? 0f : (float)(0.2 + rng.NextDouble() * 3.5),
                        WsZ = (i == 0 && v == 4) ? 0f : (float)(0.2 + rng.NextDouble() * 3.5),
                    };
                }

                EvalOcclusionReference(ref op, parts, n, stockOut);
                int occCount = NativeOcclusion.ComputeCylinders(ref op, parts, n, rustOut);
                if (occCount < 1)
                {
                    Console.Error.WriteLine($"ERROR: ksp_occlusion_cylinders returned {occCount} on vessel {v}");
                    return 1;
                }

                for (int i = 0; i < n; i++)
                {
                    double diff = Math.Abs(stockOut[i] - rustOut[i]);
                    if (diff > maxErr) maxErr = diff;
                    if (diff > 1e-4)
                    {
                        Console.Error.WriteLine($"OCCLUSION MISMATCH vessel {v} (n={n}) part {i}: stock={stockOut[i]} rust={rustOut[i]} diff={diff}");
                        for (int k = 0; k < n; k++)
                        {
                            if (Math.Abs(stockOut[k] - rustOut[k]) > 1e-4)
                            {
                                var pk = parts[k];
                                Console.Error.WriteLine($"  diff p[{k}]: ws=({pk.WsX:F3},{pk.WsY:F3},{pk.WsZ:F3}) wc=({pk.WcX:F3},{pk.WcY:F3},{pk.WcZ:F3}) pos=({pk.M03:F3},{pk.M13:F3},{pk.M23:F3}) stock={stockOut[k]:F6} rust={rustOut[k]:F6}");
                            }
                        }
                        return 1;
                    }
                }
            }

            Console.WriteLine();
            Console.WriteLine($"OCCLUSION PARITY PASSED: {vesselCount:N0} vessels ({totalParts:N0} parts) matched (max abs error = {maxErr:E3})!");

            RunOcclusionBench("Small vessel (25 parts x 10,000 ticks)", 25, 10_000, parts, stockOut, rustOut);
            RunOcclusionBench("Large vessel (150 parts x 2,000 ticks)", 150, 2_000, parts, stockOut, rustOut);
            return 0;
        }

        private static void RunOcclusionBench(
            string label,
            int n,
            int ticks,
            NativeOcclusion.PartBoxInput[] parts,
            double[] stockOut,
            double[] rustOut)
        {
            FromToRotationUp(0.3f, 0.8f, 0.5196f, out float qx, out float qy, out float qz, out float qw);
            var op = new NativeOcclusion.OcclusionParams
            {
                DirX = 0.3f, DirY = 0.8f, DirZ = 0.5196f,
                Qx = qx, Qy = qy, Qz = qz, Qw = qw
            };

            EvalOcclusionReference(ref op, parts, n, stockOut);
            NativeOcclusion.ComputeCylinders(ref op, parts, n, rustOut);

            var swStock = Stopwatch.StartNew();
            for (int t = 0; t < ticks; t++)
            {
                EvalOcclusionReference(ref op, parts, n, stockOut);
            }
            swStock.Stop();

            var swRust = Stopwatch.StartNew();
            for (int t = 0; t < ticks; t++)
            {
                NativeOcclusion.ComputeCylinders(ref op, parts, n, rustOut);
            }
            swRust.Stop();

            double stockMs = swStock.Elapsed.TotalMilliseconds;
            double rustMs = swRust.Elapsed.TotalMilliseconds;
            Console.WriteLine();
            Console.WriteLine($"=== Benchmark: {label} ===");
            Console.WriteLine($"  Stock 8-corner C# : {stockMs,8:F2} ms ({stockMs * 1000.0 / ticks,6:F2} us/tick)");
            Console.WriteLine($"  Rust Batched FFI  : {rustMs,8:F2} ms ({rustMs * 1000.0 / ticks,6:F2} us/tick)");
            Console.WriteLine($"  Speedup           : {stockMs / Math.Max(rustMs, 0.001),7:F2}x");
        }

        private static void FromToRotationUp(
            float fx, float fy, float fz,
            out float qx, out float qy, out float qz, out float qw)
        {
            // From (fx, fy, fz) to (0, 1, 0): cross = (fz, 0, -fx), dot = fy
            float dot = fy;
            if (dot > 0.999999f)
            {
                qx = 0f; qy = 0f; qz = 0f; qw = 1f;
                return;
            }
            if (dot < -0.999999f)
            {
                qx = 1f; qy = 0f; qz = 0f; qw = 0f;
                return;
            }
            qx = fz;
            qy = 0f;
            qz = -fx;
            qw = 1f + dot;
            float inv = 1f / MathF.Sqrt(qx * qx + qy * qy + qz * qz + qw * qw);
            qx *= inv; qy *= inv; qz *= inv; qw *= inv;
        }

        private static void EvalOcclusionReference(
            ref NativeOcclusion.OcclusionParams op,
            NativeOcclusion.PartBoxInput[] parts,
            int n,
            double[] outMults)
        {
            var cx = new float[8];
            var cy = new float[8];
            var cz = new float[8];
            var list = new List<StockOccPart>(n);
            for (int i = 0; i < n; i++)
            {
                var p = parts[i];
                float hx = 0.5f * p.WsX, hy = 0.5f * p.WsY, hz = 0.5f * p.WsZ;
                float minX0 = p.WcX - hx, minY0 = p.WcY - hy, minZ0 = p.WcZ - hz;
                float maxX0 = p.WcX + hx, maxY0 = p.WcY + hy, maxZ0 = p.WcZ + hz;

                cx[0] = minX0; cy[0] = minY0; cz[0] = minZ0;
                cx[1] = maxX0; cy[1] = maxY0; cz[1] = maxZ0;
                cx[2] = minX0; cy[2] = minY0; cz[2] = maxZ0;
                cx[3] = minX0; cy[3] = maxY0; cz[3] = minZ0;
                cx[4] = maxX0; cy[4] = minY0; cz[4] = minZ0;
                cx[5] = minX0; cy[5] = maxY0; cz[5] = maxZ0;
                cx[6] = maxX0; cy[6] = minY0; cz[6] = maxZ0;
                cx[7] = maxX0; cy[7] = maxY0; cz[7] = minZ0;

                double maxDot = double.MinValue;
                float minX = float.MaxValue, minY = float.MaxValue;
                float maxX = float.MinValue, maxY = float.MinValue;

                for (int c = 0; c < 8; c++)
                {
                    float wx = p.M00 * cx[c] + p.M01 * cy[c] + p.M02 * cz[c] + p.M03;
                    float wy = p.M10 * cx[c] + p.M11 * cy[c] + p.M12 * cz[c] + p.M13;
                    float wz = p.M20 * cx[c] + p.M21 * cy[c] + p.M22 * cz[c] + p.M23;

                    double dot = (double)wx * op.DirX + (double)wy * op.DirY + (double)wz * op.DirZ;
                    if (dot > maxDot) maxDot = dot;

                    RotQuat(op.Qx, op.Qy, op.Qz, op.Qw, wx, wy, wz, out float rx, out _, out float rz);
                    if (rx > maxX) maxX = rx;
                    if (rz > maxY) maxY = rz;
                    if (rx < minX) minX = rx;
                    if (rz < minY) minY = rz;
                }

                float extX = (maxX - minX) * 0.5f;
                float extY = (maxY - minY) * 0.5f;
                list.Add(new StockOccPart
                {
                    MaxDot = maxDot,
                    MinX = minX,
                    MinY = minY,
                    MaxX = maxX,
                    MaxY = maxY,
                    ExtX = extX,
                    ExtY = extY,
                    CenterX = minX + extX,
                    CenterY = minY + extY
                });
            }

            var indexOrder = new int[n];
            for (int i = 0; i < n; i++) indexOrder[i] = i;
            Array.Sort(indexOrder, (a, b) => list[a].MaxDot.CompareTo(list[b].MaxDot));

            var occs = new List<StockOccluder>(n);
            int top = indexOrder[n - 1];
            outMults[top] = 1.0;
            occs.Add(new StockOccluder
            {
                ExtX = list[top].ExtX,
                ExtY = list[top].ExtY,
                NegCx = -list[top].CenterX,
                NegCy = -list[top].CenterY
            });

            for (int k = n - 2; k >= 0; k--)
            {
                int idx = indexOrder[k];
                var pt = list[idx];
                double mult = 1.0;
                for (int j = 0; j < occs.Count; j++)
                {
                    var occ = occs[j];
                    double rMinX = pt.MinX + occ.NegCx;
                    double rMaxX = pt.MaxX + occ.NegCx;
                    double rMinY = pt.MinY + occ.NegCy;
                    double rMaxY = pt.MaxY + occ.NegCy;
                    double area = (rMaxX - rMinX) * (rMaxY - rMinY);
                    if (rMaxX >= -occ.ExtX && rMinX <= occ.ExtX && rMaxY >= -occ.ExtY && rMinY <= occ.ExtY && area != 0.0)
                    {
                        double ix = Math.Max(0.0, Math.Min(occ.ExtX, rMaxX) - Math.Max(-occ.ExtX, rMinX));
                        double iy = Math.Max(0.0, Math.Min(occ.ExtY, rMaxY) - Math.Max(-occ.ExtY, rMinY));
                        double frac = (ix * iy) / area;
                        if (!double.IsNaN(frac)) mult -= frac;
                    }
                    if (mult <= 0.001) { mult = 0.0; break; }
                }
                outMults[idx] = mult;
                if (mult > 0.0)
                {
                    occs.Add(new StockOccluder
                    {
                        ExtX = pt.ExtX,
                        ExtY = pt.ExtY,
                        NegCx = -pt.CenterX,
                        NegCy = -pt.CenterY
                    });
                }
            }
        }

        private static void RotQuat(
            float qx, float qy, float qz, float qw,
            float x, float y, float z,
            out float ox, out float oy, out float oz)
        {
            float n = qx * 2f, n2 = qy * 2f, n3 = qz * 2f;
            float n4 = qx * n, n5 = qy * n2, n6 = qz * n3;
            float n7 = qx * n2, n8 = qx * n3, n9 = qy * n3;
            float n10 = qw * n, n11 = qw * n2, n12 = qw * n3;
            ox = (1f - (n5 + n6)) * x + (n7 - n12) * y + (n8 + n11) * z;
            oy = (n7 + n12) * x + (1f - (n4 + n6)) * y + (n9 - n10) * z;
            oz = (n8 - n11) * x + (n9 + n10) * y + (1f - (n4 + n5)) * z;
        }

        private sealed class RefLink
        {
            public RefPartData Remote;
            public double ContactArea;
            public double ContactAreaSqrt;
            public double TemperatureDelta;
        }

        private sealed class RefPartData
        {
            public int Index;
            public double Temperature, SkinTemperature, SkinUnexposedTemperature;
            public double ThermalMass, ThermalMassRecip, SkinThermalMass, SkinThermalMassRecip;
            public double RadiativeArea, HeatConductivity;
            public double SkinExposedAreaFrac, SkinExposedMassMult, SkinUnexposedMassMult;
            public double SkinInternalConductionMult, SkinSkinConductionMult;
            public double ConductionMult, SkinSkinTransfer;
            public bool Exposed, Shielded;
            public List<RefLink> Links = new List<RefLink>();

            public double UnifiedTemp;
            public double IntConductionFlux, SkinConductionFlux, SkinSkinConductionFlux;
            public double SkinInternalConductionFlux, UnexpSkinInternalConductionFlux;
            public double LocalIntConduction, LocalSkinConduction;
        }

        private static int RunConductionSuite()
        {
            var rng = new Random(2026);
            const int vesselCount = 2000;
            long totalParts = 0;
            double maxRelErr = 0.0;

            var rustParts = new NativeConduction.ThermalPartInput[200];
            var rustEdges = new NativeConduction.ThermalEdge[1200];
            var rustOut = new NativeConduction.ThermalPartOutput[200];

            for (int v = 0; v < vesselCount; v++)
            {
                int n = v == 0 ? 1 : (v == 1 ? 2 : 1 + rng.Next(200));
                totalParts += n;

                var cp = new NativeConduction.ConductionParams
                {
                    ShieldedConductionFactor = 0.01,
                    SkinInternalConductionFactor = 0.25,
                    CacheSkinSkinConductionFactor = 0.001 + rng.NextDouble() * 0.02
                };

                var refList = new List<RefPartData>(n);
                for (int i = 0; i < n; i++)
                {
                    double tm = 10.0 + rng.NextDouble() * 500.0;
                    double stm = 1.0 + rng.NextDouble() * 50.0;
                    double seaf = (v % 10 == 0 && i == 0) ? 1.0 : (0.05 + rng.NextDouble() * 0.95);
                    var rp = new RefPartData
                    {
                        Index = i,
                        Temperature = 50.0 + rng.NextDouble() * 3450.0,
                        SkinTemperature = 50.0 + rng.NextDouble() * 3450.0,
                        SkinUnexposedTemperature = 50.0 + rng.NextDouble() * 3450.0,
                        ThermalMass = tm,
                        ThermalMassRecip = 1.0 / tm,
                        SkinThermalMass = stm,
                        SkinThermalMassRecip = 1.0 / stm,
                        RadiativeArea = (v % 11 == 0 && i % 3 == 0) ? 0.0 : (0.2 + rng.NextDouble() * 20.0),
                        HeatConductivity = 0.5 + rng.NextDouble() * 5.0,
                        SkinExposedAreaFrac = seaf,
                        SkinExposedMassMult = 1.0 / Math.Max(seaf, 0.01),
                        SkinUnexposedMassMult = seaf < 1.0 ? 1.0 / Math.Max(1.0 - seaf, 0.01) : 1.0,
                        SkinInternalConductionMult = 0.5 + rng.NextDouble() * 2.0,
                        SkinSkinConductionMult = 0.5 + rng.NextDouble() * 2.0,
                        ConductionMult = (v % 7 == 0) ? 50.0 : (0.005 + rng.NextDouble() * 0.1),
                        SkinSkinTransfer = 0.1 + rng.NextDouble() * 2.0,
                        Exposed = (rng.Next(4) != 0),
                        Shielded = (rng.Next(5) == 0)
                    };
                    refList.Add(rp);
                }

                // Build realistic tree + cross-links
                for (int i = 1; i < n; i++)
                {
                    int parent = rng.Next(i);
                    double ca = 0.1 + rng.NextDouble() * 4.0;
                    double cas = Math.Sqrt(ca);
                    refList[i].Links.Add(new RefLink { Remote = refList[parent], ContactArea = ca, ContactAreaSqrt = cas });
                    refList[parent].Links.Add(new RefLink { Remote = refList[i], ContactArea = ca, ContactAreaSqrt = cas });
                    if (i > 3 && rng.Next(3) == 0)
                    {
                        int other = rng.Next(i);
                        if (other != parent)
                        {
                            double ca2 = 0.05 + rng.NextDouble() * 2.0;
                            double cas2 = Math.Sqrt(ca2);
                            refList[i].Links.Add(new RefLink { Remote = refList[other], ContactArea = ca2, ContactAreaSqrt = cas2 });
                            refList[other].Links.Add(new RefLink { Remote = refList[i], ContactArea = ca2, ContactAreaSqrt = cas2 });
                        }
                    }
                }

                int edgeCount = PackCsr(refList, rustParts, rustEdges);
                int rc = NativeConduction.Solve(ref cp, rustParts, n, rustEdges, edgeCount, rustOut);
                if (rc != 0)
                {
                    Console.Error.WriteLine($"ERROR: ksp_thermal_conduction returned {rc} on vessel {v}");
                    return 1;
                }

                var listInt = new List<RefPartData>(refList);
                var listSkin = new List<RefPartData>(refList);
                EvalConductionReference(ref cp, listInt, listSkin);

                for (int i = 0; i < n; i++)
                {
                    var rp = refList[i];
                    var ro = rustOut[i];
                    CheckDoubleDiff(rp.UnifiedTemp, ro.UnifiedTemp, ref maxRelErr, out bool bad0);
                    CheckDoubleDiff(rp.IntConductionFlux, ro.IntConductionFlux, ref maxRelErr, out bool bad1);
                    CheckDoubleDiff(rp.SkinConductionFlux, ro.SkinConductionFlux, ref maxRelErr, out bool bad2);
                    CheckDoubleDiff(rp.SkinSkinConductionFlux, ro.SkinSkinConductionFlux, ref maxRelErr, out bool bad3);
                    CheckDoubleDiff(rp.SkinInternalConductionFlux, ro.SkinInternalConductionFlux, ref maxRelErr, out bool bad4);
                    CheckDoubleDiff(rp.UnexpSkinInternalConductionFlux, ro.UnexpSkinInternalConductionFlux, ref maxRelErr, out bool bad5);
                    if (bad0 || bad1 || bad2 || bad3 || bad4 || bad5)
                    {
                        Console.Error.WriteLine($"CONDUCTION MISMATCH vessel {v} part {i}:");
                        Console.Error.WriteLine($"  U : {rp.UnifiedTemp} vs {ro.UnifiedTemp}");
                        Console.Error.WriteLine($"  IF: {rp.IntConductionFlux} vs {ro.IntConductionFlux}");
                        Console.Error.WriteLine($"  SF: {rp.SkinConductionFlux} vs {ro.SkinConductionFlux}");
                        Console.Error.WriteLine($"  SS: {rp.SkinSkinConductionFlux} vs {ro.SkinSkinConductionFlux}");
                        Console.Error.WriteLine($"  SI: {rp.SkinInternalConductionFlux} vs {ro.SkinInternalConductionFlux}");
                        Console.Error.WriteLine($"  UI: {rp.UnexpSkinInternalConductionFlux} vs {ro.UnexpSkinInternalConductionFlux}");
                        return 1;
                    }
                }
            }

            Console.WriteLine();
            Console.WriteLine($"CONDUCTION PARITY PASSED: {vesselCount:N0} vessels ({totalParts:N0} parts) matched (max rel error = {maxRelErr:E3})!");

            RunConductionBench("Small vessel (30 parts x 20,000 passes)", 30, 20_000, rustParts, rustEdges, rustOut);
            RunConductionBench("Large vessel (150 parts x 5,000 passes)", 150, 5_000, rustParts, rustEdges, rustOut);
            return 0;
        }

        private static void CheckDoubleDiff(double a, double b, ref double maxRel, out bool bad)
        {
            double d = Math.Abs(a - b);
            double denom = Math.Max(1.0, Math.Max(Math.Abs(a), Math.Abs(b)));
            double rel = d / denom;
            if (rel > maxRel) maxRel = rel;
            bad = rel > 1e-9;
        }

        private static int PackCsr(
            List<RefPartData> parts,
            NativeConduction.ThermalPartInput[] outParts,
            NativeConduction.ThermalEdge[] outEdges)
        {
            int edgePos = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                int start = edgePos;
                for (int e = 0; e < p.Links.Count; e++)
                {
                    var l = p.Links[e];
                    outEdges[edgePos++] = new NativeConduction.ThermalEdge
                    {
                        Target = (uint)l.Remote.Index,
                        ContactArea = l.ContactArea,
                        ContactAreaSqrt = l.ContactAreaSqrt
                    };
                }
                outParts[i] = new NativeConduction.ThermalPartInput
                {
                    Temperature = p.Temperature,
                    SkinTemperature = p.SkinTemperature,
                    SkinUnexposedTemperature = p.SkinUnexposedTemperature,
                    ThermalMass = p.ThermalMass,
                    ThermalMassRecip = p.ThermalMassRecip,
                    SkinThermalMass = p.SkinThermalMass,
                    SkinThermalMassRecip = p.SkinThermalMassRecip,
                    RadiativeArea = p.RadiativeArea,
                    HeatConductivity = p.HeatConductivity,
                    SkinExposedAreaFrac = p.SkinExposedAreaFrac,
                    SkinExposedMassMult = p.SkinExposedMassMult,
                    SkinUnexposedMassMult = p.SkinUnexposedMassMult,
                    SkinInternalConductionMult = p.SkinInternalConductionMult,
                    SkinSkinConductionMult = p.SkinSkinConductionMult,
                    ConductionMult = p.ConductionMult,
                    SkinSkinTransfer = p.SkinSkinTransfer,
                    EdgeStart = (uint)start,
                    EdgeCount = (uint)p.Links.Count,
                    Exposed = p.Exposed ? (byte)1 : (byte)0,
                    Shielded = p.Shielded ? (byte)1 : (byte)0
                };
            }
            return edgePos;
        }

        private static void RunConductionBench(
            string label,
            int n,
            int passes,
            NativeConduction.ThermalPartInput[] rustParts,
            NativeConduction.ThermalEdge[] rustEdges,
            NativeConduction.ThermalPartOutput[] rustOut)
        {
            var rng = new Random(99 + n);
            var cp = new NativeConduction.ConductionParams
            {
                ShieldedConductionFactor = 0.01,
                SkinInternalConductionFactor = 0.25,
                CacheSkinSkinConductionFactor = 0.005
            };
            var refList = new List<RefPartData>(n);
            for (int i = 0; i < n; i++)
            {
                refList.Add(new RefPartData
                {
                    Index = i,
                    Temperature = 280.0 + i * 2.0,
                    SkinTemperature = 300.0 + i * 2.5,
                    SkinUnexposedTemperature = 290.0 + i * 2.1,
                    ThermalMass = 100.0,
                    ThermalMassRecip = 0.01,
                    SkinThermalMass = 10.0,
                    SkinThermalMassRecip = 0.1,
                    RadiativeArea = 2.0,
                    HeatConductivity = 1.0,
                    SkinExposedAreaFrac = 0.5,
                    SkinExposedMassMult = 2.0,
                    SkinUnexposedMassMult = 2.0,
                    SkinInternalConductionMult = 1.0,
                    SkinSkinConductionMult = 1.0,
                    ConductionMult = 0.02,
                    SkinSkinTransfer = 0.5,
                    Exposed = true,
                    Shielded = false
                });
            }
            for (int i = 1; i < n; i++)
            {
                int p = rng.Next(i);
                refList[i].Links.Add(new RefLink { Remote = refList[p], ContactArea = 1.2, ContactAreaSqrt = Math.Sqrt(1.2) });
                refList[p].Links.Add(new RefLink { Remote = refList[i], ContactArea = 1.2, ContactAreaSqrt = Math.Sqrt(1.2) });
            }

            var listInt = new List<RefPartData>(refList);
            var listSkin = new List<RefPartData>(refList);
            int edgeCount = PackCsr(refList, rustParts, rustEdges);

            EvalConductionReference(ref cp, listInt, listSkin);
            NativeConduction.Solve(ref cp, rustParts, n, rustEdges, edgeCount, rustOut);

            var swStock = Stopwatch.StartNew();
            for (int it = 0; it < passes; it++)
            {
                EvalConductionReference(ref cp, listInt, listSkin);
            }
            swStock.Stop();

            var swRust = Stopwatch.StartNew();
            for (int it = 0; it < passes; it++)
            {
                NativeConduction.Solve(ref cp, rustParts, n, rustEdges, edgeCount, rustOut);
            }
            swRust.Stop();

            double stockMs = swStock.Elapsed.TotalMilliseconds;
            double rustMs = swRust.Elapsed.TotalMilliseconds;
            Console.WriteLine();
            Console.WriteLine($"=== Benchmark: {label} ===");
            Console.WriteLine($"  Stock C# (List+Sort): {stockMs,8:F2} ms ({stockMs * 1000.0 / passes,6:F2} us/pass)");
            Console.WriteLine($"  Rust Batched FFI    : {rustMs,8:F2} ms ({rustMs * 1000.0 / passes,6:F2} us/pass)");
            Console.WriteLine($"  Speedup             : {stockMs / Math.Max(rustMs, 0.001),7:F2}x");
        }

        private static void EvalConductionReference(
            ref NativeConduction.ConductionParams cp,
            List<RefPartData> listInt,
            List<RefPartData> listSkin)
        {
            int count = listInt.Count;
            bool sortInt = false, sortSkin = false;
            for (int i = count - 1; i >= 0; i--)
            {
                var p = listInt[i];
                p.UnexpSkinInternalConductionFlux = 0;
                p.SkinInternalConductionFlux = 0;
                p.SkinSkinConductionFlux = 0;
                p.LocalIntConduction = 0;
                p.IntConductionFlux = 0;
                p.LocalSkinConduction = 0;
                p.SkinConductionFlux = 0;
                p.UnifiedTemp = p.Exposed
                    ? p.SkinExposedAreaFrac * p.SkinTemperature + (1.0 - p.SkinExposedAreaFrac) * p.SkinUnexposedTemperature
                    : p.SkinTemperature;

                if (!sortInt && i < count - 1 && p.Temperature > listInt[i + 1].Temperature) sortInt = true;
                if (!sortSkin && i < count - 1 && listSkin[i].UnifiedTemp > listSkin[i + 1].UnifiedTemp) sortSkin = true;
            }

            if (sortInt) listInt.Sort((a, b) => a.Temperature.CompareTo(b.Temperature));

            for (int i = count - 2; i >= 0; i--)
            {
                var p = listInt[i];
                double sysNum = p.ThermalMass * p.Temperature;
                double sysDen = p.ThermalMass;
                for (int j = p.Links.Count - 1; j >= 0; j--)
                {
                    var l = p.Links[j];
                    var rem = l.Remote;
                    l.TemperatureDelta = rem.Temperature - p.Temperature;
                    if (l.TemperatureDelta > 0)
                    {
                        sysNum += rem.ThermalMass * rem.Temperature;
                        sysDen += rem.ThermalMass;
                        double cond = p.ConductionMult * rem.HeatConductivity;
                        if (p.Shielded != rem.Shielded) cond *= cp.ShieldedConductionFactor;
                        double e = l.ContactArea * cond * l.TemperatureDelta;
                        rem.LocalIntConduction -= e;
                        p.LocalIntConduction += e;
                    }
                }
                if (p.LocalIntConduction != 0)
                {
                    double sysT = sysNum / sysDen;
                    double mult = 1.0;
                    double dt = p.LocalIntConduction * p.ThermalMassRecip;
                    double over = p.Temperature + dt - sysT;
                    if (over > dt) mult = 0;
                    else if (over > 0 && dt > 0) { mult = (dt - over) / dt; p.LocalIntConduction *= mult; }

                    for (int j = p.Links.Count - 1; j >= 0; j--)
                    {
                        var rem = p.Links[j].Remote;
                        rem.LocalIntConduction *= mult;
                        if (rem.LocalIntConduction < 0)
                        {
                            double rdt = rem.LocalIntConduction * rem.ThermalMassRecip;
                            double rover = rem.Temperature + rdt - sysT;
                            if (rover < 0 && rdt < 0)
                            {
                                double off = rover * rem.ThermalMass;
                                if (rem.LocalIntConduction < off) { p.LocalIntConduction += off; rem.LocalIntConduction -= off; }
                                else { p.LocalIntConduction += rem.LocalIntConduction; rem.LocalIntConduction = 0; }
                            }
                        }
                        rem.IntConductionFlux += rem.LocalIntConduction;
                        rem.LocalIntConduction = 0;
                    }
                    if (p.LocalIntConduction > 0) p.IntConductionFlux += p.LocalIntConduction;
                    p.LocalIntConduction = 0;
                }
            }

            if (sortSkin) listSkin.Sort((a, b) => a.UnifiedTemp.CompareTo(b.UnifiedTemp));

            for (int i = count - 1; i >= 0; i--)
            {
                var p = listSkin[i];
                if (p.RadiativeArea <= 0) continue;
                double cMult = p.ConductionMult * 0.5;
                double intMassT = p.Temperature * p.ThermalMass;

                if (p.Exposed && p.SkinExposedAreaFrac < 1.0)
                {
                    double dT = p.SkinTemperature - p.SkinUnexposedTemperature;
                    if (dT > 0.001 || dT < -0.001)
                    {
                        double tr = cMult * p.SkinSkinTransfer;
                        double d1 = -dT * tr * p.SkinThermalMassRecip * p.SkinExposedMassMult;
                        double d2 = dT * tr * p.SkinThermalMassRecip * p.SkinUnexposedMassMult;
                        double o1 = p.SkinTemperature + d1 - p.UnifiedTemp;
                        double o2 = p.SkinUnexposedTemperature + d2 - p.UnifiedTemp;
                        double f1 = 1, f2 = 1;
                        if (dT > 0) { if (o1 < 0) f1 = (d1 - o1) / d1; if (o2 > 0) f2 = (d2 - o2) / d2; }
                        else { if (o1 > 0) f1 = (d1 - o1) / d1; if (o2 < 0) f2 = (d2 - o2) / d2; }
                        p.SkinSkinConductionFlux = tr * Math.Max(0, Math.Min(f1, f2)) * dT;
                    }

                    dT = p.SkinUnexposedTemperature - p.Temperature;
                    if (dT > 0.001 || dT < -0.001)
                    {
                        double tr = p.RadiativeArea * (1.0 - p.SkinExposedAreaFrac) * cMult * cp.SkinInternalConductionFactor * p.SkinInternalConductionMult;
                        double um = p.SkinThermalMass * (1.0 - p.SkinExposedAreaFrac);
                        double sys = (intMassT + p.SkinUnexposedTemperature * um) / (p.ThermalMass + um);
                        double d1 = -dT * tr * p.SkinThermalMassRecip * p.SkinUnexposedMassMult;
                        double d2 = dT * tr * p.ThermalMassRecip;
                        double o1 = p.SkinUnexposedTemperature + d1 - sys;
                        double o2 = p.Temperature + d2 - sys;
                        double f1 = 1, f2 = 1;
                        if (dT > 0) { if (o1 < 0) f1 = (d1 - o1) / d1; if (o2 > 0) f2 = (d2 - o2) / d2; }
                        else { if (o1 > 0) f1 = (d1 - o1) / d1; if (o2 < 0) f2 = (d2 - o2) / d2; }
                        p.UnexpSkinInternalConductionFlux = tr * Math.Max(0, Math.Min(f2, f1)) * dT;
                    }
                }

                {
                    double dT = p.SkinTemperature - p.Temperature;
                    if (dT > 0.001 || dT < -0.001)
                    {
                        double tr = p.SkinExposedAreaFrac * p.RadiativeArea * cMult * cp.SkinInternalConductionFactor * p.SkinInternalConductionMult;
                        double em = p.SkinThermalMass * p.SkinExposedAreaFrac;
                        double sys = (intMassT + p.SkinTemperature * em) / (p.ThermalMass + em);
                        double d1 = -dT * tr * p.SkinThermalMassRecip * p.SkinExposedMassMult;
                        double d2 = dT * tr * p.ThermalMassRecip;
                        double o1 = p.SkinTemperature + d1 - sys;
                        double o2 = p.Temperature + d2 - sys;
                        double f1 = 1, f2 = 1;
                        if (dT > 0) { if (o1 < 0) f1 = (d1 - o1) / d1; if (o2 > 0) f2 = (d2 - o2) / d2; }
                        else { if (o1 > 0) f1 = (d1 - o1) / d1; if (o2 < 0) f2 = (d2 - o2) / d2; }
                        p.SkinInternalConductionFlux = tr * Math.Max(0, Math.Min(f2, f1)) * dT;
                    }
                }

                if (i < count - 1)
                {
                    double sysNum = p.SkinThermalMass * p.UnifiedTemp;
                    double sysDen = p.SkinThermalMass;
                    for (int j = p.Links.Count - 1; j >= 0; j--)
                    {
                        var l = p.Links[j];
                        var rem = l.Remote;
                        if (p.Shielded != rem.Shielded) continue;
                        double dU = rem.UnifiedTemp - p.UnifiedTemp;
                        if (dU <= 0) continue;
                        if (p.SkinTemperature >= Math.Max(rem.SkinTemperature, rem.SkinUnexposedTemperature)) continue;
                        sysNum += rem.SkinThermalMass * rem.UnifiedTemp;
                        sysDen += rem.SkinThermalMass;
                        double e = cMult * rem.HeatConductivity * p.SkinSkinConductionMult * rem.SkinSkinConductionMult *
                                   cp.CacheSkinSkinConductionFactor * l.ContactAreaSqrt * 200.0 * dU;
                        rem.LocalSkinConduction = -e;
                        p.LocalSkinConduction += e;
                    }
                    if (p.LocalSkinConduction != 0)
                    {
                        double sysT = sysNum / sysDen;
                        double mult = 1.0;
                        double dt = p.LocalSkinConduction * p.SkinThermalMassRecip;
                        double over = p.UnifiedTemp + dt - sysT;
                        if (over > dt) mult = 0;
                        else if (over > 0 && dt > 0) { mult = (dt - over) / dt; p.LocalSkinConduction *= mult; }

                        for (int j = p.Links.Count - 1; j >= 0; j--)
                        {
                            var rem = p.Links[j].Remote;
                            rem.LocalSkinConduction *= mult;
                            if (rem.LocalSkinConduction < 0)
                            {
                                double rdt = rem.LocalSkinConduction * rem.SkinThermalMassRecip;
                                double rover = rem.UnifiedTemp + rdt - sysT;
                                if (rover < 0 && rdt < 0)
                                {
                                    double off = rover * rem.SkinThermalMass;
                                    if (rem.LocalSkinConduction < off) { p.LocalSkinConduction += off; rem.LocalSkinConduction -= off; }
                                    else { p.LocalSkinConduction += rem.LocalSkinConduction; rem.LocalSkinConduction = 0; }
                                }
                            }
                            rem.SkinConductionFlux += rem.LocalSkinConduction;
                            rem.LocalSkinConduction = 0;
                        }
                        if (p.LocalSkinConduction > 0) p.SkinConductionFlux += p.LocalSkinConduction;
                        p.LocalSkinConduction = 0;
                    }
                }
            }
        }

        private static bool CompareTrees(ConfigNode a, ConfigNode b, out string diff)
        {
            if (a == null && b == null) { diff = null; return true; }
            if (a == null || b == null)
            {
                diff = $"null mismatch (stock={(a == null ? "null" : "non-null")}, rust={(b == null ? "null" : "non-null")})";
                return false;
            }
            if (!string.Equals(a.name, b.name, StringComparison.Ordinal))
            {
                diff = $"node name mismatch: '{a.name}' vs '{b.name}'";
                return false;
            }
            if (a.values.Count != b.values.Count)
            {
                diff = $"node '{a.name}' values count mismatch: {a.values.Count} vs {b.values.Count}";
                return false;
            }
            for (int i = 0; i < a.values.Count; i++)
            {
                ConfigNode.Value va = a.values[i];
                ConfigNode.Value vb = b.values[i];
                if (!string.Equals(va.name, vb.name, StringComparison.Ordinal) ||
                    !string.Equals(va.value, vb.value, StringComparison.Ordinal))
                {
                    diff = $"node '{a.name}' value[{i}] mismatch: '{va.name}={va.value}' vs '{vb.name}={vb.value}'";
                    return false;
                }
            }
            if (a.nodes.Count != b.nodes.Count)
            {
                diff = $"node '{a.name}' child nodes count mismatch: {a.nodes.Count} vs {b.nodes.Count}";
                return false;
            }
            for (int i = 0; i < a.nodes.Count; i++)
            {
                if (!CompareTrees(a.nodes[i], b.nodes[i], out diff)) return false;
            }
            diff = null;
            return true;
        }

        private sealed class RefMassResource
        {
            public double Amount;
            public float Density;
            public float Shc;
        }

        private sealed class RefMassPart
        {
            public float Mass;
            public float MinMass;
            public float MinRbMass;
            public double ThermalMassModifier;
            public double SkinMassPerArea;
            public double SkinThermalMassModifier;
            public double RadiativeArea;
            public bool HasRb;
            public bool HasServoRb;
            public bool Packed;
            public float ComX;
            public float ComY;
            public float ComZ;
            public List<RefMassResource> Resources = new List<RefMassResource>();
            public List<RefMassPart> Children = new List<RefMassPart>();

            // Stock outputs
            public float ResourceMass;
            public double ResourceThermalMass;
            public double SkinThermalMass;
            public double SkinThermalMassRecip;
            public double ThermalMass;
            public double ThermalMassReciprocal;
            public double PhysicsMass;
            public float RbMassWritten;
            public float ServoMassWritten;
            public float ComXWritten;
            public float ComYWritten;
            public float ComZWritten;
            public int RbWrites;
        }

        private static int RunMassStatsSuite()
        {
            Console.WriteLine();
            Console.WriteLine("=== MassStats Parity & Benchmark ===");
            const int vesselCount = 2000;
            var rng = new Random(90210);

            int mismatches = 0;
            long totalParts = 0;
            double maxRelErr = 0.0;

            for (int v = 0; v < vesselCount; v++)
            {
                int n = (v % 10 == 0) ? 1 + (v % 8) : 5 + rng.Next(296);
                totalParts += n;
                double cshc = 800.0 + rng.NextDouble() * 400.0;

                List<RefMassPart> parts = BuildRandomMassVessel(rng, n, v);

                // Persistent dirty-tracking state across 3 simulated ticks
                bool[] unpackedApplied = new bool[n];
                float[] lastRbMass = new float[n];
                float[] lastComX = new float[n];
                float[] lastComY = new float[n];
                float[] lastComZ = new float[n];

                for (int tick = 0; tick < 3; tick++)
                {
                    if (tick == 1)
                    {
                        for (int i = 0; i < n; i++)
                        {
                            if (i % 5 == 0 && parts[i].Resources.Count > 0)
                            {
                                parts[i].Resources[0].Amount = Math.Max(0.0, parts[i].Resources[0].Amount - 12.5);
                            }
                            if (i % 13 == 0)
                            {
                                parts[i].ComY += 0.01f;
                            }
                            if (i % 17 == 0)
                            {
                                parts[i].Packed = !parts[i].Packed;
                            }
                        }
                    }
                    else if (tick == 2)
                    {
                        for (int i = 0; i < n; i++)
                        {
                            if (i % 17 == 0)
                            {
                                parts[i].Packed = false;
                            }
                        }
                    }

                    EvalMassStatsReference(parts, cshc);

                    // Build Rust inputs
                    int totalRes = 0;
                    int totalPl = 0;
                    for (int i = 0; i < n; i++)
                    {
                        totalRes += parts[i].Resources.Count;
                        totalPl += parts[i].Children.Count;
                    }

                    var indexMap = new Dictionary<RefMassPart, int>(n);
                    for (int i = 0; i < n; i++) indexMap[parts[i]] = i;

                    var resAmounts = new double[totalRes];
                    var resDensities = new float[totalRes];
                    var resShcs = new float[totalRes];
                    var plChildren = new uint[totalPl];
                    var inArr = new NativeMassStats.MassPartInput[n];
                    var outArr = new NativeMassStats.MassPartOutput[n];
                    var dirtyIdx = new uint[n];

                    int rPos = 0;
                    int plPos = 0;
                    for (int i = 0; i < n; i++)
                    {
                        RefMassPart rp = parts[i];
                        int rStart = rPos;
                        for (int r = 0; r < rp.Resources.Count; r++)
                        {
                            resAmounts[rPos] = rp.Resources[r].Amount;
                            resDensities[rPos] = rp.Resources[r].Density;
                            resShcs[rPos] = rp.Resources[r].Shc;
                            rPos++;
                        }

                        int plStart = plPos;
                        int plWritten = 0;
                        for (int c = rp.Children.Count - 1; c >= 0; c--)
                        {
                            RefMassPart ch = rp.Children[c];
                            if (!ch.HasRb && indexMap.TryGetValue(ch, out int chIdx))
                            {
                                plChildren[plPos++] = (uint)chIdx;
                                plWritten++;
                            }
                        }

                        byte flags = 0;
                        if (rp.HasRb) flags |= NativeMassStats.FlagHasRb;
                        if (rp.HasServoRb) flags |= NativeMassStats.FlagHasServoRb;
                        if (rp.Packed)
                        {
                            flags |= NativeMassStats.FlagPacked;
                            unpackedApplied[i] = false;
                        }
                        else if (!unpackedApplied[i])
                        {
                            flags |= NativeMassStats.FlagForceSync;
                        }

                        inArr[i] = new NativeMassStats.MassPartInput
                        {
                            ThermalMassModifier = rp.ThermalMassModifier,
                            SkinMassPerArea = rp.SkinMassPerArea,
                            SkinThermalMassModifier = rp.SkinThermalMassModifier,
                            RadiativeArea = rp.RadiativeArea,
                            Mass = rp.Mass,
                            MinMass = rp.MinMass,
                            MinRbMass = rp.MinRbMass,
                            PrevRbMass = lastRbMass[i],
                            ComX = rp.ComX,
                            ComY = rp.ComY,
                            ComZ = rp.ComZ,
                            PrevComX = lastComX[i],
                            PrevComY = lastComY[i],
                            PrevComZ = lastComZ[i],
                            ResStart = (uint)rStart,
                            ResCount = (uint)rp.Resources.Count,
                            PlChildStart = (uint)plStart,
                            PlChildCount = (uint)plWritten,
                            Flags = flags
                        };
                    }

                    var mParams = new NativeMassStats.MassStatsParams { CacheStandardSpecificHeatCapacity = cshc };
                    int rc = NativeMassStats.Update(
                        ref mParams,
                        inArr,
                        n,
                        resAmounts,
                        resDensities,
                        resShcs,
                        rPos,
                        plChildren,
                        plPos,
                        outArr,
                        dirtyIdx,
                        out int dirtyCount);

                    if (rc != 0)
                    {
                        Console.Error.WriteLine($"ERROR: ksp_mass_stats_update returned {rc}");
                        return 1;
                    }

                    // Apply dirty updates to tracked state and verify parity
                    var expectedDirty = new List<uint>();
                    for (int i = 0; i < n; i++)
                    {
                        RefMassPart rp = parts[i];
                        NativeMassStats.MassPartOutput o = outArr[i];

                        CheckMassRelErr(rp.ResourceMass, o.ResourceMass, ref maxRelErr, ref mismatches, v, tick, i, "resourceMass");
                        CheckMassRelErr(rp.ResourceThermalMass, o.ResourceThermalMass, ref maxRelErr, ref mismatches, v, tick, i, "resourceThermalMass");
                        CheckMassRelErr(rp.SkinThermalMass, o.SkinThermalMass, ref maxRelErr, ref mismatches, v, tick, i, "skinThermalMass");
                        CheckMassRelErr(rp.SkinThermalMassRecip, o.SkinThermalMassRecip, ref maxRelErr, ref mismatches, v, tick, i, "skinThermalMassRecip");
                        CheckMassRelErr(rp.ThermalMass, o.ThermalMass, ref maxRelErr, ref mismatches, v, tick, i, "thermalMass");
                        CheckMassRelErr(rp.ThermalMassReciprocal, o.ThermalMassReciprocal, ref maxRelErr, ref mismatches, v, tick, i, "thermalMassReciprocal");
                        CheckMassRelErr(rp.PhysicsMass, o.PhysicsMass, ref maxRelErr, ref mismatches, v, tick, i, "physicsMass");

                        if (rp.HasRb && !rp.Packed)
                        {
                            float expectedRbMass = rp.HasServoRb ? rp.RbMassWritten * 2f : rp.RbMassWritten;
                            CheckMassRelErr(expectedRbMass, o.RbMass, ref maxRelErr, ref mismatches, v, tick, i, "rbMass");

                            bool wantRb = rp.HasServoRb || !unpackedApplied[i] || o.RbMass != lastRbMass[i];
                            bool wantCom = rp.HasServoRb || !unpackedApplied[i] ||
                                           rp.ComX != lastComX[i] || rp.ComY != lastComY[i] || rp.ComZ != lastComZ[i];
                            byte expFlags = 0;
                            if (rp.HasServoRb) expFlags = NativeMassStats.DirtyServoMass | NativeMassStats.DirtyCom;
                            else
                            {
                                if (wantRb) expFlags |= NativeMassStats.DirtyRbMass;
                                if (wantCom) expFlags |= NativeMassStats.DirtyCom;
                            }
                            if (o.DirtyFlags != expFlags)
                            {
                                mismatches++;
                                if (mismatches <= 10)
                                    Console.Error.WriteLine($"MISMATCH vessel={v} tick={tick} part={i} dirtyFlags={o.DirtyFlags} expected={expFlags}");
                            }
                            if (expFlags != 0) expectedDirty.Add((uint)i);
                        }
                        else if (o.DirtyFlags != 0)
                        {
                            mismatches++;
                            if (mismatches <= 10)
                                Console.Error.WriteLine($"MISMATCH vessel={v} tick={tick} part={i} expected dirtyFlags=0, got={o.DirtyFlags}");
                        }
                    }

                    if (dirtyCount != expectedDirty.Count)
                    {
                        mismatches++;
                        if (mismatches <= 10)
                            Console.Error.WriteLine($"MISMATCH vessel={v} tick={tick} dirtyCount={dirtyCount} expected={expectedDirty.Count}");
                    }
                    else
                    {
                        for (int d = 0; d < dirtyCount; d++)
                        {
                            if (dirtyIdx[d] != expectedDirty[d])
                            {
                                mismatches++;
                                if (mismatches <= 10)
                                    Console.Error.WriteLine($"MISMATCH vessel={v} tick={tick} dirtyIdx[{d}]={dirtyIdx[d]} expected={expectedDirty[d]}");
                                break;
                            }
                        }
                    }

                    for (int d = 0; d < dirtyCount; d++)
                    {
                        int idx = (int)dirtyIdx[d];
                        if ((outArr[idx].DirtyFlags & NativeMassStats.DirtyRbMass) != 0)
                        {
                            lastRbMass[idx] = outArr[idx].RbMass;
                        }
                        if ((outArr[idx].DirtyFlags & NativeMassStats.DirtyCom) != 0)
                        {
                            lastComX[idx] = parts[idx].ComX;
                            lastComY[idx] = parts[idx].ComY;
                            lastComZ[idx] = parts[idx].ComZ;
                        }
                        unpackedApplied[idx] = true;
                    }
                }
            }

            Console.WriteLine($"MassStats parity: {vesselCount} vessels ({totalParts:N0} parts, 3 ticks each), max rel err = {maxRelErr:E3}, mismatches = {mismatches}");
            if (mismatches > 0) return 1;

            BenchmarkMassStats(60, 50000);
            BenchmarkMassStats(200, 50000);
            return 0;
        }

        private static List<RefMassPart> BuildRandomMassVessel(Random rng, int n, int seedIdx)
        {
            var parts = new List<RefMassPart>(n);
            for (int i = 0; i < n; i++)
            {
                float mass = (seedIdx % 7 == 0 && i == 0)
                    ? 0.0002f
                    : (seedIdx % 11 == 0 && i == 1)
                        ? -0.05f
                        : (float)(0.05 + rng.NextDouble() * 15.0);
                float minMass = (seedIdx % 7 == 0 && i == 0) ? 0.01f : 0.001f;

                var p = new RefMassPart
                {
                    Mass = mass,
                    MinMass = minMass,
                    MinRbMass = 0.002f,
                    ThermalMassModifier = 0.5 + rng.NextDouble() * 1.5,
                    SkinMassPerArea = 0.5 + rng.NextDouble() * 2.0,
                    SkinThermalMassModifier = 0.5 + rng.NextDouble() * 1.5,
                    RadiativeArea = 0.5 + rng.NextDouble() * 25.0,
                    HasRb = i == 0 || rng.NextDouble() > 0.25,
                    HasServoRb = i > 0 && rng.NextDouble() < 0.05,
                    Packed = seedIdx % 5 == 0 && i % 4 == 0,
                    ComX = (float)(rng.NextDouble() - 0.5) * 0.2f,
                    ComY = (float)(rng.NextDouble() - 0.5) * 0.2f,
                    ComZ = (float)(rng.NextDouble() - 0.5) * 0.2f
                };
                if (p.HasServoRb) p.HasRb = true;

                int rCount = rng.Next(6);
                for (int r = 0; r < rCount; r++)
                {
                    p.Resources.Add(new RefMassResource
                    {
                        Amount = rng.NextDouble() * 800.0,
                        Density = 0.001f + (float)rng.NextDouble() * 0.009f,
                        Shc = 500f + (float)rng.NextDouble() * 2000f
                    });
                }
                parts.Add(p);
            }

            // Build tree up to depth 5
            for (int i = 1; i < n; i++)
            {
                int parentIdx = rng.Next(i);
                parts[parentIdx].Children.Add(parts[i]);
            }
            return parts;
        }

        private static void CheckMassRelErr(
            double a,
            double b,
            ref double maxRelErr,
            ref int mismatches,
            int v,
            int tick,
            int partIdx,
            string field)
        {
            double diff = Math.Abs(a - b);
            double denom = Math.Max(1.0, Math.Max(Math.Abs(a), Math.Abs(b)));
            double rel = diff / denom;
            if (rel > maxRelErr) maxRelErr = rel;
            if (double.IsNaN(rel) || rel > 1e-12)
            {
                mismatches++;
                if (mismatches <= 10)
                {
                    Console.Error.WriteLine($"MISMATCH vessel={v} tick={tick} part={partIdx} {field}: stock={a:G17} vs rust={b:G17} (rel={rel:E3})");
                }
            }
        }

        private static float StockGetPhysicslessChildMass(RefMassPart part)
        {
            float total = 0f;
            int idx = part.Children.Count;
            while (idx-- > 0)
            {
                RefMassPart ch = part.Children[idx];
                if (!ch.HasRb)
                {
                    total += (ch.Mass + ch.ResourceMass) + StockGetPhysicslessChildMass(ch);
                }
            }
            return total;
        }

        private static void EvalMassStatsReference(List<RefMassPart> parts, double cshc)
        {
            int idx = parts.Count;
            while (idx-- > 0)
            {
                RefMassPart p = parts[idx];
                float rm = 0f;
                double rtm = 0.0;
                int rIdx = p.Resources.Count;
                while (rIdx-- > 0)
                {
                    RefMassResource r = p.Resources[rIdx];
                    float m = (float)r.Amount * r.Density;
                    rm += m;
                    rtm += (double)(m * r.Shc);
                }
                p.ResourceMass = rm;
                p.ResourceThermalMass = rtm;

                double tm = (double)p.Mass * cshc * p.ThermalMassModifier + rtm;
                double c = cshc * p.ThermalMassModifier;
                double skinTm = Math.Max(0.1, Math.Min(0.001 * p.SkinMassPerArea * p.SkinThermalMassModifier * p.RadiativeArea * c, (double)p.Mass * c * 0.5));
                p.SkinThermalMass = skinTm;
                p.SkinThermalMassRecip = 1.0 / skinTm;
                double coreTm = Math.Max(tm - skinTm, 0.1);
                p.ThermalMass = coreTm;
                p.ThermalMassReciprocal = 1.0 / coreTm;
            }

            idx = parts.Count;
            while (idx-- > 0)
            {
                RefMassPart p = parts[idx];
                if (p.HasRb)
                {
                    float m = p.Mass + p.ResourceMass + StockGetPhysicslessChildMass(p);
                    float absM = Math.Abs(m);
                    float clamped = m < p.MinMass ? p.MinMass : (m > absM ? absM : m);
                    p.PhysicsMass = clamped;
                    float rbM = Math.Max(p.MinRbMass, clamped);
                    if (!p.Packed)
                    {
                        if (p.HasServoRb)
                        {
                            p.RbMassWritten = rbM / 2f;
                            p.ServoMassWritten = rbM / 2f;
                            p.RbWrites += 2;
                        }
                        else
                        {
                            p.RbMassWritten = rbM;
                            p.RbWrites++;
                        }
                        p.ComXWritten = p.ComX;
                        p.ComYWritten = p.ComY;
                        p.ComZWritten = p.ComZ;
                        p.RbWrites++;
                    }
                }
                else
                {
                    p.PhysicsMass = 0.0;
                }
            }
        }

        private static void BenchmarkMassStats(int partCount, int iterations)
        {
            var rng = new Random(777 + partCount);
            List<RefMassPart> parts = BuildRandomMassVessel(rng, partCount, 3);
            for (int i = 0; i < partCount; i++)
            {
                parts[i].Packed = false;
                parts[i].HasServoRb = false;
                parts[i].HasRb = true;
            }

            int totalRes = 0;
            for (int i = 0; i < partCount; i++) totalRes += parts[i].Resources.Count;
            var resAmounts = new double[totalRes];
            var resDensities = new float[totalRes];
            var resShcs = new float[totalRes];
            var inArr = new NativeMassStats.MassPartInput[partCount];
            var outArr = new NativeMassStats.MassPartOutput[partCount];
            var dirtyIdx = new uint[partCount];
            var plChildren = Array.Empty<uint>();

            int rPos = 0;
            for (int i = 0; i < partCount; i++)
            {
                RefMassPart rp = parts[i];
                int rStart = rPos;
                for (int r = 0; r < rp.Resources.Count; r++)
                {
                    resAmounts[rPos] = rp.Resources[r].Amount;
                    resDensities[rPos] = rp.Resources[r].Density;
                    resShcs[rPos] = rp.Resources[r].Shc;
                    rPos++;
                }
                inArr[i] = new NativeMassStats.MassPartInput
                {
                    ThermalMassModifier = rp.ThermalMassModifier,
                    SkinMassPerArea = rp.SkinMassPerArea,
                    SkinThermalMassModifier = rp.SkinThermalMassModifier,
                    RadiativeArea = rp.RadiativeArea,
                    Mass = rp.Mass,
                    MinMass = rp.MinMass,
                    MinRbMass = rp.MinRbMass,
                    ResStart = (uint)rStart,
                    ResCount = (uint)rp.Resources.Count,
                    Flags = NativeMassStats.FlagHasRb
                };
            }

            var mParams = new NativeMassStats.MassStatsParams { CacheStandardSpecificHeatCapacity = 800.0 };
            NativeMassStats.Update(ref mParams, inArr, partCount, resAmounts, resDensities, resShcs, rPos, plChildren, 0, outArr, dirtyIdx, out _);
            for (int i = 0; i < partCount; i++)
            {
                inArr[i].PrevRbMass = outArr[i].RbMass;
                inArr[i].PrevComX = inArr[i].ComX;
                inArr[i].PrevComY = inArr[i].ComY;
                inArr[i].PrevComZ = inArr[i].ComZ;
            }
            EvalMassStatsReference(parts, 800.0);

            var swCs = Stopwatch.StartNew();
            long stockRbWrites = 0;
            for (int it = 0; it < iterations; it++)
            {
                parts[0].RbWrites = 0;
                EvalMassStatsReference(parts, 800.0);
                stockRbWrites += partCount * 2L;
            }
            swCs.Stop();

            // Benchmark with 4 burning tanks per tick vs coasting
            var swRs = Stopwatch.StartNew();
            long rustRbWrites = 0;
            for (int it = 0; it < iterations; it++)
            {
                for (int t = 0; t < 4 && t < partCount; t++)
                {
                    if (inArr[t].ResCount > 0)
                    {
                        resAmounts[inArr[t].ResStart] = 100.0 + (it & 63);
                    }
                }
                NativeMassStats.Update(ref mParams, inArr, partCount, resAmounts, resDensities, resShcs, rPos, plChildren, 0, outArr, dirtyIdx, out int dc);
                rustRbWrites += dc;
            }
            swRs.Stop();

            double csMs = swCs.Elapsed.TotalMilliseconds;
            double rsMs = swRs.Elapsed.TotalMilliseconds;
            double skipPct = 100.0 * (1.0 - (double)rustRbWrites / stockRbWrites);
            Console.WriteLine($"MassStats bench ({partCount} parts x {iterations:N0}): C# ref={csMs:F2} ms vs Rust={rsMs:F2} ms (kernel {csMs / rsMs:F2}x, PhysX writes skipped={skipPct:F1}%)");
        }

        private sealed class RefConvPart
        {
            public UnityEngine.Matrix4x4 M;
            public UnityEngine.Vector3 Wc;
            public UnityEngine.Vector3 Ws;
            public float ProjectedArea;
            public float InvFineness;
            public float MaxWidthDepth;

            // Computed by Update()
            public double MaximumDot;
            public double CentroidDot;
            public UnityEngine.Vector3 ProjectedCenter;
            public double ProjectedRadius;
            public UnityEngine.Vector2 MinExtents;
            public UnityEngine.Vector2 MaxExtents;
            public UnityEngine.Vector2 Extents;
            public UnityEngine.Vector2 Center;

            // Outputs
            public double AreaMult;
            public double TempMult;
            public double CoeffMult;
        }

        private sealed class RefShockCone
        {
            public UnityEngine.Vector3 Center;
            public double Radius;
            public UnityEngine.Vector2 Offset;
            public UnityEngine.Vector2 Extents;
            public double ShockNoseDot;
            public double ShockAngle;
            public double OccludeTempMult;
            public double OccludeAreaMult;
            public double OccludeCoeffMult;
            public double ShockTempMult;
            public double ShockCoeffMult;
        }

        private static int RunOccConvectionSuite()
        {
            Console.WriteLine();
            Console.WriteLine("=== Occ.Convection Parity & Benchmark ===");
            const int vesselCount = 500;
            var rng = new Random(55123);
            int mismatches = 0;
            double maxErr = 0.0;
            long totalParts = 0;

            for (int v = 0; v < vesselCount; v++)
            {
                int n = 5 + rng.Next(196);
                totalParts += n;
                double mach = 1.05 + rng.NextDouble() * 23.95;
                var dir = new UnityEngine.Vector3(
                    (float)(rng.NextDouble() * 2.0 - 1.0),
                    (float)(rng.NextDouble() * 2.0 - 1.0),
                    (float)(rng.NextDouble() * 2.0 - 1.0)).normalized;
                var q = PureFromToUp(dir);

                var stockParts = new List<RefConvPart>(n);
                var rustParts = new NativeOcclusion.ConvPartBoxInput[n];
                for (int i = 0; i < n; i++)
                {
                    var pos = new UnityEngine.Vector3(
                        (float)(rng.NextDouble() * 6.0 - 3.0),
                        (float)(rng.NextDouble() * 24.0 - 12.0),
                        (float)(rng.NextDouble() * 6.0 - 3.0));
                    var m = PureTrs(pos, rng.NextDouble() * 6.28, rng.NextDouble() * 6.28, rng.NextDouble() * 6.28);
                    var wc = new UnityEngine.Vector3(
                        (float)(rng.NextDouble() * 0.2 - 0.1),
                        (float)(rng.NextDouble() * 0.2 - 0.1),
                        (float)(rng.NextDouble() * 0.2 - 0.1));
                    var ws = new UnityEngine.Vector3(
                        0.5f + (float)rng.NextDouble() * 2.0f,
                        0.5f + (float)rng.NextDouble() * 3.0f,
                        0.5f + (float)rng.NextDouble() * 2.0f);
                    float projArea = ws.x * ws.z * (0.6f + (float)rng.NextDouble() * 0.4f);
                    float invFineness = 0.05f + (float)rng.NextDouble() * 0.95f;
                    float depth = ws.y;

                    stockParts.Add(new RefConvPart
                    {
                        M = m,
                        Wc = wc,
                        Ws = ws,
                        ProjectedArea = projArea,
                        InvFineness = invFineness,
                        MaxWidthDepth = depth
                    });
                    rustParts[i] = new NativeOcclusion.ConvPartBoxInput
                    {
                        M00 = m.m00, M01 = m.m01, M02 = m.m02, M03 = m.m03,
                        M10 = m.m10, M11 = m.m11, M12 = m.m12, M13 = m.m13,
                        M20 = m.m20, M21 = m.m21, M22 = m.m22, M23 = m.m23,
                        WcX = wc.x, WcY = wc.y, WcZ = wc.z,
                        WsX = ws.x, WsY = ws.y, WsZ = ws.z,
                        ProjectedArea = projArea,
                        InvFineness = invFineness,
                        MaxWidthDepth = depth
                    };
                }

                int stockCones = EvalOccConvReference(stockParts, dir, q, mach, out double stockAngle);
                var op = new NativeOcclusion.ConvectionOcclusionParams
                {
                    DirX = dir.x, DirY = dir.y, DirZ = dir.z,
                    Qx = q.x, Qy = q.y, Qz = q.z, Qw = q.w,
                    Mach = mach,
                    DetachedShockHeatMult = 0.5,
                    DetachedShockCoeffMult = 1.0,
                    DetachedBehindShockHeatMult = 0.4,
                    DetachedBehindShockCoeffMult = 1.0,
                    DetachedShockMachAngleMult = 0.05,
                    DetachedShockStartAngle = 1.539380400259,
                    DetachedShockEndAngle = 1.13097335529233,
                    ObliqueShockAngleMult = 0.8,
                    ObliqueShockPartAngleMult = 0.25,
                    ObliqueShockMinAngleMult = 1.05,
                    ObliqueShockConeHeatMult = 0.75,
                    ObliqueShockConeCoeffMult = 1.0,
                    ObliqueShockCylHeatMult = 0.55,
                    ObliqueShockCylCoeffMult = 1.0
                };
                var rustOut = new NativeOcclusion.ConvPartOutput[n];
                int rustCones = NativeOcclusion.ComputeConvection(ref op, rustParts, n, rustOut, out double rustAngle);

                if (stockCones != rustCones || Math.Abs(stockAngle - rustAngle) > 1e-6)
                {
                    mismatches++;
                    if (mismatches <= 10)
                        Console.Error.WriteLine($"MISMATCH vessel={v} cones=({stockCones} vs {rustCones}) angle=({stockAngle:F6} vs {rustAngle:F6})");
                }

                for (int i = 0; i < n; i++)
                {
                    double e1 = Math.Abs(stockParts[i].AreaMult - rustOut[i].AreaMult);
                    double e2 = Math.Abs(stockParts[i].TempMult - rustOut[i].TempMult);
                    double e3 = Math.Abs(stockParts[i].CoeffMult - rustOut[i].CoeffMult);
                    double e = Math.Max(e1, Math.Max(e2, e3));
                    if (e > maxErr) maxErr = e;
                    if (double.IsNaN(e) || e > 1e-4)
                    {
                        mismatches++;
                        if (mismatches <= 10)
                            Console.Error.WriteLine($"MISMATCH vessel={v} part={i}: stock=({stockParts[i].AreaMult:F5},{stockParts[i].TempMult:F5},{stockParts[i].CoeffMult:F5}) vs rust=({rustOut[i].AreaMult:F5},{rustOut[i].TempMult:F5},{rustOut[i].CoeffMult:F5})");
                    }
                }
            }

            Console.WriteLine($"Occ.Convection parity: {vesselCount} vessels ({totalParts:N0} parts), max abs err = {maxErr:E3}, mismatches = {mismatches}");
            if (mismatches > 0) return 1;

            BenchmarkOccConv(25, 10000);
            BenchmarkOccConv(150, 2000);
            return 0;
        }

        private static int EvalOccConvReference(
            List<RefConvPart> parts,
            UnityEngine.Vector3 dir,
            UnityEngine.Quaternion q,
            double mach,
            out double firstShockAngle)
        {
            var dirD = new Vector3d(dir.x, dir.y, dir.z);
            int n = parts.Count;
            var order = new List<RefConvPart>(n);
            for (int i = 0; i < n; i++)
            {
                RefConvPart p = parts[i];
                UnityEngine.Vector3 wcW = p.M.MultiplyPoint3x4(p.Wc);
                var wcD = new Vector3d(wcW.x, wcW.y, wcW.z);
                p.CentroidDot = Vector3d.Dot(wcD, dirD);
                Vector3d pc = wcD - p.CentroidDot * dirD;
                p.ProjectedCenter = new UnityEngine.Vector3((float)pc.x, (float)pc.y, (float)pc.z);
                p.ProjectedRadius = Math.Sqrt(p.ProjectedArea / Math.PI);

                float hx = 0.5f * p.Ws.x, hy = 0.5f * p.Ws.y, hz = 0.5f * p.Ws.z;
                p.MaximumDot = double.MinValue;
                p.MinExtents = new UnityEngine.Vector2(float.MaxValue, float.MaxValue);
                p.MaxExtents = new UnityEngine.Vector2(float.MinValue, float.MinValue);
                for (int c = 0; c < 8; c++)
                {
                    float lx = p.Wc.x + ((c & 1) != 0 ? hx : -hx);
                    float ly = p.Wc.y + ((c & 2) != 0 ? hy : -hy);
                    float lz = p.Wc.z + ((c & 4) != 0 ? hz : -hz);
                    UnityEngine.Vector3 w = p.M.MultiplyPoint3x4(new UnityEngine.Vector3(lx, ly, lz));
                    double d = Vector3d.Dot(new Vector3d(w.x, w.y, w.z), dirD);
                    if (d > p.MaximumDot) p.MaximumDot = d;
                    UnityEngine.Vector3 r = q * w;
                    if (r.x > p.MaxExtents.x) p.MaxExtents.x = r.x;
                    if (r.z > p.MaxExtents.y) p.MaxExtents.y = r.z;
                    if (r.x < p.MinExtents.x) p.MinExtents.x = r.x;
                    if (r.z < p.MinExtents.y) p.MinExtents.y = r.z;
                }
                p.Extents = (p.MaxExtents - p.MinExtents) * 0.5f;
                p.Center = p.MinExtents + p.Extents;
                order.Add(p);
            }

            order.Sort((a, b) => a.MaximumDot.CompareTo(b.MaximumDot));

            double sqrtMach = Math.Sqrt(mach);
            double machAngle = Math.Asin(1.0 / sqrtMach);
            double detachAngle = 0.7957 * (1.0 - 1.0 / (mach * sqrtMach));

            var cones = new List<RefShockCone>(n);
            RefConvPart first = order[n - 1];
            first.AreaMult = 1.0;
            first.TempMult = 1.0;
            first.CoeffMult = 1.0;
            RefShockCone c0 = SetupRefCone(first, sqrtMach, machAngle, detachAngle);
            firstShockAngle = c0.ShockAngle;
            cones.Add(c0);

            for (int i = n - 2; i >= 0; i--)
            {
                RefConvPart p = order[i];
                p.AreaMult = 1.0;
                p.TempMult = 1.0;
                p.CoeffMult = 1.0;
                for (int j = 0; j < cones.Count; j++)
                {
                    double mult = GetRefShockStats(p, cones[j], ref p.TempMult, ref p.CoeffMult);
                    p.AreaMult *= mult;
                    if (p.AreaMult <= 0.001)
                    {
                        p.AreaMult = 0.0;
                        break;
                    }
                }
                if (p.AreaMult > 0.0)
                {
                    cones.Add(SetupRefCone(p, sqrtMach, machAngle, detachAngle));
                }
            }
            return cones.Count;
        }

        private static RefShockCone SetupRefCone(RefConvPart p, double sqrtMach, double machAngle, double detachAngle)
        {
            const double dHeat = 0.5, dCoeff = 1.0, dbHeat = 0.4, dbCoeff = 1.0;
            const double dMachMult = 0.05, dStart = 1.539380400259, dEnd = 1.13097335529233;
            const double oAngMult = 0.8, oPartMult = 0.25, oMinMult = 1.05;
            const double oConeHeat = 0.75, oConeCoeff = 1.0, oCylHeat = 0.55, oCylCoeff = 1.0;

            var cone = new RefShockCone
            {
                Center = p.ProjectedCenter,
                Radius = p.ProjectedRadius,
                Offset = -p.Center,
                Extents = p.Extents
            };
            double partAngle = Math.Asin(p.InvFineness);
            if (p.InvFineness >= 1.0 || partAngle > detachAngle)
            {
                cone.ShockNoseDot = p.MaximumDot + cone.Radius * p.InvFineness;
                double t = Math.Max(0.0, Math.Min(1.0, sqrtMach * dMachMult));
                cone.ShockAngle = (1.0 - t) * dEnd + t * dStart;
                cone.OccludeTempMult = 0.0;
                cone.OccludeAreaMult = 0.0;
                cone.OccludeCoeffMult = 0.0;
                if (p.TempMult < dHeat - 0.05 || p.CoeffMult < dCoeff - 0.05)
                {
                    cone.ShockTempMult = dbHeat;
                    p.TempMult = dbHeat;
                    cone.ShockCoeffMult = dbCoeff;
                    p.CoeffMult = dbCoeff;
                }
                else
                {
                    p.TempMult = dHeat;
                    p.CoeffMult = dCoeff;
                    cone.ShockTempMult = dbHeat;
                    cone.ShockCoeffMult = dbCoeff;
                }
            }
            else
            {
                cone.ShockNoseDot = p.MaximumDot;
                cone.ShockAngle = Math.Max(partAngle * oMinMult, machAngle * oAngMult + partAngle * oPartMult);
                cone.OccludeAreaMult = 1.0;
                if (p.TempMult < dHeat - 0.05 || p.CoeffMult < dCoeff - 0.05)
                {
                    double tb = Math.Max(p.TempMult, dbHeat);
                    cone.OccludeTempMult = Math.Min(tb, oCylHeat);
                    cone.ShockTempMult = Math.Min(tb, oConeHeat);
                    double cb = Math.Max(p.CoeffMult, dbCoeff);
                    cone.OccludeCoeffMult = Math.Min(cb, oCylCoeff);
                    cone.ShockCoeffMult = Math.Min(cb, oConeCoeff);
                }
                else
                {
                    cone.OccludeTempMult = oCylHeat;
                    cone.ShockTempMult = oConeHeat;
                    cone.OccludeCoeffMult = oCylCoeff;
                    cone.ShockCoeffMult = oConeCoeff;
                }
            }
            return cone;
        }

        private static double GetRefShockStats(RefConvPart p, RefShockCone cone, ref double tempMult, ref double coeffMult)
        {
            UnityEngine.Vector2 minE = cone.Offset + p.MinExtents;
            UnityEngine.Vector2 maxE = cone.Offset + p.MaxExtents;
            double pArea = (maxE.x - minE.x) * (maxE.y - minE.y);
            double rectRect;
            if (pArea == 0.0)
            {
                rectRect = 1.0;
            }
            else if (maxE.x < -cone.Extents.x || minE.x > cone.Extents.x || maxE.y < -cone.Extents.y || minE.y > cone.Extents.y)
            {
                rectRect = 0.0;
            }
            else
            {
                double ix = Math.Max(0.0, Math.Min(cone.Extents.x, maxE.x) - Math.Max(-cone.Extents.x, minE.x));
                double iy = Math.Max(0.0, Math.Min(cone.Extents.y, maxE.y) - Math.Max(-cone.Extents.y, minE.y));
                rectRect = (ix * iy) / pArea;
            }
            if (double.IsNaN(rectRect)) rectRect = 0.0;

            double cylFrac = rectRect;
            double shockFrac = 1.0;
            if (cylFrac < 0.99)
            {
                double shockR = cone.Radius + (cone.ShockNoseDot - p.CentroidDot) * Math.Tan(cone.ShockAngle);
                double dSq = (p.ProjectedCenter - cone.Center).sqrMagnitude;
                shockFrac = RefAreaOfIntersection(shockR, p.ProjectedRadius, dSq);
            }
            else
            {
                cylFrac = 1.0;
            }

            double freeFrac = 1.0 - shockFrac;
            double coneFrac = shockFrac - cylFrac;
            tempMult = freeFrac * tempMult + coneFrac * cone.ShockTempMult + cylFrac * cone.OccludeTempMult;
            coeffMult = freeFrac * coeffMult + coneFrac * cone.ShockCoeffMult + cylFrac * cone.OccludeCoeffMult;
            return (1.0 - cylFrac) + cylFrac * cone.OccludeAreaMult;
        }

        private static double RefAreaOfIntersection(double r0, double r1, double dSq)
        {
            double sumR = r0 + r1;
            if (dSq >= sumR * sumR) return 0.0;
            if (r1 == 0.0) return 1.0;
            if (r0 == 0.0) return 0.0;
            double d = Math.Sqrt(dSq);
            if (r0 >= d + r1) return 1.0;
            double r1Sq = r1 * r1;
            if (r1 >= d + r0) return Math.Max(0.0, Math.Min(1.0, (r0 * r0) / r1Sq));
            double a = r0, b = r1;
            if (r1 < r0) { a = r1; b = r0; }
            double aSq = a * a, bSq = b * b;
            double p1 = aSq * Math.Acos((dSq + aSq - bSq) / (2.0 * d * a));
            double p2 = bSq * Math.Acos((dSq + bSq - aSq) / (2.0 * d * b));
            double p3 = 0.5 * Math.Sqrt((-d + sumR) * (d + a - b) * (d - a + b) * (d + sumR));
            if (double.IsNaN(p1) || double.IsNaN(p2) || double.IsNaN(p3)) return 0.0;
            return (p1 + p2 - p3) / (Math.PI * r1Sq);
        }

        private static void BenchmarkOccConv(int partCount, int iterations)
        {
            var rng = new Random(100 + partCount);
            var stockParts = new List<RefConvPart>(partCount);
            var rustParts = new NativeOcclusion.ConvPartBoxInput[partCount];
            var rustOut = new NativeOcclusion.ConvPartOutput[partCount];
            var dir = new UnityEngine.Vector3(0f, 1f, 0f);
            var q = UnityEngine.Quaternion.identity;

            for (int i = 0; i < partCount; i++)
            {
                var m = UnityEngine.Matrix4x4.identity;
                m.m03 = (float)(rng.NextDouble() * 4.0 - 2.0);
                m.m13 = i * 1.1f;
                m.m23 = (float)(rng.NextDouble() * 4.0 - 2.0);
                var ws = new UnityEngine.Vector3(1.2f, 1.0f, 1.2f);
                stockParts.Add(new RefConvPart { M = m, Wc = UnityEngine.Vector3.zero, Ws = ws, ProjectedArea = 1.44f, InvFineness = 0.6f, MaxWidthDepth = 1.0f });
                rustParts[i] = new NativeOcclusion.ConvPartBoxInput
                {
                    M00 = m.m00, M01 = m.m01, M02 = m.m02, M03 = m.m03,
                    M10 = m.m10, M11 = m.m11, M12 = m.m12, M13 = m.m13,
                    M20 = m.m20, M21 = m.m21, M22 = m.m22, M23 = m.m23,
                    WsX = ws.x, WsY = ws.y, WsZ = ws.z,
                    ProjectedArea = 1.44f, InvFineness = 0.6f, MaxWidthDepth = 1.0f
                };
            }

            var op = new NativeOcclusion.ConvectionOcclusionParams
            {
                DirY = 1f, Qw = 1f, Mach = 6.0,
                DetachedShockHeatMult = 0.5, DetachedShockCoeffMult = 1.0,
                DetachedBehindShockHeatMult = 0.4, DetachedBehindShockCoeffMult = 1.0,
                DetachedShockMachAngleMult = 0.05, DetachedShockStartAngle = 1.539380400259, DetachedShockEndAngle = 1.13097335529233,
                ObliqueShockAngleMult = 0.8, ObliqueShockPartAngleMult = 0.25, ObliqueShockMinAngleMult = 1.05,
                ObliqueShockConeHeatMult = 0.75, ObliqueShockConeCoeffMult = 1.0, ObliqueShockCylHeatMult = 0.55, ObliqueShockCylCoeffMult = 1.0
            };

            EvalOccConvReference(stockParts, dir, q, 6.0, out _);
            NativeOcclusion.ComputeConvection(ref op, rustParts, partCount, rustOut, out _);

            var swCs = Stopwatch.StartNew();
            for (int it = 0; it < iterations; it++) EvalOccConvReference(stockParts, dir, q, 6.0, out _);
            swCs.Stop();

            var swRs = Stopwatch.StartNew();
            for (int it = 0; it < iterations; it++) NativeOcclusion.ComputeConvection(ref op, rustParts, partCount, rustOut, out _);
            swRs.Stop();

            Console.WriteLine($"Occ.Convection bench ({partCount} parts x {iterations:N0}): C#={swCs.Elapsed.TotalMilliseconds:F2} ms vs Rust={swRs.Elapsed.TotalMilliseconds:F2} ms ({swCs.Elapsed.TotalMilliseconds / swRs.Elapsed.TotalMilliseconds:F2}x)");
        }

        private static int RunOrbitSuite()
        {
            Console.WriteLine();
            Console.WriteLine("=== Orbit.UpdateFromUT Parity & Benchmark ===");
            const int orbitCount = 50000;
            var rng = new Random(314159);
            int mismatches = 0;
            double maxRelErr = 0.0;

            for (int i = 0; i < orbitCount; i++)
            {
                int kind = i % 5;
                double ecc = kind == 0 ? 0.0
                    : kind == 1 ? 0.05 + rng.NextDouble() * 0.7
                    : kind == 2 ? 0.8 + rng.NextDouble() * 0.195
                    : 1.05 + rng.NextDouble() * 3.5;
                double sma = ecc < 1.0 ? 700_000.0 + rng.NextDouble() * 50_000_000.0 : -(700_000.0 + rng.NextDouble() * 10_000_000.0);
                double mu = 3.5316e12;
                double meanMotion = Math.Sqrt(mu / Math.Pow(Math.Abs(sma), 3.0));
                double period = ecc < 1.0 ? (2.0 * Math.PI) / meanMotion : double.PositiveInfinity;
                bool invRot = (i & 1) == 0;

                var inp = new NativeOrbit.OrbitInput
                {
                    Ut = rng.NextDouble() * 100_000.0,
                    Epoch = rng.NextDouble() * 1_000.0,
                    ObtAtEpoch = rng.NextDouble() * 500.0,
                    Period = period,
                    MeanMotion = meanMotion,
                    Eccentricity = ecc,
                    SemiMajorAxis = sma,
                    GravParameter = mu,
                    BodyRadius = 600_000.0,
                    InitialRotation = 90.0,
                    RotPeriodRecip = 1.0 / 21_549.425,
                    DirectRotAngle = 15.0,
                    FrameXx = 1.0, FrameXy = 0.0, FrameXz = 0.0,
                    FrameYx = 0.0, FrameYy = Math.Cos(0.3), FrameYz = Math.Sin(0.3),
                    ZupXx = 1.0, ZupXy = 0.0, ZupXz = 0.0,
                    ZupYx = 0.0, ZupYy = 1.0, ZupYz = 0.0,
                    ZupZx = 0.0, ZupZy = 0.0, ZupZz = 1.0,
                    InverseRotation = invRot ? (byte)1 : (byte)0
                };

                EvalOrbitReference(ref inp, out NativeOrbit.OrbitOutput stock);
                NativeOrbit.UpdateFromUT(ref inp, out NativeOrbit.OrbitOutput rust);

                CheckOrbitRel(stock.Obt, rust.Obt, ref maxRelErr, ref mismatches, i, "ObT");
                CheckOrbitRel(stock.EccentricAnomaly, rust.EccentricAnomaly, ref maxRelErr, ref mismatches, i, "E");
                CheckOrbitRel(stock.TrueAnomaly, rust.TrueAnomaly, ref maxRelErr, ref mismatches, i, "nu");
                CheckOrbitRel(stock.PosX, rust.PosX, ref maxRelErr, ref mismatches, i, "pos.x");
                CheckOrbitRel(stock.PosY, rust.PosY, ref maxRelErr, ref mismatches, i, "pos.y");
                CheckOrbitRel(stock.PosZ, rust.PosZ, ref maxRelErr, ref mismatches, i, "pos.z");
                CheckOrbitRel(stock.VelX, rust.VelX, ref maxRelErr, ref mismatches, i, "vel.x");
                CheckOrbitRel(stock.VelY, rust.VelY, ref maxRelErr, ref mismatches, i, "vel.y");
                CheckOrbitRel(stock.VelZ, rust.VelZ, ref maxRelErr, ref mismatches, i, "vel.z");
                CheckOrbitRel(stock.Radius, rust.Radius, ref maxRelErr, ref mismatches, i, "radius");
                CheckOrbitRel(stock.TimeToPe, rust.TimeToPe, ref maxRelErr, ref mismatches, i, "timeToPe");
                CheckOrbitRel(stock.TimeToAp, rust.TimeToAp, ref maxRelErr, ref mismatches, i, "timeToAp");
            }

            Console.WriteLine($"Orbit.UpdateFromUT parity: {orbitCount:N0} orbits, max rel err = {maxRelErr:E3}, mismatches = {mismatches}");
            if (mismatches > 0) return 1;

            var benchIn = new NativeOrbit.OrbitInput
            {
                Ut = 12345.6, Epoch = 100.0, ObtAtEpoch = 50.0,
                Period = 3600.0, MeanMotion = (2.0 * Math.PI) / 3600.0,
                Eccentricity = 0.25, SemiMajorAxis = 1_200_000.0,
                GravParameter = 3.5316e12, BodyRadius = 600_000.0,
                InitialRotation = 90.0, RotPeriodRecip = 1.0 / 21_549.425, DirectRotAngle = 15.0,
                FrameXx = 1.0, FrameYy = 1.0, ZupXx = 1.0, ZupYy = 1.0, ZupZz = 1.0,
                InverseRotation = 1
            };
            EvalOrbitReference(ref benchIn, out NativeOrbit.OrbitOutput bOut);
            NativeOrbit.UpdateFromUT(ref benchIn, out NativeOrbit.OrbitOutput rOut);

            const int benchIters = 500000;
            double sink = 0.0;
            var swCs = Stopwatch.StartNew();
            for (int k = 0; k < benchIters; k++)
            {
                benchIn.Ut += 0.01;
                EvalOrbitReference(ref benchIn, out bOut);
                sink += bOut.Radius;
            }
            swCs.Stop();

            var swRs = Stopwatch.StartNew();
            for (int k = 0; k < benchIters; k++)
            {
                benchIn.Ut += 0.01;
                NativeOrbit.UpdateFromUT(ref benchIn, out rOut);
                sink += rOut.Radius;
            }
            swRs.Stop();

            Console.WriteLine($"Orbit bench ({benchIters:N0} calls): C#(.NET10)={swCs.Elapsed.TotalMilliseconds:F2} ms vs Rust={swRs.Elapsed.TotalMilliseconds:F2} ms ({swCs.Elapsed.TotalMilliseconds / swRs.Elapsed.TotalMilliseconds:F2}x, sink={sink:E2})");
            return 0;
        }

        private static void CheckOrbitRel(double a, double b, ref double maxRel, ref int mismatches, int idx, string field)
        {
            if (double.IsPositiveInfinity(a) && double.IsPositiveInfinity(b)) return;
            if (double.IsNegativeInfinity(a) && double.IsNegativeInfinity(b)) return;
            double diff = Math.Abs(a - b);
            double rel = diff / Math.Max(1.0, Math.Max(Math.Abs(a), Math.Abs(b)));
            if (rel > maxRel) maxRel = rel;
            if (double.IsNaN(rel) || rel > 1e-11)
            {
                mismatches++;
                if (mismatches <= 10)
                    Console.Error.WriteLine($"MISMATCH orbit[{idx}] {field}: stock={a:G17} vs rust={b:G17} (rel={rel:E3})");
            }
        }

        private static void EvalOrbitReference(ref NativeOrbit.OrbitInput inp, out NativeOrbit.OrbitOutput o)
        {
            double obt;
            if (inp.Eccentricity < 1.0)
            {
                obt = (inp.Ut - inp.Epoch + inp.ObtAtEpoch) % inp.Period;
                if (obt > inp.Period / 2.0) obt -= inp.Period;
            }
            else if (double.IsInfinity(inp.Ut))
            {
                obt = inp.Ut;
            }
            else
            {
                obt = inp.ObtAtEpoch + (inp.Ut - inp.Epoch);
            }

            double m = obt * inp.MeanMotion;
            double e;
            if (inp.Eccentricity >= 1.0)
            {
                double delta = 1.0;
                double y = 2.0 * m / inp.Eccentricity;
                e = Math.Log(Math.Sqrt(y * y + 1.0) + y);
                while (Math.Abs(delta) > 1e-7)
                {
                    delta = (inp.Eccentricity * Math.Sinh(e) - e - m) / (inp.Eccentricity * Math.Cosh(e) - 1.0);
                    e -= delta;
                }
            }
            else if (inp.Eccentricity >= 0.8)
            {
                e = m + 0.85 * inp.Eccentricity * Math.Sign(Math.Sin(m));
                for (int k = 0; k < 8; k++)
                {
                    double es = inp.Eccentricity * Math.Sin(e);
                    double ec = inp.Eccentricity * Math.Cos(e);
                    double f = e - es - m;
                    double fp = 1.0 - ec;
                    double fpp = es;
                    e += -5.0 * f / (fp + Math.Sign(fp) * Math.Sqrt(Math.Abs(16.0 * fp * fp - 20.0 * f * fpp)));
                }
            }
            else
            {
                double delta = 1.0;
                e = m + inp.Eccentricity * Math.Sin(m) + 0.5 * inp.Eccentricity * inp.Eccentricity * Math.Sin(2.0 * m);
                while (Math.Abs(delta) > 1e-7)
                {
                    double fm = e - inp.Eccentricity * Math.Sin(e);
                    delta = (m - fm) / (1.0 - inp.Eccentricity * Math.Cos(e));
                    e += delta;
                }
            }

            double nu;
            if (inp.Eccentricity < 1.0)
            {
                nu = 2.0 * Math.Atan2(Math.Sqrt(1.0 + inp.Eccentricity) * Math.Sin(e / 2.0), Math.Sqrt(1.0 - inp.Eccentricity) * Math.Cos(e / 2.0));
            }
            else if (double.IsPositiveInfinity(e)) nu = Math.Acos(-1.0 / inp.Eccentricity);
            else if (double.IsNegativeInfinity(e)) nu = -Math.Acos(-1.0 / inp.Eccentricity);
            else
            {
                nu = 2.0 * Math.Atan2(Math.Sqrt(inp.Eccentricity + 1.0) * Math.Sinh(e / 2.0), Math.Sqrt(inp.Eccentricity - 1.0) * Math.Cosh(e / 2.0));
            }

            double cTa = Math.Cos(nu), sTa = Math.Sin(nu);
            double p = inp.SemiMajorAxis * (1.0 - inp.Eccentricity * inp.Eccentricity);
            double vs = Math.Sqrt(inp.GravParameter / p);
            double vxOrb = -sTa * vs, vyOrb = (cTa + inp.Eccentricity) * vs;
            double rad = p / (1.0 + inp.Eccentricity * cTa);
            double pxOrb = cTa * rad, pyOrb = sTa * rad;

            double wpx = inp.FrameXx * pxOrb + inp.FrameYx * pyOrb;
            double wpy = inp.FrameXy * pxOrb + inp.FrameYy * pyOrb;
            double wpz = inp.FrameXz * pxOrb + inp.FrameYz * pyOrb;
            double wvx = inp.FrameXx * vxOrb + inp.FrameYx * vyOrb;
            double wvy = inp.FrameXy * vxOrb + inp.FrameYy * vyOrb;
            double wvz = inp.FrameXz * vxOrb + inp.FrameYz * vyOrb;

            double zxx = inp.ZupXx, zxy = inp.ZupXy, zxz = inp.ZupXz;
            double zyx = inp.ZupYx, zyy = inp.ZupYy, zyz = inp.ZupYz;
            double zzx = inp.ZupZx, zzy = inp.ZupZy, zzz = inp.ZupZz;
            if (inp.InverseRotation != 0)
            {
                double ang = (inp.InitialRotation + 360.0 * inp.RotPeriodRecip * inp.Ut) % 360.0;
                double rotDeg = (ang - inp.DirectRotAngle) % 360.0;
                double ra = -90.0 * Math.PI / 180.0;
                double dec = 0.0;
                double rot = (rotDeg + 90.0) * Math.PI / 180.0;
                double cr = Math.Cos(ra), sr = Math.Sin(ra), cd = Math.Cos(dec), sd = Math.Sin(dec), ct = Math.Cos(rot), st = Math.Sin(rot);
                zxx = cr * ct - sr * cd * st; zxy = sr * ct + cr * cd * st; zxz = sd * st;
                zyx = -cr * st - sr * cd * ct; zyy = -sr * st + cr * cd * ct; zyz = sd * ct;
                zzx = sr * sd; zzy = -cr * sd; zzz = cd;
            }

            double px = wpx * zxx + wpy * zxy + wpz * zxz;
            double py = wpx * zyx + wpy * zyy + wpz * zyz;
            double pz = wpx * zzx + wpy * zzy + wpz * zzz;
            double vx = wvx * zxx + wvy * zxy + wvz * zxz;
            double vy = wvx * zyx + wvy * zyy + wvz * zyz;
            double vz = wvx * zzx + wvy * zzy + wvz * zzz;
            double spd = Math.Sqrt(vx * vx + vy * vy + vz * vz);
            double eng = spd * spd / 2.0 - inp.GravParameter / rad;
            double alt = rad - inp.BodyRadius;

            double pct, tPe, tAp;
            if (inp.Eccentricity < 1.0)
            {
                pct = ((m / 6.28318530717959) + 1.0) % 1.0;
                tPe = (inp.Period - obt) % inp.Period;
                tAp = tPe - inp.Period / 2.0;
                if (tAp < 0.0) tAp += inp.Period;
            }
            else
            {
                pct = 0.0; tPe = -obt; tAp = double.PositiveInfinity;
            }

            o = new NativeOrbit.OrbitOutput
            {
                Obt = obt, MeanAnomaly = m, EccentricAnomaly = e, TrueAnomaly = nu,
                PosX = px, PosY = py, PosZ = pz, VelX = vx, VelY = vy, VelZ = vz,
                Radius = rad, OrbitalSpeed = spd, OrbitalEnergy = eng, Altitude = alt,
                OrbitPercent = pct, TimeToPe = tPe, TimeToAp = tAp
            };
        }

        private static int RunThermalPassSuite()
        {
            Console.WriteLine();
            Console.WriteLine("=== ThermalIntegrationPass Parity & Benchmark ===");
            const int vesselCount = 1000;
            var rng = new Random(88421);
            int mismatches = 0;
            double maxRelErr = 0.0;
            long totalParts = 0;

            for (int v = 0; v < vesselCount; v++)
            {
                int n = 5 + rng.Next(196);
                totalParts += n;
                List<RefPartData> stockParts = BuildRandomThermalVessel(rng, n);

                var tp = new NativeConduction.ThermalPassParams
                {
                    ShieldedConductionFactor = 0.01,
                    SkinInternalConductionFactor = 0.25,
                    CacheSkinSkinConductionFactor = 0.001,
                    ThermalConvergenceFactor = 1.0,
                    TimeFactor = 0.02,
                    CacheStefanBoltzmanConstant = 5.670373e-8,
                    CacheSpaceTemperature = 4.0,
                    ConductionEnabled = 1,
                    ConvectionEnabled = 1,
                    RadiationEnabled = 1,
                    AverageWithPrevious = 0
                };

                var rustIn = new NativeConduction.ThermalPassPartInput[n];
                var rustOut = new NativeConduction.ThermalPassPartOutput[n];
                var edgeList = new List<NativeConduction.ThermalEdge>(n * 2);

                // Extra pass fields per part
                var extra = new (double tInt, double tSkin, double tExp, double cArea, double shockT, double coeff, double brtE, double brtU, double emiss, double expF, double unexpF)[n];
                int edgePos = 0;
                for (int i = 0; i < n; i++)
                {
                    RefPartData sp = stockParts[i];
                    extra[i] = (
                        (rng.NextDouble() - 0.3) * 500.0,
                        (rng.NextDouble() - 0.3) * 200.0,
                        (rng.NextDouble() - 0.3) * 300.0,
                        rng.NextDouble() < 0.7 ? rng.NextDouble() * 5.0 : 0.0,
                        300.0 + rng.NextDouble() * 2500.0,
                        0.1 + rng.NextDouble() * 4.0,
                        4.0 + rng.NextDouble() * 300.0,
                        4.0 + rng.NextDouble() * 300.0,
                        0.5 + rng.NextDouble() * 0.5,
                        (rng.NextDouble() - 0.5) * 20.0,
                        (rng.NextDouble() - 0.5) * 20.0);

                    rustIn[i] = new NativeConduction.ThermalPassPartInput
                    {
                        Cond = new NativeConduction.ThermalPartInput
                        {
                            Temperature = sp.Temperature,
                            SkinTemperature = sp.SkinTemperature,
                            SkinUnexposedTemperature = sp.SkinUnexposedTemperature,
                            ThermalMass = sp.ThermalMass,
                            ThermalMassRecip = sp.ThermalMassRecip,
                            SkinThermalMass = sp.SkinThermalMass,
                            SkinThermalMassRecip = sp.SkinThermalMassRecip,
                            RadiativeArea = sp.RadiativeArea,
                            HeatConductivity = sp.HeatConductivity,
                            SkinExposedAreaFrac = sp.SkinExposedAreaFrac,
                            SkinExposedMassMult = sp.SkinExposedMassMult,
                            SkinUnexposedMassMult = sp.SkinUnexposedMassMult,
                            SkinInternalConductionMult = sp.SkinInternalConductionMult,
                            SkinSkinConductionMult = sp.SkinSkinConductionMult,
                            ConductionMult = sp.ConductionMult,
                            SkinSkinTransfer = sp.SkinSkinTransfer,
                            EdgeStart = (uint)edgePos,
                            EdgeCount = (uint)sp.Links.Count,
                            Exposed = sp.Exposed ? (byte)1 : (byte)0,
                            Shielded = sp.Shielded ? (byte)1 : (byte)0
                        },
                        ThermalInternalFluxPrevious = extra[i].tInt,
                        ThermalSkinFluxPrevious = extra[i].tSkin,
                        ThermalExposedFluxPrevious = extra[i].tExp,
                        ConvectionArea = extra[i].cArea,
                        PostShockExtTemp = extra[i].shockT,
                        FinalCoeff = extra[i].coeff,
                        BrtExposed = extra[i].brtE,
                        BrtUnexposed = extra[i].brtU,
                        EmissScalar = extra[i].emiss,
                        ExpFlux = extra[i].expF,
                        UnexpFlux = extra[i].unexpF
                    };
                    for (int e = 0; e < sp.Links.Count; e++)
                    {
                        edgeList.Add(new NativeConduction.ThermalEdge
                        {
                            Target = (uint)sp.Links[e].Remote.Index,
                            ContactArea = sp.Links[e].ContactArea,
                            ContactAreaSqrt = sp.Links[e].ContactAreaSqrt
                        });
                        edgePos++;
                    }
                }
                var edges = edgeList.ToArray();

                var prevT = new double[n];
                var prevSkinT = new double[n];
                var prevUnexpT = new double[n];
                var stockExpFlux = new double[n];
                var stockUnexpFlux = new double[n];
                for (int i = 0; i < n; i++) { stockExpFlux[i] = extra[i].expF; stockUnexpFlux[i] = extra[i].unexpF; }

                for (int rk = 0; rk < 2; rk++)
                {
                    bool avg = rk == 1;
                    tp.AverageWithPrevious = avg ? (byte)1 : (byte)0;
                    EvalThermalPassReference(stockParts, extra, prevT, prevSkinT, prevUnexpT, stockExpFlux, stockUnexpFlux, avg, ref tp);
                    NativeConduction.SolveThermalPass(ref tp, rustIn, n, edges, edges.Length, rustOut);

                    for (int i = 0; i < n; i++)
                    {
                        CheckMassRelErr(stockParts[i].Temperature, rustOut[i].Temperature, ref maxRelErr, ref mismatches, v, rk, i, "T");
                        CheckMassRelErr(stockParts[i].SkinTemperature, rustOut[i].SkinTemperature, ref maxRelErr, ref mismatches, v, rk, i, "skinT");
                        CheckMassRelErr(stockParts[i].SkinUnexposedTemperature, rustOut[i].SkinUnexposedTemperature, ref maxRelErr, ref mismatches, v, rk, i, "unexpT");
                        CheckMassRelErr(stockExpFlux[i], rustOut[i].ExpFlux, ref maxRelErr, ref mismatches, v, rk, i, "expFlux");

                        rustIn[i].Cond.Temperature = rustOut[i].Temperature;
                        rustIn[i].Cond.SkinTemperature = rustOut[i].SkinTemperature;
                        rustIn[i].Cond.SkinUnexposedTemperature = rustOut[i].SkinUnexposedTemperature;
                        rustIn[i].PrevTemperature = rustOut[i].PrevTemperature;
                        rustIn[i].PrevSkinTemperature = rustOut[i].PrevSkinTemperature;
                        rustIn[i].PrevSkinUnexposedTemperature = rustOut[i].PrevSkinUnexposedTemperature;
                        rustIn[i].ExpFlux = rustOut[i].ExpFlux;
                        rustIn[i].UnexpFlux = rustOut[i].UnexpFlux;
                    }
                }
            }

            Console.WriteLine($"ThermalPass parity: {vesselCount} vessels ({totalParts:N0} parts x 2 RK2), max rel err = {maxRelErr:E3}, mismatches = {mismatches}");
            if (mismatches > 0) return 1;

            BenchmarkThermalPass(30, 20000);
            BenchmarkThermalPass(150, 5000);
            return 0;
        }

        private static List<RefPartData> BuildRandomThermalVessel(Random rng, int n)
        {
            var list = new List<RefPartData>(n);
            for (int i = 0; i < n; i++)
            {
                double tm = 10.0 + rng.NextDouble() * 500.0;
                double stm = 1.0 + rng.NextDouble() * 50.0;
                double seaf = (i == 0) ? 1.0 : (0.05 + rng.NextDouble() * 0.95);
                list.Add(new RefPartData
                {
                    Index = i,
                    Temperature = 50.0 + rng.NextDouble() * 2000.0,
                    SkinTemperature = 50.0 + rng.NextDouble() * 2000.0,
                    SkinUnexposedTemperature = 50.0 + rng.NextDouble() * 2000.0,
                    ThermalMass = tm,
                    ThermalMassRecip = 1.0 / tm,
                    SkinThermalMass = stm,
                    SkinThermalMassRecip = 1.0 / stm,
                    RadiativeArea = 0.2 + rng.NextDouble() * 20.0,
                    HeatConductivity = 0.5 + rng.NextDouble() * 5.0,
                    SkinExposedAreaFrac = seaf,
                    SkinExposedMassMult = 1.0 / Math.Max(seaf, 0.01),
                    SkinUnexposedMassMult = seaf < 1.0 ? 1.0 / Math.Max(1.0 - seaf, 0.01) : 1.0,
                    SkinInternalConductionMult = 0.5 + rng.NextDouble() * 2.0,
                    SkinSkinConductionMult = 0.5 + rng.NextDouble() * 2.0,
                    ConductionMult = 0.01 + rng.NextDouble() * 0.1,
                    SkinSkinTransfer = 0.1 + rng.NextDouble() * 2.0,
                    Exposed = (rng.Next(4) != 0),
                    Shielded = (rng.Next(5) == 0)
                });
            }
            for (int i = 1; i < n; i++)
            {
                int parent = rng.Next(i);
                double area = 0.5 + rng.NextDouble() * 3.0;
                double areaSqrt = Math.Sqrt(area);
                list[parent].Links.Add(new RefLink { Remote = list[i], ContactArea = area, ContactAreaSqrt = areaSqrt });
                list[i].Links.Add(new RefLink { Remote = list[parent], ContactArea = area, ContactAreaSqrt = areaSqrt });
            }
            return list;
        }

        private static void EvalThermalPassReference(
            List<RefPartData> parts,
            (double tInt, double tSkin, double tExp, double cArea, double shockT, double coeff, double brtE, double brtU, double emiss, double expF, double unexpF)[] extra,
            double[] prevT,
            double[] prevSkinT,
            double[] prevUnexpT,
            double[] expFlux,
            double[] unexpFlux,
            bool avg,
            ref NativeConduction.ThermalPassParams tp)
        {
            var cp = new NativeConduction.ConductionParams
            {
                ShieldedConductionFactor = tp.ShieldedConductionFactor,
                SkinInternalConductionFactor = tp.SkinInternalConductionFactor,
                CacheSkinSkinConductionFactor = tp.CacheSkinSkinConductionFactor
            };
            EvalConductionReference(ref cp, new List<RefPartData>(parts), new List<RefPartData>(parts));

            double tcf = tp.ThermalConvergenceFactor, tf = tp.TimeFactor, sb = tp.CacheStefanBoltzmanConstant, spaceT = tp.CacheSpaceTemperature;
            for (int i = parts.Count - 1; i >= 0; i--)
            {
                RefPartData p = parts[i];
                if (!avg) { prevT[i] = p.Temperature; prevSkinT[i] = p.SkinTemperature; prevUnexpT[i] = p.SkinUnexposedTemperature; }
                double convF = extra[i].cArea > 0.0 ? (extra[i].shockT - p.SkinTemperature) * extra[i].coeff : 0.0;
                double radF = 0.0, unexpRadF = 0.0;
                if (!p.Shielded)
                {
                    double ea = p.RadiativeArea * p.SkinExposedAreaFrac;
                    double ua = p.RadiativeArea * (1.0 - p.SkinExposedAreaFrac);
                    if (p.SkinUnexposedTemperature > 0.0 && ua > 0.0)
                    {
                        double b = extra[i].brtU; b *= b; b *= b;
                        double s = p.SkinUnexposedTemperature; s *= s; s *= s;
                        unexpFlux[i] -= (s - b) * sb * extra[i].emiss * ua;
                    }
                    if (p.SkinTemperature > 0.0 && ea > 0.0)
                    {
                        double b = extra[i].brtE; b *= b; b *= b;
                        double s = p.SkinTemperature; s *= s; s *= s;
                        expFlux[i] -= (s - b) * sb * extra[i].emiss * ea;
                    }
                    radF += expFlux[i];
                    unexpRadF += unexpFlux[i];
                }
                double emf = p.SkinThermalMassRecip * p.SkinExposedMassMult * tf;
                double umf = p.SkinExposedAreaFrac > 0.0 ? p.SkinThermalMassRecip * p.SkinUnexposedMassMult * tf : 0.0;
                double pmf = p.ThermalMassRecip * tf;
                p.Temperature += extra[i].tInt * pmf;
                double sd = extra[i].tSkin * p.SkinThermalMassRecip * tf;
                if (p.SkinExposedAreaFrac > 0.0) p.SkinTemperature += sd;
                if (p.SkinExposedAreaFrac < 1.0) p.SkinUnexposedTemperature += sd;
                if (p.SkinExposedAreaFrac > 0.0) p.SkinTemperature += extra[i].tExp * emf; else p.SkinUnexposedTemperature += extra[i].tExp * umf;
                double s2i = (p.SkinInternalConductionFlux + p.UnexpSkinInternalConductionFlux) * tcf;
                double tcfFlux = p.IntConductionFlux * tcf;
                p.Temperature += (tcfFlux + s2i) * pmf;
                p.SkinTemperature += (p.SkinConductionFlux * p.SkinExposedAreaFrac - p.SkinSkinConductionFlux - p.SkinInternalConductionFlux) * emf * tcf;
                p.SkinUnexposedTemperature += (p.SkinConductionFlux * (1.0 - p.SkinExposedAreaFrac) + p.SkinSkinConductionFlux - p.UnexpSkinInternalConductionFlux) * umf * tcf;
                p.SkinTemperature += convF * tcf * emf;
                p.SkinTemperature += radF * emf;
                p.SkinUnexposedTemperature += unexpRadF * umf;
                if (double.IsNaN(p.Temperature)) p.Temperature = prevT[i];
                if (double.IsNaN(p.SkinTemperature)) p.SkinTemperature = prevSkinT[i];
                if (double.IsNaN(p.SkinUnexposedTemperature)) p.SkinUnexposedTemperature = prevUnexpT[i];
                if (avg) { p.Temperature = (prevT[i] + p.Temperature) * 0.5; p.SkinTemperature = (p.SkinTemperature + prevSkinT[i]) * 0.5; p.SkinUnexposedTemperature = (p.SkinUnexposedTemperature + prevUnexpT[i]) * 0.5; }
                if (p.Temperature < spaceT) p.Temperature = spaceT;
                if (p.SkinTemperature < spaceT) p.SkinTemperature = spaceT;
                if (p.SkinUnexposedTemperature < spaceT) p.SkinUnexposedTemperature = spaceT;
            }
        }

        private static void BenchmarkThermalPass(int partCount, int iterations)
        {
            var rng = new Random(9900 + partCount);
            List<RefPartData> stockParts = BuildRandomThermalVessel(rng, partCount);
            var tp = new NativeConduction.ThermalPassParams
            {
                ShieldedConductionFactor = 0.01, SkinInternalConductionFactor = 0.25, CacheSkinSkinConductionFactor = 0.001,
                ThermalConvergenceFactor = 1.0, TimeFactor = 0.02, CacheStefanBoltzmanConstant = 5.670373e-8, CacheSpaceTemperature = 4.0,
                ConductionEnabled = 1, ConvectionEnabled = 1, RadiationEnabled = 1, AverageWithPrevious = 0
            };
            var rustIn = new NativeConduction.ThermalPassPartInput[partCount];
            var rustOut = new NativeConduction.ThermalPassPartOutput[partCount];
            var edgeList = new List<NativeConduction.ThermalEdge>(partCount * 2);
            var extra = new (double, double, double, double, double, double, double, double, double, double, double)[partCount];
            int ep = 0;
            for (int i = 0; i < partCount; i++)
            {
                RefPartData sp = stockParts[i];
                extra[i] = (10, 5, 5, 1.5, 1000, 1.0, 200, 200, 0.9, 0, 0);
                rustIn[i] = new NativeConduction.ThermalPassPartInput
                {
                    Cond = new NativeConduction.ThermalPartInput
                    {
                        Temperature = sp.Temperature, SkinTemperature = sp.SkinTemperature, SkinUnexposedTemperature = sp.SkinUnexposedTemperature,
                        ThermalMass = sp.ThermalMass, ThermalMassRecip = sp.ThermalMassRecip, SkinThermalMass = sp.SkinThermalMass, SkinThermalMassRecip = sp.SkinThermalMassRecip,
                        RadiativeArea = sp.RadiativeArea, HeatConductivity = sp.HeatConductivity, SkinExposedAreaFrac = sp.SkinExposedAreaFrac,
                        SkinExposedMassMult = sp.SkinExposedMassMult, SkinUnexposedMassMult = sp.SkinUnexposedMassMult,
                        SkinInternalConductionMult = sp.SkinInternalConductionMult, SkinSkinConductionMult = sp.SkinSkinConductionMult,
                        ConductionMult = sp.ConductionMult, SkinSkinTransfer = sp.SkinSkinTransfer,
                        EdgeStart = (uint)ep, EdgeCount = (uint)sp.Links.Count,
                        Exposed = sp.Exposed ? (byte)1 : (byte)0, Shielded = sp.Shielded ? (byte)1 : (byte)0
                    },
                    ConvectionArea = 1.5, PostShockExtTemp = 1000, FinalCoeff = 1.0, BrtExposed = 200, BrtUnexposed = 200, EmissScalar = 0.9
                };
                for (int e = 0; e < sp.Links.Count; e++)
                {
                    edgeList.Add(new NativeConduction.ThermalEdge { Target = (uint)sp.Links[e].Remote.Index, ContactArea = sp.Links[e].ContactArea, ContactAreaSqrt = sp.Links[e].ContactAreaSqrt });
                    ep++;
                }
            }
            var edges = edgeList.ToArray();
            var prevT = new double[partCount]; var prevS = new double[partCount]; var prevU = new double[partCount];
            var expF = new double[partCount]; var unexpF = new double[partCount];

            EvalThermalPassReference(stockParts, extra, prevT, prevS, prevU, expF, unexpF, false, ref tp);
            NativeConduction.SolveThermalPass(ref tp, rustIn, partCount, edges, edges.Length, rustOut);

            var swCs = Stopwatch.StartNew();
            for (int k = 0; k < iterations; k++) EvalThermalPassReference(stockParts, extra, prevT, prevS, prevU, expF, unexpF, false, ref tp);
            swCs.Stop();

            var swRs = Stopwatch.StartNew();
            for (int k = 0; k < iterations; k++) NativeConduction.SolveThermalPass(ref tp, rustIn, partCount, edges, edges.Length, rustOut);
            swRs.Stop();

            Console.WriteLine($"ThermalPass bench ({partCount} parts x {iterations:N0}): C#={swCs.Elapsed.TotalMilliseconds:F2} ms vs Rust={swRs.Elapsed.TotalMilliseconds:F2} ms ({swCs.Elapsed.TotalMilliseconds / swRs.Elapsed.TotalMilliseconds:F2}x)");
        }

        private static UnityEngine.Quaternion PureFromToUp(UnityEngine.Vector3 dir)
        {
            double x = dir.x, y = dir.y, z = dir.z;
            double dot = y;
            if (dot > 0.999999) return new UnityEngine.Quaternion(0f, 0f, 0f, 1f);
            if (dot < -0.999999) return new UnityEngine.Quaternion(1f, 0f, 0f, 0f);
            double cx = z, cy = 0.0, cz = -x;
            double w = 1.0 + dot;
            double len = Math.Sqrt(cx * cx + cy * cy + cz * cz + w * w);
            return new UnityEngine.Quaternion((float)(cx / len), (float)(cy / len), (float)(cz / len), (float)(w / len));
        }

        private static UnityEngine.Matrix4x4 PureTrs(UnityEngine.Vector3 pos, double rx, double ry, double rz)
        {
            double cx = Math.Cos(rx), sx = Math.Sin(rx);
            double cy = Math.Cos(ry), sy = Math.Sin(ry);
            double cz = Math.Cos(rz), sz = Math.Sin(rz);
            var m = UnityEngine.Matrix4x4.identity;
            m.m00 = (float)(cy * cz);
            m.m01 = (float)(sx * sy * cz - cx * sz);
            m.m02 = (float)(cx * sy * cz + sx * sz);
            m.m03 = pos.x;
            m.m10 = (float)(cy * sz);
            m.m11 = (float)(sx * sy * sz + cx * cz);
            m.m12 = (float)(cx * sy * sz - sx * cz);
            m.m13 = pos.y;
            m.m20 = (float)(-sy);
            m.m21 = (float)(sx * cy);
            m.m22 = (float)(cx * cy);
            m.m23 = pos.z;
            return m;
        }

        private static float EvalRefHermite(NativeDragCube.NativeKeyframe[] keys, float t)
        {
            if (keys.Length == 0) return 0f;
            if (keys.Length == 1 || t <= keys[0].Time) return keys[0].Value;
            int last = keys.Length - 1;
            if (t >= keys[last].Time) return keys[last].Value;
            for (int i = 0; i < last; i++)
            {
                if (t <= keys[i + 1].Time)
                {
                    float dt = keys[i + 1].Time - keys[i].Time;
                    if (dt <= 0f) return keys[i].Value;
                    float u = (t - keys[i].Time) / dt;
                    float u2 = u * u, u3 = u2 * u;
                    float h00 = 2f * u3 - 3f * u2 + 1f;
                    float h10 = u3 - 2f * u2 + u;
                    float h01 = -2f * u3 + 3f * u2;
                    float h11 = u3 - u2;
                    return h00 * keys[i].Value + h10 * (keys[i].OutTangent * dt) + h01 * keys[i + 1].Value + h11 * (keys[i + 1].InTangent * dt);
                }
            }
            return keys[last].Value;
        }

        private static int RunAeroStatsSuite()
        {
            Console.WriteLine();
            Console.WriteLine("=== AeroStats (DragCubeSetup) Parity & Benchmark ===");
            var normKeys = new[]
            {
                new NativeDragCube.NativeKeyframe { Time = 0f, Value = 1f, InTangent = 0f, OutTangent = -2f },
                new NativeDragCube.NativeKeyframe { Time = 0.5f, Value = 0.35f, InTangent = -0.8f, OutTangent = -0.6f },
                new NativeDragCube.NativeKeyframe { Time = 1f, Value = 0f, InTangent = -0.1f, OutTangent = 0f }
            };
            var rawKeys = new[]
            {
                new NativeDragCube.NativeKeyframe { Time = 0f, Value = 101.325f, InTangent = 0f, OutTangent = -0.01f },
                new NativeDragCube.NativeKeyframe { Time = 35000f, Value = 10f, InTangent = -0.001f, OutTangent = -0.0005f },
                new NativeDragCube.NativeKeyframe { Time = 70000f, Value = 0f, InTangent = 0f, OutTangent = 0f }
            };
            uint normId = NativeAeroStats.RegisterPressureCurve(normKeys);
            uint rawId = NativeAeroStats.RegisterPressureCurve(rawKeys);

            const int vesselCount = 500;
            var rng = new Random(424242);
            int mismatches = 0;
            double maxRelErr = 0.0;
            long totalParts = 0;

            for (int v = 0; v < vesselCount; v++)
            {
                int n = 10 + rng.Next(191);
                totalParts += n;
                int mode = v % 4; // 0: vacuum, 1: norm curve + ocean, 2: raw curve, 3: lapse rate
                double baseAlt = mode == 0 ? 90_000.0 : (mode == 1 ? -15.0 + rng.NextDouble() * 5000.0 : rng.NextDouble() * (mode == 3 ? 40_000.0 : 65_000.0));

                var ap = new NativeAeroStats.AeroStatsParams
                {
                    BodyPosX = 0.0, BodyPosY = -600_000.0, BodyPosZ = 0.0,
                    BodyRadius = 600_000.0, AtmosphereDepth = 70_000.0,
                    PressureSeaLevel = 101.325, TempLapseRate = 0.0065, TempSeaLevel = 288.15,
                    GasMassLapseRate = 5.255, OceanDensity = 1.0, GravMag = 9.81,
                    CurveId = mode == 1 ? normId : (mode == 2 ? rawId : 0),
                    Atmosphere = mode == 0 ? (byte)0 : (byte)1,
                    UsePressureCurve = (mode == 1 || mode == 2) ? (byte)1 : (byte)0,
                    PressureCurveNormalized = mode == 1 ? (byte)1 : (byte)0,
                    Ocean = mode == 1 ? (byte)1 : (byte)0
                };

                var pos = new NativeAeroStats.PartPosInput[n];
                var rustOut = new double[n];
                for (int i = 0; i < n; i++)
                {
                    pos[i] = new NativeAeroStats.PartPosInput
                    {
                        X = (float)(rng.NextDouble() * 20.0 - 10.0),
                        Y = (float)(baseAlt + rng.NextDouble() * 30.0),
                        Z = (float)(rng.NextDouble() * 20.0 - 10.0)
                    };
                }

                NativeAeroStats.ComputeBatch(ref ap, pos, n, rustOut);

                for (int i = 0; i < n; i++)
                {
                    double dx = pos[i].X - ap.BodyPosX, dy = pos[i].Y - ap.BodyPosY, dz = pos[i].Z - ap.BodyPosZ;
                    double alt = Math.Sqrt(dx * dx + dy * dy + dz * dz) - ap.BodyRadius;
                    double pkpa;
                    if (ap.Atmosphere == 0 || alt >= ap.AtmosphereDepth) pkpa = 0.0;
                    else if (ap.UsePressureCurve != 0)
                    {
                        if (ap.PressureCurveNormalized != 0)
                        {
                            float t = EvalRefHermite(normKeys, (float)(alt / ap.AtmosphereDepth));
                            pkpa = (float)ap.PressureSeaLevel * Math.Max(0f, Math.Min(1f, t));
                        }
                        else
                        {
                            pkpa = EvalRefHermite(rawKeys, (float)alt);
                        }
                    }
                    else
                    {
                        pkpa = ap.PressureSeaLevel * Math.Pow(1.0 - ap.TempLapseRate * alt / ap.TempSeaLevel, ap.GasMassLapseRate);
                    }
                    if (ap.Ocean != 0 && alt < 0.0) pkpa += ap.GravMag * (-alt) * ap.OceanDensity;
                    double stock = pkpa * 0.00986923266716013;

                    if (double.IsNaN(stock) && double.IsNaN(rustOut[i])) continue;
                    double diff = Math.Abs(stock - rustOut[i]);
                    double rel = diff / Math.Max(1.0, Math.Max(Math.Abs(stock), Math.Abs(rustOut[i])));
                    if (rel > maxRelErr) maxRelErr = rel;
                    if (double.IsNaN(rel) || rel > 1e-5)
                    {
                        mismatches++;
                        if (mismatches <= 10)
                            Console.Error.WriteLine($"MISMATCH vessel={v} part={i}: stock={stock:G8} vs rust={rustOut[i]:G8} (rel={rel:E3})");
                    }
                }
            }

            Console.WriteLine($"AeroStats parity: {vesselCount} vessels ({totalParts:N0} parts), max rel err = {maxRelErr:E3}, mismatches = {mismatches}");
            if (mismatches > 0) return 1;

            BenchmarkAeroStats(50, 20000, normId, normKeys);
            BenchmarkAeroStats(150, 5000, normId, normKeys);
            return 0;
        }

        private static void BenchmarkAeroStats(int partCount, int iterations, uint normId, NativeDragCube.NativeKeyframe[] normKeys)
        {
            var pos = new NativeAeroStats.PartPosInput[partCount];
            var outArr = new double[partCount];
            for (int i = 0; i < partCount; i++) pos[i] = new NativeAeroStats.PartPosInput { X = 1f, Y = 1000f + i * 0.5f, Z = 1f };
            var ap = new NativeAeroStats.AeroStatsParams
            {
                BodyPosY = -600_000.0, BodyRadius = 600_000.0, AtmosphereDepth = 70_000.0,
                PressureSeaLevel = 101.325, CurveId = normId, Atmosphere = 1, UsePressureCurve = 1, PressureCurveNormalized = 1
            };

            NativeAeroStats.ComputeBatch(ref ap, pos, partCount, outArr);
            double sink = 0.0;
            var swCs = Stopwatch.StartNew();
            for (int it = 0; it < iterations; it++)
            {
                for (int i = 0; i < partCount; i++)
                {
                    double dx = pos[i].X - ap.BodyPosX, dy = pos[i].Y - ap.BodyPosY, dz = pos[i].Z - ap.BodyPosZ;
                    double alt = Math.Sqrt(dx * dx + dy * dy + dz * dz) - ap.BodyRadius;
                    float t = EvalRefHermite(normKeys, (float)(alt / ap.AtmosphereDepth));
                    outArr[i] = ((float)ap.PressureSeaLevel * Math.Max(0f, Math.Min(1f, t))) * 0.00986923266716013;
                }
                sink += outArr[0];
            }
            swCs.Stop();

            var swRs = Stopwatch.StartNew();
            for (int it = 0; it < iterations; it++)
            {
                NativeAeroStats.ComputeBatch(ref ap, pos, partCount, outArr);
                sink += outArr[0];
            }
            swRs.Stop();

            Console.WriteLine($"AeroStats bench ({partCount} parts x {iterations:N0}): C#={swCs.Elapsed.TotalMilliseconds:F2} ms vs Rust={swRs.Elapsed.TotalMilliseconds:F2} ms ({swCs.Elapsed.TotalMilliseconds / swRs.Elapsed.TotalMilliseconds:F2}x, sink={sink:E2})");
        }

        private static UnityEngine.Vector3 PureQuatInvMulVec(float qx, float qy, float qz, float qw, UnityEngine.Vector3 v)
        {
            float ix = -qx, iy = -qy, iz = -qz;
            float x = ix * 2f, y = iy * 2f, z = iz * 2f;
            float xx = ix * x, yy = iy * y, zz = iz * z;
            float xy = ix * y, xz = ix * z, yz = iy * z;
            float wx = qw * x, wy = qw * y, wz = qw * z;
            return new UnityEngine.Vector3(
                (1f - (yy + zz)) * v.x + (xy - wz) * v.y + (xz + wy) * v.z,
                (xy + wz) * v.x + (1f - (xx + zz)) * v.y + (yz - wx) * v.z,
                (xz - wy) * v.x + (yz + wx) * v.y + (1f - (xx + yy)) * v.z);
        }

        private static float PureCubeAreaDir(UnityEngine.Vector3 local, float[] a)
        {
            float sum = 0f;
            if (local.x > 0f) sum += a[0] * local.x; else if (local.x < 0f) sum += a[1] * -local.x;
            if (local.y > 0f) sum += a[2] * local.y; else if (local.y < 0f) sum += a[3] * -local.y;
            if (local.z > 0f) sum += a[4] * local.z; else if (local.z < 0f) sum += a[5] * -local.z;
            return sum;
        }

        private static int RunThermoFullSuite()
        {
            Console.WriteLine();
            Console.WriteLine("=== UpdateThermodynamics Full Parity & Benchmark ===");
            const int vesselCount = 500;
            var rng = new Random(717171);
            int mismatches = 0;
            double maxRelErr = 0.0;
            long totalParts = 0;

            for (int v = 0; v < vesselCount; v++)
            {
                int n = 5 + rng.Next(146);
                totalParts += n;
                List<RefPartData> stockParts = BuildRandomThermalVessel(rng, n);

                bool doRk2 = (v % 2) == 0;
                uint passes = doRk2 && (v % 4 == 0) ? 2u : 1u;
                var fp = new NativeConduction.ThermalFullParams
                {
                    ShieldedConductionFactor = 0.01,
                    SkinInternalConductionFactor = 0.25,
                    CacheSkinSkinConductionFactor = 0.001,
                    ThermalConvergenceFactor = 1.0,
                    CacheStefanBoltzmanConstant = 5.670373e-8,
                    CacheSpaceTemperature = 4.0,
                    FTimeSinceThermo = 0.02,
                    FTimeSinceThermoRecip = 50.0,
                    CacheConductionFactor = 0.02,
                    CacheRadiationFactor = 1.0,
                    CacheFullConvectionAreaMin = 0.1,
                    CacheFullToCrossSectionLerpStart = 1.5,
                    CacheFullToCrossSectionLerpEnd = 4.0,
                    Mach = 0.5 + rng.NextDouble() * 6.0,
                    AtmosphericTemperature = 250.0,
                    ExternalTemperature = 1200.0,
                    ConvectiveCoefficient = 25.0,
                    PseudoReynolds = 1000.0 + rng.NextDouble() * 10000.0,
                    CacheTurbulentConvectionStart = 2000.0,
                    CacheTurbulentConvectionEnd = 8000.0,
                    CacheTurbulentConvectionMult = 2.0,
                    PseudoReLerpTimeMult = 1.0 / 6000.0,
                    BodyEmissiveFlux = 100.0,
                    BodyAlbedoFlux = 80.0,
                    BackgroundRadiationTemp = 4.0,
                    BackgroundRadiationTempExposed = 300.0,
                    SolarFlux = 1360.0,
                    DensityThermalLerp = 0.5,
                    TimeFactor = 0.02 / passes,
                    SunX = 0.577f, SunY = 0.577f, SunZ = 0.577f,
                    NegUpX = 0f, NegUpY = -1f, NegUpZ = 0f,
                    NvelX = 0f, NvelY = 1f, NvelZ = 0f,
                    Passes = passes,
                    ConductionEnabled = 1,
                    ConvectionEnabled = 1,
                    RadiationEnabled = 1,
                    DirectSunlight = 1,
                    DoRk2 = doRk2 ? (byte)1 : (byte)0
                };

                var rustIn = new NativeConduction.ThermalFullPartInput[n];
                var rustOut = new NativeConduction.ThermalFullPartOutput[n];
                var edgeList = new List<NativeConduction.ThermalEdge>(n * 2);

                var exposedAreas = new double[n];
                var atmDensities = new double[n];
                var heatConvConsts = new double[n];
                var emissConsts = new double[n];
                var absorbConsts = new double[n];
                var convAreaM = new double[n];
                var convTempM = new double[n];
                var convCoeffM = new double[n];
                var sunAreaM = new double[n];
                var bodyAreaM = new double[n];
                var tIntF = new double[n];
                var tSkinF = new double[n];
                var tExpF = new double[n];
                var dragCoeffs = new float[n];
                var quats = new UnityEngine.Quaternion[n];
                var occ6 = new float[n][];

                int ep = 0;
                for (int i = 0; i < n; i++)
                {
                    RefPartData sp = stockParts[i];
                    exposedAreas[i] = sp.RadiativeArea * (0.3 + rng.NextDouble() * 0.7);
                    atmDensities[i] = (v % 5 == 0) ? 0.0 : 0.2;
                    heatConvConsts[i] = 1.0;
                    emissConsts[i] = 0.85;
                    absorbConsts[i] = 0.75;
                    convAreaM[i] = 0.5 + rng.NextDouble() * 0.5;
                    convTempM[i] = 0.5 + rng.NextDouble() * 0.5;
                    convCoeffM[i] = 0.5 + rng.NextDouble() * 0.5;
                    sunAreaM[i] = 0.5 + rng.NextDouble() * 0.5;
                    bodyAreaM[i] = 0.5 + rng.NextDouble() * 0.5;
                    tIntF[i] = rng.NextDouble() * 5.0;
                    tSkinF[i] = rng.NextDouble() * 2.0;
                    tExpF[i] = rng.NextDouble() * 3.0;
                    dragCoeffs[i] = 0.5f + (float)rng.NextDouble();
                    double rx = rng.NextDouble() * 3.14;
                    quats[i] = new UnityEngine.Quaternion((float)Math.Sin(rx), 0f, 0f, (float)Math.Cos(rx));
                    occ6[i] = new[] { 1f, 1f, 1.2f, 1.2f, 0.8f, 0.8f };

                    rustIn[i] = new NativeConduction.ThermalFullPartInput
                    {
                        Temperature = sp.Temperature,
                        SkinTemperature = sp.SkinTemperature,
                        SkinUnexposedTemperature = sp.SkinUnexposedTemperature,
                        ThermalMass = sp.ThermalMass,
                        ThermalMassRecip = sp.ThermalMassRecip,
                        SkinThermalMass = sp.SkinThermalMass,
                        SkinThermalMassRecip = sp.SkinThermalMassRecip,
                        RadiativeArea = sp.RadiativeArea,
                        ExposedArea = exposedAreas[i],
                        AtmDensity = atmDensities[i],
                        HeatConductivity = sp.HeatConductivity,
                        HeatConvectiveConstant = heatConvConsts[i],
                        EmissiveConstant = emissConsts[i],
                        AbsorptiveConstant = absorbConsts[i],
                        SkinExposedAreaFrac = sp.SkinExposedAreaFrac,
                        SkinExposedArea = sp.RadiativeArea * sp.SkinExposedAreaFrac,
                        SkinExposedMassMult = sp.SkinExposedMassMult,
                        SkinUnexposedMassMult = sp.SkinUnexposedMassMult,
                        SkinInternalConductionMult = sp.SkinInternalConductionMult,
                        SkinSkinConductionMult = sp.SkinSkinConductionMult,
                        ConvectionAreaMultiplier = convAreaM[i],
                        ConvectionTempMultiplier = convTempM[i],
                        ConvectionCoeffMultiplier = convCoeffM[i],
                        SunAreaMultiplier = sunAreaM[i],
                        BodyAreaMultiplier = bodyAreaM[i],
                        ThermalInternalFlux = tIntF[i],
                        ThermalSkinFlux = tSkinF[i],
                        ThermalExposedFlux = tExpF[i],
                        DragCoeff = dragCoeffs[i],
                        Qx = quats[i].x, Qy = quats[i].y, Qz = quats[i].z, Qw = quats[i].w,
                        AreaOcc0 = occ6[i][0], AreaOcc1 = occ6[i][1], AreaOcc2 = occ6[i][2],
                        AreaOcc3 = occ6[i][3], AreaOcc4 = occ6[i][4], AreaOcc5 = occ6[i][5],
                        EdgeStart = (uint)ep,
                        EdgeCount = (uint)sp.Links.Count,
                        Exposed = sp.Exposed ? (byte)1 : (byte)0,
                        Shielded = sp.Shielded ? (byte)1 : (byte)0,
                        DragNone = 0
                    };
                    for (int e = 0; e < sp.Links.Count; e++)
                    {
                        edgeList.Add(new NativeConduction.ThermalEdge
                        {
                            Target = (uint)sp.Links[e].Remote.Index,
                            ContactArea = sp.Links[e].ContactArea,
                            ContactAreaSqrt = sp.Links[e].ContactAreaSqrt
                        });
                        ep++;
                    }
                }
                var edges = edgeList.ToArray();

                EvalThermoFullReference(
                    stockParts, ref fp, exposedAreas, atmDensities, heatConvConsts, emissConsts, absorbConsts,
                    convAreaM, convTempM, convCoeffM, sunAreaM, bodyAreaM, tIntF, tSkinF, tExpF, dragCoeffs, quats, occ6);

                NativeConduction.SolveThermalFullStep(ref fp, rustIn, n, edges, edges.Length, rustOut);

                for (int i = 0; i < n; i++)
                {
                    CheckMassRelErr(stockParts[i].Temperature, rustOut[i].Temperature, ref maxRelErr, ref mismatches, v, 0, i, "fullT");
                    CheckMassRelErr(stockParts[i].SkinTemperature, rustOut[i].SkinTemperature, ref maxRelErr, ref mismatches, v, 0, i, "fullSkinT");
                    CheckMassRelErr(stockParts[i].SkinUnexposedTemperature, rustOut[i].SkinUnexposedTemperature, ref maxRelErr, ref mismatches, v, 0, i, "fullUnexpT");
                }
            }

            Console.WriteLine($"ThermoFull parity: {vesselCount} vessels ({totalParts:N0} parts), max rel err = {maxRelErr:E3}, mismatches = {mismatches}");
            if (mismatches > 0) return 1;

            BenchmarkThermoFull(30, 10000);
            BenchmarkThermoFull(150, 2000);
            return 0;
        }

        private static void EvalThermoFullReference(
            List<RefPartData> parts,
            ref NativeConduction.ThermalFullParams fp,
            double[] exposedAreas, double[] atmDensities, double[] heatConvConsts, double[] emissConsts, double[] absorbConsts,
            double[] convAreaM, double[] convTempM, double[] convCoeffM, double[] sunAreaM, double[] bodyAreaM,
            double[] tIntF, double[] tSkinF, double[] tExpF, float[] dragCoeffs, UnityEngine.Quaternion[] quats, float[][] occ6)
        {
            int n = parts.Count;
            var extra = new (double, double, double, double, double, double, double, double, double, double, double)[n];
            var prevT = new double[n]; var prevSkinT = new double[n]; var prevUnexpT = new double[n];
            var expFlux = new double[n]; var unexpFlux = new double[n];

            double lerpDen = fp.CacheFullToCrossSectionLerpEnd - fp.CacheFullToCrossSectionLerpStart;
            double machLerpT = -fp.CacheFullConvectionAreaMin + (fp.Mach - fp.CacheFullToCrossSectionLerpStart) / lerpDen;
            double radScaled = fp.CacheRadiationFactor * 0.001;
            double bodyFluxRaw = fp.BodyEmissiveFlux + fp.BodyAlbedoFlux;
            double sunDotNvel = (fp.SunX * fp.NvelX + fp.SunY * fp.NvelY + fp.SunZ * fp.NvelZ);
            float negUpDotNvel = fp.NegUpX * fp.NvelX + fp.NegUpY * fp.NvelY + fp.NegUpZ * fp.NvelZ;
            var sunV = new UnityEngine.Vector3(fp.SunX, fp.SunY, fp.SunZ);
            var negUpV = new UnityEngine.Vector3(fp.NegUpX, fp.NegUpY, fp.NegUpZ);

            for (int i = n - 1; i >= 0; i--)
            {
                RefPartData p = parts[i];
                if (p.SkinUnexposedTemperature < fp.CacheSpaceTemperature) p.SkinUnexposedTemperature = p.SkinTemperature;
                double radC = Math.Max(p.RadiativeArea, 0.001);
                double radRecip = radC == 0.0 ? 1.0 : 1.0 / radC;

                bool isConvExp = false;
                double newFrac = 1.0, convArea = 0.0;
                if (!p.Shielded && atmDensities[i] > 0.0)
                {
                    double t = Math.Max(0.0, Math.Min(1.0, machLerpT));
                    convArea = ((1.0 - t) * radC + t * exposedAreas[i]) * convAreaM[i];
                    double r = convArea * radRecip;
                    if (r >= 0.999 || double.IsNaN(r)) { newFrac = 1.0; isConvExp = true; }
                    else if (r > 0.001) { newFrac = r; isConvExp = true; }
                    else { newFrac = 0.0; }
                }

                if (isConvExp)
                {
                    if (!p.Exposed || newFrac == 1.0) { p.SkinUnexposedTemperature = p.SkinTemperature; p.Exposed = true; }
                    p.SkinExposedMassMult = 1.0 / newFrac;
                    p.SkinUnexposedMassMult = newFrac < 1.0 ? 1.0 / (1.0 - newFrac) : 0.0;
                    if (p.SkinExposedAreaFrac != newFrac && p.SkinUnexposedTemperature != p.SkinTemperature && p.SkinExposedAreaFrac > 0.0 && p.SkinExposedAreaFrac < 1.0 && newFrac < 1.0)
                    {
                        double oldU = 1.0 - p.SkinExposedAreaFrac;
                        double eExp = p.SkinTemperature * p.SkinExposedAreaFrac * p.SkinThermalMass;
                        double eUnexp = p.SkinUnexposedTemperature * oldU * p.SkinThermalMass;
                        double df = newFrac - p.SkinExposedAreaFrac;
                        double tr = df > 0.0 ? (df / oldU) * eUnexp : (df / p.SkinExposedAreaFrac) * eExp;
                        p.SkinTemperature = (eExp + tr) * p.SkinExposedMassMult * p.SkinThermalMassRecip;
                        p.SkinUnexposedTemperature = (eUnexp - tr) * p.SkinUnexposedMassMult * p.SkinThermalMassRecip;
                    }
                    p.SkinExposedAreaFrac = newFrac;
                }
                else
                {
                    if (p.Exposed)
                    {
                        p.SkinTemperature = p.SkinExposedAreaFrac * p.SkinTemperature + (1.0 - p.SkinExposedAreaFrac) * p.SkinUnexposedTemperature;
                        p.SkinUnexposedTemperature = 0.0;
                    }
                    p.Exposed = false; p.SkinUnexposedMassMult = 0.0; convArea = 0.0; p.SkinExposedMassMult = 1.0; p.SkinExposedAreaFrac = 1.0;
                }
                double skinExpArea = p.Exposed ? p.SkinExposedAreaFrac * radC : 0.0;

                p.ConductionMult = fp.CacheConductionFactor * 10.0 * p.HeatConductivity;
                p.SkinSkinTransfer = p.SkinSkinConductionMult * fp.CacheSkinSkinConductionFactor * Math.Min(p.SkinExposedAreaFrac, 1.0 - p.SkinExposedAreaFrac) * 2.0 * Math.Sqrt(p.RadiativeArea);

                double postShockT = 0.0, finalCoeff = 0.0;
                if (convArea > 0.0)
                {
                    postShockT = (1.0 - convTempM[i]) * fp.AtmosphericTemperature + convTempM[i] * fp.ExternalTemperature;
                    finalCoeff = fp.ConvectiveCoefficient * convArea * 0.001 * heatConvConsts[i] * convCoeffM[i];
                    double pre = fp.PseudoReynolds * dragCoeffs[i];
                    if (pre > fp.CacheTurbulentConvectionStart)
                    {
                        if (pre > fp.CacheTurbulentConvectionEnd) finalCoeff *= fp.CacheTurbulentConvectionMult;
                        else
                        {
                            double lt = (pre - fp.CacheTurbulentConvectionStart) * fp.PseudoReLerpTimeMult;
                            finalCoeff *= (1.0 - lt) * 1.0 + lt * fp.CacheTurbulentConvectionMult;
                        }
                    }
                    finalCoeff = Math.Min(finalCoeff, p.SkinThermalMass * p.SkinExposedAreaFrac);
                }

                double emissS = emissConsts[i] * radScaled;
                double absorbS = absorbConsts[i] * radScaled;
                double unexpArea = p.RadiativeArea * (1.0 - p.SkinExposedAreaFrac);
                double brtU = fp.BackgroundRadiationTemp;
                double bt = Math.Max(0.0, Math.Min(1.0, convTempM[i]));
                double brtE = (1.0 - bt) * fp.BackgroundRadiationTemp + bt * fp.BackgroundRadiationTempExposed;
                expFlux[i] = 0.0; unexpFlux[i] = 0.0;

                if (!p.Shielded)
                {
                    if (fp.DirectSunlight != 0)
                    {
                        double sa = PureCubeAreaDir(PureQuatInvMulVec(quats[i].x, quats[i].y, quats[i].z, quats[i].w, sunV), occ6[i]) * sunAreaM[i];
                        if (sa > 0.0)
                        {
                            double sf = absorbS * fp.SolarFlux;
                            if (p.Exposed)
                            {
                                double f = (sunDotNvel + 1.0) * 0.5;
                                double ea = Math.Min(sa, skinExpArea * f);
                                double ua = Math.Min(sa - ea, unexpArea * (1.0 - f));
                                expFlux[i] += sf * ea; unexpFlux[i] += sf * ua;
                            }
                            else expFlux[i] += sf * sa;
                        }
                    }
                    if (bodyFluxRaw > 0.0)
                    {
                        double ba = PureCubeAreaDir(PureQuatInvMulVec(quats[i].x, quats[i].y, quats[i].z, quats[i].w, negUpV), occ6[i]) * bodyAreaM[i];
                        if (ba > 0.0)
                        {
                            double dt = Math.Max(0.0, Math.Min(1.0, fp.DensityThermalLerp));
                            double bf = (dt * bodyFluxRaw) * absorbS;
                            if (p.Exposed)
                            {
                                double f = ((negUpDotNvel + 1.0f) * 0.5f);
                                double ea = Math.Min(ba, skinExpArea * f);
                                double ua = Math.Min(ba - ea, unexpArea * (1.0 - f));
                                expFlux[i] += bf * ea; unexpFlux[i] += bf * ua;
                            }
                            else expFlux[i] += bf * ba;
                        }
                    }
                }

                extra[i] = (tIntF[i] * fp.FTimeSinceThermoRecip, tSkinF[i] * fp.FTimeSinceThermoRecip, tExpF[i] * fp.FTimeSinceThermoRecip,
                    convArea, postShockT, finalCoeff, brtE, brtU, emissS, expFlux[i], unexpFlux[i]);
            }

            var tp = new NativeConduction.ThermalPassParams
            {
                ShieldedConductionFactor = fp.ShieldedConductionFactor,
                SkinInternalConductionFactor = fp.SkinInternalConductionFactor,
                CacheSkinSkinConductionFactor = fp.CacheSkinSkinConductionFactor,
                ThermalConvergenceFactor = fp.ThermalConvergenceFactor,
                TimeFactor = fp.TimeFactor,
                CacheStefanBoltzmanConstant = fp.CacheStefanBoltzmanConstant,
                CacheSpaceTemperature = fp.CacheSpaceTemperature,
                ConductionEnabled = fp.ConductionEnabled,
                ConvectionEnabled = fp.ConvectionEnabled,
                RadiationEnabled = fp.RadiationEnabled
            };

            uint numPasses = fp.DoRk2 != 0 ? Math.Max(1u, fp.Passes) : 1u;
            for (uint pass = 0; pass < numPasses; pass++)
            {
                EvalThermalPassReference(parts, extra, prevT, prevSkinT, prevUnexpT, expFlux, unexpFlux, false, ref tp);
                if (fp.DoRk2 != 0)
                {
                    EvalThermalPassReference(parts, extra, prevT, prevSkinT, prevUnexpT, expFlux, unexpFlux, true, ref tp);
                }
            }
        }

        private static void BenchmarkThermoFull(int partCount, int iterations)
        {
            var rng = new Random(5151 + partCount);
            List<RefPartData> stockParts = BuildRandomThermalVessel(rng, partCount);
            var fp = new NativeConduction.ThermalFullParams
            {
                ShieldedConductionFactor = 0.01, SkinInternalConductionFactor = 0.25, CacheSkinSkinConductionFactor = 0.001,
                ThermalConvergenceFactor = 1.0, CacheStefanBoltzmanConstant = 5.670373e-8, CacheSpaceTemperature = 4.0,
                FTimeSinceThermo = 0.02, FTimeSinceThermoRecip = 50.0, CacheConductionFactor = 0.02, CacheRadiationFactor = 1.0,
                CacheFullConvectionAreaMin = 0.1, CacheFullToCrossSectionLerpStart = 1.5, CacheFullToCrossSectionLerpEnd = 4.0,
                Mach = 2.5, AtmosphericTemperature = 250.0, ExternalTemperature = 1000.0, ConvectiveCoefficient = 20.0,
                PseudoReynolds = 4000.0, CacheTurbulentConvectionStart = 2000.0, CacheTurbulentConvectionEnd = 8000.0,
                CacheTurbulentConvectionMult = 2.0, PseudoReLerpTimeMult = 1.0 / 6000.0,
                BodyEmissiveFlux = 100.0, BodyAlbedoFlux = 80.0, BackgroundRadiationTemp = 4.0, BackgroundRadiationTempExposed = 300.0,
                SolarFlux = 1360.0, DensityThermalLerp = 0.5, TimeFactor = 0.02,
                SunX = 1f, NegUpY = -1f, NvelY = 1f, Passes = 1, ConductionEnabled = 1, ConvectionEnabled = 1, RadiationEnabled = 1, DirectSunlight = 1, DoRk2 = 1
            };

            var rustIn = new NativeConduction.ThermalFullPartInput[partCount];
            var rustOut = new NativeConduction.ThermalFullPartOutput[partCount];
            var edgeList = new List<NativeConduction.ThermalEdge>(partCount * 2);
            var ea = new double[partCount]; var ad = new double[partCount]; var hc = new double[partCount];
            var ec = new double[partCount]; var ac = new double[partCount]; var cam = new double[partCount];
            var ctm = new double[partCount]; var ccm = new double[partCount]; var sam = new double[partCount];
            var bam = new double[partCount]; var tif = new double[partCount]; var tsf = new double[partCount];
            var tef = new double[partCount]; var dc = new float[partCount]; var qs = new UnityEngine.Quaternion[partCount];
            var occ6 = new float[partCount][];
            int ep = 0;
            for (int i = 0; i < partCount; i++)
            {
                RefPartData sp = stockParts[i];
                ea[i] = sp.RadiativeArea * 0.5; ad[i] = 0.2; hc[i] = 1.0; ec[i] = 0.85; ac[i] = 0.75;
                cam[i] = 1.0; ctm[i] = 1.0; ccm[i] = 1.0; sam[i] = 1.0; bam[i] = 1.0;
                dc[i] = 1.0f; qs[i] = new UnityEngine.Quaternion(0f, 0f, 0f, 1f);
                occ6[i] = new[] { 1f, 1f, 1f, 1f, 1f, 1f };
                rustIn[i] = new NativeConduction.ThermalFullPartInput
                {
                    Temperature = sp.Temperature, SkinTemperature = sp.SkinTemperature, SkinUnexposedTemperature = sp.SkinUnexposedTemperature,
                    ThermalMass = sp.ThermalMass, ThermalMassRecip = sp.ThermalMassRecip, SkinThermalMass = sp.SkinThermalMass, SkinThermalMassRecip = sp.SkinThermalMassRecip,
                    RadiativeArea = sp.RadiativeArea, ExposedArea = ea[i], AtmDensity = ad[i], HeatConductivity = sp.HeatConductivity,
                    HeatConvectiveConstant = 1.0, EmissiveConstant = 0.85, AbsorptiveConstant = 0.75,
                    SkinExposedAreaFrac = sp.SkinExposedAreaFrac, SkinExposedArea = ea[i], SkinExposedMassMult = sp.SkinExposedMassMult, SkinUnexposedMassMult = sp.SkinUnexposedMassMult,
                    SkinInternalConductionMult = sp.SkinInternalConductionMult, SkinSkinConductionMult = sp.SkinSkinConductionMult,
                    ConvectionAreaMultiplier = 1.0, ConvectionTempMultiplier = 1.0, ConvectionCoeffMultiplier = 1.0, SunAreaMultiplier = 1.0, BodyAreaMultiplier = 1.0,
                    DragCoeff = 1f, Qw = 1f, AreaOcc0 = 1f, AreaOcc1 = 1f, AreaOcc2 = 1f, AreaOcc3 = 1f, AreaOcc4 = 1f, AreaOcc5 = 1f,
                    EdgeStart = (uint)ep, EdgeCount = (uint)sp.Links.Count, Exposed = sp.Exposed ? (byte)1 : (byte)0, Shielded = sp.Shielded ? (byte)1 : (byte)0
                };
                for (int e = 0; e < sp.Links.Count; e++)
                {
                    edgeList.Add(new NativeConduction.ThermalEdge { Target = (uint)sp.Links[e].Remote.Index, ContactArea = sp.Links[e].ContactArea, ContactAreaSqrt = sp.Links[e].ContactAreaSqrt });
                    ep++;
                }
            }
            var edges = edgeList.ToArray();

            EvalThermoFullReference(stockParts, ref fp, ea, ad, hc, ec, ac, cam, ctm, ccm, sam, bam, tif, tsf, tef, dc, qs, occ6);
            NativeConduction.SolveThermalFullStep(ref fp, rustIn, partCount, edges, edges.Length, rustOut);

            var swCs = Stopwatch.StartNew();
            for (int k = 0; k < iterations; k++)
                EvalThermoFullReference(stockParts, ref fp, ea, ad, hc, ec, ac, cam, ctm, ccm, sam, bam, tif, tsf, tef, dc, qs, occ6);
            swCs.Stop();

            var swRs = Stopwatch.StartNew();
            for (int k = 0; k < iterations; k++)
                NativeConduction.SolveThermalFullStep(ref fp, rustIn, partCount, edges, edges.Length, rustOut);
            swRs.Stop();

            Console.WriteLine($"ThermoFull bench ({partCount} parts x {iterations:N0}): C#={swCs.Elapsed.TotalMilliseconds:F2} ms vs Rust={swRs.Elapsed.TotalMilliseconds:F2} ms ({swCs.Elapsed.TotalMilliseconds / swRs.Elapsed.TotalMilliseconds:F2}x)");
        }

        // ==================== Stage 12: VesselPrecalculate.CalculatePhysicsStats ====================

        private static UnityEngine.Quaternion PureNormQ(UnityEngine.Quaternion q)
        {
            float m = (float)Math.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            return m > 0f ? new UnityEngine.Quaternion(q.x / m, q.y / m, q.z / m, q.w / m) : UnityEngine.Quaternion.identity;
        }

        private static UnityEngine.Quaternion PureInvQ(UnityEngine.Quaternion q)
        {
            float m2 = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            if (m2 <= 0f) return UnityEngine.Quaternion.identity;
            float inv = 1f / m2;
            return new UnityEngine.Quaternion(-q.x * inv, -q.y * inv, -q.z * inv, q.w * inv);
        }

        private static UnityEngine.QuaternionD PureInvQD(UnityEngine.QuaternionD q)
        {
            double m2 = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            if (m2 <= 0.0) return UnityEngine.QuaternionD.identity;
            double inv = 1.0 / m2;
            return new UnityEngine.QuaternionD(-q.x * inv, -q.y * inv, -q.z * inv, q.w * inv);
        }

        private static UnityEngine.Matrix4x4 PureRotMat(UnityEngine.Quaternion q)
        {
            float x = q.x * 2f, y = q.y * 2f, z = q.z * 2f;
            float xx = q.x * x, yy = q.y * y, zz = q.z * z;
            float xy = q.x * y, xz = q.x * z, yz = q.y * z;
            float wx = q.w * x, wy = q.w * y, wz = q.w * z;
            var m = UnityEngine.Matrix4x4.identity;
            m.m00 = 1f - (yy + zz); m.m01 = xy - wz; m.m02 = xz + wy;
            m.m10 = xy + wz; m.m11 = 1f - (xx + zz); m.m12 = yz - wx;
            m.m20 = xz - wy; m.m21 = yz + wx; m.m22 = 1f - (xx + yy);
            return m;
        }

        private static NativeVesselStats.VesselPhysOutput EvalVesselStatsReference(
            ref NativeVesselStats.VesselPhysParams p,
            NativeVesselStats.VesselPhysPartInput[] parts,
            int count)
        {
            var o = new NativeVesselStats.VesselPhysOutput();
            if (count <= 0) return o;
            var refQ = new UnityEngine.QuaternionD(p.RefRotX, p.RefRotY, p.RefRotZ, p.RefRotW);
            var invRefD = PureInvQD(refQ);
            double totalMass = 0.0;
            Vector3d comSum = Vector3d.zero, velSum = Vector3d.zero, angSum = Vector3d.zero;
            for (int i = count - 1; i >= 0; i--)
            {
                double m = parts[i].PhysicsMass;
                totalMass += m;
                comSum += new Vector3d(parts[i].WcomX, parts[i].WcomY, parts[i].WcomZ) * m;
                velSum += new Vector3d(parts[i].VelX, parts[i].VelY, parts[i].VelZ) * m;
                angSum += (invRefD * new Vector3d(parts[i].AngVelX, parts[i].AngVelY, parts[i].AngVelZ)) * m;
            }
            if (totalMass <= 0.0) return o;
            double invM = 1.0 / totalMass;
            Vector3d comD = comSum * invM;
            Vector3d rbVelD = velSum * invM;
            Vector3d velD = rbVelD + new Vector3d(p.FrameVelX, p.FrameVelY, p.FrameVelZ);
            Vector3d angVelD = angSum * invM;
            o.HasMass = 1;
            o.TotalMass = totalMass;
            o.ComDX = comD.x; o.ComDY = comD.y; o.ComDZ = comD.z;
            o.RbVelDX = rbVelD.x; o.RbVelDY = rbVelD.y; o.RbVelDZ = rbVelD.z;
            o.VelDX = velD.x; o.VelDY = velD.y; o.VelDZ = velD.z;
            o.AngVelDX = angVelD.x; o.AngVelDY = angVelD.y; o.AngVelDZ = angVelD.z;

            if (angVelD != Vector3d.zero || p.Packed == 0)
            {
                var invRefF = new UnityEngine.Quaternion((float)invRefD.x, (float)invRefD.y, (float)invRefD.z, (float)invRefD.w);
                UnityEngine.Matrix4x4 moiMat = UnityEngine.Matrix4x4.zero;
                UnityEngine.Matrix4x4 diagMat = UnityEngine.Matrix4x4.identity;
                UnityEngine.Matrix4x4 offMat = UnityEngine.Matrix4x4.identity;
                UnityEngine.Matrix4x4 outerMat = UnityEngine.Matrix4x4.identity;
                for (int i = 0; i < count; i++)
                {
                    var partQ = new UnityEngine.Quaternion(parts[i].PartRotX, parts[i].PartRotY, parts[i].PartRotZ, parts[i].PartRotW);
                    var inQ = new UnityEngine.Quaternion(parts[i].InertiaRotX, parts[i].InertiaRotY, parts[i].InertiaRotZ, parts[i].InertiaRotW);
                    var q = PureNormQ(invRefF * partQ * inQ);
                    var qInv = PureInvQ(q);
                    diagMat.m00 = parts[i].InertiaX; diagMat.m11 = parts[i].InertiaY; diagMat.m22 = parts[i].InertiaZ;
                    var prod = PureRotMat(q) * diagMat * PureRotMat(qInv);
                    KSPUtil.Add(ref moiMat, ref prod);

                    Vector3d diffD = new Vector3d(parts[i].RbPosX, parts[i].RbPosY, parts[i].RbPosZ) - comD;
                    var d = invRefF * new UnityEngine.Vector3((float)diffD.x, (float)diffD.y, (float)diffD.z);
                    KSPUtil.ToDiagonalMatrix2(parts[i].RbMass * d.sqrMagnitude, ref offMat);
                    KSPUtil.Add(ref moiMat, ref offMat);
                    KSPUtil.OuterProduct2(d, -parts[i].RbMass * d, ref outerMat);
                    KSPUtil.Add(ref moiMat, ref outerMat);
                }
                o.HasMoi = 1;
                o.MoiX = moiMat.m00; o.MoiY = moiMat.m11; o.MoiZ = moiMat.m22;
                o.AngMomX = (float)(o.MoiX * angVelD.x);
                o.AngMomY = (float)(o.MoiY * angVelD.y);
                o.AngMomZ = (float)(o.MoiZ * angVelD.z);
            }
            return o;
        }

        private static int RunVesselStatsSuite()
        {
            Console.WriteLine();
            Console.WriteLine("=== VesselStats Parity & Benchmark ===");
            var rng = new Random(121212);
            const int vessels = 500;
            int mismatches = 0;
            double maxRelErr = 0.0;
            var parts = new NativeVesselStats.VesselPhysPartInput[150];

            for (int v = 0; v < vessels; v++)
            {
                int n = 1 + rng.Next(150);
                var rq = PureNormQ(new UnityEngine.Quaternion((float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1)));
                var p = new NativeVesselStats.VesselPhysParams
                {
                    RefRotX = rq.x, RefRotY = rq.y, RefRotZ = rq.z, RefRotW = rq.w,
                    FrameVelX = (rng.NextDouble() - 0.5) * 2000, FrameVelY = (rng.NextDouble() - 0.5) * 2000, FrameVelZ = (rng.NextDouble() - 0.5) * 2000,
                    Packed = (byte)(v % 5 == 0 ? 1 : 0)
                };
                bool zeroAng = v % 10 == 0;
                for (int i = 0; i < n; i++)
                {
                    var pq = PureNormQ(new UnityEngine.Quaternion((float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1)));
                    var iq = PureNormQ(new UnityEngine.Quaternion((float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1)));
                    double m = 0.1 + rng.NextDouble() * 15.0;
                    parts[i] = new NativeVesselStats.VesselPhysPartInput
                    {
                        PhysicsMass = m, RbMass = (float)m,
                        WcomX = (float)((rng.NextDouble() - 0.5) * 40), WcomY = (float)((rng.NextDouble() - 0.5) * 40), WcomZ = (float)((rng.NextDouble() - 0.5) * 40),
                        VelX = (float)((rng.NextDouble() - 0.5) * 50), VelY = (float)((rng.NextDouble() - 0.5) * 50), VelZ = (float)((rng.NextDouble() - 0.5) * 50),
                        AngVelX = zeroAng ? 0f : (float)((rng.NextDouble() - 0.5) * 2), AngVelY = zeroAng ? 0f : (float)((rng.NextDouble() - 0.5) * 2), AngVelZ = zeroAng ? 0f : (float)((rng.NextDouble() - 0.5) * 2),
                        RbPosX = (float)((rng.NextDouble() - 0.5) * 40), RbPosY = (float)((rng.NextDouble() - 0.5) * 40), RbPosZ = (float)((rng.NextDouble() - 0.5) * 40),
                        PartRotX = pq.x, PartRotY = pq.y, PartRotZ = pq.z, PartRotW = pq.w,
                        InertiaX = (float)(0.2 + rng.NextDouble() * 20), InertiaY = (float)(0.2 + rng.NextDouble() * 20), InertiaZ = (float)(0.2 + rng.NextDouble() * 20),
                        InertiaRotX = iq.x, InertiaRotY = iq.y, InertiaRotZ = iq.z, InertiaRotW = iq.w
                    };
                }
                var stock = EvalVesselStatsReference(ref p, parts, n);
                NativeVesselStats.Compute(ref p, parts, n, out var rust);
                void Check(double a, double b, double tol)
                {
                    double err = Math.Abs(a - b) / Math.Max(1.0, Math.Abs(a));
                    if (err > maxRelErr) maxRelErr = err;
                    if (err > tol || double.IsNaN(a) != double.IsNaN(b)) mismatches++;
                }
                Check(stock.TotalMass, rust.TotalMass, 1e-12);
                Check(stock.ComDX, rust.ComDX, 1e-12); Check(stock.ComDY, rust.ComDY, 1e-12); Check(stock.ComDZ, rust.ComDZ, 1e-12);
                Check(stock.VelDX, rust.VelDX, 1e-12); Check(stock.AngVelDX, rust.AngVelDX, 1e-12);
                if (stock.HasMoi != rust.HasMoi) mismatches++;
                if (stock.HasMoi != 0)
                {
                    Check(stock.MoiX, rust.MoiX, 1e-4); Check(stock.MoiY, rust.MoiY, 1e-4); Check(stock.MoiZ, rust.MoiZ, 1e-4);
                    Check(stock.AngMomX, rust.AngMomX, 1e-4); Check(stock.AngMomY, rust.AngMomY, 1e-4); Check(stock.AngMomZ, rust.AngMomZ, 1e-4);
                }
            }
            Console.WriteLine($"VesselStats parity: {vessels} vessels, mismatches={mismatches}, max rel err={maxRelErr:E3}");
            if (mismatches > 0) return 1;

            const int benchParts = 100, iters = 20000;
            var bp = new NativeVesselStats.VesselPhysParams { RefRotW = 1.0, FrameVelX = 100.0 };
            for (int i = 0; i < benchParts; i++)
            {
                parts[i] = new NativeVesselStats.VesselPhysPartInput
                {
                    PhysicsMass = 2.0, RbMass = 2.0f, WcomX = i * 0.2f, RbPosX = i * 0.2f,
                    PartRotW = 1f, InertiaX = 1f, InertiaY = 2f, InertiaZ = 3f, InertiaRotW = 1f, AngVelY = 0.1f
                };
            }
            EvalVesselStatsReference(ref bp, parts, benchParts);
            NativeVesselStats.Compute(ref bp, parts, benchParts, out _);
            var swCs = Stopwatch.StartNew();
            for (int k = 0; k < iters; k++) EvalVesselStatsReference(ref bp, parts, benchParts);
            swCs.Stop();
            var swRs = Stopwatch.StartNew();
            for (int k = 0; k < iters; k++) NativeVesselStats.Compute(ref bp, parts, benchParts, out _);
            swRs.Stop();
            Console.WriteLine($"VesselStats bench ({benchParts} parts x {iters:N0}): C#={swCs.Elapsed.TotalMilliseconds:F2} ms vs Rust={swRs.Elapsed.TotalMilliseconds:F2} ms ({swCs.Elapsed.TotalMilliseconds / swRs.Elapsed.TotalMilliseconds:F2}x)");
            return 0;
        }

        // ==================== Stage 13: Orbit.UpdateFromFixedVectors ====================

        private static NativeOrbit.OrbitFixedVecOutput EvalOrbitFixedVecReference(ref NativeOrbit.OrbitFixedVecInput inp)
        {
            const double Rad2Deg = 57.2957795130823;
            const double Tau = Math.PI * 2.0;
            var pos = new Vector3d(inp.PosX, inp.PosY, inp.PosZ);
            var vel = new Vector3d(inp.VelX, inp.VelY, inp.VelZ);
            double mu = inp.GravParameter;
            Vector3d h = Vector3d.Cross(pos, vel);
            double hSqr = h.sqrMagnitude;
            Vector3d frameX, frameY, frameZ = Vector3d.zero, an;
            double inc;
            if (hSqr.Equals(0.0))
            {
                inc = Math.Acos(pos.z / pos.magnitude) * Rad2Deg;
                an = Vector3d.Cross(pos, Vector3d.forward);
            }
            else
            {
                an = Vector3d.Cross(Vector3d.forward, h);
                frameZ = h / h.magnitude;
                inc = UtilMath.AngleBetween(frameZ, Vector3d.forward) * Rad2Deg;
            }
            if (an.sqrMagnitude.Equals(0.0)) an = Vector3d.right;
            double lan = (Math.Atan2(an.y, an.x) * Rad2Deg + 360.0) % 360.0;
            Vector3d eccVec = (vel.sqrMagnitude / mu - 1.0 / pos.magnitude) * pos - (Vector3d.Dot(pos, vel) * vel) / mu;
            double ecc = eccVec.magnitude;
            double energy = vel.sqrMagnitude / 2.0 - mu / pos.magnitude;
            double sma = ecc < 1.0 ? -mu / (2.0 * energy) : -(hSqr / mu) / (eccVec.sqrMagnitude - 1.0);
            double aop;
            if (ecc.Equals(0.0)) { frameX = an.normalized; aop = 0.0; }
            else
            {
                frameX = eccVec.normalized;
                aop = UtilMath.AngleBetween(an, frameX);
                if (Vector3d.Dot(Vector3d.Cross(an, frameX), h) < 0.0) aop = Tau - aop;
            }
            if (hSqr.Equals(0.0)) { frameY = an.normalized; frameZ = Vector3d.Cross(frameX, frameY); }
            else frameY = Vector3d.Cross(frameZ, frameX);
            aop *= Rad2Deg;
            double absA = Math.Abs(sma);
            double n = Math.Sqrt(mu / (absA * absA * absA));
            double ta = Math.Atan2(Vector3d.Dot(pos, frameY), Vector3d.Dot(pos, frameX));
            double cosH = Math.Cos(ta / 2.0), sinH = Math.Sin(ta / 2.0);
            double ea;
            if (ecc < 1.0) ea = 2.0 * Math.Atan2(Math.Sqrt(1.0 - ecc) * sinH, Math.Sqrt(1.0 + ecc) * cosH);
            else
            {
                double x = Math.Sqrt((ecc - 1.0) / (ecc + 1.0)) * sinH / cosH;
                ea = x >= 1.0 ? double.PositiveInfinity : (x <= -1.0 ? double.NegativeInfinity : Math.Log((1.0 + x) / (1.0 - x)));
            }
            double ma = ecc < 1.0 ? ((ea - ecc * Math.Sin(ea)) % Tau + Tau) % Tau : (double.IsInfinity(ea) ? ea : ecc * Math.Sinh(ea) - ea);
            double obt = ma / n;
            double period, pct, tPe, tAp;
            if (ecc < 1.0)
            {
                period = Tau / n;
                pct = (ma / Tau + 1.0) % 1.0;
                tPe = (period - obt) % period;
                tAp = tPe - period / 2.0;
                if (tAp < 0.0) tAp += period;
            }
            else { period = double.PositiveInfinity; pct = 0.0; tPe = -obt; tAp = double.PositiveInfinity; }
            double radius = pos.magnitude;
            var zx = new Vector3d(inp.ZupXx, inp.ZupXy, inp.ZupXz);
            var zy = new Vector3d(inp.ZupYx, inp.ZupYy, inp.ZupYz);
            var zz = new Vector3d(inp.ZupZx, inp.ZupZy, inp.ZupZz);
            return new NativeOrbit.OrbitFixedVecOutput
            {
                HLocalX = Vector3d.Dot(h, zx), HLocalY = Vector3d.Dot(h, zy), HLocalZ = Vector3d.Dot(h, zz),
                AnX = an.x, AnY = an.y, AnZ = an.z,
                EccVecX = eccVec.x, EccVecY = eccVec.y, EccVecZ = eccVec.z,
                FrameXx = frameX.x, FrameXy = frameX.y, FrameXz = frameX.z,
                FrameYx = frameY.x, FrameYy = frameY.y, FrameYz = frameY.z,
                FrameZx = frameZ.x, FrameZy = frameZ.y, FrameZz = frameZ.z,
                PosX = Vector3d.Dot(pos, zx), PosY = Vector3d.Dot(pos, zy), PosZ = Vector3d.Dot(pos, zz),
                VelX = Vector3d.Dot(vel, zx), VelY = Vector3d.Dot(vel, zy), VelZ = Vector3d.Dot(vel, zz),
                Inclination = inc, Lan = lan, Eccentricity = ecc, OrbitalEnergy = energy, SemiMajorAxis = sma,
                ArgumentOfPeriapsis = aop, MeanMotion = n, TrueAnomaly = ta, EccentricAnomaly = ea, MeanAnomaly = ma,
                Obt = obt, Period = period, OrbitPercent = pct, TimeToPe = tPe, TimeToAp = tAp,
                Radius = radius, Altitude = radius - inp.BodyRadius
            };
        }

        private static int RunOrbitFixedVecSuite()
        {
            Console.WriteLine();
            Console.WriteLine("=== OrbitFixedVec Parity & Benchmark ===");
            var rng = new Random(131313);
            const int cases = 50000;
            const double mu = 3.5316e12;
            int mismatches = 0;
            double maxRelErr = 0.0;
            var inp = new NativeOrbit.OrbitFixedVecInput
            {
                GravParameter = mu, BodyRadius = 600000.0, Ut = 1000.0,
                ZupXx = 1.0, ZupYy = 1.0, ZupZz = 1.0
            };

            for (int i = 0; i < cases; i++)
            {
                if (i % 100 == 0)
                {
                    double r = 700000.0 + rng.NextDouble() * 500000.0;
                    inp.PosX = r; inp.PosY = 0.0; inp.PosZ = 0.0;
                    inp.VelX = 0.0; inp.VelY = Math.Sqrt(mu / r); inp.VelZ = 0.0;
                }
                else if (i % 100 == 1)
                {
                    inp.PosX = 800000.0; inp.PosY = 200000.0; inp.PosZ = 100000.0;
                    inp.VelX = 800.0; inp.VelY = 200.0; inp.VelZ = 100.0;
                }
                else
                {
                    double r = 700000.0 + rng.NextDouble() * 4000000.0;
                    double th = rng.NextDouble() * Math.PI * 2.0, ph = (rng.NextDouble() - 0.5) * Math.PI;
                    inp.PosX = r * Math.Cos(ph) * Math.Cos(th);
                    inp.PosY = r * Math.Cos(ph) * Math.Sin(th);
                    inp.PosZ = r * Math.Sin(ph);
                    double vScale = (i % 5 == 0) ? 4500.0 : 2400.0;
                    inp.VelX = (rng.NextDouble() - 0.5) * vScale;
                    inp.VelY = (rng.NextDouble() - 0.5) * vScale;
                    inp.VelZ = (rng.NextDouble() - 0.5) * vScale;
                }
                var stock = EvalOrbitFixedVecReference(ref inp);
                NativeOrbit.UpdateFromFixedVectors(ref inp, out var rust);
                void Check(string name, double a, double b)
                {
                    if (double.IsInfinity(a) && double.IsInfinity(b) && (a > 0) == (b > 0)) return;
                    double err = Math.Abs(a - b) / Math.Max(1.0, Math.Abs(a));
                    if (err > maxRelErr) maxRelErr = err;
                    if (err > 1e-9 || double.IsNaN(a) != double.IsNaN(b))
                    {
                        if (mismatches < 10) Console.WriteLine($"  mismatch[{i}] {name}: stock={a:R} rust={b:R} err={err:E3}");
                        mismatches++;
                    }
                }
                Check("Inc", stock.Inclination, rust.Inclination); Check("Lan", stock.Lan, rust.Lan);
                Check("Ecc", stock.Eccentricity, rust.Eccentricity); Check("Sma", stock.SemiMajorAxis, rust.SemiMajorAxis);
                Check("Aop", stock.ArgumentOfPeriapsis, rust.ArgumentOfPeriapsis); Check("N", stock.MeanMotion, rust.MeanMotion);
                Check("Ta", stock.TrueAnomaly, rust.TrueAnomaly); Check("Ea", stock.EccentricAnomaly, rust.EccentricAnomaly);
                Check("Ma", stock.MeanAnomaly, rust.MeanAnomaly); Check("Obt", stock.Obt, rust.Obt);
                Check("Period", stock.Period, rust.Period); Check("TPe", stock.TimeToPe, rust.TimeToPe); Check("TAp", stock.TimeToAp, rust.TimeToAp);
                Check("PosX", stock.PosX, rust.PosX); Check("VelX", stock.VelX, rust.VelX); Check("HLz", stock.HLocalZ, rust.HLocalZ);
            }
            Console.WriteLine($"OrbitFixedVec parity: {cases:N0} orbits, mismatches={mismatches}, max rel err={maxRelErr:E3}");
            if (mismatches > 0) return 1;

            const int iters = 200000;
            inp.PosX = 700000.0; inp.PosY = 150000.0; inp.PosZ = 80000.0;
            inp.VelX = -400.0; inp.VelY = 2300.0; inp.VelZ = 700.0;
            EvalOrbitFixedVecReference(ref inp);
            NativeOrbit.UpdateFromFixedVectors(ref inp, out _);
            var swCs = Stopwatch.StartNew();
            double sink = 0.0;
            for (int k = 0; k < iters; k++) sink += EvalOrbitFixedVecReference(ref inp).SemiMajorAxis;
            swCs.Stop();
            var swRs = Stopwatch.StartNew();
            for (int k = 0; k < iters; k++) { NativeOrbit.UpdateFromFixedVectors(ref inp, out var ro); sink += ro.SemiMajorAxis; }
            swRs.Stop();
            if (sink == 123456.789) Console.WriteLine(sink);
            Console.WriteLine($"OrbitFixedVec bench ({iters:N0} calls): C#={swCs.Elapsed.TotalMilliseconds:F2} ms vs Rust={swRs.Elapsed.TotalMilliseconds:F2} ms ({swCs.Elapsed.TotalMilliseconds / swRs.Elapsed.TotalMilliseconds:F2}x)");
            return 0;
        }

        // ==================== Stage 14: Batched UpdateAerodynamics + SetDrag ====================

        private static unsafe void EvalAeroIntegrateReference(
            ref NativeAeroStats.AeroIntegrateParams p,
            NativeAeroStats.AeroIntegratePartInput[] parts,
            int count,
            NativeAeroStats.AeroIntegratePartOutput[] outArr)
        {
            const double KpaToAtm = 0.00986923266716013;
            for (int i = 0; i < count; i++)
            {
                ref var pi = ref parts[i];
                var o = new NativeAeroStats.AeroIntegratePartOutput();
                bool cubesNone = (pi.Flags & NativeAeroStats.AeroInCubesNone) != 0;
                bool writeAng = (pi.Flags & NativeAeroStats.AeroInHasRb) != 0 && (pi.Flags & NativeAeroStats.AeroInAngDragByFi) != 0;
                if (writeAng) o.OutFlags |= NativeAeroStats.AeroOutWriteAngDrag;
                o.ExposedArea = !cubesNone ? pi.PrevExposedArea : pi.MaxDrag;
                float dvx = (float)(pi.RbVelX + p.FrameVelX), dvy = (float)(pi.RbVelY + p.FrameVelY), dvz = (float)(pi.RbVelZ + p.FrameVelZ);
                o.DragVecX = dvx; o.DragVecY = dvy; o.DragVecZ = dvz;
                float sqr = dvx * dvx + dvy * dvy + dvz * dvz;
                o.DragVecSqrMag = sqr;
                bool hasVel = sqr != 0f;
                if (hasVel)
                {
                    float mag = (float)Math.Sqrt(sqr);
                    o.DragVecMag = mag;
                    var dir = new UnityEngine.Vector3(dvx / mag, dvy / mag, dvz / mag);
                    o.DragVecDirX = dir.x; o.DragVecDirY = dir.y; o.DragVecDirZ = dir.z;
                    var loc = PureQuatInvMulVec(pi.PartRotX, pi.PartRotY, pi.PartRotZ, pi.PartRotW, dir);
                    o.DragVecDirLocalX = -loc.x; o.DragVecDirLocalY = -loc.y; o.DragVecDirLocalZ = -loc.z;
                }
                if ((pi.Flags & NativeAeroStats.AeroInShielded) != 0 || (pi.AtmDensity <= 0.0 && pi.SubmergedPortion <= 0.0))
                {
                    outArr[i] = o;
                    continue;
                }
                float areaDrag = 0f;
                if (!cubesNone)
                {
                    var sdir = new UnityEngine.Vector3(-o.DragVecDirLocalX, -o.DragVecDirLocalY, -o.DragVecDirLocalZ);
                    if ((pi.Flags & NativeAeroStats.AeroInRotateDragVec) != 0)
                    {
                        sdir = PureQuatInvMulVec(-pi.DragRotX, -pi.DragRotY, -pi.DragRotZ, pi.DragRotW, sdir);
                    }
                    var di = new NativeDragCube.DragInput { DirX = sdir.x, DirY = sdir.y, DirZ = sdir.z, Mach = p.Mach };
                    for (int f = 0; f < 6; f++)
                    {
                        di.AreaOccluded[f] = pi.AreaOccluded[f];
                        di.WeightedDrag[f] = pi.WeightedDrag[f];
                        di.WeightedDepth[f] = pi.WeightedDepth[f];
                    }
                    NativeDragCube.EvalSurface(pi.CurveSetId, ref di, out var cubeOut);
                    o.CubeDragVecX = sdir.x; o.CubeDragVecY = sdir.y; o.CubeDragVecZ = sdir.z;
                    o.CubeLiftX = cubeOut.LiftX; o.CubeLiftY = cubeOut.LiftY; o.CubeLiftZ = cubeOut.LiftZ;
                    o.CubeArea = cubeOut.Area; o.CubeAreaDrag = cubeOut.AreaDrag; o.CubeDepth = cubeOut.Depth;
                    o.CubeCrossSectionalArea = cubeOut.CrossSectionalArea; o.CubeExposedArea = cubeOut.ExposedArea;
                    o.CubeDragCoeff = cubeOut.DragCoeff; o.CubeTaperDot = cubeOut.TaperDot;
                    o.AerodynamicArea = cubeOut.Area;
                    areaDrag = cubeOut.AreaDrag;
                    o.OutFlags |= NativeAeroStats.AeroOutUpdatedCubeData;
                }
                else o.AerodynamicArea = pi.MaxDrag;

                bool sameRb = (pi.Flags & NativeAeroStats.AeroInSameRbAsActive) != 0;
                if (!(p.ApplyDrag != 0 && hasVel) || (!sameRb && p.ApplyDragNonPhys == 0)) { outArr[i] = o; continue; }

                double dryFrac = 1.0, angQ; bool sub = false;
                if (p.BodyOcean != 0 && pi.SubmergedPortion > 0.0)
                {
                    sub = true; o.OutFlags |= NativeAeroStats.AeroOutSubmerged;
                    if (pi.SubmergedPortion >= 1.0) { dryFrac = 0.0; o.SubmergedDynamicPressureKpa = p.OceanBaseKpa; angQ = p.OceanBaseKpa * p.BuoyancyWaterAngDrag * pi.WaterAngularDragMult; }
                    else { dryFrac = 1.0 - pi.SubmergedPortion; o.SubmergedDynamicPressureKpa = p.OceanBaseKpa; angQ = pi.StaticPressureAtm * dryFrac + pi.SubmergedPortion * p.OceanBaseKpa * p.BuoyancyWaterAngDrag * pi.WaterAngularDragMult; }
                }
                else { o.DynamicPressureKpa = pi.AtmDensity; angQ = pi.StaticPressureAtm; }
                double qf = 0.0005 * sqr;
                o.DynamicPressureKpa *= qf; o.SubmergedDynamicPressureKpa *= qf;
                if (writeAng)
                {
                    if (sub) { angQ += o.DynamicPressureKpa * KpaToAtm * dryFrac + o.SubmergedDynamicPressureKpa * KpaToAtm * p.BuoyancyWaterAngDrag * pi.WaterAngularDragMult * pi.SubmergedPortion; }
                    else angQ = o.DynamicPressureKpa * KpaToAtm;
                    if (angQ <= 0.0) angQ = 0.0;
                    o.FinalAngDrag = pi.AngularDrag * (float)angQ * p.AngDragMult;
                }
                if (pi.DragModel == 4 || (pi.DragModel == 0 && p.UseSpherical == 0 && !cubesNone))
                {
                    double dv = (areaDrag * p.DragCubeMult) * p.PseudoReDragMult;
                    if (!double.IsNaN(dv) && dv != 0.0) { o.DragScalar = (float)(o.DynamicPressureKpa * dv * dryFrac) * p.DragMult; o.OutFlags |= NativeAeroStats.AeroOutApplyDrag; }
                }
                else o.OutFlags |= NativeAeroStats.AeroOutNeedCalcDragFallback;
                if ((pi.Flags & NativeAeroStats.AeroInHasLiftModule) == 0 && (pi.Flags & NativeAeroStats.AeroInSkipBodyLift) == 0)
                {
                    double lq = sub ? (o.DynamicPressureKpa * dryFrac + o.SubmergedDynamicPressureKpa * pi.SubmergedLiftScalar * pi.SubmergedPortion) : o.DynamicPressureKpa;
                    o.BodyLiftScalar = (float)lq * pi.BodyLiftMult * p.BodyLiftMult * p.BodyLiftMachVal;
                    if (o.BodyLiftScalar != 0f && !cubesNone && (o.CubeLiftX != 0f || o.CubeLiftY != 0f || o.CubeLiftZ != 0f)) o.OutFlags |= NativeAeroStats.AeroOutApplyLift;
                }
                outArr[i] = o;
            }
        }

        private static unsafe int RunAeroIntegrateSuite()
        {
            Console.WriteLine();
            Console.WriteLine("=== AeroIntegrate Parity & Benchmark ===");
            var one = new[] { new NativeDragCube.NativeKeyframe { Time = 0f, Value = 1f } };
            uint setId = NativeDragCube.RegisterCurves(new[] { one, one, one, one, one, one, one, one });
            var rng = new Random(141414);
            const int vessels = 500, maxParts = 300;
            var parts = new NativeAeroStats.AeroIntegratePartInput[maxParts];
            var refOut = new NativeAeroStats.AeroIntegratePartOutput[maxParts];
            var rustOut = new NativeAeroStats.AeroIntegratePartOutput[maxParts];
            int mismatches = 0; double maxRelErr = 0.0;

            for (int v = 0; v < vessels; v++)
            {
                int n = 1 + rng.Next(maxParts);
                var p = new NativeAeroStats.AeroIntegrateParams
                {
                    FrameVelX = (rng.NextDouble() - 0.5) * 200, FrameVelY = (rng.NextDouble() - 0.5) * 200, FrameVelZ = (rng.NextDouble() - 0.5) * 200,
                    BuoyancyWaterAngDrag = 1.0, PseudoReDragMult = 1.0, OceanBaseKpa = 1000.0,
                    Mach = (float)(rng.NextDouble() * 4.0), DragMult = 1f, DragCubeMult = 1f, AngDragMult = 1f, BodyLiftMult = 1f, BodyLiftMachVal = 1f,
                    BodyOcean = 1, ApplyDrag = 1, ApplyDragNonPhys = 1
                };
                for (int i = 0; i < n; i++)
                {
                    var pq = PureNormQ(new UnityEngine.Quaternion((float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1)));
                    uint flags = NativeAeroStats.AeroInHasRb | NativeAeroStats.AeroInAngDragByFi | NativeAeroStats.AeroInSameRbAsActive;
                    if (i % 15 == 0) flags |= NativeAeroStats.AeroInCubesNone;
                    if (i % 19 == 0) flags |= NativeAeroStats.AeroInShielded;
                    if (i % 7 == 0) flags |= NativeAeroStats.AeroInRotateDragVec;
                    parts[i] = new NativeAeroStats.AeroIntegratePartInput
                    {
                        AtmDensity = (i % 11 == 0) ? 0.0 : rng.NextDouble() * 1.3,
                        StaticPressureAtm = rng.NextDouble(),
                        SubmergedPortion = (i % 9 == 0) ? rng.NextDouble() : 0.0,
                        SubmergedLiftScalar = 1.0,
                        RbVelX = (float)((rng.NextDouble() - 0.5) * 800), RbVelY = (float)((rng.NextDouble() - 0.5) * 800), RbVelZ = (float)((rng.NextDouble() - 0.5) * 800),
                        PartRotX = pq.x, PartRotY = pq.y, PartRotZ = pq.z, PartRotW = pq.w,
                        DragRotW = 1f, PrevExposedArea = 1.5f, MaxDrag = 0.2f, AngularDrag = 2f, WaterAngularDragMult = 1f, BodyLiftMult = 1f,
                        CurveSetId = setId, DragModel = 0, Flags = flags
                    };
                    for (int f = 0; f < 6; f++)
                    {
                        parts[i].AreaOccluded[f] = (float)(0.2 + rng.NextDouble() * 2.0);
                        parts[i].WeightedDrag[f] = (float)(0.1 + rng.NextDouble() * 0.9);
                        parts[i].WeightedDepth[f] = (float)(0.5 + rng.NextDouble() * 2.0);
                    }
                }
                EvalAeroIntegrateReference(ref p, parts, n, refOut);
                NativeAeroStats.IntegrateAeroBatch(ref p, parts, n, rustOut);
                for (int i = 0; i < n; i++)
                {
                    if (refOut[i].OutFlags != rustOut[i].OutFlags) mismatches++;
                    double err = Math.Abs(refOut[i].DragScalar - rustOut[i].DragScalar) / Math.Max(1.0, Math.Abs(refOut[i].DragScalar));
                    if (err > maxRelErr) maxRelErr = err;
                    if (err > 1e-5) mismatches++;
                }
            }
            Console.WriteLine($"AeroIntegrate parity: {vessels} vessels, mismatches={mismatches}, max rel err={maxRelErr:E3}");
            if (mismatches > 0) return 1;

            const int bp = 100, iters = 10000;
            var bpParams = new NativeAeroStats.AeroIntegrateParams { Mach = 1.2f, DragMult = 1f, DragCubeMult = 1f, AngDragMult = 1f, BodyLiftMult = 1f, BodyLiftMachVal = 1f, PseudoReDragMult = 1.0, ApplyDrag = 1 };
            EvalAeroIntegrateReference(ref bpParams, parts, bp, refOut);
            NativeAeroStats.IntegrateAeroBatch(ref bpParams, parts, bp, rustOut);
            var swCs = Stopwatch.StartNew();
            for (int k = 0; k < iters; k++) EvalAeroIntegrateReference(ref bpParams, parts, bp, refOut);
            swCs.Stop();
            var swRs = Stopwatch.StartNew();
            for (int k = 0; k < iters; k++) NativeAeroStats.IntegrateAeroBatch(ref bpParams, parts, bp, rustOut);
            swRs.Stop();
            Console.WriteLine($"AeroIntegrate bench ({bp} parts x {iters:N0}): C#={swCs.Elapsed.TotalMilliseconds:F2} ms vs Rust={swRs.Elapsed.TotalMilliseconds:F2} ms ({swCs.Elapsed.TotalMilliseconds / swRs.Elapsed.TotalMilliseconds:F2}x)");

            const int bpLarge = 300, itersLarge = 5000;
            EvalAeroIntegrateReference(ref bpParams, parts, bpLarge, refOut);
            NativeAeroStats.IntegrateAeroBatch(ref bpParams, parts, bpLarge, rustOut);
            swCs.Restart();
            for (int k = 0; k < itersLarge; k++) EvalAeroIntegrateReference(ref bpParams, parts, bpLarge, refOut);
            swCs.Stop();
            swRs.Restart();
            for (int k = 0; k < itersLarge; k++) NativeAeroStats.IntegrateAeroBatch(ref bpParams, parts, bpLarge, rustOut);
            swRs.Stop();
            Console.WriteLine($"AeroIntegrate multi-core bench ({bpLarge} parts x {itersLarge:N0}): C#={swCs.Elapsed.TotalMilliseconds:F2} ms vs Rust={swRs.Elapsed.TotalMilliseconds:F2} ms ({swCs.Elapsed.TotalMilliseconds / swRs.Elapsed.TotalMilliseconds:F2}x)");
            return 0;
        }

        private static int RunPqsNormalsSuite()
        {
            const int side = 16; // 16x16 verts = 256 verts, 450 tris (standard KSP PQ quad cacheRes=15)
            int vc = side * side;
            int tc = (side - 1) * (side - 1) * 2;
            var verts = new Vector3d[vc];
            var indices = new int[tc * 3];
            var refTri = new UnityEngine.Vector3[tc];
            var refVert = new UnityEngine.Vector3[vc];
            var rustTri = new UnityEngine.Vector3[tc];
            var rustVert = new UnityEngine.Vector3[vc];

            var rng = new Random(421337);
            for (int y = 0; y < side; y++)
            {
                for (int x = 0; x < side; x++)
                {
                    int i = y * side + x;
                    double h = 600000.0 + rng.NextDouble() * 4000.0;
                    verts[i] = new Vector3d(x * 120.0, y * 120.0, h);
                }
            }
            int ti = 0;
            for (int y = 0; y < side - 1; y++)
            {
                for (int x = 0; x < side - 1; x++)
                {
                    int v0 = y * side + x;
                    int v1 = v0 + 1;
                    int v2 = v0 + side;
                    int v3 = v2 + 1;
                    indices[ti++] = v0; indices[ti++] = v1; indices[ti++] = v3;
                    indices[ti++] = v0; indices[ti++] = v3; indices[ti++] = v2;
                }
            }

            void EvalManaged()
            {
                for (int t = 0; t < tc; t++)
                {
                    int b = t * 3;
                    int i0 = indices[b], i1 = indices[b + 1], i2 = indices[b + 2];
                    UnityEngine.Vector3 a = (UnityEngine.Vector3)(verts[i1] - verts[i0]);
                    UnityEngine.Vector3 c = (UnityEngine.Vector3)(verts[i2] - verts[i0]);
                    UnityEngine.Vector3 cr = new UnityEngine.Vector3(a.y * c.z - a.z * c.y, a.z * c.x - a.x * c.z, a.x * c.y - a.y * c.x);
                    refTri[t] = cr.normalized;
                }
                Array.Clear(refVert, 0, vc);
                for (int t = 0; t < tc; t++)
                {
                    int b = t * 3;
                    UnityEngine.Vector3 tn = refTri[t];
                    refVert[indices[b]] += tn;
                    refVert[indices[b + 1]] += tn;
                    refVert[indices[b + 2]] += tn;
                }
                for (int v = 0; v < vc; v++) refVert[v] = refVert[v].normalized;
            }

            EvalManaged();
            int rc = NativePqsNormals.BuildNormals(verts, vc, indices, tc, rustTri, rustVert);
            if (rc != 0)
            {
                Console.WriteLine($"PqsNormals Rust failed rc={rc}");
                return 1;
            }

            int mismatches = 0;
            float maxDiff = 0f;
            for (int v = 0; v < vc; v++)
            {
                float d = (refVert[v] - rustVert[v]).magnitude;
                if (d > maxDiff) maxDiff = d;
                if (d > 1e-5f) mismatches++;
            }
            Console.WriteLine($"PqsNormals parity ({vc} verts, {tc} tris): mismatches={mismatches}, maxDiff={maxDiff:E3}");
            if (mismatches > 0) return 1;

            const int iters = 20000;
            var swCs = Stopwatch.StartNew();
            for (int k = 0; k < iters; k++) EvalManaged();
            swCs.Stop();
            var swRs = Stopwatch.StartNew();
            for (int k = 0; k < iters; k++) NativePqsNormals.BuildNormals(verts, vc, indices, tc, rustTri, rustVert);
            swRs.Stop();
            Console.WriteLine($"PqsNormals bench ({tc} tris x {iters:N0}): C#={swCs.Elapsed.TotalMilliseconds:F2} ms vs Rust={swRs.Elapsed.TotalMilliseconds:F2} ms ({swCs.Elapsed.TotalMilliseconds / swRs.Elapsed.TotalMilliseconds:F2}x)");
            return 0;
        }
    }
}
