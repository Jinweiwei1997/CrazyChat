using UnityEngine;
using UnityEngine.UI;

namespace CrazyChat.Overlay
{
    public static class OverlaySkin
    {
        public const string Minimal = "minimal";
        public const string Basic = "basic";
        public const float OpenWindowScale = 1.3f;
        public const float SettingsChatWidthScale = 0.7f;

        const string ResVertical = "Overlay/Skins/basic/panel_vertical";
        const string ResHorizontal = "Overlay/Skins/basic/panel_horizontal";
        const string ArtVertical = "Assets/Art/Package/Basic/Textures/panel_vertical.png";
        const string ArtHorizontal = "Assets/Art/Package/Basic/Textures/panel_horizontal.png";

        static readonly Color BasicText = new Color(0.18f, 0.20f, 0.24f, 1f);
        static readonly Color BasicMuted = new Color(0.40f, 0.42f, 0.48f, 1f);
        static readonly Color BasicAccent = new Color(0.76f, 0.86f, 1f, 1f);
        static readonly Color BasicDanger = new Color(1f, 0.78f, 0.78f, 1f);
        static readonly Color BasicWell = new Color(0.93f, 0.94f, 0.96f, 1f);
        static readonly Color BasicMine = new Color(0.72f, 0.84f, 1f, 1f);

        static string _id = Minimal;
        static Sprite _panelVertical;
        static Sprite _panelHorizontal;
        static bool _triedLoad;
        static float _themeHue = 0.95f;
        static float _themeIntensity = 0.24f;

        public static string Id => _id;

        public static bool IsBasic => _id == Basic;

        public static string Label => IsBasic ? "Basic" : "极简";

        public static Color Text => IsBasic ? BasicText : Color.white;

        public static Color TextMuted => IsBasic ? BasicMuted : OverlaySprites.TextMuted;

        public static Color SettingsText => Color.white;

        public static Color SettingsMuted => new Color(1f, 1f, 1f, 0.72f);

        public static Color PresetBackground(int theme) => theme == 2
            ? new Color(0.98f, 0.98f, 0.98f, 1f)
            : new Color(0.118f, 0.118f, 0.118f, 1f);

        public static void ConfigureAppearance(float hue, float intensity)
        {
            _themeHue = Mathf.Repeat(hue, 1f);
            _themeIntensity = Mathf.Clamp01(intensity);
        }

        public static bool ReduceTransparency => false;

        public static Color ThemeBackground(int theme) => Tint(BaseBackground(theme));

        public static Color ThemeHeader(int theme) =>
            Shade(Tint(BaseBackground(theme)), IsLight(theme) ? -0.015f : -0.20f);

        public static Color ThemeSection(int theme) =>
            Shade(Tint(BaseBackground(theme)), IsLight(theme) ? -0.03f : -0.14f);

        public static Color ThemeControl(int theme) =>
            Shade(Tint(BaseBackground(theme)), IsLight(theme) ? -0.04f : 0.066f);

        public static Color ThemeAccent(int theme) =>
            Color.Lerp(NeutralAccent(theme), HueColor(_themeHue), _themeIntensity);

        public static Color ThemeAccentText(int theme) =>
            IsLightColor(ThemeAccent(theme)) ? Color.black : Color.white;

        /// <summary>压在实心底色上的图标/文字色。</summary>
        public static Color ContrastText(Color background) =>
            IsLightColor(background) ? Color.black : Color.white;

        public static Color ThemeMuted(int theme) => IsLight(theme)
            ? new Color(0.34f, 0.34f, 0.34f, 1f)
            : Color.Lerp(SettingsThemeText(theme), Tint(BaseBackground(theme)), 0.42f);

        public static Color ThemeHover(int theme) => WithAlpha(
            Color.Lerp(
                SettingsThemeText(theme),
                ThemeAccent(theme),
                _themeIntensity * 0.35f),
            IsLight(theme) ? 0.06f : 0.08f);

        public static Color ThemeDivider(int theme) =>
            Shade(Tint(BaseBackground(theme)), IsLight(theme) ? -0.07f : 0.133f);

        public static Color ThemeInputBackground(int theme) =>
            Shade(Tint(BaseBackground(theme)), IsLight(theme) ? -0.025f : 0.007f);

        public static Color ThemeDanger(int theme) => IsLight(theme)
            ? new Color(0.78f, 0.18f, 0.18f, 1f)
            : new Color(0.96f, 0.53f, 0.44f, 1f);

        public static Color ThemeSuccess(int theme) => IsLight(theme)
            ? new Color(0.18f, 0.62f, 0.32f, 1f)
            : new Color(0.42f, 0.84f, 0.54f, 1f);

        public static Color CheckinSuccess(int theme)
        {
            // 浅色主题略加深圆底，两种主题都保留深色对勾。
            Color green = new Color32(133, 175, 55, 255);
            return IsLight(theme) ? Color.Lerp(green, ThemeSuccess(theme), 0.5f) : green;
        }

        // 从正上方开始逆时针，与打卡光线的朝向一一对应。
        static readonly Color32[] CheckinRayColors =
        {
            new Color32(187, 89, 146, 255), new Color32(137, 181, 58, 255),
            new Color32(71, 128, 220, 255), new Color32(235, 136, 13, 255),
            new Color32(178, 97, 239, 255), new Color32(141, 177, 82, 255),
            new Color32(228, 102, 177, 255), new Color32(88, 172, 197, 255)
        };

