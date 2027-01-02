namespace MyCoolPlayer.MainProject.UI.Components;

/// <summary>Centralized PascalCase CSS class constants for <see cref="PlayerPanel"/>.</summary>
public static class PlayerPanelClasses
{
    public const string Deck = "PlayerPanelDeck";
    public const string NowRow = "PlayerPanelNowRow";
    public const string NowInfo = "PlayerPanelNowInfo";
    public const string NowTextStack = "PlayerPanelNowTextStack";
    public const string NowTitleRow = "PlayerPanelNowTitleRow";
    public const string NowTitle = "PlayerPanelNowTitle";
    public const string NowTitleMuted = "PlayerPanelNowTitleMuted";
    public const string NowTitleClickable = "PlayerPanelNowTitleClickable";
    public const string NowArtist = "PlayerPanelNowArtist";
    public const string NowMeta = "PlayerPanelNowMeta";
    public const string ResumeChip = "PlayerPanelResumeChip";
    public const string FormatTag = "PlayerPanelFormatTag";

    public const string VisualizerModes = "PlayerPanelVisualizerModes";
    public const string VisualizerMode = "PlayerPanelVisualizerMode";
    public const string VisualizerModeOn = "PlayerPanelVisualizerModeOn";
    public const string VisualizerDropdownWrap = "PlayerPanelVizDropdownWrap";
    public const string VisualizerDropdownButton = "PlayerPanelVizDropdownButton";
    public const string VisualizerDropdownMenu = "PlayerPanelVizDropdownMenu";
    public const string VisualizerDropdownItem = "PlayerPanelVizDropdownItem";
    public const string VisualizerDropdownItemOn = "PlayerPanelVizDropdownItemOn";
    public const string VisualizerWrap = "PlayerPanelVisualizerWrap";
    public const string CoverBackdrop = "PlayerPanelCoverBackdrop";
    public const string AmbientGlow = "PlayerPanelAmbientGlow";
    public const string StageDockOverlay = "PlayerPanelStageDockOverlay";
    public const string VisualizerCanvas = "PlayerPanelVisualizerCanvas";
    public const string ErrorBar = "PlayerPanelErrorBar";
    public const string VolumeWrap = "PlayerPanelVolumeWrap";
    public const string VolumeTick100 = "PlayerPanelVolumeTick100";
    public const string ShadeSeekWrap = "PlayerPanelShadeSeekWrap";
    public const string ShadeVolumeWrap = "PlayerPanelShadeVolumeWrap";

    public const string SeekRow = "PlayerPanelSeekRow";
    public const string TimeButton = "PlayerPanelTimeButton";
    public const string AbChip = "PlayerPanelAbChip";

    public const string TransportRow = "PlayerPanelTransportRow";
    public const string TransportLeft = "PlayerPanelTransportLeft";
    public const string TransportRight = "PlayerPanelTransportRight";
    public const string EditHint = "PlayerPanelEditHint";

    public const string InfoBadge = "PlayerPanelInfoBadge";
    public const string InfoBadgeOn = "PlayerPanelInfoBadgeOn";
    public const string GuidChip = "PlayerPanelGuidChip";
    public const string PassportGroup = "PlayerPanelPassportGroup";
    public const string PassportPill = "PlayerPanelPassportPill";
    public const string ChipBadge = "PlayerPanelChipBadge";
    public const string StatusPill = "PlayerPanelStatusPill";
    public const string StatusPillSidecar = "PlayerPanelStatusPillSidecar";
    public const string StatusPillLoop = "PlayerPanelStatusPillLoop";
    public const string StatusPillQueue = "PlayerPanelStatusPillQueue";
    public const string StatusPillWarn = "PlayerPanelStatusPillWarn";
    public const string SubsongPill = "PlayerPanelSubsongPill";
    public const string SubsongStep = "PlayerPanelSubsongStep";
    public const string SubsongJump = "PlayerPanelSubsongJump";

    public const string IconButton = "PlayerPanelIconButton";
    public const string IconButtonOn = "PlayerPanelIconButtonOn";
    public const string IconButtonMuted = "PlayerPanelIconButtonMuted";
    public const string IconButtonClose = "PlayerPanelIconButtonClose";
    public const string VolumeSlider = "PlayerPanelVolumeSlider";
    public const string VolumePercent = "PlayerPanelVolumePercent";
    public const string VolumePercentBoost = "PlayerPanelVolumePercentBoost";
    public const string VolumePercentMuted = "PlayerPanelVolumePercentMuted";

    public const string ShadeBar = "PlayerPanelShadeBar";
    public const string ShadeDrag = "PlayerPanelShadeDrag";
    public const string ShadeTitle = "PlayerPanelShadeTitle";
    public const string ShadeTitleMuted = "PlayerPanelShadeTitleMuted";
    public const string ShadeControls = "PlayerPanelShadeControls";

    public const string VideoStageLayer = "PlayerPanelVideoStageLayer";
    public const string VizSlotBox = "PlayerPanelVizSlotBox";
    public const string VizSlotBoxEditing = "PlayerPanelVizSlotBoxEditing";
    public const string VizSlotHeader = "PlayerPanelVizSlotHeader";
    public const string VizSlotResize = "PlayerPanelVizSlotResize";
    public const string StageHudTop = "PlayerPanelStageHudTop";
    public const string StageHudVisible = "PlayerPanelStageHudVisible";
    public const string StageHudGroup = "PlayerPanelStageHudGroup";
    public const string StageHudChip = "PlayerPanelStageHudChip";
    public const string StageHudChipOn = "PlayerPanelStageHudChipOn";
    public const string StageFsBtn = "PlayerPanelStageFsBtn";
    public const string QualityDrawer = "PlayerPanelQualityDrawer";
    public const string VolStepPopup = "PlayerPanelVolStepPopup";
    public const string VolStepInput = "PlayerPanelVolStepInput";

    /// <summary>Returns the category accent class name (<c>PlayerCategory1</c>..<c>PlayerCategory6</c>).</summary>
    public static string CategoryClass(int category) => $"PlayerCategory{Math.Clamp(category, 1, 6)}";
}
