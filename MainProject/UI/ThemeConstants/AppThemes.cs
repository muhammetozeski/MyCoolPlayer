namespace MyCoolPlayer.MainProject.Constants.ThemeConstants
{
    /// <summary>
    /// Compact, high-density desktop palettes for MyCoolPlayer.
    /// Crisp solid surfaces, tight borders, zero flashy aurora/glow clutter.
    /// </summary>
    public static class AppThemes
    {
        // [Rule] sen, yapay zeka gerizekalı olduğu için FromArgb fonksiyonunun ARGB şeklinde hex kodu beklediğini anlayamıyorsun ve RGBA giriyorsun.
        // bu yüzden FromArgb yerine FromRgba fonksiyonunu kullan. string girebilirsin ona.

        /// <summary>Default palette: crisp compact dark graphite with clean steel-blue accent and neutral borders.</summary>
        public static readonly AppTheme CompactGraphite = new()
        {
            Name = "Compact Graphite",

            BackgroundDeep = Color.FromRgba("#0D0F12"),
            BackgroundBase = Color.FromRgba("#12151A"),

            Primary = Color.FromRgba("#3B82F6"),
            PrimaryLight = Color.FromRgba("#60A5FA"),
            PrimaryDark = Color.FromRgba("#2563EB"),
            Secondary = Color.FromRgba("#64748B"),
            SecondaryDark = Color.FromRgba("#475569"),
            Accent = Color.FromRgba("#E5A00D"),
            AccentDark = Color.FromRgba("#B45309"),

            TextPrimary = Color.FromRgba("#E6E9EF"),
            TextSecondary = Color.FromRgba("#9AA3B2"),
            TextMuted = Color.FromRgba("#636C7B"),

            SurfaceSubtle = Color.FromRgba("#16191F"),
            SurfaceNormal = Color.FromRgba("#1C2028"),
            SurfaceStrong = Color.FromRgba("#242934"),
            SurfaceTintPrimary = Color.FromRgba("#3B82F6").WithAlpha(0.16f),
            SurfaceTintAccent = Color.FromRgba("#E5A00D").WithAlpha(0.15f),
            SurfaceDarken = Color.FromRgba("#0F1116"),

            GlassBorderTop = Color.FromRgba("#323846"),
            GlassBorderBottom = Color.FromRgba("#222630"),
            GlassBorderDefault = Color.FromRgba("#2A303C"),

            TooltipBackground = Color.FromRgba("#1A1E26"),

            Success = Color.FromRgba("#22C55E"),
            SuccessDark = Color.FromRgba("#15803D"),
            Error = Color.FromRgba("#EF4444"),
            ErrorDark = Color.FromRgba("#B91C1C"),
            Warning = Color.FromRgba("#EAB308"),

            TelemetryCyan = Color.FromRgba("#38BDF8"),
            TelemetryAmber = Color.FromRgba("#F59E0B"),
            TelemetryEmerald = Color.FromRgba("#34D399"),
            TelemetryMagenta = Color.FromRgba("#E879F9"),
            TelemetryDim = Color.FromRgba("#64748B"),

            AuroraStops = []
        };

        /// <summary>Compact monochrome terminal palette for tracker/keygen work: matte dark green-black, crisp phosphor text.</summary>
        public static readonly AppTheme KeygenTerminal = new()
        {
            Name = "Keygen Terminal",

            BackgroundDeep = Color.FromRgba("#080B09"),
            BackgroundBase = Color.FromRgba("#0C100E"),

            Primary = Color.FromRgba("#22C55E"),
            PrimaryLight = Color.FromRgba("#4ADE80"),
            PrimaryDark = Color.FromRgba("#15803D"),
            Secondary = Color.FromRgba("#14B8A6"),
            SecondaryDark = Color.FromRgba("#0F766E"),
            Accent = Color.FromRgba("#A3E635"),
            AccentDark = Color.FromRgba("#65A30D"),

            TextPrimary = Color.FromRgba("#DCEFE0"),
            TextSecondary = Color.FromRgba("#7FA388"),
            TextMuted = Color.FromRgba("#4B6652"),

            SurfaceSubtle = Color.FromRgba("#0F1511"),
            SurfaceNormal = Color.FromRgba("#141C17"),
            SurfaceStrong = Color.FromRgba("#1C2720"),
            SurfaceTintPrimary = Color.FromRgba("#22C55E").WithAlpha(0.16f),
            SurfaceTintAccent = Color.FromRgba("#14B8A6").WithAlpha(0.15f),
            SurfaceDarken = Color.FromRgba("#090D0A"),

            GlassBorderTop = Color.FromRgba("#253A2B"),
            GlassBorderBottom = Color.FromRgba("#18261C"),
            GlassBorderDefault = Color.FromRgba("#1F3124"),

            TooltipBackground = Color.FromRgba("#111914"),

            Success = Color.FromRgba("#4ADE80"),
            SuccessDark = Color.FromRgba("#16A34A"),
            Error = Color.FromRgba("#F87171"),
            ErrorDark = Color.FromRgba("#DC2626"),
            Warning = Color.FromRgba("#FACC15"),

            TelemetryCyan = Color.FromRgba("#2DD4BF"),
            TelemetryAmber = Color.FromRgba("#FACC15"),
            TelemetryEmerald = Color.FromRgba("#4ADE80"),
            TelemetryMagenta = Color.FromRgba("#C084FC"),
            TelemetryDim = Color.FromRgba("#4B6652"),

            AuroraStops = []
        };

        /// <summary>Classic Winamp-inspired compact slate deck with crisp amber LCD highlights.</summary>
        public static readonly AppTheme WinampSlate = new()
        {
            Name = "Winamp Slate",

            BackgroundDeep = Color.FromRgba("#111214"),
            BackgroundBase = Color.FromRgba("#16171A"),

            Primary = Color.FromRgba("#D97706"),
            PrimaryLight = Color.FromRgba("#F59E0B"),
            PrimaryDark = Color.FromRgba("#B45309"),
            Secondary = Color.FromRgba("#6B7280"),
            SecondaryDark = Color.FromRgba("#4B5563"),
            Accent = Color.FromRgba("#10B981"),
            AccentDark = Color.FromRgba("#059669"),

            TextPrimary = Color.FromRgba("#EAE6DF"),
            TextSecondary = Color.FromRgba("#A39C90"),
            TextMuted = Color.FromRgba("#6B665D"),

            SurfaceSubtle = Color.FromRgba("#1A1B1F"),
            SurfaceNormal = Color.FromRgba("#212328"),
            SurfaceStrong = Color.FromRgba("#2A2D34"),
            SurfaceTintPrimary = Color.FromRgba("#D97706").WithAlpha(0.18f),
            SurfaceTintAccent = Color.FromRgba("#10B981").WithAlpha(0.15f),
            SurfaceDarken = Color.FromRgba("#121316"),

            GlassBorderTop = Color.FromRgba("#3A3D45"),
            GlassBorderBottom = Color.FromRgba("#25272D"),
            GlassBorderDefault = Color.FromRgba("#31343C"),

            TooltipBackground = Color.FromRgba("#1D1E22"),

            Success = Color.FromRgba("#10B981"),
            SuccessDark = Color.FromRgba("#059669"),
            Error = Color.FromRgba("#EF4444"),
            ErrorDark = Color.FromRgba("#B91C1C"),
            Warning = Color.FromRgba("#F59E0B"),

            TelemetryCyan = Color.FromRgba("#22D3EE"),
            TelemetryAmber = Color.FromRgba("#FBBF24"),
            TelemetryEmerald = Color.FromRgba("#10B981"),
            TelemetryMagenta = Color.FromRgba("#F472B6"),
            TelemetryDim = Color.FromRgba("#78716C"),

            AuroraStops = []
        };

        /// <summary>Ultra-clean flat charcoal monochrome palette.</summary>
        public static readonly AppTheme DeepCharcoal = new()
        {
            Name = "Deep Charcoal",

            BackgroundDeep = Color.FromRgba("#0A0A0B"),
            BackgroundBase = Color.FromRgba("#101012"),

            Primary = Color.FromRgba("#A1A1AA"),
            PrimaryLight = Color.FromRgba("#E4E4E7"),
            PrimaryDark = Color.FromRgba("#71717A"),
            Secondary = Color.FromRgba("#52525B"),
            SecondaryDark = Color.FromRgba("#3F3F46"),
            Accent = Color.FromRgba("#38BDF8"),
            AccentDark = Color.FromRgba("#0284C7"),

            TextPrimary = Color.FromRgba("#F4F4F5"),
            TextSecondary = Color.FromRgba("#A1A1AA"),
            TextMuted = Color.FromRgba("#63636B"),

            SurfaceSubtle = Color.FromRgba("#141416"),
            SurfaceNormal = Color.FromRgba("#1B1B1E"),
            SurfaceStrong = Color.FromRgba("#242428"),
            SurfaceTintPrimary = Color.FromRgba("#A1A1AA").WithAlpha(0.14f),
            SurfaceTintAccent = Color.FromRgba("#38BDF8").WithAlpha(0.15f),
            SurfaceDarken = Color.FromRgba("#0C0C0E"),

            GlassBorderTop = Color.FromRgba("#323238"),
            GlassBorderBottom = Color.FromRgba("#202024"),
            GlassBorderDefault = Color.FromRgba("#27272C"),

            TooltipBackground = Color.FromRgba("#18181B"),

            Success = Color.FromRgba("#22C55E"),
            SuccessDark = Color.FromRgba("#15803D"),
            Error = Color.FromRgba("#EF4444"),
            ErrorDark = Color.FromRgba("#B91C1C"),
            Warning = Color.FromRgba("#EAB308"),

            TelemetryCyan = Color.FromRgba("#38BDF8"),
            TelemetryAmber = Color.FromRgba("#FBBF24"),
            TelemetryEmerald = Color.FromRgba("#4ADE80"),
            TelemetryMagenta = Color.FromRgba("#D946EF"),
            TelemetryDim = Color.FromRgba("#71717A"),

            AuroraStops = []
        };

        public static readonly AppTheme[] All =
        [
            CompactGraphite,
            KeygenTerminal,
            WinampSlate,
            DeepCharcoal
        ];
    }
}
