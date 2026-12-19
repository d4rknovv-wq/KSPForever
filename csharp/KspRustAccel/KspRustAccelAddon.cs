using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace KspRustAccel
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class KspRustAccelAddon : MonoBehaviour
    {
        private static bool _bootstrapped;
        private static AccelConfig _config;
        private static string _modDir;

        private bool _showOverlay;
        private int _activeTab = 1; // 0 = CPU, 1 = Graphics
        private GfxUpscalerController _gfx;
        private OverlayTheme _theme;
        private Rect _windowRect = new Rect(24f, 48f, 560f, 640f);
        private Vector2 _scrollPos;
        private float _nextSampleTime;
        private readonly MetricSnapshot[] _snapshots = new MetricSnapshot[(int)MetricId.Count];
        private string _statusMessage = string.Empty;
        private bool _statusIsSuccess;

        private void Awake()
        {
            if (_bootstrapped)
            {
                Destroy(this);
                return;
            }
            _bootstrapped = true;
            DontDestroyOnLoad(this);

            _modDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)
                      ?? AppDomain.CurrentDomain.BaseDirectory;
            string cfgPath = Path.Combine(_modDir, "KspRustAccel.cfg");
            _config = AccelConfig.Load(cfgPath);
            _theme = new OverlayTheme();

            try
            {
                if (_config.ConfigNodeMode != AccelMode.Off ||
                    _config.DragCubeMode != AccelMode.Off ||
                    _config.OcclusionMode != AccelMode.Off ||
                    _config.OccConvectionMode != AccelMode.Off ||
                    _config.ConductionMode != AccelMode.Off ||
                    _config.ThermalPassMode != AccelMode.Off ||
                    _config.ThermoFullMode != AccelMode.Off ||
                    _config.DragSetupMode != AccelMode.Off ||
                    _config.AeroMode != AccelMode.Off ||
                    _config.MassStatsMode != AccelMode.Off ||
                    _config.OrbitMode != AccelMode.Off ||
                    _config.VesselStatsMode != AccelMode.Off ||
                    _config.BuoyancyMode != AccelMode.Off ||
                    _config.PqsMode != AccelMode.Off)
                {
                    NativeConfigNode.EnsureLoaded();
                }

                ConfigNodePatch.Configure(_config);
                DragCubePatch.Configure(_config);
                OcclusionPatch.Configure(_config);
                ConductionPatch.Configure(_config);
                DragSetupPatch.Configure(_config);
                AeroPatch.Configure(_config);
                AeroIntegratePatch.Configure(_config);
                MassStatsPatch.Configure(_config);
                OrbitPatch.Configure(_config);
                OrbitFixedVecPatch.Configure(_config);
                VesselStatsPatch.Configure(_config);
                BuoyancyPatch.Configure(_config);
                PqsNormalsPatch.Configure(_config);
                GcAndEngineTuner.Apply(_config);

                _gfx = gameObject.AddComponent<GfxUpscalerController>();
                _gfx.Initialize(_config);

                var harmony = new Harmony("com.ksprustaccel.core");
                int patchOk = 0;
                int patchErr = 0;
                foreach (Type t in AccessTools.GetTypesFromAssembly(Assembly.GetExecutingAssembly()))
                {
                    if (t.GetCustomAttributes(typeof(HarmonyPatch), inherit: true).Length == 0)
                    {
                        continue;
                    }
                    try
                    {
                        harmony.CreateClassProcessor(t).Patch();
                        patchOk++;
                    }
                    catch (Exception ex)
                    {
                        patchErr++;
                        Debug.LogError($"[KspRustAccel] Failed to patch {t.Name}: {ex}");
                    }
                }

                if (_config.ProfilerEnabled)
                {
                    ProfilerPatches.Install(harmony);
                }

                Debug.Log($"[KspRustAccel] Initialized ({patchOk} patch classes ok, {patchErr} failed; ConfigNode={_config.ConfigNodeMode}, DragCube={_config.DragCubeMode}, DragSetup={_config.DragSetupMode}, Aero={_config.AeroMode}, Occlusion={_config.OcclusionMode}, OccConv={_config.OccConvectionMode}, Conduction={_config.ConductionMode}, ThermalPass={_config.ThermalPassMode}, ThermoFull={_config.ThermoFullMode}, Mass={_config.MassStatsMode}, Orbit={_config.OrbitMode}, VesselStats={_config.VesselStatsMode}, Buoyancy={_config.BuoyancyMode}, Profiler={_config.ProfilerEnabled}, Hotkey=Alt+{_config.OverlayHotkey}).");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[KspRustAccel] Initialization error: {ex}");
            }
        }

        private void OnDestroy()
        {
            if (_theme != null)
            {
                _theme.Dispose();
                _theme = null;
            }
        }

        private void Update()
        {
            if (_config == null) return;
            bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            if (alt && Input.GetKeyDown(_config.OverlayHotkey))
            {
                _showOverlay = !_showOverlay;
                if (_showOverlay)
                {
                    RuntimeProfiler.CaptureAndResetRecent(_snapshots);
                    _nextSampleTime = Time.realtimeSinceStartup + 1.0f;
                }
            }

            if (_showOverlay && Time.realtimeSinceStartup >= _nextSampleTime)
            {
                RuntimeProfiler.CaptureAndResetRecent(_snapshots);
                _nextSampleTime = Time.realtimeSinceStartup + 1.0f;
            }
        }

        private void OnGUI()
        {
            if (!_showOverlay) return;
            if (_theme == null) _theme = new OverlayTheme();
            _theme.EnsureInitialized();

            _windowRect.width = 560f;
            _windowRect.height = Mathf.Min(_windowRect.height, Screen.height - 24f);
            _windowRect.x = Mathf.Clamp(_windowRect.x, 8f, Mathf.Max(8f, Screen.width - _windowRect.width - 8f));
            _windowRect.y = Mathf.Clamp(_windowRect.y, 8f, Mathf.Max(8f, Screen.height - _windowRect.height - 8f));

            _windowRect = GUILayout.Window(
                981247,
                _windowRect,
                DrawWindow,
                string.Empty,
                _theme.WindowStyle);
        }

        private bool IsRu => _config != null && string.Equals(_config.UiLanguage, "ru", StringComparison.OrdinalIgnoreCase);
        private string Tr(string en, string ru) => IsRu ? ru : en;

        private void DrawWindow(int windowId)
        {
            GUILayout.BeginVertical();

            // Header bar
            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical();
            GUILayout.Label("KSP Forever", _theme.HeaderTitleStyle);
            GUILayout.Label(Tr("Graphics & performance • Alt+", "Графика и производительность • Alt+") + _config.OverlayHotkey, _theme.HeaderSubtitleStyle);
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();

            if (GUILayout.Button(IsRu ? "RU" : "EN", _theme.PillActiveStyle, GUILayout.Width(38), GUILayout.Height(26)))
            {
                _config.UiLanguage = IsRu ? "en" : "ru";
                _statusMessage = IsRu ? "Язык: Русский" : "Language: English";
                _statusIsSuccess = true;
            }

            if (_gfx != null)
            {
                string fpsTxt = FormatFpsBadge();
                GUILayout.Label(fpsTxt, _theme.FpsBadgeStyle);
            }

            if (GUILayout.Button("✕", _theme.CloseBtnStyle))
            {
                _showOverlay = false;
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(8);

            // Tabs
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Tr("Graphics & FPS", "Графика и FPS"), _activeTab == 1 ? _theme.TabActiveStyle : _theme.TabStyle))
            {
                _activeTab = 1;
            }
            if (GUILayout.Button(Tr("CPU Acceleration", "Ускорение CPU"), _activeTab == 0 ? _theme.TabActiveStyle : _theme.TabStyle))
            {
                _activeTab = 0;
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(8);

            if (_activeTab == 1)
            {
                DrawGraphicsTab();
            }
            else
            {
                DrawProfilerTab();
            }

            GUILayout.EndVertical();
            GUI.DragWindow(new Rect(0f, 0f, _windowRect.width - 36f, 44f));
        }

        private string FormatFpsBadge()
        {
            float fps = _gfx.SmoothedFps;
            float ms = _gfx.SmoothedFrameMs;
            GfxFrameGenMode fgMode = _gfx.FrameGenMode;

            if (fgMode == GfxFrameGenMode.Off || _gfx.LastFgStatus.Dx12Ready == 0)
            {
                return $"{fps:F0} FPS ({ms:F1} мс)";
            }

            if (fgMode == GfxFrameGenMode.DlssG2x)
            {
                if (_gfx.LastFgStatus.DlssgSupported == 0 || _gfx.LastFgStatus.DlssgStatus != 0)
                {
                    return $"{fps:F0} FPS ({ms:F1} мс)";
                }
                int mult = Mathf.Clamp((int)_gfx.LastFgStatus.MaxFramesToGen + 1, 2, Mathf.Max(2, _gfx.FgMultiplier));
                return $"{fps:F0} → ~{fps * mult:F0} FPS (DLSS-G ×{mult})";
            }

            if (fgMode == GfxFrameGenMode.FsrFg)
            {
                int mult = Mathf.Clamp(_gfx.FgMultiplier, 2, 6);
                return $"{fps:F0} → ~{fps * mult:F0} FPS (FSR FG ×{mult})";
            }

            int mfgMult = Mathf.Clamp(_gfx.FgMultiplier, 2, 6);
            return $"{fps:F0} → ~{fps * mfgMult:F0} FPS (Мульти-FG ×{mfgMult})";
        }

        private void DrawGraphicsTab()
        {
            if (_gfx == null)
            {
                GUILayout.Label(Tr("Graphics module is not ready yet.", "Графический модуль ещё не готов."), _theme.HintStyle);
                return;
            }

            GfxStatus st = _gfx.LastStatus;

            // Quick presets card
            GUILayout.BeginVertical(_theme.CardStyle);
            GUILayout.Label(Tr("Quick Presets", "Быстрые пресеты"), _theme.SectionTitleStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Tr("Max Clarity", "Макс. чёткость"), _theme.PresetStyle))
            {
                ApplyPreset(
                    st.DlssAvailable != 0 ? GfxMode.Dlss : GfxMode.Fsr3,
                    GfxQuality.NativeAA,
                    0.35f,
                    GfxFrameGenMode.DlssG2x,
                    2,
                    GfxReflexMode.On,
                    Tr("Applied \"Max Clarity\" preset", "Применён пресет «Макс. чёткость»"));
            }
            if (GUILayout.Button(Tr("Balanced", "Баланс"), _theme.PresetStyle))
            {
                ApplyPreset(
                    st.DlssAvailable != 0 ? GfxMode.Dlss : GfxMode.Fsr3,
                    GfxQuality.Quality,
                    0.45f,
                    GfxFrameGenMode.DlssG2x,
                    2,
                    GfxReflexMode.On,
                    Tr("Applied \"Balanced\" preset", "Применён пресет «Баланс»"));
            }
            if (GUILayout.Button(Tr("Max FPS", "Макс. FPS"), _theme.PresetStyle))
            {
                ApplyPreset(
                    st.DlssAvailable != 0 ? GfxMode.Dlss : GfxMode.Fsr3,
                    GfxQuality.Performance,
                    0.50f,
                    GfxFrameGenMode.MultiFg,
                    3,
                    GfxReflexMode.OnBoost,
                    Tr("Applied \"Max FPS\" preset", "Применён пресет «Макс. FPS»"));
            }
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            // Upscaler card
            GUILayout.BeginVertical(_theme.CardStyle);
            GUILayout.Label(Tr("Anti-Aliasing & Upscaling", "Сглаживание и апскейл"), _theme.SectionTitleStyle);
            GUILayout.BeginHorizontal();
            DrawModeBtn(Tr("Off", "Выкл"), GfxMode.Off);
            DrawModeBtn("DLSS 4", GfxMode.Dlss);
            DrawModeBtn("FSR 3.1/4", GfxMode.Fsr3);
            DrawModeBtn("TAAU v2", GfxMode.Taau);
            DrawModeBtn("FSR 1", GfxMode.Fsr1);
            GUILayout.EndHorizontal();

            if (_gfx.Mode == GfxMode.Dlss)
            {
                GUILayout.Space(4);
                GUILayout.BeginHorizontal();
                GUILayout.Label(Tr("DLSS Model:", "Модель DLSS:"), _theme.HintStyle, GUILayout.Width(92));
                DrawDlssPresetBtn("Auto", GfxDlssPreset.Auto);
                DrawDlssPresetBtn("E", GfxDlssPreset.PresetE);
                DrawDlssPresetBtn("F", GfxDlssPreset.PresetF);
                DrawDlssPresetBtn("J", GfxDlssPreset.PresetJ);
                DrawDlssPresetBtn("K", GfxDlssPreset.PresetK);
                DrawDlssPresetBtn("L", GfxDlssPreset.PresetL);
                DrawDlssPresetBtn("M", GfxDlssPreset.PresetM);
                GUILayout.EndHorizontal();
                GUILayout.Label(GetDlssPresetDescription(_gfx.DlssPreset), _theme.HintStyle);
            }

            GUILayout.Label(GetModeDescription(_gfx.Mode), _theme.HintStyle);
            GUILayout.EndVertical();

            // Quality & Sharpness card
            GUILayout.BeginVertical(_theme.CardStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label(Tr("Image Quality", "Качество картинки"), _theme.SectionTitleStyle);
            GUILayout.FlexibleSpace();
            string resText = (_gfx.LastSrcWidth > 0 && _gfx.LastDstWidth > 0)
                ? $"{_gfx.LastSrcWidth}×{_gfx.LastSrcHeight} → {_gfx.LastDstWidth}×{_gfx.LastDstHeight}"
                : Tr("Waiting for frame...", "Ожидание кадра...");
            GUILayout.Label(resText, _theme.HintRightStyle);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            DrawQualityBtn(Tr("Native (100%)", "Нативное (100%)"), GfxQuality.NativeAA);
            DrawQualityBtn(Tr("Ultra Q (77%)", "Ультра (77%)"), GfxQuality.UltraQuality);
            DrawQualityBtn(Tr("Quality (67%)", "Качество (67%)"), GfxQuality.Quality);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            DrawQualityBtn(Tr("Balanced (59%)", "Баланс (59%)"), GfxQuality.Balanced);
            DrawQualityBtn(Tr("Max FPS (50%)", "Макс. FPS (50%)"), GfxQuality.Performance);
            GUILayout.EndHorizontal();

            GUILayout.Space(8);
            GUILayout.BeginHorizontal();
            int sharpPct = Mathf.RoundToInt(_gfx.Sharpness * 100f);
            GUILayout.Label(Tr($"Sharpness (RCAS): {sharpPct}%", $"Резкость (RCAS): {sharpPct}%"), _theme.SectionTitleStyle);
            GUILayout.FlexibleSpace();
            if (_gfx.Sharpness > 1.0f)
            {
                GUILayout.Label(Tr("High sharpness may add ringing", "Высокая резкость может добавлять пиксели"), _theme.WarningRightStyle);
            }
            else
            {
                GUILayout.Label(Tr("Recommended 30–50%", "Рекомендуется 30–50%"), _theme.HintRightStyle);
            }
            GUILayout.EndHorizontal();

            float sliderMax = Mathf.Max(1.5f, _gfx.Sharpness);
            _gfx.Sharpness = GUILayout.HorizontalSlider(_gfx.Sharpness, 0f, sliderMax, _theme.SliderStyle, _theme.SliderThumbStyle);
            GUILayout.EndVertical();

            // Frame Generation & Reflex card
            GUILayout.BeginVertical(_theme.CardStyle);
            GUILayout.Label(Tr("Frame Generation (FPS)", "Генерация кадров (FPS)"), _theme.SectionTitleStyle);
            GUILayout.BeginHorizontal();
            DrawFgBtn(Tr("Off", "Выкл"), GfxFrameGenMode.Off);
            DrawFgBtn("DLSS-G", GfxFrameGenMode.DlssG2x);
            DrawFgBtn("FSR FG", GfxFrameGenMode.FsrFg);
            DrawFgBtn(Tr("Multi-FG", "Мульти-FG"), GfxFrameGenMode.MultiFg);
            GUILayout.EndHorizontal();

            if (_gfx.FrameGenMode == GfxFrameGenMode.DlssG2x)
            {
                GUILayout.Space(4);
                GUILayout.BeginHorizontal();
                GUILayout.Label(Tr("DLSS-G Preset:", "Модель DLSS-G:"), _theme.HintStyle, GUILayout.Width(108));
                DrawDlssgPresetBtn("A", GfxDlssgPreset.PresetA);
                DrawDlssgPresetBtn("B", GfxDlssgPreset.PresetB);
                DrawDlssgPresetBtn("C", GfxDlssgPreset.PresetC);
                GUILayout.EndHorizontal();
                GUILayout.Label(GetDlssgPresetDescription(_gfx.DlssgPreset), _theme.HintStyle);
            }
            if (_gfx.FrameGenMode == GfxFrameGenMode.FsrFg || _gfx.FrameGenMode == GfxFrameGenMode.MultiFg)
            {
                GUILayout.Space(4);
                GUILayout.BeginHorizontal();
                GUILayout.Label(Tr("Frame multiplier:", "Множитель кадров:"), _theme.HintStyle, GUILayout.Width(125));
                for (int m = 2; m <= 6; m++)
                {
                    if (GUILayout.Button($"×{m}", _gfx.FgMultiplier == m ? _theme.PillActiveStyle : _theme.PillStyle))
                    {
                        if (_gfx.FgMultiplier != m)
                        {
                            _gfx.FgMultiplier = m;
                            _gfx.ApplyFrameGenMode();
                        }
                    }
                }
                GUILayout.EndHorizontal();
            }

            GUILayout.Label(GetFgDescription(_gfx.FrameGenMode), _theme.HintStyle);

            GUILayout.Space(8);
            GUILayout.Label(Tr("Latency Reduction (NVIDIA Reflex)", "Снижение задержки (NVIDIA Reflex)"), _theme.SectionTitleStyle);
            GUILayout.BeginHorizontal();
            DrawReflexBtn(Tr("Off", "Выкл"), GfxReflexMode.Off);
            DrawReflexBtn(Tr("On", "Вкл"), GfxReflexMode.On);
            DrawReflexBtn(Tr("On + Boost", "Вкл + Ускорение"), GfxReflexMode.OnBoost);
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            // Footer
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Tr("Save", "Сохранить"), _theme.PrimaryBtnStyle, GUILayout.Width(125)))
            {
                _config.GfxMode = _gfx.Mode;
                _config.GfxQuality = _gfx.Quality;
                _config.GfxSharpness = _gfx.Sharpness;
                _config.GfxReflex = _gfx.ReflexMode;
                _config.GfxFrameGen = _gfx.FrameGenMode;
                _config.GfxDlssPreset = _gfx.DlssPreset;
                _config.GfxDlssgMode = _gfx.DlssgSubMode;
                _config.GfxDlssgPreset = _gfx.DlssgPreset;
                _config.GfxFgMultiplier = _gfx.FgMultiplier;
                string cfgPath = Path.Combine(_modDir, "KspRustAccel.cfg");
                try
                {
                    _config.SaveGfxSettings(cfgPath);
                    _statusMessage = Tr("Settings saved.", "Настройки сохранены.");
                    _statusIsSuccess = true;
                }
                catch (Exception ex)
                {
                    _statusMessage = Tr($"Save failed: {ex.Message}", $"Ошибка сохранения: {ex.Message}");
                    _statusIsSuccess = false;
                }
            }
            if (GUILayout.Button(Tr("Reset Buffer", "Сбросить буфер"), _theme.SecondaryBtnStyle, GUILayout.Width(125)))
            {
                _gfx.NotifyHistoryReset();
                _statusMessage = Tr("Frame history reset.", "Буфер кадров сброшен.");
                _statusIsSuccess = false;
            }
            GUILayout.Label(
                !string.IsNullOrEmpty(_statusMessage) ? _statusMessage : BuildCompactStatus(st),
                _statusIsSuccess ? _theme.StatusSuccessStyle : _theme.StatusStyle,
                GUILayout.Height(30));
            GUILayout.EndHorizontal();
        }

        private void DrawProfilerTab()
        {
            GUILayout.BeginVertical(_theme.CardStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label(Tr("Subsystem", "Подсистема"), _theme.TableHeaderStyle, GUILayout.Width(210));
            GUILayout.Label(Tr("Calls", "Вызовы"), _theme.TableHeaderStyle, GUILayout.Width(75));
            GUILayout.Label(Tr("Total (ms)", "Всего (мс)"), _theme.TableHeaderStyle, GUILayout.Width(80));
            GUILayout.Label(Tr("1s (ms)", "За 1с (мс)"), _theme.TableHeaderStyle, GUILayout.Width(75));
            GUILayout.Label(Tr("Max (ms)", "Макс (мс)"), _theme.TableHeaderStyle, GUILayout.Width(70));
            GUILayout.EndHorizontal();

            _scrollPos = GUILayout.BeginScrollView(_scrollPos, GUILayout.Height(390));
            for (int i = 0; i < _snapshots.Length; i++)
            {
                MetricSnapshot s = _snapshots[i];
                GUILayout.BeginHorizontal();
                GUILayout.Label(s.Name ?? string.Empty, _theme.TableRowStyle, GUILayout.Width(210));
                GUILayout.Label(s.Calls.ToString(), _theme.TableRowStyle, GUILayout.Width(75));
                GUILayout.Label(s.TotalMs.ToString("F2"), _theme.TableRowStyle, GUILayout.Width(80));
                GUILayout.Label(s.RecentMs.ToString("F2"), _theme.TableRowStyle, GUILayout.Width(75));
                GUILayout.Label(s.MaxMs.ToString("F3"), _theme.TableRowStyle, GUILayout.Width(70));
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Tr("Reset", "Сбросить"), _theme.SecondaryBtnStyle, GUILayout.Width(115)))
            {
                RuntimeProfiler.ResetAll();
                RuntimeProfiler.CaptureAndResetRecent(_snapshots);
                _statusMessage = Tr("Stats reset.", "Статистика сброшена.");
                _statusIsSuccess = false;
            }
            if (GUILayout.Button(Tr("Export CSV", "Экспорт CSV"), _theme.PrimaryBtnStyle, GUILayout.Width(125)))
            {
                string csvPath = Path.Combine(_modDir, "ksp_rust_profile.csv");
                try
                {
                    RuntimeProfiler.ExportCsv(csvPath);
                    _statusMessage = Tr("Saved to ksp_rust_profile.csv", "Сохранено в ksp_rust_profile.csv");
                    _statusIsSuccess = true;
                }
                catch (Exception ex)
                {
                    _statusMessage = Tr($"Export error: {ex.Message}", $"Ошибка экспорта: {ex.Message}");
                    _statusIsSuccess = false;
                }
            }
            if (!string.IsNullOrEmpty(_statusMessage))
            {
                GUILayout.Label(_statusMessage, _statusIsSuccess ? _theme.StatusSuccessStyle : _theme.StatusStyle, GUILayout.Height(30));
            }
            GUILayout.EndHorizontal();
        }

        private void ApplyPreset(
            GfxMode mode,
            GfxQuality quality,
            float sharpness,
            GfxFrameGenMode fg,
            int mult,
            GfxReflexMode reflex,
            string message)
        {
            _gfx.Mode = mode;
            _gfx.Quality = quality;
            _gfx.Sharpness = sharpness;
            _gfx.FrameGenMode = fg;
            _gfx.FgMultiplier = mult;
            _gfx.ReflexMode = reflex;
            _gfx.ApplyMsaaPolicy();
            _gfx.ApplyReflexMode();
            _gfx.ApplyFrameGenMode();
            _gfx.NotifyHistoryReset();
            _statusMessage = message;
            _statusIsSuccess = true;
        }

        private string BuildCompactStatus(GfxStatus st)
        {
            string engine = st.DlssAvailable != 0
                ? Tr("DLSS 4 ready", "DLSS 4 готов")
                : (st.TaauReady != 0 ? Tr("TAAU ready", "TAAU готов") : Tr("Ready", "Готово"));
            string reflex = st.ReflexAvailable != 0 && _gfx.ReflexMode != GfxReflexMode.Off
                ? Tr(" • Reflex active", " • Reflex активен")
                : string.Empty;
            string gpuMs = st.LastDispatchUs > 0
                ? Tr($" • {st.LastDispatchUs / 1000f:F2} ms GPU", $" • {st.LastDispatchUs / 1000f:F2} мс GPU")
                : string.Empty;
            return engine + reflex + gpuMs;
        }

        private string GetModeDescription(GfxMode mode)
        {
            switch (mode)
            {
                case GfxMode.Dlss:
                    return Tr(
                        "Best quality and detail on NVIDIA RTX GPUs.",
                        "Лучшее качество сглаживания и детализации на видеокартах NVIDIA RTX.");
                case GfxMode.Fsr3:
                    return Tr(
                        "Temporal upscaling — works on any modern GPU.",
                        "Темпоральный апскейлинг сглаживания — работает на любых видеокартах.");
                case GfxMode.Taau:
                    return Tr(
                        "Built-in temporal anti-aliasing with flicker reduction.",
                        "Фирменное временное сглаживание с защитой от мерцания краёв.");
                case GfxMode.Fsr1:
                    return Tr(
                        "Lightweight spatial upscaling for max FPS with no history.",
                        "Лёгкий пространственный апскейлинг для максимального FPS без истории кадров.");
                default:
                    return Tr(
                        "Upscaling disabled — standard game rendering.",
                        "Апскейлинг отключён — стандартная картинка игры.");
            }
        }

        private string GetFgDescription(GfxFrameGenMode fg)
        {
            switch (fg)
            {
                case GfxFrameGenMode.DlssG2x:
                    return Tr(
                        "Native NVIDIA AI Frame Gen (×2 on RTX 40, up to ×4 on RTX 50).",
                        "Нативный ИИ NVIDIA (×2 на RTX 40, до ×4 на RTX 50 — максимально чистое изображение).");
                case GfxFrameGenMode.FsrFg:
                    return Tr(
                        "Smooth frame generation with ghosting protection and crisp HUD.",
                        "Плавная генерация кадров с защитой от двоения и сохранением чёткого HUD.");
                case GfxFrameGenMode.MultiFg:
                    return Tr(
                        "Multi-frame generation up to ×6 — best quality at ×2–×4.",
                        "Мультигенерация кадров до ×6 — оптимальное качество на ×2–×4.");
                default:
                    return Tr(
                        "Frame generation is turned off.",
                        "Генерация дополнительных кадров выключена.");
            }
        }

        private string GetDlssPresetDescription(GfxDlssPreset preset)
        {
            switch (preset)
            {
                case GfxDlssPreset.Auto: return Tr("Auto — NVIDIA driver default selection.", "Auto — выбор модели по умолчанию от драйвера NVIDIA.");
                case GfxDlssPreset.PresetE: return Tr("E — DLSS 3.7 CNN (fastest on RTX 20/30/40).", "E — DLSS 3.7 CNN (самый быстрый на RTX 20/30/40).");
                case GfxDlssPreset.PresetF: return Tr("F — DLSS 3.7 CNN (soft smoothing for DLAA / Ultra Perf).", "F — DLSS 3.7 CNN (мягкое сглаживание для DLAA / Ultra Perf).");
                case GfxDlssPreset.PresetJ: return Tr("J — Transformer v1 (less ghosting, slight flicker possible).", "J — Transformer v1 (чуть меньше шлейфов, возможен фликер).");
                case GfxDlssPreset.PresetK: return Tr("K — Transformer v2 (best sharpness & detail balance).", "K — Transformer v2 (лучшая чёткость и баланс деталей).");
                case GfxDlssPreset.PresetL: return Tr("L — DLSS 4.5 Transformer (tuned for Ultra Perf).", "L — DLSS 4.5 Transformer (оптимизирован для Ultra Perf).");
                case GfxDlssPreset.PresetM: return Tr("M — DLSS 4.5 Transformer (default, tuned for Perf).", "M — DLSS 4.5 Transformer (по умолчанию, оптимизирован для Perf).");
                default: return string.Empty;
            }
        }

        private void DrawDlssPresetBtn(string label, GfxDlssPreset preset)
        {
            if (GUILayout.Button(label, _gfx.DlssPreset == preset ? _theme.PillActiveStyle : _theme.PillStyle))
            {
                if (_gfx.DlssPreset != preset)
                {
                    _gfx.DlssPreset = preset;
                    _gfx.NotifyHistoryReset();
                    _statusMessage = string.Empty;
                }
            }
        }

        private string GetDlssgPresetDescription(GfxDlssgPreset preset)
        {
            switch (preset)
            {
                case GfxDlssgPreset.PresetA: return Tr("A — baseline frame generation model (balanced).", "A — базовая модель генерации кадров (баланс).");
                case GfxDlssgPreset.PresetB: return Tr("B — cleaner HUD and better stability (less ghosting).", "B — стабильнее и чище HUD (меньше двоения и мерцания).");
                case GfxDlssgPreset.PresetC: return Tr("C — max speed and lower latency (lighter optical flow).", "C — максимальная скорость и ниже задержка (легче optical flow).");
                default: return string.Empty;
            }
        }

        private void DrawDlssgPresetBtn(string label, GfxDlssgPreset preset)
        {
            if (GUILayout.Button(label, _gfx.DlssgPreset == preset ? _theme.PillActiveStyle : _theme.PillStyle))
            {
                if (_gfx.DlssgPreset != preset)
                {
                    _gfx.DlssgPreset = preset;
                    int rc = _gfx.ApplyDlssgPreset();
                    if (rc == 0)
                    {
                        _statusMessage = Tr(
                            $"DLSS-G preset {label} saved to NVIDIA profile (restart game to apply).",
                            $"DLSS-G пресет {label} записан в профиль NVIDIA (применится при перезапуске).");
                        _statusIsSuccess = true;
                    }
                    else
                    {
                        _statusMessage = Tr(
                            $"Failed to write NVIDIA profile (code {rc}).",
                            $"Не удалось записать профиль NVIDIA (код {rc}).");
                        _statusIsSuccess = false;
                    }
                }
            }
        }

        private void DrawModeBtn(string label, GfxMode mode)
        {
            if (GUILayout.Button(label, _gfx.Mode == mode ? _theme.PillActiveStyle : _theme.PillStyle))
            {
                if (_gfx.Mode != mode)
                {
                    _gfx.Mode = mode;
                    _gfx.ApplyMsaaPolicy();
                    _gfx.NotifyHistoryReset();
                    _statusMessage = string.Empty;
                }
            }
        }

        private void DrawQualityBtn(string label, GfxQuality q)
        {
            if (GUILayout.Button(label, _gfx.Quality == q ? _theme.PillActiveStyle : _theme.PillStyle))
            {
                if (_gfx.Quality != q)
                {
                    _gfx.Quality = q;
                    _gfx.NotifyHistoryReset();
                    _statusMessage = string.Empty;
                }
            }
        }

        private void DrawReflexBtn(string label, GfxReflexMode r)
        {
            if (GUILayout.Button(label, _gfx.ReflexMode == r ? _theme.PillActiveStyle : _theme.PillStyle))
            {
                if (_gfx.ReflexMode != r)
                {
                    _gfx.ReflexMode = r;
                    _gfx.ApplyReflexMode();
                    _statusMessage = string.Empty;
                }
            }
        }

        private void DrawFgBtn(string label, GfxFrameGenMode fg)
        {
            if (GUILayout.Button(label, _gfx.FrameGenMode == fg ? _theme.PillActiveStyle : _theme.PillStyle))
            {
                if (_gfx.FrameGenMode != fg)
                {
                    _gfx.FrameGenMode = fg;
                    _gfx.ApplyFrameGenMode();
                    _statusMessage = string.Empty;
                }
            }
        }
    }
}
