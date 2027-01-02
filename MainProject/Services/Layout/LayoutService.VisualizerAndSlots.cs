using System.Text.Json;
using MyCoolPlayer.MainProject.Infrastructure;

namespace MyCoolPlayer.MainProject.Services.Layout;

/// <summary>
/// Persisted geometry and render configuration for one visualizer canvas instance inside the main Player stage.
/// Coordinates are stored as stage percentages (0..100) so multiple visualizers scale cleanly across window resizes,
/// work-area maximize, and physical monitor fullscreen.
/// </summary>
public sealed class VisualizerSlotConfig
{
    /// <summary>Unique canvas slot identifier passed to <c>CoreCanvas.CanvasId</c>.</summary>
    public string Id { get; set; } = "viz-" + Guid.NewGuid().ToString("N")[..6];

    /// <summary>Visualizer rendering mode (for example <c>PrecisionBars</c>, <c>Oscilloscope</c>, <c>phase-attractor</c>, <c>corrscope</c>).</summary>
    public string Mode { get; set; } = "PrecisionBars";

    /// <summary>Phase projection variant when <see cref="Mode"/> is <c>phase-attractor</c> (<c>delay</c>, <c>derivative</c>, <c>stereo-xy</c>).</summary>
    public string PhaseVariant { get; set; } = "delay";

    /// <summary>Left offset percentage (0..95) within the stage container.</summary>
    public double XPercent { get; set; }

    /// <summary>Top offset percentage (0..95) within the stage container.</summary>
    public double YPercent { get; set; }

    /// <summary>Width percentage (10..100) within the stage container.</summary>
    public double WidthPercent { get; set; } = 100.0;

    /// <summary>Height percentage (12..100) within the stage container.</summary>
    public double HeightPercent { get; set; } = 100.0;

    /// <summary>Whether this individual visualizer slot is currently visible.</summary>
    public bool Visible { get; set; } = true;
}

public static partial class LayoutService
{
    public const string ZoneHeaderPrefix = "header:";
    public const string ZonePlayerNow = "player-now";
    public const string ZoneTransportRight = "transport-right";
    public const string ZoneTrackerBar = "tracker-bar";
    public const string ZoneChipLabBar = "chiplab-bar";
    public const string ZoneSettingsBar = "settings-bar";

    static readonly Lock VizSlotsLock = new();
    static readonly Lock HiddenSlotsLock = new();
    static List<VisualizerSlotConfig>? _visualizerSlots;
    static HashSet<string>? _hiddenBuiltInSlots;

    /// <summary>Builds the canonical header toolbar zone identifier (<c>header:&lt;panelId&gt;</c>) for any studio window.</summary>
    /// <param name="panelId">Panel identifier.</param>
    /// <returns>Header zone identifier.</returns>
    public static string GetHeaderZoneId(string panelId) =>
        ZoneHeaderPrefix + NormalizePanelIdRaw(panelId).ToLowerInvariant();

