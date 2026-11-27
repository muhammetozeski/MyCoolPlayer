using System.Globalization;

namespace MyCoolPlayer.MainProject.Constants.ThemeConstants
{
    /// <summary> Density levels for <see cref="AppStyles.BuildAcrylicStyle"/>: each maps to one of the Surface* tokens. </summary>
    public enum AcrylicLevel
    {
        Subtle,
        Normal,
        Strong,
        TintPrimary,
        TintAccent
    }

    /// <summary> Builds reusable CSS fragments — shadows, glows, the glass/acrylic surface block, aurora backdrop, and central UI typography — from the active theme and settings. </summary>
    public static class AppStyles
    {
        /// <summary> Builds a CSS shadow string (x/y offset, blur radius, color, opacity); shared by both box-shadow and text-shadow. </summary>
        public static string GetShadow(int x, int y, int blur, Color color, float opacity)
            => $"{x}px {y}px {blur}px rgba({(int)(color.Red * 255)}, {(int)(color.Green * 255)}, {(int)(color.Blue * 255)}, {opacity.ToString(CultureInfo.InvariantCulture)})";

        public static string ShadowSoft => GetShadow(0, 4, 12, Colors.Black, 0.05f);
        public static string ShadowMedium => GetShadow(0, 10, 25, Colors.Black, 0.15f);
        public static string ShadowHeavy => GetShadow(0, 20, 40, Colors.Black, 0.25f);
        public static string ShadowPrimaryGlow => GetShadow(0, 8, 20, AppColors.Primary, 0.3f);
        public static string ShadowErrorGlow => GetShadow(0, 10, 20, AppColors.Error, 0.4f);

        /// <summary> Same shape as <see cref="ShadowPrimaryGlow"/> but tinted by an arbitrary color so gradient cards can glow in their own hue. </summary>
        public static string GetGlow(Color tint, float opacity = 0.3f) => GetShadow(0, 8, 20, tint, opacity);

        /// <summary> Black drop / text shadow — the common case, so call sites skip passing Colors.Black each time. </summary>
        public static string GetShadow(int x, int y, int blur, float opacity) => GetShadow(x, y, blur, Colors.Black, opacity);

        /// <summary> Translucent black darkening layer for image overlays and modal backdrops — one central "scrim" so every dimming surface stays consistent. </summary>
        public static string Scrim(float opacity) => Colors.Black.WithAlpha(opacity).ToRgbaHex(true);

        const float BackdropScrimOpacity = 0.4f;

        /// <summary>
        /// Builds the CSS for the full-screen layer that sits BEHIND a modal card: a normal backdrop blur plus a
        /// dark scrim and boosted saturation, so the whole viewport reads as color-mixing glass.
        /// </summary>
        public static string BuildBackdropFrost(int blur = AppMeasures.Blur.Normal)
            => $"background:{Scrim(BackdropScrimOpacity)};" +
               $"backdrop-filter:blur({blur}px) saturate(160%);-webkit-backdrop-filter:blur({blur}px) saturate(160%);";

        const float StrongFrostDarkOpacity = 0.82f;

        /// <summary>
        /// Produces a full glass-morphism CSS declaration block: translucent background, blur, hairline
        /// border, and dual inset highlight/shadow that fakes the top-edge light reflection of real glass.
        /// </summary>
        public static string BuildAcrylicStyle(AcrylicLevel level = AcrylicLevel.Normal, int blur = AppMeasures.Blur.Normal)
        {
            Color bg = level switch
            {
                AcrylicLevel.Subtle => AppColors.SurfaceSubtle,
                AcrylicLevel.Strong => AppColors.SurfaceStrong,
                AcrylicLevel.TintPrimary => AppColors.SurfaceTintPrimary,
                AcrylicLevel.TintAccent => AppColors.SurfaceTintAccent,
                _ => AppColors.SurfaceNormal
            };

            string background = level == AcrylicLevel.Strong
                ? $"linear-gradient({bg.ToRgbaHex(true)}, {bg.ToRgbaHex(true)}), " +
                  $"linear-gradient({AppColors.BackgroundDeep.WithAlpha(StrongFrostDarkOpacity).ToRgbaHex(true)}, {AppColors.BackgroundDeep.WithAlpha(StrongFrostDarkOpacity).ToRgbaHex(true)})"
                : bg.ToRgbaHex(true);

            return $"background:{background};" +
                   $"backdrop-filter:blur({blur}px) saturate(140%);-webkit-backdrop-filter:blur({blur}px) saturate(140%);" +
                   $"border:1px solid {AppColors.GlassBorderDefault.ToRgbaHex(true)};" +
                   $"box-shadow:inset 0 1px 0 {AppColors.GlassBorderTop.ToRgbaHex(true)}," +
                   $"inset 0 -1px 0 {AppColors.GlassBorderBottom.ToRgbaHex(true)},{ShadowSoft};";
        }

