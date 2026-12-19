using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace KspRustAccel
{
    internal sealed class GfxUpscalerController : MonoBehaviour
    {
        public static GfxUpscalerController Instance { get; private set; }

        public GfxMode Mode { get; set; } = GfxMode.Taau;
        public GfxQuality Quality { get; set; } = GfxQuality.NativeAA;
        public float Sharpness { get; set; } = 0.50f;
        public GfxReflexMode ReflexMode { get; set; } = GfxReflexMode.On;
        public GfxFrameGenMode FrameGenMode { get; set; } = GfxFrameGenMode.Off;
        public GfxDlssPreset DlssPreset { get; set; } = GfxDlssPreset.PresetM;
        public GfxDlssgSubMode DlssgSubMode { get; set; } = GfxDlssgSubMode.On;
        public GfxDlssgPreset DlssgPreset { get; set; } = GfxDlssgPreset.PresetB;
        public int FgMultiplier { get; set; } = 2;

        public float SmoothedFps { get; private set; }
        public float SmoothedFrameMs { get; private set; }
        public int LastSrcWidth { get; private set; }
        public int LastSrcHeight { get; private set; }
        public int LastDstWidth { get; private set; }
        public int LastDstHeight { get; private set; }
        public string ActiveCameraName { get; private set; } = "-";
        public GfxStatus LastStatus { get; private set; }
        public GfxFgStatus LastFgStatus { get; private set; }

        private int _savedAntiAliasing = -1;
        private bool _pluginInitAttempted;
        private float _nextCameraScan;
        private float _nextStatusPoll;
        private KspCameraUpscalerHook _currentHook;
        private Camera _currentCamera;
        private bool _fgPausedByLoading;

        public static float GetRenderScale(GfxQuality q)
        {
            switch (q)
            {
                case GfxQuality.NativeAA: return 1.0f;
                case GfxQuality.UltraQuality: return 0.77f;
                case GfxQuality.Quality: return 0.67f;
                case GfxQuality.Balanced: return 0.59f;
                case GfxQuality.Performance: return 0.50f;
                default: return 1.0f;
            }
        }

        public static string GetQualityLabel(GfxQuality q)
        {
            switch (q)
            {
                case GfxQuality.NativeAA: return "Native AA (100%)";
                case GfxQuality.UltraQuality: return "Ultra Quality (77%)";
                case GfxQuality.Quality: return "Quality (67%)";
                case GfxQuality.Balanced: return "Balanced (59%)";
                case GfxQuality.Performance: return "Performance (50%)";
                default: return q.ToString();
            }
        }

        public void Initialize(AccelConfig cfg)
        {
            Instance = this;
            Mode = cfg.GfxMode;
            Quality = cfg.GfxQuality;
            Sharpness = Mathf.Clamp(cfg.GfxSharpness, 0f, 2f);
            ReflexMode = cfg.GfxReflex;
            FrameGenMode = cfg.GfxFrameGen;
            DlssPreset = cfg.GfxDlssPreset;
            DlssgSubMode = cfg.GfxDlssgMode;
            DlssgPreset = cfg.GfxDlssgPreset;
            FgMultiplier = Mathf.Clamp(cfg.GfxFgMultiplier, 2, 6);
        }

        public void ApplyReflexMode()
        {
            if (NativeGfx.IsAvailable)
            {
                if (FrameGenMode != GfxFrameGenMode.Off)
                {
                    if (ReflexMode == GfxReflexMode.Off) ReflexMode = GfxReflexMode.On;
                    NativeGfx.SetFrameGen(FrameGenMode, ReflexMode);
                }
                else
                {
                    NativeGfx.SetReflex(ReflexMode);
                }
            }
        }

        public int ApplyDlssgPreset()
        {
            if (NativeGfx.IsAvailable)
            {
                return NativeGfx.SetDlssgPreset(DlssgPreset);
            }
            return -1;
        }

        public void ApplyFrameGenMode()
        {
            if (NativeGfx.IsAvailable)
            {
                if (FrameGenMode != GfxFrameGenMode.Off && ReflexMode == GfxReflexMode.Off)
                {
                    ReflexMode = GfxReflexMode.On;
                }
                NativeGfx.SetFgMultiplier(FgMultiplier);
                NativeGfx.SetDlssgMode(DlssgSubMode);
                if (FrameGenMode == GfxFrameGenMode.DlssG2x)
                {
                    NativeGfx.SetDlssgPreset(DlssgPreset);
                }
                NativeGfx.SetFrameGen(FrameGenMode, ReflexMode);
            }
        }

        public void ApplyMsaaPolicy()
        {
            bool wantsUpscaler = Mode != GfxMode.Off && NativeGfx.IsAvailable;
            if (wantsUpscaler)
            {
                if (_savedAntiAliasing < 0)
                {
                    _savedAntiAliasing = QualitySettings.antiAliasing;
                }
                if (QualitySettings.antiAliasing != 0)
                {
                    QualitySettings.antiAliasing = 0;
                }
            }
            else if (_savedAntiAliasing >= 0)
            {
                QualitySettings.antiAliasing = _savedAntiAliasing;
                _savedAntiAliasing = -1;
            }
        }

        private float _appliedMipScale = 1.0f;
        private GameScenes _lastMipScene = GameScenes.LOADING;
        private readonly System.Collections.Generic.Dictionary<int, float> _origMipBias = new System.Collections.Generic.Dictionary<int, float>(512);

        private void UpdateMipBiasIfNeeded()
        {
            float targetScale = (Mode != GfxMode.Off && NativeGfx.IsAvailable && !HighLogic.LoadedSceneIsEditor)
                ? GetRenderScale(Quality)
                : 1.0f;
            if (Mathf.Abs(targetScale - _appliedMipScale) < 0.01f && HighLogic.LoadedScene == _lastMipScene)
            {
                return;
            }
            _appliedMipScale = targetScale;
            _lastMipScene = HighLogic.LoadedScene;
            float bias = (targetScale < 0.995f) ? Mathf.Clamp(Mathf.Log(targetScale, 2f), -1.2f, 0f) : 0f;

            var textures = Resources.FindObjectsOfTypeAll<Texture2D>();
            for (int i = 0; i < textures.Length; i++)
            {
                Texture2D t = textures[i];
                if (t == null || t.mipmapCount <= 1 || t.width < 128 || t.height < 128) continue;
                int id = t.GetInstanceID();
                if (!_origMipBias.TryGetValue(id, out float orig))
                {
                    orig = t.mipMapBias;
                    _origMipBias[id] = orig;
                }
                t.mipMapBias = orig + bias;
            }
        }

        private void RestoreAllMipBias()
        {
            if (_origMipBias.Count == 0) return;
            var textures = Resources.FindObjectsOfTypeAll<Texture2D>();
            for (int i = 0; i < textures.Length; i++)
            {
                Texture2D t = textures[i];
                if (t != null && _origMipBias.TryGetValue(t.GetInstanceID(), out float orig))
                {
                    t.mipMapBias = orig;
                }
            }
            _origMipBias.Clear();
            _appliedMipScale = 1.0f;
        }

        public void NotifyHistoryReset()
        {
            if (_currentHook != null)
            {
                _currentHook.ResetHistory();
            }
        }

        internal void ReportFrameDims(int sw, int sh, int dw, int dh)
        {
            LastSrcWidth = sw;
            LastSrcHeight = sh;
            LastDstWidth = dw;
            LastDstHeight = dh;
        }

        private void Update()
        {
            if (!_pluginInitAttempted && Time.frameCount > 2)
            {
                _pluginInitAttempted = true;
                NativeGfx.TryEnsureLoaded();
                ApplyMsaaPolicy();
                UpdateMipBiasIfNeeded();
                ApplyReflexMode();
                ApplyFrameGenMode();
            }

            if (_pluginInitAttempted && ReflexMode != GfxReflexMode.Off && FrameGenMode == GfxFrameGenMode.Off && NativeGfx.IsAvailable)
            {
                NativeGfx.ReflexSleep((ulong)Time.frameCount);
            }

            float dt = Time.unscaledDeltaTime;
            if (dt > 0.0001f && dt < 2.0f)
            {
                float instMs = dt * 1000f;
                float instFps = 1f / dt;
                SmoothedFrameMs = SmoothedFrameMs <= 0f ? instMs : Mathf.Lerp(SmoothedFrameMs, instMs, 0.08f);
                SmoothedFps = SmoothedFps <= 0f ? instFps : Mathf.Lerp(SmoothedFps, instFps, 0.08f);
            }

            float now = Time.realtimeSinceStartup;
            if (now >= _nextStatusPoll)
            {
                _nextStatusPoll = now + 0.5f;
                if (NativeGfx.GetStatus(out GfxStatus st))
                {
                    LastStatus = st;
                }
                if (NativeGfx.GetFgStatus(out GfxFgStatus fgSt))
                {
                    LastFgStatus = fgSt;
                }
                ApplyMsaaPolicy();
                UpdateMipBiasIfNeeded();

                if (FrameGenMode != GfxFrameGenMode.Off && NativeGfx.IsAvailable)
                {
                    bool isLoading = HighLogic.LoadedScene == GameScenes.LOADING ||
                                     HighLogic.LoadedScene == GameScenes.LOADINGBUFFER;
                    if (isLoading && !_fgPausedByLoading)
                    {
                        _fgPausedByLoading = true;
                        NativeGfx.SetFrameGen(GfxFrameGenMode.Off, ReflexMode);
                    }
                    else if (!isLoading && _fgPausedByLoading)
                    {
                        _fgPausedByLoading = false;
                        NativeGfx.SetFrameGen(FrameGenMode, ReflexMode);
                    }
                }
                else
                {
                    _fgPausedByLoading = false;
                }
            }

            if (now >= _nextCameraScan)
            {
                _nextCameraScan = now + 0.75f;
                AttachToPrimaryCamera();
            }
        }

        private void AttachToPrimaryCamera()
        {
            Camera target = FindPrimarySceneCamera();
            if (target == _currentCamera) return;

            if (_currentHook != null)
            {
                Destroy(_currentHook);
                _currentHook = null;
            }

            _currentCamera = target;
            if (target != null)
            {
                _currentHook = target.gameObject.GetComponent<KspCameraUpscalerHook>()
                    ?? target.gameObject.AddComponent<KspCameraUpscalerHook>();
                _currentHook.Bind(this, target);
                ActiveCameraName = target.name;
            }
            else
            {
                ActiveCameraName = "-";
            }
        }

        private void OnDestroy()
        {
            if (_currentHook != null)
            {
                Destroy(_currentHook);
                _currentHook = null;
            }
            RestoreAllMipBias();
            if (_savedAntiAliasing >= 0)
            {
                QualitySettings.antiAliasing = _savedAntiAliasing;
                _savedAntiAliasing = -1;
            }
            if (Instance == this)
            {
                Instance = null;
            }
        }

        private static readonly Camera[] CameraScanBuffer = new Camera[32];

        private static Camera FindPrimarySceneCamera()
        {
            if (FlightCamera.fetch != null && FlightCamera.fetch.mainCamera != null && FlightCamera.fetch.mainCamera.isActiveAndEnabled)
            {
                return FlightCamera.fetch.mainCamera;
            }
            Camera c0 = Camera.main;
            if (c0 != null && c0.isActiveAndEnabled)
            {
                return c0;
            }
            int count = Camera.GetAllCameras(CameraScanBuffer);
            for (int i = 0; i < count; i++)
            {
                Camera c = CameraScanBuffer[i];
                if (c != null && c.isActiveAndEnabled && c.name == "Camera 00")
                {
                    return c;
                }
            }
            return null;
        }
    }

    internal sealed class KspCameraUpscalerHook : MonoBehaviour
    {
        private static readonly Vector2[] HaltonJitter16 = BuildHalton16();

        private GfxUpscalerController _ctrl;
        private Camera _cam;
        private CommandBuffer _cb;
        private RenderTexture _scaledSrc;
        private RenderTexture _lowResRt;
        private RenderTexture _outputRt;
        private readonly System.Collections.Generic.List<Camera> _redirectedCams = new System.Collections.Generic.List<Camera>(8);
        private bool _usingLowResTarget;
        private const int DescRingSize = 8;
        private GfxFrameDesc[] _descBox;
        private GCHandle _descHandle;
        private IntPtr _descPtr;
        private int _descStride;
        private int _frameIndex;
        private bool _forceReset = true;
        private GameScenes _lastScene = GameScenes.LOADING;
        private DepthTextureMode _savedDepthMode;
        private bool _depthModeSaved;
        private Matrix4x4 _prevViewProj = Matrix4x4.identity;
        private bool _hasPrevViewProj;

        private static Vector2[] BuildHalton16()
        {
            var arr = new Vector2[16];
            for (int i = 0; i < 16; i++)
            {
                arr[i] = new Vector2(Halton(i + 1, 2) - 0.5f, Halton(i + 1, 3) - 0.5f);
            }
            return arr;
        }

        private static float Halton(int index, int b)
        {
            float f = 1f;
            float r = 0f;
            while (index > 0)
            {
                f /= b;
                r += f * (index % b);
                index /= b;
            }
            return r;
        }

        public void Bind(GfxUpscalerController ctrl, Camera cam)
        {
            RestoreRedirectedCameras();
            Camera.onPreCull -= OnAnyCameraPreCull;
            if (_cb != null)
            {
                _cb.Release();
                _cb = null;
            }
            if (_descHandle.IsAllocated)
            {
                _descHandle.Free();
            }
            _ctrl = ctrl;
            _cam = cam;
            _cb = new CommandBuffer { name = "KspGfxUpscaler" };
            _descBox = new GfxFrameDesc[DescRingSize];
            _descStride = Marshal.SizeOf(typeof(GfxFrameDesc));
            _descHandle = GCHandle.Alloc(_descBox, GCHandleType.Pinned);
            _descPtr = _descHandle.AddrOfPinnedObject();
            _forceReset = true;
            Camera.onPreCull += OnAnyCameraPreCull;
        }

        private bool ShouldUseTrueLowRes()
        {
            if (_ctrl == null || _ctrl.Mode == GfxMode.Off || !NativeGfx.IsAvailable) return false;
            if (HighLogic.LoadedSceneIsEditor ||
                HighLogic.LoadedScene == GameScenes.LOADING ||
                HighLogic.LoadedScene == GameScenes.LOADINGBUFFER)
            {
                return false;
            }
            if (Screen.width < 320 || Screen.height < 240) return false;
            return GfxUpscalerController.GetRenderScale(_ctrl.Quality) < 0.995f;
        }

        private bool IsStack3DCamera(Camera c)
        {
            if (c == null || _cam == null || !c.isActiveAndEnabled) return false;
            if (c.targetTexture != null) return false;
            if (c.depth > _cam.depth) return false;
            string n = c.name;
            if (string.IsNullOrEmpty(n)) return false;
            if (n.IndexOf("UI", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Portrait", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Internal", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("IVA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Map", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("NavBall", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Reflection", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Probe", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("FX", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }
            return true;
        }

        private void OnAnyCameraPreCull(Camera c)
        {
            if (!ShouldUseTrueLowRes() || !IsStack3DCamera(c)) return;

            float scale = GfxUpscalerController.GetRenderScale(_ctrl.Quality);
            int srcW = Math.Max(64, Mathf.RoundToInt(Screen.width * scale));
            int srcH = Math.Max(64, Mathf.RoundToInt(Screen.height * scale));
            if (_lowResRt == null || _lowResRt.width != srcW || _lowResRt.height != srcH)
            {
                ReleaseRt(ref _lowResRt);
                _lowResRt = new RenderTexture(srcW, srcH, 24, RenderTextureFormat.ARGBHalf)
                {
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    antiAliasing = 1
                };
                _lowResRt.Create();
                _forceReset = true;
            }

            c.targetTexture = _lowResRt;
            if (!_redirectedCams.Contains(c))
            {
                _redirectedCams.Add(c);
            }
            _usingLowResTarget = true;
        }

        private void RestoreRedirectedCameras()
        {
            for (int i = 0; i < _redirectedCams.Count; i++)
            {
                Camera c = _redirectedCams[i];
                if (c != null && c.targetTexture == _lowResRt)
                {
                    c.targetTexture = null;
                }
            }
            _redirectedCams.Clear();
            _usingLowResTarget = false;
        }

        public void ResetHistory()
        {
            _forceReset = true;
        }

        private void OnPreCull()
        {
            if (_ctrl == null || _cam == null) return;

            if (HighLogic.LoadedScene != _lastScene)
            {
                _lastScene = HighLogic.LoadedScene;
                _forceReset = true;
                _hasPrevViewProj = false;
            }

            GfxMode mode = _ctrl.Mode;
            bool needFg = _ctrl.FrameGenMode != GfxFrameGenMode.Off;
            if ((mode == GfxMode.Off && !needFg) || !NativeGfx.IsAvailable)
            {
                if (_depthModeSaved)
                {
                    _cam.depthTextureMode = _savedDepthMode;
                    _depthModeSaved = false;
                }
                _cam.ResetProjectionMatrix();
                return;
            }

            bool temporal = mode == GfxMode.Taau || mode == GfxMode.Dlss || mode == GfxMode.Fsr3 || needFg;
            if (temporal)
            {
                if (!_depthModeSaved)
                {
                    _savedDepthMode = _cam.depthTextureMode;
                    _depthModeSaved = true;
                }
                _cam.depthTextureMode |= DepthTextureMode.Depth | DepthTextureMode.MotionVectors;

                _cam.ResetProjectionMatrix();
                Matrix4x4 baseProj = _cam.projectionMatrix;
                _cam.nonJitteredProjectionMatrix = baseProj;
                if (!HighLogic.LoadedSceneIsEditor && (mode == GfxMode.Taau || mode == GfxMode.Dlss || mode == GfxMode.Fsr3))
                {
                    Matrix4x4 proj = baseProj;
                    _cam.useJitteredProjectionMatrixForTransparentRendering = false;

                    float scale = GfxUpscalerController.GetRenderScale(_ctrl.Quality);
                    int rw = Math.Max(64, Mathf.RoundToInt(Screen.width * scale));
                    int rh = Math.Max(64, Mathf.RoundToInt(Screen.height * scale));

                    Vector2 j = HaltonJitter16[_frameIndex & 15];
                    proj.m02 += (j.x * 2f) / rw;
                    proj.m12 -= (j.y * 2f) / rh;
                    _cam.projectionMatrix = proj;
                }
            }
            else
            {
                _cam.ResetProjectionMatrix();
            }
        }

        private void OnPostRender()
        {
            if (_cam != null)
            {
                _cam.ResetProjectionMatrix();
            }
            // Do NOT call RestoreRedirectedCameras() here: in Unity 2019.4 OnPostRender runs BEFORE OnRenderImage!
        }

        private void OnDisable()
        {
            if (_cam != null)
            {
                _cam.ResetProjectionMatrix();
            }
            RestoreRedirectedCameras();
        }

        private void BlitToScreenFull(RenderTexture tex)
        {
            RestoreRedirectedCameras();
            RenderTexture.active = null;
            GL.Viewport(new Rect(0f, 0f, Screen.width, Screen.height));
            Graphics.Blit(tex, (RenderTexture)null);
        }

        private void OnRenderImage(RenderTexture src, RenderTexture dst)
        {
            bool isLowRes = _usingLowResTarget;
            try
            {
                if (_ctrl == null || src == null || _ctrl.Mode == GfxMode.Off || !NativeGfx.IsAvailable || _cb == null || _descPtr == IntPtr.Zero)
                {
                    if (_ctrl != null && _ctrl.Mode == GfxMode.Off)
                    {
                        RestoreRedirectedCameras();
                        ReleaseRt(ref _lowResRt);
                        ReleaseRt(ref _scaledSrc);
                        ReleaseRt(ref _outputRt);
                    }
                    if (isLowRes && src != null)
                    {
                        BlitToScreenFull(src);
                    }
                    else
                    {
                        Graphics.Blit(src, dst);
                    }
                    return;
                }

                RenderTexture finalDst = isLowRes ? null : dst;
                int dstW = isLowRes ? Screen.width : (dst != null ? dst.width : Screen.width);
                int dstH = isLowRes ? Screen.height : (dst != null ? dst.height : Screen.height);
                float scale = GfxUpscalerController.GetRenderScale(_ctrl.Quality);
                int srcW = isLowRes ? src.width : Math.Max(64, Mathf.RoundToInt(dstW * scale));
                int srcH = isLowRes ? src.height : Math.Max(64, Mathf.RoundToInt(dstH * scale));

                if (srcW > src.width) srcW = src.width;
                if (srcH > src.height) srcH = src.height;

                RenderTexture activeSrc = src;
                // When using true low-res targetTexture, src is already srcW x srcH — zero downsampling blit or dlss_prep!
                if (!isLowRes && _ctrl.Mode != GfxMode.Dlss && (srcW != src.width || srcH != src.height))
                {
                    if (_scaledSrc == null || _scaledSrc.width != srcW || _scaledSrc.height != srcH)
                    {
                        ReleaseRt(ref _scaledSrc);
                        _scaledSrc = new RenderTexture(srcW, srcH, 0, RenderTextureFormat.ARGBHalf)
                        {
                            filterMode = FilterMode.Bilinear,
                            wrapMode = TextureWrapMode.Clamp
                        };
                        _scaledSrc.Create();
                        _forceReset = true;
                    }
                    Graphics.Blit(src, _scaledSrc);
                    activeSrc = _scaledSrc;
                }

                if (_outputRt == null || _outputRt.width != dstW || _outputRt.height != dstH)
                {
                    ReleaseRt(ref _outputRt);
                    _outputRt = new RenderTexture(dstW, dstH, 0, RenderTextureFormat.ARGBHalf)
                    {
                        enableRandomWrite = true,
                        filterMode = FilterMode.Point,
                        wrapMode = TextureWrapMode.Clamp
                    };
                    _outputRt.Create();
                    _forceReset = true;
                }

                Texture depthTex = Shader.GetGlobalTexture("_CameraDepthTexture");
                Texture mvTex = Shader.GetGlobalTexture("_CameraMotionVectorsTexture");
                bool hasMv = depthTex != null && mvTex != null;

                bool temporalActive = (_ctrl.Mode == GfxMode.Taau || _ctrl.Mode == GfxMode.Dlss || _ctrl.Mode == GfxMode.Fsr3) && !HighLogic.LoadedSceneIsEditor;
                Vector2 j = temporalActive
                    ? HaltonJitter16[_frameIndex & 15]
                    : Vector2.zero;

                uint flags = 0;
                if (_forceReset) flags |= 1u;
                if (hasMv) flags |= 2u;
                flags |= ((uint)_ctrl.DlssPreset & 0xFu) << 2;

                int ringSlot = _frameIndex & (DescRingSize - 1);
                _descBox[ringSlot] = new GfxFrameDesc
                {
                    SrcColorTex = activeSrc.GetNativeTexturePtr(),
                    DstColorTex = _outputRt.GetNativeTexturePtr(),
                    DepthTex = depthTex != null ? depthTex.GetNativeTexturePtr() : IntPtr.Zero,
                    MotionVecTex = mvTex != null ? mvTex.GetNativeTexturePtr() : IntPtr.Zero,
                    SrcWidth = (uint)srcW,
                    SrcHeight = (uint)srcH,
                    DstWidth = (uint)dstW,
                    DstHeight = (uint)dstH,
                    Mode = (uint)_ctrl.Mode,
                    Flags = flags,
                    JitterX = j.x,
                    JitterY = j.y,
                    Sharpness = _ctrl.Sharpness,
                    Quality = (uint)_ctrl.Quality
                };

                if (_ctrl.FrameGenMode != GfxFrameGenMode.Off && _cam != null)
                {
                    Matrix4x4 proj = GL.GetGPUProjectionMatrix(_cam.nonJitteredProjectionMatrix, true);
                    Matrix4x4 view = _cam.worldToCameraMatrix;
                    Matrix4x4 viewProj = proj * view;
                    Matrix4x4 clipToView = proj.inverse;
                    Matrix4x4 clipToPrev = _hasPrevViewProj ? (_prevViewProj * viewProj.inverse) : Matrix4x4.identity;
                    Matrix4x4 prevToClip = clipToPrev.inverse;

                    // Unity Matrix4x4 is column-major column-vector; its 16 floats are already rows of M^T expected by Streamline
                    var fgConsts = new GfxFgCameraConsts
                    {
                        ViewToClip = proj,
                        ClipToView = clipToView,
                        ClipToPrevClip = clipToPrev,
                        PrevClipToClip = prevToClip,
                        JitterX = -j.x,
                        JitterY = -j.y,
                        MvScaleX = -1f,
                        MvScaleY = -1f,
                        CameraNear = _cam.nearClipPlane,
                        CameraFar = _cam.farClipPlane,
                        CameraFovRad = _cam.fieldOfView * Mathf.Deg2Rad,
                        CameraAspect = _cam.aspect,
                        Reset = (_forceReset || !_hasPrevViewProj) ? 1u : 0u,
                        DepthInverted = 1u,
                        CameraPos = _cam.transform.position,
                        CameraUp = _cam.transform.up,
                        CameraRight = _cam.transform.right,
                        CameraFwd = _cam.transform.forward
                    };
                    NativeGfx.SubmitFgCamera(ref fgConsts);
                    _prevViewProj = viewProj;
                    _hasPrevViewProj = true;
                }

                _forceReset = false;
                _frameIndex++;
                _ctrl.ReportFrameDims(srcW, srcH, dstW, dstH);

                IntPtr slotPtr = new IntPtr(_descPtr.ToInt64() + ringSlot * _descStride);
                RenderTexture.active = null;
                _cb.Clear();
                _cb.IssuePluginEventAndData(NativeGfx.RenderEventFunc, 1, slotPtr);
                Graphics.ExecuteCommandBuffer(_cb);
                GL.InvalidateState();

                if (NativeGfx.GetStatus(out GfxStatus st) && (st.LastErrorCode != 0 || st.D3d11Ready == 0))
                {
                    if (isLowRes)
                    {
                        BlitToScreenFull(src);
                    }
                    else
                    {
                        Graphics.Blit(src, finalDst);
                    }
                    return;
                }

                if (isLowRes)
                {
                    BlitToScreenFull(_outputRt);
                }
                else
                {
                    Graphics.Blit(_outputRt, finalDst);
                }
            }
            finally
            {
                if (isLowRes)
                {
                    RestoreRedirectedCameras();
                }
            }
        }

        private static void ReleaseRt(ref RenderTexture rt)
        {
            if (rt != null)
            {
                rt.Release();
                Destroy(rt);
                rt = null;
            }
        }

        private void OnDestroy()
        {
            Camera.onPreCull -= OnAnyCameraPreCull;
            RestoreRedirectedCameras();
            if (_cam != null)
            {
                if (_depthModeSaved)
                {
                    _cam.depthTextureMode = _savedDepthMode;
                }
                _cam.ResetProjectionMatrix();
            }
            ReleaseRt(ref _lowResRt);
            ReleaseRt(ref _scaledSrc);
            ReleaseRt(ref _outputRt);
            if (_cb != null)
            {
                _cb.Release();
                _cb = null;
            }
            if (_descHandle.IsAllocated)
            {
                _descHandle.Free();
            }
            _descPtr = IntPtr.Zero;
        }
    }
}