    #region Hidden / Moved Built-In UI Slots
    static HashSet<string> EnsureHiddenSlotsLoadedLocked()
    {
        if (_hiddenBuiltInSlots is not null)
            return _hiddenBuiltInSlots;

        _hiddenBuiltInSlots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string raw = Settings.HiddenBuiltInSlotsJson.Value;
        if (!string.IsNullOrWhiteSpace(raw) && raw.Trim() != "[]")
        {
            try
            {
                string[]? parsed = JsonSerializer.Deserialize<string[]>(raw);
                if (parsed is not null)
                {
                    foreach (string id in parsed)
                    {
                        if (!string.IsNullOrWhiteSpace(id))
                            _hiddenBuiltInSlots.Add(id.Trim());
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"Failed parsing HiddenBuiltInSlotsJson; resetting hidden slots: {ex.Message}", LogLevel.Warning, isRun: IsLogEnabled);
                _hiddenBuiltInSlots.Clear();
            }
        }
        return _hiddenBuiltInSlots;
    }

    /// <summary>Returns <see langword="true"/> when a built-in UI element slot was moved away (hidden at its default location).</summary>
    /// <param name="slotId">Built-in element slot identifier.</param>
    public static bool IsBuiltInSlotHidden(string? slotId)
    {
        if (string.IsNullOrWhiteSpace(slotId))
            return false;
        lock (HiddenSlotsLock)
        {
            return EnsureHiddenSlotsLoadedLocked().Contains(slotId.Trim());
        }
    }

    /// <summary>Marks a built-in UI element slot as hidden (moved away) or visible at its original location.</summary>
    /// <param name="slotId">Built-in element slot identifier.</param>
    /// <param name="hidden">True to hide at origin; false to restore.</param>
    public static void SetBuiltInSlotHidden(string? slotId, bool hidden)
    {
        if (string.IsNullOrWhiteSpace(slotId))
            return;

        bool changed;
        lock (HiddenSlotsLock)
        {
            var set = EnsureHiddenSlotsLoadedLocked();
            changed = hidden ? set.Add(slotId.Trim()) : set.Remove(slotId.Trim());
            if (changed)
                Settings.HiddenBuiltInSlotsJson.Value = set.Count == 0 ? "[]" : JsonSerializer.Serialize(set.ToArray());
        }

        if (changed)
        {
            ApplicationServices.ScheduleSaveSettings();
            NotifyChanged();
        }
    }

    /// <summary>Restores all moved/hidden built-in UI element slots back to their original locations.</summary>
    public static void ResetHiddenBuiltInSlots()
    {
        lock (HiddenSlotsLock)
        {
            _hiddenBuiltInSlots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Settings.HiddenBuiltInSlotsJson.Value = "[]";
        }
        ApplicationServices.ScheduleSaveSettings();
        NotifyChanged();
    }
    #endregion

    #region Multi-Instance Editable Visualizer Slots
    static List<VisualizerSlotConfig> EnsureVisualizerSlotsLoadedLocked()
    {
        if (_visualizerSlots is not null)
            return _visualizerSlots;

        _visualizerSlots = [];
        string raw = Settings.VisualizerSlotsJson.Value;
        if (!string.IsNullOrWhiteSpace(raw) && raw.Trim() != "[]")
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<List<VisualizerSlotConfig>>(raw);
                if (parsed is { Count: > 0 })
                {
                    foreach (var item in parsed)
                    {
                        if (string.IsNullOrWhiteSpace(item.Id))
                            item.Id = "viz-" + Guid.NewGuid().ToString("N")[..6];
                        if (string.IsNullOrWhiteSpace(item.Mode))
                            item.Mode = Settings.VisualizerMode.Value ?? "PrecisionBars";
                        if (string.IsNullOrWhiteSpace(item.PhaseVariant))
                            item.PhaseVariant = "delay";
                        ClampSlotGeometry(item);
                        _visualizerSlots.Add(item);
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"Failed parsing VisualizerSlotsJson; creating default primary slot: {ex.Message}", LogLevel.Warning, isRun: IsLogEnabled);
                _visualizerSlots.Clear();
            }
        }

        if (_visualizerSlots.Count == 0)
        {
            _visualizerSlots.Add(new VisualizerSlotConfig
            {
                Id = "mcp-visualizer",
                Mode = string.IsNullOrWhiteSpace(Settings.VisualizerMode.Value) ? "PrecisionBars" : Settings.VisualizerMode.Value,
                PhaseVariant = "delay",
                XPercent = 0,
                YPercent = 0,
                WidthPercent = 100,
                HeightPercent = 100,
                Visible = true
            });
        }
        return _visualizerSlots;
    }

    static void PersistVisualizerSlotsLocked(List<VisualizerSlotConfig> slots)
    {
        if (slots.Count > 0)
            Settings.VisualizerMode.Value = slots[0].Mode;
        Settings.VisualizerSlotsJson.Value = JsonSerializer.Serialize(slots);
        ApplicationServices.ScheduleSaveSettings();
    }

    static void ClampSlotGeometry(VisualizerSlotConfig slot)
    {
        slot.WidthPercent = Math.Round(Math.Clamp(slot.WidthPercent, 12.0, 100.0), 2);
        slot.HeightPercent = Math.Round(Math.Clamp(slot.HeightPercent, 14.0, 100.0), 2);
        slot.XPercent = Math.Round(Math.Clamp(slot.XPercent, 0.0, Math.Max(0.0, 100.0 - slot.WidthPercent)), 2);
        slot.YPercent = Math.Round(Math.Clamp(slot.YPercent, 0.0, Math.Max(0.0, 100.0 - slot.HeightPercent)), 2);
    }

    /// <summary>Returns an immutable snapshot of all configured visualizer slots on the main Player stage.</summary>
    public static IReadOnlyList<VisualizerSlotConfig> GetVisualizerSlots()
    {
        lock (VizSlotsLock)
        {
            var list = EnsureVisualizerSlotsLoadedLocked();
            return list.Select(static s => new VisualizerSlotConfig
            {
                Id = s.Id,
                Mode = s.Mode,
                PhaseVariant = s.PhaseVariant,
                XPercent = s.XPercent,
                YPercent = s.YPercent,
                WidthPercent = s.WidthPercent,
                HeightPercent = s.HeightPercent,
                Visible = s.Visible
            }).ToArray();
        }
    }

