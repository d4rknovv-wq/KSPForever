using System.Runtime.InteropServices;

namespace KspRustAccel
{
    internal static unsafe class NativeOrbit
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct OrbitInput
        {
            public double Ut;
            public double Epoch;
            public double ObtAtEpoch;
            public double Period;
            public double MeanMotion;
            public double Eccentricity;
            public double SemiMajorAxis;
            public double GravParameter;
            public double BodyRadius;
            public double InitialRotation;
            public double RotPeriodRecip;
            public double DirectRotAngle;
            public double FrameXx;
            public double FrameXy;
            public double FrameXz;
            public double FrameYx;
            public double FrameYy;
            public double FrameYz;
            public double ZupXx;
            public double ZupXy;
            public double ZupXz;
            public double ZupYx;
            public double ZupYy;
            public double ZupYz;
            public double ZupZx;
            public double ZupZy;
            public double ZupZz;
            public byte InverseRotation;
            private byte _pad0, _pad1, _pad2, _pad3, _pad4, _pad5, _pad6;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct OrbitOutput
        {
            public double Obt;
            public double MeanAnomaly;
            public double EccentricAnomaly;
            public double TrueAnomaly;
            public double PosX;
            public double PosY;
            public double PosZ;
            public double VelX;
            public double VelY;
            public double VelZ;
            public double Radius;
            public double OrbitalSpeed;
            public double OrbitalEnergy;
            public double Altitude;
            public double OrbitPercent;
            public double TimeToPe;
            public double TimeToAp;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct OrbitFixedVecInput
        {
            public double PosX;
            public double PosY;
            public double PosZ;
            public double VelX;
            public double VelY;
            public double VelZ;
            public double GravParameter;
            public double BodyRadius;
            public double Ut;
            public double ZupXx;
            public double ZupXy;
            public double ZupXz;
            public double ZupYx;
            public double ZupYy;
            public double ZupYz;
            public double ZupZx;
            public double ZupZy;
            public double ZupZz;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct OrbitFixedVecOutput
        {
            public double HLocalX;
            public double HLocalY;
            public double HLocalZ;
            public double AnX;
            public double AnY;
            public double AnZ;
            public double EccVecX;
            public double EccVecY;
            public double EccVecZ;
            public double FrameXx;
            public double FrameXy;
            public double FrameXz;
            public double FrameYx;
            public double FrameYy;
            public double FrameYz;
            public double FrameZx;
            public double FrameZy;
            public double FrameZz;
            public double PosX;
            public double PosY;
            public double PosZ;
            public double VelX;
            public double VelY;
            public double VelZ;
            public double Inclination;
            public double Lan;
            public double Eccentricity;
            public double OrbitalEnergy;
            public double SemiMajorAxis;
            public double ArgumentOfPeriapsis;
            public double MeanMotion;
            public double TrueAnomaly;
            public double EccentricAnomaly;
            public double MeanAnomaly;
            public double Obt;
            public double Period;
            public double OrbitPercent;
            public double TimeToPe;
            public double TimeToAp;
            public double Radius;
            public double Altitude;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int OrbitUpdateFromUtFn(OrbitInput* input, OrbitOutput* output);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int OrbitUpdateFromFixedVectorsFn(OrbitFixedVecInput* input, OrbitFixedVecOutput* output);

        private static readonly object InitLock = new object();
        private static volatile bool _initialized;
        private static OrbitUpdateFromUtFn _updateFn;
        private static OrbitUpdateFromFixedVectorsFn _updateFixedFn;

        public static void EnsureLoaded()
        {
            if (_initialized) return;
            lock (InitLock)
            {
                if (_initialized) return;
                _updateFn = NativeConfigNode.LoadProc<OrbitUpdateFromUtFn>("ksp_orbit_update_from_ut");
                _updateFixedFn = NativeConfigNode.LoadProc<OrbitUpdateFromFixedVectorsFn>("ksp_orbit_update_from_fixed_vectors");
                _initialized = true;
            }
        }

        public static int UpdateFromUT(ref OrbitInput input, out OrbitOutput output)
        {
            EnsureLoaded();
            fixed (OrbitInput* pIn = &input)
            fixed (OrbitOutput* pOut = &output)
            {
                return _updateFn(pIn, pOut);
            }
        }

        public static int UpdateFromFixedVectors(ref OrbitFixedVecInput input, out OrbitFixedVecOutput output)
        {
            EnsureLoaded();
            fixed (OrbitFixedVecInput* pIn = &input)
            fixed (OrbitFixedVecOutput* pOut = &output)
            {
                return _updateFixedFn(pIn, pOut);
            }
        }
    }
}
