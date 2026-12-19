using System;
using UnityEngine;

namespace KspRustAccel
{
    /// <summary>
    /// Deep Orbital Slate theme matching KSPForever.exe launcher.
    /// Caches solid/bordered Texture2D backgrounds and reusable IMGUI styles.
    /// </summary>
    internal sealed class OverlayTheme : IDisposable
    {
        public static readonly Color BgWindow = Hex(0x0E141E, 0.96f);
        public static readonly Color BorderWindow = Hex(0x253247, 1.0f);
        public static readonly Color BgCard = Hex(0x151D2B, 0.98f);
        public static readonly Color BorderCard = Hex(0x233044, 1.0f);
        public static readonly Color BgButton = Hex(0x1E293B, 1.0f);
        public static readonly Color BgButtonHover = Hex(0x273549, 1.0f);
        public static readonly Color BgActive = Hex(0x1BA6C4, 1.0f);
        public static readonly Color BgActiveHover = Hex(0x22B8D8, 1.0f);
        public static readonly Color BgPrimary = Hex(0x0EA5E9, 1.0f);
        public static readonly Color BgPrimaryHover = Hex(0x22C5D8, 1.0f);
        public static readonly Color BgBadge = Hex(0x112736, 1.0f);
        public static readonly Color BorderBadge = Hex(0x1E5F74, 1.0f);
        public static readonly Color BgCloseHover = Hex(0x7F1D1D, 1.0f);

        public static readonly Color TextPrimary = Hex(0xE8EEF7, 1.0f);
        public static readonly Color TextSecondary = Hex(0x8FA1B8, 1.0f);
        public static readonly Color TextAccent = Hex(0x4DD9F0, 1.0f);
        public static readonly Color TextSuccess = Hex(0x34D399, 1.0f);
        public static readonly Color TextWarning = Hex(0xF59E0B, 1.0f);

        private bool _initialized;

        private Texture2D _windowTex;
        private Texture2D _cardTex;
        private Texture2D _btnTex;
        private Texture2D _btnHoverTex;
        private Texture2D _activeTex;
        private Texture2D _activeHoverTex;
        private Texture2D _primaryTex;
        private Texture2D _primaryHoverTex;
        private Texture2D _badgeTex;
        private Texture2D _closeHoverTex;
        private Texture2D _sliderTrackTex;
        private Texture2D _sliderThumbTex;

        public GUIStyle WindowStyle { get; private set; }
        public GUIStyle CardStyle { get; private set; }
        public GUIStyle HeaderTitleStyle { get; private set; }
        public GUIStyle HeaderSubtitleStyle { get; private set; }
        public GUIStyle FpsBadgeStyle { get; private set; }
        public GUIStyle SectionTitleStyle { get; private set; }
        public GUIStyle HintStyle { get; private set; }
        public GUIStyle HintRightStyle { get; private set; }
        public GUIStyle WarningRightStyle { get; private set; }
        public GUIStyle StatusStyle { get; private set; }
        public GUIStyle StatusSuccessStyle { get; private set; }
        public GUIStyle PillStyle { get; private set; }
        public GUIStyle PillActiveStyle { get; private set; }
        public GUIStyle PresetStyle { get; private set; }
        public GUIStyle PrimaryBtnStyle { get; private set; }
        public GUIStyle SecondaryBtnStyle { get; private set; }
        public GUIStyle TabStyle { get; private set; }
        public GUIStyle TabActiveStyle { get; private set; }
        public GUIStyle CloseBtnStyle { get; private set; }
        public GUIStyle SliderStyle { get; private set; }
        public GUIStyle SliderThumbStyle { get; private set; }
        public GUIStyle TableHeaderStyle { get; private set; }
        public GUIStyle TableRowStyle { get; private set; }