    /// <summary>Adds a new independent visualizer canvas slot to the main Player stage and arranges clean non-overlapping bounds.</summary>
    /// <param name="mode">Initial visualizer mode; when null, picks a complementary mode.</param>
    /// <returns>The created slot snapshot.</returns>
    public static VisualizerSlotConfig AddVisualizerSlot(string? mode = null)
    {
        string[] complementaryCycle = ["phase-attractor", "Oscilloscope", "PrecisionBars", "polar-wave", "corrscope", "Spectrogram"];
        VisualizerSlotConfig created;

        lock (VizSlotsLock)
        {
            var list = EnsureVisualizerSlotsLoadedLocked();
            string chosenMode = !string.IsNullOrWhiteSpace(mode)
                ? mode.Trim()
                : complementaryCycle.FirstOrDefault(m => !list.Any(s => string.Equals(s.Mode, m, StringComparison.OrdinalIgnoreCase))) ?? "Oscilloscope";

            if (list.Count == 1 && list[0].XPercent <= 1 && list[0].YPercent <= 1 && list[0].WidthPercent >= 98 && list[0].HeightPercent >= 98)
            {
                // Auto-split 50/50 side-by-side when adding a second visualizer to a full-stage single slot
                list[0].XPercent = 0;
                list[0].YPercent = 0;
                list[0].WidthPercent = 50;
                list[0].HeightPercent = 100;
                created = new VisualizerSlotConfig
                {
                    Mode = chosenMode,
                    XPercent = 50,
                    YPercent = 0,
                    WidthPercent = 50,
                    HeightPercent = 100,
                    Visible = true
                };
            }
            else
            {
                int idx = list.Count;
                double offset = (idx % 4) * 6.0;
                created = new VisualizerSlotConfig
                {
                    Mode = chosenMode,
                    XPercent = Math.Clamp(52.0 - offset, 4.0, 60.0),
                    YPercent = Math.Clamp(8.0 + offset, 4.0, 56.0),
                    WidthPercent = 44.0,
                    HeightPercent = 44.0,
                    Visible = true
                };
            }

            ClampSlotGeometry(created);
            list.Add(created);
            Settings.VisualizerOverlayVisible.Value = true;
            PersistVisualizerSlotsLocked(list);
        }

        NotifyChanged();
        Events.MainEvents.Trigger("OnVisualizerConfigChanged");
        return created;
    }