        public static Color CheckinRayColor(int theme, int index)
        {
            Color color = CheckinRayColors[index];
            return IsLight(theme) ? Color.Lerp(color, Color.black, 0.15f) : color;
        }

        public static Color SettingsThemeText(int theme)
        {
            return IsLight(theme)
                ? Color.black
                : Color.white;
        }

        public static Color SettingsEntryIconColor(int theme)
        {
            return IsLight(theme)
                ? new Color(0.94f, 0.94f, 0.94f, 1f)
                : new Color(0.14f, 0.14f, 0.15f, 1f);
        }

        public static Color InputIconColor(int theme)
        {
            return ThemeAccent(theme);
        }

        static Color BaseBackground(int theme) => PresetBackground(theme);

        public static Color ColorFromHue(float hue)
        {
            return HueColor(hue);
        }

        public static Color ColorFromHue(float hue, float intensity)
        {
            return Color.Lerp(
                new Color(0.58f, 0.58f, 0.58f, 1f),
                HueColor(hue),
                Mathf.Clamp01(intensity));
        }

        static Color HueColor(float hue) =>
            Color.HSVToRGB(Mathf.Repeat(hue, 1f), 0.90f, 0.96f);

        static Color NeutralAccent(int theme) => IsLight(theme)
            ? new Color(0.42f, 0.42f, 0.42f, 1f)
            : new Color(0.58f, 0.58f, 0.58f, 1f);

        static Color Tint(Color neutral)
        {
            Color.RGBToHSV(neutral, out _, out _, out var value);
            var tintSaturation = IsLightColor(neutral) ? 0.07f : 0.45f;
            var tint = Color.HSVToRGB(_themeHue, tintSaturation, value);
            tint.a = neutral.a;
            return Color.Lerp(neutral, tint, _themeIntensity);
        }

        static bool IsLightColor(Color color) =>
            color.r * 0.2126f + color.g * 0.7152f + color.b * 0.0722f >= 0.55f;

        static bool IsLight(int theme)
        {
            return IsLightColor(BaseBackground(theme));
        }

        static Color Shade(Color color, float amount)
        {
            var target = amount >= 0f ? Color.white : Color.black;
            var result = Color.Lerp(color, target, Mathf.Abs(amount));
            result.a = 1f;
            return result;
        }

        static Color WithAlpha(Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }

        public static void Set(string id)
        {
            _id = id == Basic ? Basic : Minimal;
        }

        public static void ApplyPanel(Image image)
        {
            if (image == null)
            {
                return;
            }

            if (IsBasic)
            {
                ClearFx(image);
                ApplySliced(image, PanelVertical, Color.white, 5f);
                return;
            }

            OverlaySprites.StylePanel(image);
        }

        public static void ApplyButton(Image image, bool accent = false, bool danger = false, bool well = false)
        {
            if (image == null)
            {
                return;
            }

            if (IsBasic)
            {
                ClearFx(image);
                var tint = Color.white;
                if (danger)
                {
                    tint = BasicDanger;
                }
                else if (accent)
                {
                    tint = BasicAccent;
                }
                else if (well)
                {
                    tint = BasicWell;
                }

                ApplySliced(image, PanelHorizontal, tint, 6f);
                return;
            }

            var color = OverlaySprites.Button;
            if (danger)
            {
                color = OverlaySprites.Danger;
            }
            else if (accent)
            {
                color = OverlaySprites.Accent;
            }
            else if (well)
            {
                color = OverlaySprites.Well;
            }

            OverlaySprites.StyleFill(image, color);
        }

        public static void ApplyBubble(Image image, bool mine)
        {
            if (image == null)
            {
                return;
            }

            if (IsBasic)
            {
                ClearFx(image);
                ApplySliced(image, PanelHorizontal, mine ? BasicMine : Color.white, 5.5f);
                return;
            }

            OverlaySprites.StyleFill(image, mine ? OverlaySprites.Accent : OverlaySprites.Button);
        }

        static Sprite PanelVertical
        {
            get
            {
                EnsureLoaded();
                return _panelVertical;
            }
        }

        static Sprite PanelHorizontal
        {
            get
            {
                EnsureLoaded();
                return _panelHorizontal;
            }
        }

        static void EnsureLoaded()
        {
            if (_triedLoad)
            {
                return;
            }

            _triedLoad = true;
            _panelVertical = LoadSprite(ResVertical, ArtVertical);
            _panelHorizontal = LoadSprite(ResHorizontal, ArtHorizontal);
        }

        static Sprite LoadSprite(string resourcesPath, string artPath)
        {
            var sprite = Resources.Load<Sprite>(resourcesPath);
            if (sprite != null)
            {
                return sprite;
            }

#if UNITY_EDITOR
            sprite = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(artPath);
#endif
            return sprite;
        }

        static void ApplySliced(Image image, Sprite sprite, Color color, float ppu)
        {
            if (sprite != null)
            {
                image.sprite = sprite;
                image.pixelsPerUnitMultiplier = ppu;
            }
            else
            {
                image.sprite = OverlaySprites.RoundedRect;
                image.pixelsPerUnitMultiplier = 1f;
            }

            image.type = Image.Type.Sliced;
            image.preserveAspect = false;
            image.color = color;
        }

        static void ClearFx(Image image)
        {
            var shadow = image.GetComponent<Shadow>();
            if (shadow != null)
            {
                shadow.enabled = false;
            }

            var outline = image.GetComponent<Outline>();
            if (outline != null)
            {
                outline.enabled = false;
            }
        }
    }
}