        public void EnsureInitialized()
        {
            if (_initialized) return;
            _initialized = true;

            _windowTex = MakeBorderedTex(BgWindow, BorderWindow);
            _cardTex = MakeBorderedTex(BgCard, BorderCard);
            _btnTex = MakeBorderedTex(BgButton, BorderCard);
            _btnHoverTex = MakeBorderedTex(BgButtonHover, Hex(0x3B4E6B, 1.0f));
            _activeTex = MakeBorderedTex(BgActive, Hex(0x4DD9F0, 1.0f));
            _activeHoverTex = MakeBorderedTex(BgActiveHover, Hex(0x7DE6F5, 1.0f));
            _primaryTex = MakeBorderedTex(BgPrimary, Hex(0x38BDF8, 1.0f));
            _primaryHoverTex = MakeBorderedTex(BgPrimaryHover, Hex(0x67E8F9, 1.0f));
            _badgeTex = MakeBorderedTex(BgBadge, BorderBadge);
            _closeHoverTex = MakeBorderedTex(BgCloseHover, Hex(0xDC2626, 1.0f));
            _sliderTrackTex = MakeSolidTex(Hex(0x253247, 1.0f));
            _sliderThumbTex = MakeBorderedTex(BgActive, Hex(0xA5F3FC, 1.0f));

            WindowStyle = new GUIStyle
            {
                normal = { background = _windowTex, textColor = TextPrimary },
                border = new RectOffset(1, 1, 1, 1),
                padding = new RectOffset(14, 14, 12, 12)
            };

            CardStyle = new GUIStyle
            {
                normal = { background = _cardTex, textColor = TextPrimary },
                border = new RectOffset(1, 1, 1, 1),
                padding = new RectOffset(12, 12, 9, 9),
                margin = new RectOffset(0, 0, 0, 8)
            };

            HeaderTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 17,
                fontStyle = FontStyle.Bold,
                normal = { textColor = TextPrimary },
                margin = new RectOffset(0, 0, 0, 0),
                padding = new RectOffset(0, 0, 0, 0)
            };

            HeaderSubtitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                normal = { textColor = TextSecondary },
                margin = new RectOffset(0, 0, 0, 0),
                padding = new RectOffset(0, 0, 0, 0)
            };

            FpsBadgeStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { background = _badgeTex, textColor = TextAccent },
                border = new RectOffset(1, 1, 1, 1),
                padding = new RectOffset(10, 10, 4, 4),
                margin = new RectOffset(0, 6, 4, 0)
            };

            SectionTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = TextPrimary },
                margin = new RectOffset(0, 0, 0, 4),
                padding = new RectOffset(0, 0, 0, 0)
            };

            HintStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                wordWrap = true,
                normal = { textColor = TextSecondary },
                margin = new RectOffset(0, 0, 3, 0),
                padding = new RectOffset(0, 0, 0, 0)
            };

            HintRightStyle = new GUIStyle(HintStyle)
            {
                alignment = TextAnchor.MiddleRight,
                wordWrap = false,
                margin = new RectOffset(0, 0, 0, 4)
            };

            WarningRightStyle = new GUIStyle(HintRightStyle)
            {
                normal = { textColor = TextWarning }
            };

            StatusStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = TextSecondary },
                margin = new RectOffset(8, 0, 0, 0),
                padding = new RectOffset(0, 0, 0, 0)
            };

            StatusSuccessStyle = new GUIStyle(StatusStyle)
            {
                normal = { textColor = TextSuccess }
            };

            PillStyle = MakeButtonStyle(_btnTex, _btnHoverTex, TextPrimary, FontStyle.Normal, 12, 26);
            PillActiveStyle = MakeButtonStyle(_activeTex, _activeHoverTex, Hex(0x06202B, 1.0f), FontStyle.Bold, 12, 26);
            PresetStyle = MakeButtonStyle(_btnTex, _btnHoverTex, TextAccent, FontStyle.Bold, 12, 28);
            PrimaryBtnStyle = MakeButtonStyle(_primaryTex, _primaryHoverTex, Hex(0x06202B, 1.0f), FontStyle.Bold, 12, 30);
            SecondaryBtnStyle = MakeButtonStyle(_btnTex, _btnHoverTex, TextPrimary, FontStyle.Normal, 12, 30);

            TabStyle = MakeButtonStyle(_btnTex, _btnHoverTex, TextSecondary, FontStyle.Normal, 12, 28);
            TabActiveStyle = MakeButtonStyle(_activeTex, _activeHoverTex, Hex(0x06202B, 1.0f), FontStyle.Bold, 12, 28);

            CloseBtnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                fixedWidth = 28,
                fixedHeight = 28,
                normal = { background = _btnTex, textColor = TextSecondary },
                hover = { background = _closeHoverTex, textColor = Color.white },
                active = { background = _closeHoverTex, textColor = Color.white },
                border = new RectOffset(1, 1, 1, 1),
                margin = new RectOffset(0, 0, 4, 0)
            };

            SliderStyle = new GUIStyle(GUI.skin.horizontalSlider)
            {
                normal = { background = _sliderTrackTex },
                fixedHeight = 6,
                margin = new RectOffset(2, 2, 8, 6)
            };

            SliderThumbStyle = new GUIStyle(GUI.skin.horizontalSliderThumb)
            {
                normal = { background = _sliderThumbTex },
                hover = { background = _activeHoverTex },
                active = { background = _activeHoverTex },
                fixedWidth = 14,
                fixedHeight = 14,
                border = new RectOffset(1, 1, 1, 1)
            };

            TableHeaderStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                normal = { textColor = TextAccent },
                padding = new RectOffset(2, 2, 2, 2)
            };

            TableRowStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                normal = { textColor = TextPrimary },
                padding = new RectOffset(2, 2, 1, 1)
            };
        }

        private static GUIStyle MakeButtonStyle(
            Texture2D normalTex,
            Texture2D hoverTex,
            Color textColor,
            FontStyle fontStyle,
            int fontSize,
            float height)
        {
            return new GUIStyle(GUI.skin.button)
            {
                fontSize = fontSize,
                fontStyle = fontStyle,
                alignment = TextAnchor.MiddleCenter,
                fixedHeight = height,
                border = new RectOffset(1, 1, 1, 1),
                padding = new RectOffset(8, 8, 2, 2),
                margin = new RectOffset(2, 2, 1, 1),
                normal = { background = normalTex, textColor = textColor },
                hover = { background = hoverTex, textColor = textColor },
                active = { background = hoverTex, textColor = textColor },
                focused = { background = normalTex, textColor = textColor }
            };
        }

        private static Color Hex(uint rgb, float alpha)
        {
            float r = ((rgb >> 16) & 0xFF) / 255f;
            float g = ((rgb >> 8) & 0xFF) / 255f;
            float b = (rgb & 0xFF) / 255f;
            return new Color(r, g, b, alpha);
        }

        private static Texture2D MakeSolidTex(Color color)
        {
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            tex.SetPixel(0, 0, color);
            tex.Apply(false, true);
            return tex;
        }

        private static Texture2D MakeBorderedTex(Color fill, Color border)
        {
            const int size = 3;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool isBorder = x == 0 || y == 0 || x == size - 1 || y == size - 1;
                    tex.SetPixel(x, y, isBorder ? border : fill);
                }
            }
            tex.Apply(false, true);
            return tex;
        }

        public void Dispose()
        {
            DestroyTex(ref _windowTex);
            DestroyTex(ref _cardTex);
            DestroyTex(ref _btnTex);
            DestroyTex(ref _btnHoverTex);
            DestroyTex(ref _activeTex);
            DestroyTex(ref _activeHoverTex);
            DestroyTex(ref _primaryTex);
            DestroyTex(ref _primaryHoverTex);
            DestroyTex(ref _badgeTex);
            DestroyTex(ref _closeHoverTex);
            DestroyTex(ref _sliderTrackTex);
            DestroyTex(ref _sliderThumbTex);
            _initialized = false;
        }

        private static void DestroyTex(ref Texture2D tex)
        {
            if (tex != null)
            {
                UnityEngine.Object.Destroy(tex);
                tex = null;
            }
        }
    }
}