    /// <summary>Removes a visualizer slot by ID while keeping at least one slot configured.</summary>
    /// <param name="slotId">Slot identifier to remove.</param>
    /// <returns>True when removed.</returns>
    public static bool RemoveVisualizerSlot(string slotId)
    {
        if (string.IsNullOrWhiteSpace(slotId))
            return false;

        bool removed;
        lock (VizSlotsLock)
        {
            var list = EnsureVisualizerSlotsLoadedLocked();
            if (list.Count <= 1)
                return false;

            removed = list.RemoveAll(s => string.Equals(s.Id, slotId, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed)
            {
                if (list.Count == 1)
                {
                    list[0].XPercent = 0;
                    list[0].YPercent = 0;
                    list[0].WidthPercent = 100;
                    list[0].HeightPercent = 100;
                }
                PersistVisualizerSlotsLocked(list);
            }
        }

        if (removed)
        {
            NotifyChanged();
            Events.MainEvents.Trigger("OnVisualizerConfigChanged");
        }
        return removed;
    }

    /// <summary>Updates the visualizer mode (and optional phase variant) of a specific slot, or the primary slot when <paramref name="slotId"/> is null.</summary>
    public static void SetVisualizerSlotMode(string? slotId, string mode, string? phaseVariant = null)
    {
        if (string.IsNullOrWhiteSpace(mode))
            return;

        lock (VizSlotsLock)
        {
            var list = EnsureVisualizerSlotsLoadedLocked();
            VisualizerSlotConfig target = (!string.IsNullOrWhiteSpace(slotId)
                ? list.FirstOrDefault(s => string.Equals(s.Id, slotId, StringComparison.OrdinalIgnoreCase))
                : null) ?? list[0];

            target.Mode = mode.Trim();
            if (!string.IsNullOrWhiteSpace(phaseVariant))
                target.PhaseVariant = phaseVariant.Trim();
            PersistVisualizerSlotsLocked(list);
        }

        NotifyChanged();
        Events.MainEvents.Trigger("OnVisualizerConfigChanged");
    }

    /// <summary>Toggles visibility of a single visualizer slot.</summary>
    public static void ToggleVisualizerSlotVisible(string slotId)
    {
        lock (VizSlotsLock)
        {
            var list = EnsureVisualizerSlotsLoadedLocked();
            var slot = list.FirstOrDefault(s => string.Equals(s.Id, slotId, StringComparison.OrdinalIgnoreCase));
            if (slot is null)
                return;
            slot.Visible = !slot.Visible;
            PersistVisualizerSlotsLocked(list);
        }
        NotifyChanged();
    }

    /// <summary>Updates percentage position and size of a visualizer slot after a stage drag/resize gesture.</summary>
    public static void UpdateVisualizerSlotBounds(string slotId, double xPct, double yPct, double wPct, double hPct)
    {
        if (!double.IsFinite(xPct) || !double.IsFinite(yPct) || !double.IsFinite(wPct) || !double.IsFinite(hPct))
            return;

        lock (VizSlotsLock)
        {
            var list = EnsureVisualizerSlotsLoadedLocked();
            var slot = list.FirstOrDefault(s => string.Equals(s.Id, slotId, StringComparison.OrdinalIgnoreCase));
            if (slot is null)
                return;
            slot.XPercent = xPct;
            slot.YPercent = yPct;
            slot.WidthPercent = wPct;
            slot.HeightPercent = hPct;
            ClampSlotGeometry(slot);
            PersistVisualizerSlotsLocked(list);
        }

        NotifyChanged();
    }

    /// <summary>Arranges all active visualizer slots into a clean preset tiling (<c>columns</c>, <c>rows</c>, <c>grid</c>, <c>pip</c>, or <c>full</c>).</summary>
    /// <param name="arrangement">Arrangement key.</param>
    public static void ArrangeVisualizerSlots(string arrangement)
    {
        lock (VizSlotsLock)
        {
            var list = EnsureVisualizerSlotsLoadedLocked();
            int n = list.Count;
            if (n == 0) return;

            switch ((arrangement ?? "columns").ToLowerInvariant())
            {
                case "rows":
                {
                    double h = 100.0 / n;
                    for (int i = 0; i < n; i++)
                    {
                        list[i].XPercent = 0;
                        list[i].YPercent = i * h;
                        list[i].WidthPercent = 100;
                        list[i].HeightPercent = h;
                        list[i].Visible = true;
                        ClampSlotGeometry(list[i]);
                    }
                    break;
                }
                case "grid":
                {
                    int cols = (int)Math.Ceiling(Math.Sqrt(n));
                    int rows = (int)Math.Ceiling((double)n / cols);
                    double w = 100.0 / cols;
                    double h = 100.0 / rows;
                    for (int i = 0; i < n; i++)
                    {
                        int r = i / cols;
                        int c = i % cols;
                        list[i].XPercent = c * w;
                        list[i].YPercent = r * h;
                        list[i].WidthPercent = w;
                        list[i].HeightPercent = h;
                        list[i].Visible = true;
                        ClampSlotGeometry(list[i]);
                    }
                    break;
                }
                case "pip":
                {
                    // Primary bottom strip or corner overlays ideal for watching video underneath
                    for (int i = 0; i < n; i++)
                    {
                        if (i == 0)
                        {
                            list[i].XPercent = 2;
                            list[i].YPercent = 66;
                            list[i].WidthPercent = n == 1 ? 96 : 60;
                            list[i].HeightPercent = 32;
                        }
                        else
                        {
                            list[i].XPercent = 65;
                            list[i].YPercent = Math.Min(64, 4 + (i - 1) * 32);
                            list[i].WidthPercent = 33;
                            list[i].HeightPercent = 30;
                        }
                        list[i].Visible = true;
                        ClampSlotGeometry(list[i]);
                    }
                    break;
                }
                default: // "columns"
                {
                    double w = 100.0 / n;
                    for (int i = 0; i < n; i++)
                    {
                        list[i].XPercent = i * w;
                        list[i].YPercent = 0;
                        list[i].WidthPercent = w;
                        list[i].HeightPercent = 100;
                        list[i].Visible = true;
                        ClampSlotGeometry(list[i]);
                    }
                    break;
                }
            }

            Settings.VisualizerOverlayVisible.Value = true;
            PersistVisualizerSlotsLocked(list);
        }

        NotifyChanged();
        Events.MainEvents.Trigger("OnVisualizerConfigChanged");
    }

    /// <summary>Resets visualizer slots back to a single full-stage canvas.</summary>
    public static void ResetVisualizerSlots()
    {
        lock (VizSlotsLock)
        {
            string primaryMode = _visualizerSlots is { Count: > 0 } ? _visualizerSlots[0].Mode : (Settings.VisualizerMode.Value ?? "PrecisionBars");
            _visualizerSlots =
            [
                new VisualizerSlotConfig
                {
                    Id = "mcp-visualizer",
                    Mode = primaryMode,
                    PhaseVariant = "delay",
                    XPercent = 0,
                    YPercent = 0,
                    WidthPercent = 100,
                    HeightPercent = 100,
                    Visible = true
                }
            ];
            Settings.VisualizerOverlayVisible.Value = true;
            PersistVisualizerSlotsLocked(_visualizerSlots);
        }

        NotifyChanged();
        Events.MainEvents.Trigger("OnVisualizerConfigChanged");
    }
    #endregion
}