        /// <summary> The frosted bar surface shared by the top header and the bottom navigation. </summary>
        public static string BuildBarSurface(bool pinnedToBottom)
        {
            string innerEdge = pinnedToBottom
                ? $"border-top-left-radius:{AppMeasures.Radius.XLarge}px;border-top-right-radius:{AppMeasures.Radius.XLarge}px;border-bottom:none;"
                : $"border-bottom-left-radius:{AppMeasures.Radius.XLarge}px;border-bottom-right-radius:{AppMeasures.Radius.XLarge}px;border-top:none;";
            return BuildAcrylicStyle(AcrylicLevel.Subtle, AppMeasures.Blur.Strong) + innerEdge + "border-left:none;border-right:none;";
        }

        /// <summary> Stacks the active theme's AuroraStops as overlapping radial gradients on top of a vertical base gradient. </summary>
        public static string BuildAuroraBackground()
        {
            string baseGrad = $"linear-gradient(180deg, {AppColors.BackgroundBase.ToRgbaHex(true)} 0%, {AppColors.BackgroundDeep.ToRgbaHex(true)} 100%)";
            if (AppColors.AuroraStops.Length == 0)
            {
                return $"background:{baseGrad};";
            }

            string radials = string.Join(", ", AppColors.AuroraStops.Select(s =>
                $"radial-gradient(ellipse {s.Size} at {s.Position}, {s.Color.WithAlpha(0.55f).ToRgbaHex(true)} 0%, transparent 70%)"));
            return $"background:{radials}, {baseGrad};";
        }

        public const float MinFontSizePx = 9.5f;
        public const float MaxFontSizePx = 18.0f;
        public const float DefaultFontSizePx = 12.0f;
        public const int MinFontWeightOffset = -200;
        public const int MaxFontWeightOffset = 500;
        public const int MinEffectiveFontWeight = 200;
        public const int MaxEffectiveFontWeight = 900;

        /// <summary>Scale multiplier derived from the persisted UI base font size relative to the 12px default.</summary>
        public static float UiFontScale =>
            Math.Clamp(Settings.UiFontSizePx.Value, MinFontSizePx, MaxFontSizePx) / DefaultFontSizePx;

        /// <summary>Proportional height of each virtualized track row so larger fonts never clip vertically.</summary>
        public static int TrackRowHeightPx =>
            (int)Math.Clamp(MathF.Round(30f * UiFontScale), 26f, 44f);

        /// <summary>Proportional height of each playlist sidebar row so larger fonts stay readable.</summary>
        public static int PlaylistRowHeightPx =>
            (int)Math.Clamp(MathF.Round(28f * UiFontScale), 24f, 42f);

        /// <summary>Scales a base CSS pixel size proportionally to the user's chosen UI font size.</summary>
        public static string ScaleFontSize(double basePx)
        {
            double scaled = Math.Clamp(basePx * UiFontScale, 8.5, 96.0);
            return $"{scaled.ToString("0.##", CultureInfo.InvariantCulture)}px";
        }

        /// <summary>
        /// Applies the user's integer font-weight offset (positive or negative) onto any element's natural weight,
        /// clamped to a readable floor (200) and upper ceiling (900).
        /// </summary>
        public static int ResolveFontWeight(int baseWeight)
        {
            int offset = Math.Clamp(Settings.UiFontWeightOffset.Value, MinFontWeightOffset, MaxFontWeightOffset);
            return Math.Clamp(baseWeight + offset, MinEffectiveFontWeight, MaxEffectiveFontWeight);
        }

        /// <summary>Builds the active CSS font-family stack for the whole application or a preview entry.</summary>
        public static string BuildUiFontFamily(string? familyOverride = null)
        {
            string raw = (familyOverride ?? Settings.UiFontFamily.Value ?? "Segoe UI").Trim();
            if (string.IsNullOrEmpty(raw)) raw = "Segoe UI";
            string safe = raw.Replace("\"", string.Empty).Replace(";", string.Empty);

            string segoeFallback = string.Equals(safe, "Segoe UI", StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : "\"Segoe UI\", ";
            return $"\"{safe}\", {segoeFallback}\"Segoe UI Emoji\", \"Segoe UI Symbol\", -apple-system, BlinkMacSystemFont, Roboto, Arial, sans-serif";
        }
    }
}
