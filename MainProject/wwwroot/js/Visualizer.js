// MyCoolPlayer Multi-Instance 60FPS Mathematical & Studio Canvas Visualizer + Global Deck Keyboard Bridge + Pointer Cross-Window Drag
window.mcpVisualizer = (() => {
    const FALLBACK_THEME = Object.freeze({
        primary: "#38BDF8",
        secondary: "#A78BFA",
        accent: "#F59E0B",
        success: "#10B981",
        error: "#F43F5E",
        bg: "#090B10",
        showPeaks: true
    });

    const instances = new Map();
    let primaryCanvasId = null;
    let keyHandler = null;

    // -------------------------------------------------------------------------
    // Color & Theme Palette Utilities (Zero Hardcoded UI Hexes in Render Paths)
    // -------------------------------------------------------------------------
    function parseRgb(colorStr, fallbackRgb) {
        if (typeof colorStr === "string") {
            const s = colorStr.trim();
            if (s[0] === "#") {
                if (s.length === 4) {
                    return [
                        parseInt(s[1] + s[1], 16),
                        parseInt(s[2] + s[2], 16),
                        parseInt(s[3] + s[3], 16)
                    ];
                }
                if (s.length >= 7) {
                    const r = parseInt(s.slice(1, 3), 16);
                    const g = parseInt(s.slice(3, 5), 16);
                    const b = parseInt(s.slice(5, 7), 16);
                    if (!Number.isNaN(r) && !Number.isNaN(g) && !Number.isNaN(b)) return [r, g, b];
                }
            } else if (s.startsWith("rgb")) {
                const m = s.match(/rgba?\s*\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)/i);
                if (m) return [parseInt(m[1], 10), parseInt(m[2], 10), parseInt(m[3], 10)];
            }
        }
        return fallbackRgb || [56, 189, 248];
    }

    function rgbToCss(rgb, alpha) {
        const r = Math.max(0, Math.min(255, Math.round(rgb[0])));
        const g = Math.max(0, Math.min(255, Math.round(rgb[1])));
        const b = Math.max(0, Math.min(255, Math.round(rgb[2])));
        return alpha === undefined ? `rgb(${r},${g},${b})` : `rgba(${r},${g},${b},${alpha})`;
    }

    function mixRgb(a, b, t) {
        const k = Math.max(0, Math.min(1, t));
        return [
            a[0] + (b[0] - a[0]) * k,
            a[1] + (b[1] - a[1]) * k,
            a[2] + (b[2] - a[2]) * k
        ];
    }

    function buildPalette(rawTheme) {
        const t = { ...FALLBACK_THEME, ...(rawTheme || {}) };
        const bgRgb = parseRgb(t.bg, [9, 11, 16]);
        const primaryRgb = parseRgb(t.primary, [56, 189, 248]);
        const secondaryRgb = parseRgb(t.secondary, [167, 139, 250]);
        const accentRgb = parseRgb(t.accent, [245, 158, 11]);
        const successRgb = parseRgb(t.success, [16, 185, 129]);
        const errorRgb = parseRgb(t.error, [244, 63, 94]);

        // Luminance-aware text lift so light and dark themes both stay crisp without literal hex constants
        const bgLum = (bgRgb[0] * 0.299 + bgRgb[1] * 0.587 + bgRgb[2] * 0.114) / 255;
        const inkTarget = bgLum > 0.55 ? [15, 23, 42] : [245, 249, 255];

        const textPrimaryRgb = t.textPrimary
            ? parseRgb(t.textPrimary, inkTarget)
            : mixRgb(primaryRgb, inkTarget, 0.84);
        const textSecondaryRgb = t.textSecondary
            ? parseRgb(t.textSecondary, inkTarget)
            : mixRgb(bgRgb, inkTarget, 0.68);
        const textMutedRgb = t.textMuted
            ? parseRgb(t.textMuted, inkTarget)
            : mixRgb(bgRgb, inkTarget, 0.44);
        const borderRgb = t.border
            ? parseRgb(t.border, primaryRgb)
            : mixRgb(bgRgb, textSecondaryRgb, 0.28);

        const cyanRgb = t.telemetryCyan ? parseRgb(t.telemetryCyan, primaryRgb) : primaryRgb;
        const amberRgb = t.telemetryAmber ? parseRgb(t.telemetryAmber, accentRgb) : accentRgb;
        const emeraldRgb = t.telemetryEmerald ? parseRgb(t.telemetryEmerald, successRgb) : successRgb;
        const magentaRgb = t.telemetryMagenta ? parseRgb(t.telemetryMagenta, secondaryRgb) : secondaryRgb;
        const dimRgb = t.telemetryDim ? parseRgb(t.telemetryDim, textMutedRgb) : textMutedRgb;

        return {
            raw: t,
            showPeaks: t.showPeaks !== false,
            primary: rgbToCss(primaryRgb),
            secondary: rgbToCss(secondaryRgb),
            accent: rgbToCss(accentRgb),
            success: rgbToCss(successRgb),
            error: rgbToCss(errorRgb),
            bg: rgbToCss(bgRgb),
            textPrimary: rgbToCss(textPrimaryRgb),
            textSecondary: rgbToCss(textSecondaryRgb),
            textMuted: rgbToCss(textMutedRgb),
            border: rgbToCss(borderRgb, 0.34),
            borderStrong: rgbToCss(borderRgb, 0.62),
            telemetryCyan: rgbToCss(cyanRgb),
            telemetryAmber: rgbToCss(amberRgb),
            telemetryEmerald: rgbToCss(emeraldRgb),
            telemetryMagenta: rgbToCss(magentaRgb),
            telemetryDim: rgbToCss(dimRgb),
            rgb: {
                bg: bgRgb,
                primary: primaryRgb,
                secondary: secondaryRgb,
                accent: accentRgb,
                success: successRgb,
                error: errorRgb,
                textPrimary: textPrimaryRgb,
                textSecondary: textSecondaryRgb,
                textMuted: textMutedRgb,
                border: borderRgb,
                cyan: cyanRgb,
                amber: amberRgb,
                emerald: emeraldRgb,
                magenta: magentaRgb,
                dim: dimRgb
            },
            channelCycle: [cyanRgb, emeraldRgb, amberRgb, magentaRgb, primaryRgb, secondaryRgb]
        };
    }

    function normalizeMode(modeName) {
        if (!modeName || typeof modeName !== "string") return "PrecisionBars";
        const key = modeName.trim();
        switch (key.toLowerCase()) {
            case "phase-attractor":
            case "phaseattractor":
                return "phase-attractor";
            case "phase-derivative":
            case "phasederivative":
                return "phase-derivative";
            case "phase-stereo-xy":
            case "phasestereoxy":
                return "phase-stereo-xy";
            case "polar-wave":
            case "polarwave":
                return "polar-wave";
            case "corrscope":
                return "corrscope";
            default:
                return key;
        }
    }

    function normalizePhaseVariant(variant) {
        if (!variant || typeof variant !== "string") return "delay";
        switch (variant.trim().toLowerCase()) {
            case "derivative":
            case "dx":
            case "dxdt":
                return "derivative";
            case "stereo-xy":
            case "stereoxy":
            case "xy":
                return "stereo-xy";
            default:
                return "delay";
        }
    }

    // -------------------------------------------------------------------------
    // Per-Instance Lifecycle, Sizing & Offscreen Persistence Management
    // -------------------------------------------------------------------------
    function syncSize(inst) {
        if (!inst || !inst.canvas) return false;
        const rect = inst.canvas.getBoundingClientRect();
        if (rect.width <= 0 || rect.height <= 0) return false;
        const nextDpr = Math.min(window.devicePixelRatio || 1, 2);
        const nextW = rect.width;
        const nextH = rect.height;
        const targetW = Math.max(1, Math.round(nextW * nextDpr));
        const targetH = Math.max(1, Math.round(nextH * nextDpr));
        let changed = false;

        inst.dpr = nextDpr;
        inst.width = nextW;
        inst.height = nextH;

        if (inst.canvas.width !== targetW || inst.canvas.height !== targetH) {
            inst.canvas.width = targetW;
            inst.canvas.height = targetH;
            changed = true;
        }
        return changed;
    }

    function ensurePersistCanvas(inst, modeKey) {
        const targetW = Math.max(1, Math.round(inst.width * inst.dpr));
        const targetH = Math.max(1, Math.round(inst.height * inst.dpr));
        if (!inst.persistCanvas || inst.persistCanvas.width !== targetW || inst.persistCanvas.height !== targetH) {
            inst.persistCanvas = document.createElement("canvas");
            inst.persistCanvas.width = targetW;
            inst.persistCanvas.height = targetH;
            inst.persistCtx = inst.persistCanvas.getContext("2d", { alpha: true });
            inst.persistMode = modeKey;
        } else if (inst.persistMode !== modeKey) {
            inst.persistCtx.clearRect(0, 0, targetW, targetH);
            inst.persistMode = modeKey;
        }
        return inst.persistCtx;
    }

    function clearPersist(inst) {
        if (inst && inst.persistCtx && inst.persistCanvas) {
            inst.persistCtx.clearRect(0, 0, inst.persistCanvas.width, inst.persistCanvas.height);
        }
    }

    function applyConfigToInstance(inst, configOrMode, maybeTheme) {
        const prevMode = inst.mode;
        const prevVariant = inst.phaseVariant;

        if (configOrMode && typeof configOrMode === "object") {
            if (configOrMode.mode) inst.mode = normalizeMode(configOrMode.mode);
            if (configOrMode.phaseVariant) inst.phaseVariant = normalizePhaseVariant(configOrMode.phaseVariant);
            const incomingTheme = configOrMode.theme !== undefined ? configOrMode.theme : configOrMode;
            if (incomingTheme && typeof incomingTheme === "object") {
                const merged = { ...inst.theme, ...incomingTheme };
                delete merged.mode;
                delete merged.phaseVariant;
                delete merged.theme;
                inst.theme = merged;
            }
        } else {
            if (typeof configOrMode === "string" && configOrMode.length > 0) {
                inst.mode = normalizeMode(configOrMode);
            }
            if (maybeTheme && typeof maybeTheme === "object") {
                if (maybeTheme.phaseVariant) inst.phaseVariant = normalizePhaseVariant(maybeTheme.phaseVariant);
                inst.theme = { ...inst.theme, ...maybeTheme };
            }
        }

        inst.palette = buildPalette(inst.theme);
        if (prevMode !== inst.mode || prevVariant !== inst.phaseVariant) {
            clearPersist(inst);
            inst.channelHitBoxes = [];
            inst.hoveredChannelIndex = -1;
            if (inst.canvas) inst.canvas.style.cursor = "";
        }
    }

    function hitTestChannelLane(inst, clientX, clientY) {
        if (!inst || !inst.canvas || !inst.channelHitBoxes || inst.channelHitBoxes.length === 0) return null;
        const rect = inst.canvas.getBoundingClientRect();
        const x = clientX - rect.left;
        const y = clientY - rect.top;
        for (let i = 0; i < inst.channelHitBoxes.length; i++) {
            const box = inst.channelHitBoxes[i];
            if (x >= box.x && x <= box.x + box.w && y >= box.y && y <= box.y + box.h) {
                return box;
            }
        }
        return null;
    }

    function attachPointerHandlers(inst) {
        inst.onClick = (e) => {
            if (e.button !== 0 || inst.mode !== "corrscope") return;
            const hit = hitTestChannelLane(inst, e.clientX, e.clientY);
            if (!hit) return;
            if (inst.dotNetRef) {
                inst.dotNetRef.invokeMethodAsync("NotifyChannelAction", hit.index, false).catch(() => {});
            }
        };

        inst.onContextMenu = (e) => {
            if (inst.mode !== "corrscope") return;
            const hit = hitTestChannelLane(inst, e.clientX, e.clientY);
            if (!hit) return;
            e.preventDefault();
            e.stopPropagation();
            if (inst.dotNetRef) {
                inst.dotNetRef.invokeMethodAsync("NotifyChannelAction", hit.index, true).catch(() => {});
            }
        };

        inst.onMouseMove = (e) => {
            if (inst.mode !== "corrscope") {
                if (inst.hoveredChannelIndex !== -1) {
                    inst.hoveredChannelIndex = -1;
                    inst.canvas.style.cursor = "";
                }
                return;
            }
            const hit = hitTestChannelLane(inst, e.clientX, e.clientY);
            const nextIdx = hit ? hit.index : -1;
            inst.canvas.style.cursor = hit ? "pointer" : "";
            if (nextIdx !== inst.hoveredChannelIndex) {
                inst.hoveredChannelIndex = nextIdx;
                if (inst.lastScopePayload) drawCorrscope(inst, inst.lastScopePayload);
            }
        };

        inst.onMouseLeave = () => {
            if (inst.hoveredChannelIndex !== -1) {
                inst.hoveredChannelIndex = -1;
                if (inst.canvas) inst.canvas.style.cursor = "";
                if (inst.mode === "corrscope" && inst.lastScopePayload) {
                    drawCorrscope(inst, inst.lastScopePayload);
                }
            }
        };

        inst.canvas.addEventListener("click", inst.onClick);
        inst.canvas.addEventListener("contextmenu", inst.onContextMenu);
        inst.canvas.addEventListener("mousemove", inst.onMouseMove);
        inst.canvas.addEventListener("mouseleave", inst.onMouseLeave);
    }

    function detachInstanceResources(inst) {
        if (!inst) return;
        if (inst.resizeObserver) {
            inst.resizeObserver.disconnect();
            inst.resizeObserver = null;
        }
        if (inst.canvas) {
            if (inst.onClick) inst.canvas.removeEventListener("click", inst.onClick);
            if (inst.onContextMenu) inst.canvas.removeEventListener("contextmenu", inst.onContextMenu);
            if (inst.onMouseMove) inst.canvas.removeEventListener("mousemove", inst.onMouseMove);
            if (inst.onMouseLeave) inst.canvas.removeEventListener("mouseleave", inst.onMouseLeave);
            inst.canvas.style.cursor = "";
        }
        inst.onClick = null;
        inst.onContextMenu = null;
        inst.onMouseMove = null;
        inst.onMouseLeave = null;
        inst.canvas = null;
        inst.ctx = null;
        inst.specCanvas = null;
        inst.specCtx = null;
        inst.persistCanvas = null;
        inst.persistCtx = null;
        inst.dotNetRef = null;
        inst.channelHitBoxes = [];
    }

    function resolveInstance(canvasId) {
        if (typeof canvasId === "string" && canvasId.length > 0) {
            return instances.get(canvasId) || null;
        }
        if (primaryCanvasId) return instances.get(primaryCanvasId) || null;
        const first = instances.values().next();
        return first.done ? null : first.value;
    }

    // -------------------------------------------------------------------------
    // Public Multi-Instance API (With Full Legacy Single-Canvas Compatibility)
    // -------------------------------------------------------------------------
    function init(canvasId, configOrMode, themeOrDotNetRef, maybeDotNetRef) {
        const canvas = document.getElementById(canvasId);
        if (!canvas) return false;

        if (instances.has(canvasId)) {
            detachInstanceResources(instances.get(canvasId));
            instances.delete(canvasId);
        }

        const isConfigObj = configOrMode !== null && typeof configOrMode === "object";
        const dotNetRef = isConfigObj ? (themeOrDotNetRef || null) : (maybeDotNetRef || null);
        const legacyTheme = isConfigObj ? null : themeOrDotNetRef;

        const inst = {
            id: canvasId,
            canvas,
            ctx: canvas.getContext("2d", { alpha: true }),
            dotNetRef,
            width: 600,
            height: 140,
            dpr: 1,
            mode: "PrecisionBars",
            phaseVariant: "delay",
            theme: { ...FALLBACK_THEME },
            palette: buildPalette(FALLBACK_THEME),
            lastFrame: null,
            lastScopePayload: null,
            resizeObserver: null,
            specCanvas: null,
            specCtx: null,
            persistCanvas: null,
            persistCtx: null,
            persistMode: "",
            channelHitBoxes: [],
            hoveredChannelIndex: -1,
            onClick: null,
            onContextMenu: null,
            onMouseMove: null,
            onMouseLeave: null,
            autoGain: 1.0,
            smoothLag: 8.0,
            smoothDerivScale: 2.8
        };

        applyConfigToInstance(inst, configOrMode, legacyTheme);
        syncSize(inst);
        attachPointerHandlers(inst);

        inst.resizeObserver = new ResizeObserver(() => {
            syncSize(inst);
            if (inst.mode === "corrscope" && inst.lastScopePayload) {
                drawCorrscope(inst, inst.lastScopePayload);
            } else if (inst.lastFrame) {
                renderFrameOnInstance(inst, inst.lastFrame);
            } else {
                drawIdle(inst);
            }
        });
        inst.resizeObserver.observe(canvas);

        instances.set(canvasId, inst);
        if (!primaryCanvasId || !instances.has(primaryCanvasId)) {
            primaryCanvasId = canvasId;
        }

        drawIdle(inst);
        return true;
    }

    function setConfig(canvasIdOrMode, configOrTheme, maybeTheme) {
        let inst = null;
        if (typeof canvasIdOrMode === "string" && instances.has(canvasIdOrMode)) {
            inst = instances.get(canvasIdOrMode);
            applyConfigToInstance(inst, configOrTheme, maybeTheme);
        } else {
            const isExplicitMultiInstanceCall = typeof canvasIdOrMode === "string"
                && (maybeTheme !== undefined
                    || (configOrTheme !== null
                        && typeof configOrTheme === "object"
                        && ("mode" in configOrTheme || "phaseVariant" in configOrTheme || "theme" in configOrTheme)));
            if (isExplicitMultiInstanceCall) return;

            // Backward-compatible legacy call: setConfig(newMode, newTheme)
            inst = resolveInstance(null);
            if (!inst) return;
            applyConfigToInstance(inst, canvasIdOrMode, configOrTheme);
        }

        if (inst.mode === "corrscope" && inst.lastScopePayload) {
            drawCorrscope(inst, inst.lastScopePayload);
        } else if (inst.lastFrame) {
            renderFrameOnInstance(inst, inst.lastFrame);
        } else {
            drawIdle(inst);
        }
    }

    function renderFrame(canvasIdOrFrame, maybeFrame) {
        let inst;
        let frame;
        if (typeof canvasIdOrFrame === "string") {
            inst = instances.get(canvasIdOrFrame);
            frame = maybeFrame;
        } else {
            inst = resolveInstance(null);
            frame = canvasIdOrFrame;
        }
        if (!inst || !frame) return;
        renderFrameOnInstance(inst, frame);
    }

    function renderChannelScope(canvasIdOrPayload, maybePayload) {
        let inst;
        let payload;
        if (typeof canvasIdOrPayload === "string") {
            inst = instances.get(canvasIdOrPayload);
            payload = maybePayload;
        } else {
            inst = resolveInstance(null);
            payload = canvasIdOrPayload;
        }
        if (!inst || !payload) return;
        inst.lastScopePayload = payload;
        if (inst.mode !== "corrscope") inst.mode = "corrscope";
        drawCorrscope(inst, payload);
    }

    function dispose(canvasId) {
        if (typeof canvasId === "string" && canvasId.length > 0) {
            const inst = instances.get(canvasId);
            if (inst) {
                detachInstanceResources(inst);
                instances.delete(canvasId);
            }
            if (primaryCanvasId === canvasId) {
                const next = instances.keys().next();
                primaryCanvasId = next.done ? null : next.value;
            }
            return;
        }

        // Backward-compatible legacy 0-arg dispose: clean up primary instance
        if (primaryCanvasId && instances.has(primaryCanvasId)) {
            detachInstanceResources(instances.get(primaryCanvasId));
            instances.delete(primaryCanvasId);
        }
        const next = instances.keys().next();
        primaryCanvasId = next.done ? null : next.value;
    }

    // -------------------------------------------------------------------------
    // Core Per-Instance Frame Dispatcher
    // -------------------------------------------------------------------------
    function drawIdle(inst) {
        if (!inst || !inst.ctx || !inst.canvas) return;
        syncSize(inst);
        const { ctx, width, height, dpr, palette } = inst;
        ctx.save();
        ctx.scale(dpr, dpr);
        ctx.clearRect(0, 0, width, height);
        ctx.strokeStyle = rgbToCss(palette.rgb.primary, 0.22);
        ctx.lineWidth = 1;
        ctx.beginPath();
        ctx.moveTo(0, height * 0.5);
        ctx.lineTo(width, height * 0.5);
        ctx.stroke();
        ctx.restore();
    }

    function renderFrameOnInstance(inst, frame) {
        inst.lastFrame = frame;
        if (!inst.ctx || !inst.canvas) return;
        syncSize(inst);

        const { ctx, width, height, dpr, palette } = inst;
        const bands = frame.bands;
        const peaks = frame.peaks;
        const wave = frame.waveform || frame.wave;
        const beat = frame.beatEnergy || 0;
        const leftRms = frame.leftRms || 0;
        const rightRms = frame.rightRms || 0;

        if (inst.mode === "phase-attractor" || inst.mode === "phase-derivative" || inst.mode === "phase-stereo-xy") {
            const variant = inst.mode === "phase-derivative"
                ? "derivative"
                : (inst.mode === "phase-stereo-xy" ? "stereo-xy" : inst.phaseVariant);
            drawPhaseAttractor(inst, frame, variant);
            return;
        }

        if (inst.mode === "polar-wave") {
            drawPolarWave(inst, frame);
            return;
        }

        if (inst.mode === "corrscope") {
            if (inst.lastScopePayload && Array.isArray(inst.lastScopePayload.channels) && inst.lastScopePayload.channels.length > 0) {
                drawCorrscope(inst, inst.lastScopePayload);
            } else {
                // Single-lane zero-crossing-locked master fallback when per-channel payload is not active
                const fallbackSamples = frame.phaseSamples || frame.phaseWave || wave || [];
                drawCorrscope(inst, {
                    triggerMode: "rising-zero",
                    channels: [{
                        index: 0,
                        name: "MASTER MIX",
                        badge: "PCM",
                        muted: false,
                        soloed: false,
                        vu: Math.max(leftRms, rightRms),
                        samples: fallbackSamples
                    }]
                });
            }
            return;
        }

        ctx.save();
        ctx.scale(dpr, dpr);
        ctx.clearRect(0, 0, width, height);

        if (beat > 0.04) {
            const bgGrad = ctx.createRadialGradient(width * 0.5, height * 0.6, 8, width * 0.5, height * 0.6, width * 0.65);
            bgGrad.addColorStop(0, rgbToCss(palette.rgb.primary, Math.min(0.22, beat * 0.28)));
            bgGrad.addColorStop(0.55, rgbToCss(palette.rgb.secondary, Math.min(0.12, beat * 0.16)));
            bgGrad.addColorStop(1, "rgba(0,0,0,0)");
            ctx.fillStyle = bgGrad;
            ctx.fillRect(0, 0, width, height);
        }

        switch (inst.mode) {
            case "MirrorSpectrum":
                drawMirrorSpectrum(inst, bands, peaks);
                break;
            case "Oscilloscope":
                drawOscilloscope(inst, wave, beat, 0, height);
                break;
            case "RadialPulse":
                drawRadialPulse(inst, bands, peaks, beat);
                break;
            case "KeygenPixels":
                drawKeygenPixels(inst, bands, peaks, 6, height - 10);
                break;
            case "StereoMeters":
                drawOscilloscope(inst, wave, beat, 2, height * 0.44);
                drawStereoMeters(inst, leftRms, rightRms, height * 0.48, height * 0.48);
                break;
            case "DualStudio":
                drawOscilloscope(inst, wave, beat, 2, height * 0.38);
                drawPrecisionBars(inst, bands, peaks, height * 0.42, height * 0.54);
                drawStereoVu(inst, leftRms, rightRms);
                break;
            case "Spectrogram":
                drawSpectrogram(inst, bands);
                drawStereoVu(inst, leftRms, rightRms);
                break;
            case "PhaseScope":
                drawPhaseScope(inst, frame.leftWave, frame.rightWave, frame.phaseCorrelation || 0, leftRms, rightRms);
                break;
            case "StereoScope":
                drawStereoScope(inst, frame.leftWave, frame.rightWave, leftRms, rightRms);
                break;
            default:
                drawPrecisionBars(inst, bands, peaks, 8, height - 14);
                drawStereoVu(inst, leftRms, rightRms);
                break;
        }
        ctx.restore();
    }

    // -------------------------------------------------------------------------
    // Signal Processing Helpers (Zero-Crossing Trigger & Quarter-Period Lag)
    // -------------------------------------------------------------------------
    function findRisingZeroCrossingJs(samples, windowLen, centered) {
        if (!samples || samples.length === 0) return 0;
        const n = samples.length;
        if (windowLen <= 0 || n <= windowLen) return 0;

        const halfWin = Math.floor(windowLen * 0.5);
        const searchStart = centered ? halfWin : 0;
        const searchEnd = centered ? (n - (windowLen - halfWin)) : (n - windowLen);
        if (searchEnd <= searchStart) return 0;

        let peak = 0;
        let sum = 0;
        for (let i = searchStart; i <= searchEnd; i++) {
            const v = samples[i];
            const av = Math.abs(v);
            if (av > peak) peak = av;
            sum += v;
        }
        if (peak < 1e-5) return searchStart;

        const hysteresis = Math.max(0.004, peak * 0.06);
        let armed = false;
        let bestIdx = -1;

        for (let i = searchStart; i <= searchEnd; i++) {
            const curr = samples[i];
            if (curr <= -hysteresis) {
                armed = true;
            } else if (armed && i > searchStart && samples[i - 1] <= 0 && curr > 0) {
                bestIdx = i;
                armed = false;
            }
        }

        if (bestIdx >= 0) return centered ? (bestIdx - halfWin) : bestIdx;

        // DC-biased waveform fallback (e.g. unipolar triangle/pulse)
        const mean = sum / (searchEnd - searchStart + 1);
        for (let i = searchEnd; i > searchStart; i--) {
            if (samples[i - 1] <= mean && samples[i] > mean) {
                return centered ? (i - halfWin) : i;
            }
        }
        return centered ? (searchStart - halfWin) : 0;
    }

    function estimateQuarterPeriodLag(samples) {
        const n = samples.length;
        if (n < 40) return 8;
        let prevCross = -1;
        let periodSum = 0;
        let periodCount = 0;

        for (let i = 1; i < n; i++) {
            if (samples[i - 1] <= 0 && samples[i] > 0) {
                if (prevCross >= 0) {
                    const p = i - prevCross;
                    if (p >= 12 && p <= 160) {
                        periodSum += p;
                        periodCount++;
                    }
                }
                prevCross = i;
            }
        }

        if (periodCount === 0) return 8;
        const avgPeriod = periodSum / periodCount;
        return Math.max(5, Math.min(20, avgPeriod * 0.25));
    }

    function updateAutoGain(inst, samples) {
        let peak = 0;
        for (let i = 0; i < samples.length; i++) {
            const a = Math.abs(samples[i]);
            if (a > peak) peak = a;
        }
        const target = peak > 0.015 ? Math.max(0.85, Math.min(3.0, 0.84 / peak)) : 1.0;
        inst.autoGain = target < inst.autoGain
            ? inst.autoGain * 0.45 + target * 0.55
            : inst.autoGain * 0.92 + target * 0.08;
        return inst.autoGain;
    }

    // -------------------------------------------------------------------------
    // NEW MODE 1: Phase-Space Attractor (Delay / Derivative / Stereo XY)
    // TRUE Teleporting Point + CRT Phosphor Afterglow Persistence
    // -------------------------------------------------------------------------
    function drawPhaseAttractor(inst, frame, variant) {
        const { ctx, width, height, dpr, palette } = inst;
        const mono = frame.phaseSamples || frame.phaseWave || frame.waveform || frame.wave;
        const left = frame.phaseLeftSamples || frame.leftWave;
        const right = frame.phaseRightSamples || frame.rightWave;
        const useStereo = variant === "stereo-xy" && left && right && left.length > 2;
        const beat = frame.beatEnergy || 0;

        const modeKey = `phase:${variant}`;
        const pCtx = ensurePersistCanvas(inst, modeKey);
        const pW = inst.persistCanvas.width;
        const pH = inst.persistCanvas.height;

        // Smooth CRT phosphor persistence decay via destination-out alpha
        pCtx.save();
        pCtx.globalCompositeOperation = "destination-out";
        pCtx.fillStyle = "rgba(0,0,0,0.11)";
        pCtx.fillRect(0, 0, pW, pH);
        pCtx.restore();

        const cx = width * 0.5;
        const cy = height * 0.52;
        const radius = Math.max(24, Math.min(width, height) * 0.42);

        const pointsX = [];
        const pointsY = [];
        let tau = 8;

        if (useStereo) {
            const count = Math.min(left.length, right.length);
            const gain = updateAutoGain(inst, left);
            for (let i = 0; i < count; i++) {
                pointsX.push(Math.max(-1, Math.min(1, left[i] * gain)));
                pointsY.push(Math.max(-1, Math.min(1, right[i] * gain)));
            }
        } else if (mono && mono.length > 16) {
            const gain = updateAutoGain(inst, mono);
            if (variant === "derivative") {
                let maxDeriv = 0.04;
                for (let i = 1; i < mono.length; i++) {
                    const d = Math.abs(mono[i] - mono[i - 1]);
                    if (d > maxDeriv) maxDeriv = d;
                }
                const targetScale = Math.max(1.2, Math.min(12.0, 0.84 / maxDeriv));
                inst.smoothDerivScale = targetScale < inst.smoothDerivScale
                    ? inst.smoothDerivScale * 0.5 + targetScale * 0.5
                    : inst.smoothDerivScale * 0.9 + targetScale * 0.1;

                for (let i = 1; i < mono.length; i++) {
                    const xVal = Math.max(-1, Math.min(1, mono[i] * gain));
                    const dVal = Math.max(-1, Math.min(1, (mono[i] - mono[i - 1]) * inst.smoothDerivScale));
                    pointsX.push(xVal);
                    pointsY.push(dVal);
                }
            } else {
                const targetLag = estimateQuarterPeriodLag(mono);
                inst.smoothLag = inst.smoothLag * 0.85 + targetLag * 0.15;
                tau = Math.max(5, Math.min(20, Math.round(inst.smoothLag)));
                for (let i = tau; i < mono.length; i++) {
                    pointsX.push(Math.max(-1, Math.min(1, mono[i] * gain)));
                    pointsY.push(Math.max(-1, Math.min(1, mono[i - tau] * gain)));
                }
            }
        }

        // Measure step distribution to distinguish continuous high-frequency motion from true teleport jumps
        const teleports = [];
        const nPts = pointsX.length;
        let teleportThreshold = variant === "derivative" ? 0.62 : 0.50;
        if (nPts > 4) {
            let stepSum = 0;
            for (let i = 1; i < nPts; i++) {
                stepSum += Math.hypot(pointsX[i] - pointsX[i - 1], pointsY[i] - pointsY[i - 1]);
            }
            const avgStep = stepSum / (nPts - 1);
            teleportThreshold = Math.max(variant === "derivative" ? 0.56 : 0.44, Math.min(0.95, avgStep * 3.6));
        }

        // Paint phosphor trajectory onto offscreen persistence canvas
        if (nPts > 1) {
            pCtx.save();
            pCtx.scale(dpr, dpr);
            pCtx.lineCap = "round";
            pCtx.lineJoin = "round";

            const traceColor = variant === "derivative"
                ? palette.rgb.amber
                : (useStereo ? palette.rgb.emerald : palette.rgb.cyan);
            const haloColor = variant === "derivative"
                ? palette.rgb.magenta
                : palette.rgb.primary;

            // Outer phosphor bloom pass (breaks cleanly on teleport jumps)
            pCtx.strokeStyle = rgbToCss(haloColor, 0.24 + beat * 0.14);
            pCtx.lineWidth = 4.2;
            pCtx.beginPath();
            let penDown = false;
            for (let i = 0; i < nPts; i++) {
                const sx = cx + pointsX[i] * radius;
                const sy = cy - pointsY[i] * radius;
                if (i === 0) {
                    pCtx.moveTo(sx, sy);
                    penDown = true;
                    continue;
                }
                const jump = Math.hypot(pointsX[i] - pointsX[i - 1], pointsY[i] - pointsY[i - 1]);
                if (jump > teleportThreshold) {
                    teleports.push({
                        fromX: cx + pointsX[i - 1] * radius,
                        fromY: cy - pointsY[i - 1] * radius,
                        toX: sx,
                        toY: sy,
                        strength: Math.min(1, jump / 1.5)
                    });
                    pCtx.moveTo(sx, sy);
                    penDown = true;
                } else {
                    if (!penDown) {
                        pCtx.moveTo(sx, sy);
                        penDown = true;
                    } else {
                        pCtx.lineTo(sx, sy);
                    }
                }
            }
            pCtx.stroke();

            // Inner sharp CRT beam trace (breaks cleanly on teleport jumps)
            pCtx.strokeStyle = rgbToCss(traceColor, 0.92);
            pCtx.lineWidth = 1.45;
            pCtx.beginPath();
            for (let i = 0; i < nPts; i++) {
                const sx = cx + pointsX[i] * radius;
                const sy = cy - pointsY[i] * radius;
                if (i === 0) {
                    pCtx.moveTo(sx, sy);
                    continue;
                }
                const jump = Math.hypot(pointsX[i] - pointsX[i - 1], pointsY[i] - pointsY[i - 1]);
                if (jump > teleportThreshold) {
                    pCtx.moveTo(sx, sy);
                } else {
                    pCtx.lineTo(sx, sy);
                }
            }
            pCtx.stroke();

            // Ultra-faint ghost cue + glowing phosphor landing dots for true teleporting points
            for (let t = 0; t < teleports.length; t++) {
                const tp = teleports[t];
                pCtx.strokeStyle = rgbToCss(palette.rgb.magenta, 0.08);
                pCtx.lineWidth = 0.75;
                pCtx.beginPath();
                pCtx.moveTo(tp.fromX, tp.fromY);
                pCtx.lineTo(tp.toX, tp.toY);
                pCtx.stroke();

                pCtx.fillStyle = rgbToCss(palette.rgb.amber, 0.55);
                pCtx.beginPath();
                pCtx.arc(tp.toX, tp.toY, 2.2 + tp.strength * 1.4, 0, Math.PI * 2);
                pCtx.fill();
            }

            pCtx.restore();
        }

        // Composite main canvas: crisp vector reticle + persisted phosphor layer + razor-sharp live cursors
        ctx.save();
        ctx.scale(dpr, dpr);
        ctx.clearRect(0, 0, width, height);

        // Subtle CRT radial backdrop glow
        const crtGlow = ctx.createRadialGradient(cx, cy, 4, cx, cy, radius * 1.15);
        crtGlow.addColorStop(0, rgbToCss(palette.rgb.cyan, 0.06 + beat * 0.06));
        crtGlow.addColorStop(1, "rgba(0,0,0,0)");
        ctx.fillStyle = crtGlow;
        ctx.fillRect(0, 0, width, height);

        // Reticle guides (square frame, inner circle, axes, and tick marks)
        ctx.strokeStyle = palette.border;
        ctx.lineWidth = 1;
        ctx.strokeRect(cx - radius, cy - radius, radius * 2, radius * 2);

        ctx.beginPath();
        ctx.arc(cx, cy, radius, 0, Math.PI * 2);
        ctx.stroke();

        ctx.strokeStyle = rgbToCss(palette.rgb.border, 0.22);
        ctx.beginPath();
        ctx.arc(cx, cy, radius * 0.5, 0, Math.PI * 2);
        ctx.moveTo(cx - radius, cy);
        ctx.lineTo(cx + radius, cy);
        ctx.moveTo(cx, cy - radius);
        ctx.lineTo(cx, cy + radius);
        ctx.stroke();

        // Composite phosphor trail
        ctx.drawImage(inst.persistCanvas, 0, 0, width, height);

        // Crisp live teleport landing flares (capped to avoid clutter on pure white noise)
        const maxLandingDots = Math.min(teleports.length, 14);
        for (let t = teleports.length - maxLandingDots; t < teleports.length; t++) {
            const tp = teleports[t];
            const glow = ctx.createRadialGradient(tp.toX, tp.toY, 0.5, tp.toX, tp.toY, 7.5);
            glow.addColorStop(0, rgbToCss(palette.rgb.textPrimary, 0.95));
            glow.addColorStop(0.35, rgbToCss(palette.rgb.amber, 0.72));
            glow.addColorStop(1, "rgba(0,0,0,0)");
            ctx.fillStyle = glow;
            ctx.beginPath();
            ctx.arc(tp.toX, tp.toY, 7.5, 0, Math.PI * 2);
            ctx.fill();

            ctx.fillStyle = palette.textPrimary;
            ctx.beginPath();
            ctx.arc(tp.toX, tp.toY, 1.8, 0, Math.PI * 2);
            ctx.fill();
        }

        // Live electron beam cursor head at the freshest sample
        if (nPts > 0) {
            const headAlpha = frame.isActive === false ? 0.35 : 1.0;
            const headX = cx + pointsX[nPts - 1] * radius;
            const headY = cy - pointsY[nPts - 1] * radius;
            const headGlow = ctx.createRadialGradient(headX, headY, 0.5, headX, headY, 9);
            headGlow.addColorStop(0, rgbToCss(palette.rgb.textPrimary, 0.98 * headAlpha));
            headGlow.addColorStop(0.4, rgbToCss(palette.rgb.cyan, 0.75 * headAlpha));
            headGlow.addColorStop(1, "rgba(0,0,0,0)");
            ctx.fillStyle = headGlow;
            ctx.beginPath();
            ctx.arc(headX, headY, 9, 0, Math.PI * 2);
            ctx.fill();

            ctx.fillStyle = rgbToCss(palette.rgb.textPrimary, headAlpha);
            ctx.beginPath();
            ctx.arc(headX, headY, 2.2, 0, Math.PI * 2);
            ctx.fill();
        }

        // Compact monospace axis & mode telemetry labels
        ctx.font = "700 9px Consolas, monospace";
        ctx.textBaseline = "top";
        ctx.textAlign = "left";
        ctx.fillStyle = palette.textMuted;
        const modeLabel = variant === "derivative"
            ? "PHASE  x(t) · dx/dt"
            : (useStereo ? "STEREO  L(t) · R(t)" : `ATTRACTOR  x(t) · x(t-${tau})`);
        ctx.fillText(modeLabel, 8, 6);

        if (teleports.length > 0 && width >= 180) {
            ctx.textAlign = "right";
            ctx.fillStyle = palette.telemetryAmber;
            ctx.fillText(`TELEPORT ×${teleports.length}`, width - 8, 6);
        }

        ctx.restore();
    }

    // -------------------------------------------------------------------------
    // NEW MODE 2: Polar Harmonic Orbit (Phase-Locked Rosettes & Mandalas)
    // -------------------------------------------------------------------------
    function drawPolarWave(inst, frame) {
        const { ctx, width, height, dpr, palette } = inst;
        const rawSamples = frame.phaseSamples || frame.phaseWave || frame.waveform || frame.wave;
        const beat = frame.beatEnergy || 0;

        const pCtx = ensurePersistCanvas(inst, "polar-wave");
        const pW = inst.persistCanvas.width;
        const pH = inst.persistCanvas.height;

        pCtx.save();
        pCtx.globalCompositeOperation = "destination-out";
        pCtx.fillStyle = "rgba(0,0,0,0.14)";
        pCtx.fillRect(0, 0, pW, pH);
        pCtx.restore();

        const cx = width * 0.5;
        const cy = height * 0.51;
        const maxR = Math.max(22, Math.min(width, height) * 0.44);
        const r0 = maxR * 0.62;
        const amp = maxR * 0.34;

        let startIdx = 0;
        let winLen = 0;
        let gain = 1.0;

        if (rawSamples && rawSamples.length > 16) {
            winLen = rawSamples.length >= 256 ? Math.min(360, Math.floor(rawSamples.length * 0.72)) : rawSamples.length;
            startIdx = findRisingZeroCrossingJs(rawSamples, winLen, false);
            gain = updateAutoGain(inst, rawSamples);

            pCtx.save();
            pCtx.scale(dpr, dpr);
            pCtx.lineJoin = "round";
            pCtx.lineCap = "round";

            // Harmonic persistence glow pass
            const orbitGrad = pCtx.createLinearGradient(cx - maxR, cy - maxR, cx + maxR, cy + maxR);
            orbitGrad.addColorStop(0, palette.telemetryCyan);
            orbitGrad.addColorStop(0.5, palette.telemetryMagenta);
            orbitGrad.addColorStop(1, palette.telemetryAmber);

            const drawOrbitPath = (targetCtx) => {
                targetCtx.beginPath();
                for (let i = 0; i <= winLen; i++) {
                    const idx = startIdx + (i % winLen);
                    const s = Math.max(-1, Math.min(1, rawSamples[idx] * gain));
                    const theta = (i / winLen) * Math.PI * 2 - Math.PI * 0.5;
                    const r = Math.max(4, r0 + amp * s);
                    const px = cx + Math.cos(theta) * r;
                    const py = cy + Math.sin(theta) * r;
                    if (i === 0) targetCtx.moveTo(px, py);
                    else targetCtx.lineTo(px, py);
                }
                targetCtx.closePath();
            };

            drawOrbitPath(pCtx);
            pCtx.strokeStyle = rgbToCss(palette.rgb.magenta, 0.28 + beat * 0.16);
            pCtx.lineWidth = 4.4;
            pCtx.stroke();

            pCtx.strokeStyle = orbitGrad;
            pCtx.lineWidth = 1.65;
            pCtx.stroke();

            // Sparkle sharp square/pulse radial jumps
            for (let i = 1; i < winLen; i++) {
                const s0 = Math.max(-1, Math.min(1, rawSamples[startIdx + i - 1] * gain));
                const s1 = Math.max(-1, Math.min(1, rawSamples[startIdx + i] * gain));
                if (Math.abs(s1 - s0) > 0.72) {
                    const theta = (i / winLen) * Math.PI * 2 - Math.PI * 0.5;
                    const r = Math.max(4, r0 + amp * s1);
                    pCtx.fillStyle = palette.textPrimary;
                    pCtx.beginPath();
                    pCtx.arc(cx + Math.cos(theta) * r, cy + Math.sin(theta) * r, 2.0, 0, Math.PI * 2);
                    pCtx.fill();
                }
            }

            pCtx.restore();
        }

        ctx.save();
        ctx.scale(dpr, dpr);
        ctx.clearRect(0, 0, width, height);

        // Radial harmonic guide rings (R0 - A, R0, R0 + A) & 8 angular harmonic spokes
        ctx.strokeStyle = palette.border;
        ctx.lineWidth = 1;
        ctx.beginPath();
        ctx.arc(cx, cy, r0, 0, Math.PI * 2);
        ctx.stroke();

        ctx.strokeStyle = rgbToCss(palette.rgb.border, 0.20);
        ctx.beginPath();
        ctx.arc(cx, cy, Math.max(4, r0 - amp), 0, Math.PI * 2);
        ctx.arc(cx, cy, r0 + amp, 0, Math.PI * 2);
        for (let k = 0; k < 8; k++) {
            const ang = (k / 8) * Math.PI * 2;
            ctx.moveTo(cx + Math.cos(ang) * Math.max(6, r0 - amp), cy + Math.sin(ang) * Math.max(6, r0 - amp));
            ctx.lineTo(cx + Math.cos(ang) * (r0 + amp), cy + Math.sin(ang) * (r0 + amp));
        }
        ctx.stroke();

        // Subtle center beat core
        const coreR = Math.max(3, r0 * (0.14 + beat * 0.08));
        ctx.fillStyle = rgbToCss(palette.rgb.cyan, 0.14 + beat * 0.16);
        ctx.beginPath();
        ctx.arc(cx, cy, coreR, 0, Math.PI * 2);
        ctx.fill();

        // Composite persisted polar orbit
        ctx.drawImage(inst.persistCanvas, 0, 0, width, height);

        // Phase-locked start marker on top axis
        if (rawSamples && winLen > 0) {
            const s0 = Math.max(-1, Math.min(1, rawSamples[startIdx] * gain));
            const headR = Math.max(4, r0 + amp * s0);
            const hx = cx;
            const hy = cy - headR;
            const headGlow = ctx.createRadialGradient(hx, hy, 0.5, hx, hy, 7);
            headGlow.addColorStop(0, rgbToCss(palette.rgb.textPrimary, 0.95));
            headGlow.addColorStop(0.45, rgbToCss(palette.rgb.cyan, 0.65));
            headGlow.addColorStop(1, "rgba(0,0,0,0)");
            ctx.fillStyle = headGlow;
            ctx.beginPath();
            ctx.arc(hx, hy, 7, 0, Math.PI * 2);
            ctx.fill();
        }

        ctx.font = "700 9px Consolas, monospace";
        ctx.textAlign = "left";
        ctx.textBaseline = "top";
        ctx.fillStyle = palette.textMuted;
        ctx.fillText("POLAR  r(θ) = R₀ + A·x(θ)", 8, 6);

        ctx.restore();
    }

    // -------------------------------------------------------------------------
    // NEW MODE 3: Corrscope (Zero-Crossing-Locked Per-Channel Hardware Scope)
    // Interactive Left-Click Mute / Right-Click Solo Hit-Testing
    // -------------------------------------------------------------------------
    function drawCorrscope(inst, payload) {
        if (!inst || !inst.ctx || !inst.canvas) return;
        syncSize(inst);
        const { ctx, width, height, dpr, palette } = inst;
        const channels = Array.isArray(payload && payload.channels) ? payload.channels : [];
        const triggerMode = (payload && payload.triggerMode) || "rising-zero";
        inst.channelHitBoxes = [];

        ctx.save();
        ctx.scale(dpr, dpr);
        ctx.clearRect(0, 0, width, height);

        if (channels.length === 0) {
            ctx.font = "600 10px Consolas, monospace";
            ctx.textAlign = "center";
            ctx.textBaseline = "middle";
            ctx.fillStyle = palette.textMuted;
            ctx.fillText("CORRSCOPE · NO ACTIVE CHANNELS", width * 0.5, height * 0.5);
            ctx.restore();
            return;
        }

        const padOuter = 4;
        const gap = 4;
        const cols = channels.length > 6 ? 2 : 1;
        const rows = Math.ceil(channels.length / cols);
        const laneW = Math.max(40, (width - padOuter * 2 - gap * (cols - 1)) / cols);
        const laneH = Math.max(18, (height - padOuter * 2 - gap * (rows - 1)) / rows);
        const compact = laneH < 28 || laneW < 180;
        const labelGutter = compact ? Math.min(72, laneW * 0.34) : Math.min(118, laneW * 0.30);

        for (let i = 0; i < channels.length; i++) {
            const ch = channels[i];
            const chIndex = typeof ch.index === "number" ? ch.index : i;
            const col = cols === 1 ? 0 : Math.floor(i / rows);
            const row = cols === 1 ? i : (i % rows);
            const lx = padOuter + col * (laneW + gap);
            const ly = padOuter + row * (laneH + gap);

            inst.channelHitBoxes.push({ x: lx, y: ly, w: laneW, h: laneH, index: chIndex });

            const isMuted = !!ch.muted;
            const isSoloed = !!ch.soloed;
            const isHovered = inst.hoveredChannelIndex === chIndex;
            const baseRgb = palette.channelCycle[i % palette.channelCycle.length];
            const traceRgb = isMuted ? palette.rgb.dim : (isSoloed ? palette.rgb.amber : baseRgb);

            // Lane background & state border
            ctx.fillStyle = isHovered
                ? rgbToCss(palette.rgb.primary, 0.11)
                : (isSoloed
                    ? rgbToCss(palette.rgb.amber, 0.08)
                    : rgbToCss(palette.rgb.bg, 0.58));
            ctx.fillRect(lx, ly, laneW, laneH);

            ctx.strokeStyle = isSoloed
                ? palette.telemetryAmber
                : (isHovered ? palette.borderStrong : palette.border);
            ctx.lineWidth = isSoloed || isHovered ? 1.25 : 0.85;
            ctx.strokeRect(lx + 0.5, ly + 0.5, laneW - 1, laneH - 1);

            // Left info gutter separator
            const traceX = lx + labelGutter;
            const traceW = Math.max(16, laneW - labelGutter - 6);
            const midY = ly + laneH * 0.5;
            const amp = Math.max(4, laneH * 0.38);

            ctx.strokeStyle = rgbToCss(palette.rgb.border, 0.24);
            ctx.lineWidth = 1;
            ctx.beginPath();
            ctx.moveTo(traceX - 3, ly + 3);
            ctx.lineTo(traceX - 3, ly + laneH - 3);
            ctx.stroke();

            // Channel label + optional badge + Mute/Solo tag
            ctx.save();
            ctx.beginPath();
            ctx.rect(lx + 3, ly + 1, labelGutter - 8, laneH - 2);
            ctx.clip();

            const fontSize = compact ? 8.5 : 9.5;
            ctx.font = `700 ${fontSize}px Consolas, monospace`;
            ctx.textAlign = "left";
            ctx.textBaseline = "middle";
            ctx.fillStyle = isMuted ? palette.textMuted : rgbToCss(traceRgb);
            const titleY = (!compact && ch.badge) ? (ly + laneH * 0.34) : (ly + laneH * 0.44);
            const labelText = ch.name ? ch.name : `CH ${chIndex + 1}`;
            ctx.fillText(labelText, lx + 5, titleY);

            if (!compact && ch.badge) {
                ctx.font = "600 8px Consolas, monospace";
                ctx.fillStyle = palette.textSecondary;
                ctx.fillText(String(ch.badge), lx + 5, ly + laneH * 0.68);
            }

            if (isSoloed || isMuted) {
                const tag = isSoloed ? "S" : "M";
                const tagX = lx + labelGutter - 18;
                const tagY = ly + 3;
                ctx.fillStyle = isSoloed
                    ? rgbToCss(palette.rgb.amber, 0.25)
                    : rgbToCss(palette.rgb.error, 0.22);
                ctx.fillRect(tagX, tagY, 12, 11);
                ctx.font = "700 8px Consolas, monospace";
                ctx.textAlign = "center";
                ctx.textBaseline = "middle";
                ctx.fillStyle = isSoloed ? palette.telemetryAmber : palette.error;
                ctx.fillText(tag, tagX + 6, tagY + 6);
            }
            ctx.restore();

            // Subtle channel VU bar along bottom of label gutter
            const vu = Math.max(0, Math.min(1, Number(ch.vu) || 0));
            const vuBarW = Math.max(8, labelGutter - 12);
            const vuY = ly + laneH - 4;
            ctx.fillStyle = rgbToCss(palette.rgb.border, 0.25);
            ctx.fillRect(lx + 5, vuY, vuBarW, 2);
            if (!isMuted && vu > 0.005) {
                ctx.fillStyle = vu > 0.86 ? palette.error : rgbToCss(traceRgb, 0.85);
                ctx.fillRect(lx + 5, vuY, vuBarW * vu, 2);
            }

            // Zero-line & center rising-edge trigger crosshair
            ctx.strokeStyle = rgbToCss(traceRgb, isMuted ? 0.14 : 0.18);
            ctx.lineWidth = 1;
            ctx.beginPath();
            if (isMuted) ctx.setLineDash([3, 3]);
            ctx.moveTo(traceX, midY);
            ctx.lineTo(traceX + traceW, midY);
            ctx.stroke();
            ctx.setLineDash([]);

            const triggerX = traceX + traceW * 0.5;
            ctx.strokeStyle = rgbToCss(palette.rgb.border, 0.22);
            ctx.beginPath();
            ctx.moveTo(triggerX, ly + 3);
            ctx.lineTo(triggerX, ly + laneH - 3);
            ctx.stroke();

            // Independent per-channel zero-crossing-triggered oscilloscope trace
            const samples = ch.samples;
            if (samples && samples.length >= 2) {
                const winLen = samples.length >= 128
                    ? Math.min(samples.length, Math.max(64, Math.floor(samples.length * 0.5)))
                    : samples.length;
                const useTrigger = triggerMode !== "free";
                const startIdx = useTrigger
                    ? findRisingZeroCrossingJs(samples, winLen, samples.length >= winLen * 2)
                    : Math.max(0, samples.length - winLen);
                const drawCount = Math.min(winLen, samples.length - startIdx);

                if (drawCount >= 2) {
                    const stepX = traceW / (drawCount - 1);
                    ctx.save();
                    ctx.beginPath();
                    ctx.rect(traceX, ly + 2, traceW, laneH - 4);
                    ctx.clip();

                    ctx.beginPath();
                    for (let s = 0; s < drawCount; s++) {
                        const val = Math.max(-1, Math.min(1, samples[startIdx + s] || 0));
                        const px = traceX + s * stepX;
                        const py = midY - val * amp;
                        if (s === 0) ctx.moveTo(px, py);
                        else ctx.lineTo(px, py);
                    }

                    if (!isMuted) {
                        ctx.strokeStyle = rgbToCss(traceRgb, 0.26);
                        ctx.lineWidth = 3.2;
                        ctx.stroke();
                    }

                    ctx.strokeStyle = rgbToCss(traceRgb, isMuted ? 0.35 : 0.96);
                    ctx.lineWidth = isMuted ? 1.0 : 1.45;
                    ctx.stroke();
                    ctx.restore();
                }
            }
        }

        ctx.restore();
    }

    // -------------------------------------------------------------------------
    // Upgraded Existing Studio Modes (Per-Instance & Theme-Hygienic)
    // -------------------------------------------------------------------------
    function specHeatColor(palette, v) {
        const x = Math.max(0, Math.min(1, v));
        const r = palette.rgb;
        if (x < 0.04) return "rgba(0,0,0,0)";
        if (x < 0.30) return rgbToCss(mixRgb(r.bg, r.primary, (x - 0.04) / 0.26), 0.72);
        if (x < 0.58) return rgbToCss(mixRgb(r.primary, r.secondary, (x - 0.30) / 0.28));
        if (x < 0.84) return rgbToCss(mixRgb(r.secondary, r.accent, (x - 0.58) / 0.26));
        return rgbToCss(mixRgb(r.accent, r.textPrimary, (x - 0.84) / 0.16));
    }

    function drawSpectrogram(inst, bands) {
        const { ctx, width, height, palette } = inst;
        const w = Math.max(20, Math.floor(width));
        const h = Math.max(20, Math.floor(height - 12));
        if (!inst.specCanvas || inst.specCanvas.width !== w || inst.specCanvas.height !== h) {
            inst.specCanvas = document.createElement("canvas");
            inst.specCanvas.width = w;
            inst.specCanvas.height = h;
            inst.specCtx = inst.specCanvas.getContext("2d", { alpha: false });
            inst.specCtx.fillStyle = palette.bg;
            inst.specCtx.fillRect(0, 0, w, h);
        }
        const shift = 2;
        inst.specCtx.drawImage(inst.specCanvas, -shift, 0);
        const count = bands ? bands.length : 0;
        if (count > 0) {
            const cellH = h / count;
            for (let i = 0; i < count; i++) {
                inst.specCtx.fillStyle = specHeatColor(palette, bands[i]);
                const y = h - (i + 1) * cellH;
                inst.specCtx.fillRect(w - shift, y, shift, Math.ceil(cellH) + 0.5);
            }
        }
        ctx.drawImage(inst.specCanvas, 0, 0, width, h);
    }

    function drawStereoScope(inst, leftWave, rightWave, leftRms, rightRms) {
        const { ctx, width, height, palette } = inst;
        const padX = 24;
        const usableW = Math.max(20, width - padX - 8);
        const halfH = height * 0.5;
        const amp = Math.max(10, halfH * 0.40);

        ctx.save();
        ctx.strokeStyle = palette.border;
        ctx.lineWidth = 1;
        ctx.beginPath();
        ctx.moveTo(padX, halfH);
        ctx.lineTo(width - 8, halfH);
        ctx.stroke();

        const drawLane = (wave, midY, colorRgb, label, rms) => {
            const colorCss = rgbToCss(colorRgb);
            ctx.strokeStyle = rgbToCss(colorRgb, 0.16);
            ctx.beginPath();
            ctx.moveTo(padX, midY);
            ctx.lineTo(width - 8, midY);
            ctx.stroke();

            ctx.font = "700 10px Consolas, monospace";
            ctx.textBaseline = "middle";
            ctx.fillStyle = colorCss;
            ctx.fillText(label, 8, midY);

            if (!wave || wave.length < 2) return;
            const step = usableW / (wave.length - 1);
            ctx.beginPath();
            for (let i = 0; i < wave.length; i++) {
                const x = padX + i * step;
                const y = midY - Math.max(-1, Math.min(1, wave[i])) * amp;
                if (i === 0) ctx.moveTo(x, y);
                else ctx.lineTo(x, y);
            }
            ctx.strokeStyle = colorCss;
            ctx.lineWidth = 1.65;
            ctx.stroke();

            const vuW = Math.min(44, Math.max(0, rms * 44));
            ctx.fillStyle = rgbToCss(colorRgb, 0.35);
            ctx.fillRect(width - 52, midY - 2, vuW, 4);
        };

        drawLane(leftWave, halfH * 0.5, palette.rgb.primary, "L", leftRms);
        drawLane(rightWave, halfH * 1.5, palette.rgb.accent, "R", rightRms);
        ctx.restore();
    }

    function drawPhaseScope(inst, leftWave, rightWave, corr, leftRms, rightRms) {
        const { ctx, width, height, palette } = inst;
        const radius = Math.max(22, Math.min(width * 0.25, height * 0.39));
        const cx = Math.max(radius + 18, width * 0.34);
        const cy = height * 0.54;

        ctx.save();
        ctx.strokeStyle = rgbToCss(palette.rgb.primary, 0.22);
        ctx.lineWidth = 1;
        ctx.beginPath();
        ctx.arc(cx, cy, radius, 0, Math.PI * 2);
        ctx.stroke();

        ctx.beginPath();
        ctx.arc(cx, cy, radius * 0.5, 0, Math.PI * 2);
        ctx.stroke();

        const diag = radius * 0.7071;
        ctx.strokeStyle = rgbToCss(palette.rgb.secondary, 0.22);
        ctx.beginPath();
        ctx.moveTo(cx - diag, cy - diag); ctx.lineTo(cx + diag, cy + diag);
        ctx.moveTo(cx + diag, cy - diag); ctx.lineTo(cx - diag, cy + diag);
        ctx.moveTo(cx, cy - radius); ctx.lineTo(cx, cy + radius);
        ctx.moveTo(cx - radius, cy); ctx.lineTo(cx + radius, cy);
        ctx.stroke();

        ctx.font = "700 9px Consolas, monospace";
        ctx.fillStyle = rgbToCss(palette.rgb.accent, 0.78);
        ctx.textAlign = "center";
        ctx.textBaseline = "middle";
        ctx.fillText("L", cx - diag - 7, cy - diag - 4);
        ctx.fillText("R", cx + diag + 7, cy - diag - 4);
        ctx.fillText("M", cx, cy - radius - 6);

        if (leftWave && rightWave && leftWave.length > 1) {
            ctx.strokeStyle = rgbToCss(palette.rgb.success, 0.38);
            ctx.lineWidth = 3.2;
            ctx.beginPath();
            for (let i = 0; i < leftWave.length; i++) {
                const l = leftWave[i] || 0;
                const r = rightWave[i] || 0;
                const x = cx + (r - l) * 0.7071 * radius * 0.92;
                const y = cy - (l + r) * 0.7071 * radius * 0.92;
                if (i === 0) ctx.moveTo(x, y);
                else ctx.lineTo(x, y);
            }
            ctx.stroke();

            ctx.strokeStyle = palette.primary;
            ctx.lineWidth = 1.4;
            ctx.stroke();
        }

        const panelX = cx + radius + 24;
        const panelW = Math.max(80, width - panelX - 14);
        if (panelW >= 70) {
            ctx.textAlign = "left";
            ctx.fillStyle = palette.textSecondary;
            ctx.font = "700 9.5px Consolas, monospace";
            const corrSign = corr >= 0 ? "+" : "";
            const corrLabel = palette.raw.phaseCorrLabel || "PHASE CORR";
            ctx.fillText(`${corrLabel}  ${corrSign}${corr.toFixed(2)}`, panelX, height * 0.24);

            const barY = height * 0.35;
            const barH = 10;
            ctx.fillStyle = rgbToCss(palette.rgb.primary, 0.14);
            ctx.fillRect(panelX, barY, panelW, barH);

            const midX = panelX + panelW * 0.5;
            const clampedCorr = Math.max(-1, Math.min(1, corr));
            const fillW = Math.abs(clampedCorr) * (panelW * 0.5);
            ctx.fillStyle = clampedCorr < -0.15 ? palette.error : (clampedCorr < 0.25 ? palette.accent : palette.primary);
            if (clampedCorr >= 0) ctx.fillRect(midX, barY, fillW, barH);
            else ctx.fillRect(midX - fillW, barY, fillW, barH);

            ctx.fillStyle = palette.textPrimary;
            ctx.fillRect(midX - 0.5, barY - 2, 1, barH + 4);

            ctx.font = "600 8.5px Consolas, monospace";
            ctx.fillStyle = palette.textMuted;
            ctx.fillText("-1", panelX, barY + barH + 9);
            ctx.textAlign = "center";
            ctx.fillText("0", midX, barY + barH + 9);
            ctx.textAlign = "right";
            ctx.fillText("+1", panelX + panelW, barY + barH + 9);

            ctx.textAlign = "left";
            const lrY = height * 0.68;
            const lrW = panelW - 16;
            const meters = [
                { lbl: "L", v: Math.min(1, leftRms), y: lrY },
                { lbl: "R", v: Math.min(1, rightRms), y: lrY + 13 }
            ];
            for (const m of meters) {
                ctx.fillStyle = palette.accent;
                ctx.fillText(m.lbl, panelX, m.y + 4);
                ctx.fillStyle = rgbToCss(palette.rgb.primary, 0.14);
                ctx.fillRect(panelX + 14, m.y, lrW, 7);
                ctx.fillStyle = m.v > 0.85 ? palette.error : palette.primary;
                ctx.fillRect(panelX + 14, m.y, lrW * m.v, 7);
            }
        }
        ctx.restore();
    }

    function drawPrecisionBars(inst, bands, peaks, topY, drawH) {
        if (!bands || bands.length === 0) return;
        const { ctx, width, palette } = inst;
        const count = bands.length;
        const padX = 6;
        const usableW = Math.max(10, width - padX * 2);
        const step = usableW / count;
        const barW = Math.max(2, step * 0.72);
        const baseY = topY + drawH;

        const barGrad = ctx.createLinearGradient(0, baseY, 0, topY);
        barGrad.addColorStop(0, palette.primary);
        barGrad.addColorStop(0.62, palette.secondary);
        barGrad.addColorStop(0.92, palette.accent);
        barGrad.addColorStop(1, palette.error);

        ctx.fillStyle = barGrad;
        for (let i = 0; i < count; i++) {
            const v = Math.max(0, Math.min(1, bands[i]));
            const h = Math.max(1.5, v * drawH);
            const x = padX + i * step + (step - barW) * 0.5;
            const y = baseY - h;
            ctx.fillRect(x, y, barW, h);

            const p = peaks ? Math.max(0, Math.min(1, peaks[i])) : 0;
            if (palette.showPeaks && p > 0.02) {
                const py = baseY - p * drawH - 2;
                ctx.fillStyle = p > 0.86 ? palette.error : palette.accent;
                ctx.fillRect(x, Math.max(topY, py), barW, 2.2);
                ctx.fillStyle = barGrad;
            }
        }
    }

    function drawMirrorSpectrum(inst, bands, peaks) {
        if (!bands || bands.length === 0) return;
        const { ctx, width, height, palette } = inst;
        const count = bands.length;
        const midY = height * 0.5;
        const maxHalf = height * 0.44;
        const padX = 6;
        const usableW = Math.max(10, width - padX * 2);
        const step = usableW / count;
        const barW = Math.max(2, step * 0.7);

        const gradUp = ctx.createLinearGradient(0, midY, 0, midY - maxHalf);
        gradUp.addColorStop(0, palette.primary);
        gradUp.addColorStop(0.65, palette.secondary);
        gradUp.addColorStop(1, palette.accent);

        const gradDown = ctx.createLinearGradient(0, midY, 0, midY + maxHalf);
        gradDown.addColorStop(0, rgbToCss(palette.rgb.primary, 0.75));
        gradDown.addColorStop(1, rgbToCss(palette.rgb.secondary, 0.12));

        for (let i = 0; i < count; i++) {
            const v = Math.max(0, Math.min(1, bands[i]));
            const h = Math.max(1.5, v * maxHalf);
            const x = padX + i * step + (step - barW) * 0.5;

            ctx.fillStyle = gradUp;
            ctx.fillRect(x, midY - h, barW, h);
            ctx.fillStyle = gradDown;
            ctx.fillRect(x, midY + 1, barW, h * 0.78);

            const p = peaks ? Math.max(0, Math.min(1, peaks[i])) : 0;
            if (palette.showPeaks && p > 0.03) {
                ctx.fillStyle = palette.accent;
                ctx.fillRect(x, midY - p * maxHalf - 2.5, barW, 2);
            }
        }
    }

    function drawOscilloscope(inst, wave, beat, topY, drawH) {
        if (!wave || wave.length < 2) return;
        const { ctx, width, palette } = inst;
        const midY = topY + drawH * 0.5;
        const amp = drawH * 0.44;
        const stepX = width / (wave.length - 1);

        ctx.strokeStyle = rgbToCss(palette.rgb.primary, 0.16);
        ctx.lineWidth = 1;
        ctx.beginPath();
        ctx.moveTo(0, midY);
        ctx.lineTo(width, midY);
        ctx.stroke();

        ctx.save();
        ctx.strokeStyle = rgbToCss(palette.rgb.secondary, 0.35 + beat * 0.35);
        ctx.lineWidth = 5;
        ctx.lineJoin = "round";
        ctx.beginPath();
        for (let i = 0; i < wave.length; i++) {
            const x = i * stepX;
            const y = midY - wave[i] * amp;
            if (i === 0) ctx.moveTo(x, y);
            else ctx.lineTo(x, y);
        }
        ctx.stroke();

        const beamGrad = ctx.createLinearGradient(0, 0, width, 0);
        beamGrad.addColorStop(0, palette.primary);
        beamGrad.addColorStop(0.5, palette.accent);
        beamGrad.addColorStop(1, palette.secondary);
        ctx.strokeStyle = beamGrad;
        ctx.lineWidth = 2;
        ctx.stroke();
        ctx.restore();
    }

    function drawRadialPulse(inst, bands, peaks, beat) {
        if (!bands || bands.length === 0) return;
        const { ctx, width, height, palette } = inst;
        const cx = width * 0.5;
        const cy = height * 0.52;
        const baseR = Math.min(width, height) * (0.20 + beat * 0.07);
        const maxLen = Math.min(width, height) * 0.27;
        const count = bands.length;

        ctx.strokeStyle = rgbToCss(palette.rgb.primary, 0.45 + beat * 0.45);
        ctx.lineWidth = 2;
        ctx.beginPath();
        ctx.arc(cx, cy, baseR, 0, Math.PI * 2);
        ctx.stroke();

        for (let i = 0; i < count; i++) {
            const angle = (i / count) * Math.PI * 2 - Math.PI * 0.5;
            const v = Math.max(0.03, Math.min(1, bands[i]));
            const p = peaks ? Math.max(0, Math.min(1, peaks[i])) : 0;
            const cos = Math.cos(angle);
            const sin = Math.sin(angle);

            ctx.strokeStyle = i % 2 === 0 ? palette.primary : palette.secondary;
            ctx.lineWidth = 2.4;
            ctx.beginPath();
            ctx.moveTo(cx + cos * (baseR + 2), cy + sin * (baseR + 2));
            ctx.lineTo(cx + cos * (baseR + 2 + v * maxLen), cy + sin * (baseR + 2 + v * maxLen));
            ctx.stroke();

            if (palette.showPeaks && p > 0.05) {
                const px = cx + cos * (baseR + 4 + p * maxLen);
                const py = cy + sin * (baseR + 4 + p * maxLen);
                ctx.fillStyle = palette.accent;
                ctx.fillRect(px - 1.5, py - 1.5, 3, 3);
            }
        }
    }

    function drawKeygenPixels(inst, bands, peaks, topY, drawH) {
        if (!bands || bands.length === 0) return;
        const { ctx, width, palette } = inst;
        const count = bands.length;
        const padX = 6;
        const usableW = Math.max(10, width - padX * 2);
        const step = usableW / count;
        const barW = Math.max(2, Math.floor(step * 0.72));
        const segH = 4;
        const gap = 2;
        const maxSegs = Math.max(4, Math.floor(drawH / (segH + gap)));
        const baseY = topY + drawH;

        for (let i = 0; i < count; i++) {
            const v = Math.max(0, Math.min(1, bands[i]));
            const lit = Math.round(v * maxSegs);
            const x = Math.floor(padX + i * step + (step - barW) * 0.5);

            for (let s = 0; s < lit; s++) {
                const ratio = s / maxSegs;
                ctx.fillStyle = ratio > 0.80 ? palette.error : (ratio > 0.52 ? palette.accent : palette.success);
                const y = baseY - (s + 1) * (segH + gap);
                ctx.fillRect(x, y, barW, segH);
            }

            const p = peaks ? Math.max(0, Math.min(1, peaks[i])) : 0;
            if (palette.showPeaks && p > 0.04) {
                const pSeg = Math.min(maxSegs - 1, Math.floor(p * maxSegs));
                ctx.fillStyle = palette.textPrimary;
                const py = baseY - (pSeg + 1) * (segH + gap);
                ctx.fillRect(x, py, barW, 2);
            }
        }
    }

    function drawStereoMeters(inst, leftRms, rightRms, topY, drawH) {
        const { ctx, width, palette } = inst;
        const padX = 24;
        const maxW = Math.max(20, width - padX - 10);
        const segs = 40;
        const segGap = 2;
        const segW = Math.max(2, (maxW - segGap * (segs - 1)) / segs);
        const rowH = Math.max(8, Math.floor((drawH - 10) / 2));

        const rows = [
            { lbl: "L", val: Math.min(1, leftRms * 1.15), y: topY + 2 },
            { lbl: "R", val: Math.min(1, rightRms * 1.15), y: topY + rowH + 6 }
        ];

        ctx.font = "700 10px Consolas, monospace";
        ctx.textBaseline = "middle";
        for (const r of rows) {
            ctx.fillStyle = palette.accent;
            ctx.fillText(r.lbl, 8, r.y + rowH * 0.5);
            const lit = Math.round(r.val * segs);
            for (let s = 0; s < segs; s++) {
                const x = padX + s * (segW + segGap);
                const ratio = s / segs;
                if (s < lit) {
                    ctx.fillStyle = ratio > 0.82 ? palette.error : (ratio > 0.58 ? palette.accent : palette.success);
                } else {
                    ctx.fillStyle = rgbToCss(palette.rgb.primary, 0.12);
                }
                ctx.fillRect(x, r.y, segW, rowH);
            }
        }
    }

    function drawStereoVu(inst, leftRms, rightRms) {
        const { ctx, width, height, palette } = inst;
        const barH = 3;
        const yL = height - 8;
        const yR = height - 4;
        const padX = 6;
        const maxW = Math.max(10, width - padX * 2);

        ctx.fillStyle = rgbToCss(palette.rgb.primary, 0.16);
        ctx.fillRect(padX, yL, maxW, barH);
        ctx.fillRect(padX, yR, maxW, barH);

        const grad = ctx.createLinearGradient(padX, 0, padX + maxW, 0);
        grad.addColorStop(0, palette.success);
        grad.addColorStop(0.7, palette.accent);
        grad.addColorStop(1, palette.error);

        ctx.fillStyle = grad;
        ctx.fillRect(padX, yL, maxW * Math.min(1, leftRms), barH);
        ctx.fillRect(padX, yR, maxW * Math.min(1, rightRms), barH);
    }

    // -------------------------------------------------------------------------
    // Global Deck Keyboard Bridge (Shared Window Surface)
    // -------------------------------------------------------------------------
    function isTextEntryElement(el) {
        if (!el || !el.tagName) return false;
        const tag = el.tagName.toLowerCase();
        if (tag === "textarea" || tag === "select" || el.isContentEditable) return true;
        if (tag === "input") {
            const t = (el.type || "text").toLowerCase();
            return t !== "range" && t !== "checkbox" && t !== "radio" && t !== "button" && t !== "submit";
        }
        return !!(el.closest && el.closest('[data-hotkey-capture="true"], [contenteditable="true"]'));
    }

    function bindKeys(dotNetRef) {
        unbindKeys();
        keyHandler = (e) => {
            if (document.querySelector('[data-hotkey-capture="true"]')) return;
            const tag = (e.target && e.target.tagName) ? e.target.tagName.toLowerCase() : "";
            const isTextEntry = isTextEntryElement(e.target) || isTextEntryElement(document.activeElement);
            const hasModalPanel = !!(document.querySelector('[data-panel-id="dialog"]') || document.querySelector('[data-panel-id="palette"]'));

            if (e.ctrlKey && !e.altKey && (e.key === "f" || e.key === "F")) {
                if (hasModalPanel) return;
                e.preventDefault();
                dotNetRef.invokeMethodAsync("HandleGlobalKey", "KeyF", e.key, true, e.shiftKey).catch(() => {});
                return;
            }
            if (e.code === "Escape" && (hasModalPanel || document.querySelector(".StudioContextMenu, .core-popup-layer.is-transient"))) {
                e.preventDefault();
                dotNetRef.invokeMethodAsync("HandleGlobalKey", "Escape", "Escape", false, false).catch(() => {});
                return;
            }
            if (isTextEntry) return;
            if (hasModalPanel && e.code !== "Escape") return;
            const isDigit = e.key >= "0" && e.key <= "9" && !e.ctrlKey && !e.altKey;
            const isRatingKey = e.ctrlKey && !e.altKey && e.key >= "0" && e.key <= "5";
            const hasTextSel = !!(window.getSelection && window.getSelection().toString());
            const isCopyKey = e.ctrlKey && !e.altKey && (e.key === "c" || e.key === "C") && (!hasTextSel || e.shiftKey);
            const isCtrlShortcut = isCopyKey || (e.ctrlKey && !e.altKey && (e.key === "a" || e.key === "A" || e.key === "z" || e.key === "Z" || e.key === "y" || e.key === "Y" || e.key === "k" || e.key === "K" || e.key === "h" || e.key === "H" || e.key === "v" || e.key === "V"));
            const isAbKey = (!e.ctrlKey && !e.altKey && (e.key === "[" || e.key === "]" || e.key === "{" || e.key === "}" || e.key === "\\" || e.key === "," || e.key === "." || e.key === "<" || e.key === ">" || e.code === "BracketLeft" || e.code === "BracketRight"))
                || (e.ctrlKey && !e.altKey && (e.code === "BracketLeft" || e.code === "BracketRight"));
            const isNavEnter = e.code === "Enter" && !e.ctrlKey && !e.altKey && tag !== "button" && tag !== "a";
            const isSingleKey = !e.ctrlKey && !e.altKey && e.key.length === 1 && /[a-zA-Z]/.test(e.key);
            const isSpeedKey = !e.ctrlKey && !e.altKey && (e.code === "Minus" || e.code === "Equal");
            const isFnKey = !e.ctrlKey && !e.altKey && /^F([1-9]|1[0-2])$/.test(e.code);
            const isAltMove = e.altKey && !e.ctrlKey && (e.code === "ArrowUp" || e.code === "ArrowDown" || e.code === "ArrowLeft" || e.code === "ArrowRight" || e.code === "Enter" || e.code.startsWith("Key") || e.code.startsWith("Digit"));
            if (isAltMove) {
                e.preventDefault();
                dotNetRef.invokeMethodAsync("HandleGlobalKey", "Alt" + e.code, e.key, false, e.shiftKey).catch(() => {});
                return;
            }
            if (isDigit || isRatingKey || isCtrlShortcut || isAbKey || isNavEnter || isSingleKey || isSpeedKey || isFnKey || e.code === "Space" || e.code === "Delete" || e.code === "Backspace" || e.code === "Escape" || e.code === "Home" || e.code === "End" || e.code === "PageUp" || e.code === "PageDown" || e.code === "ArrowRight" || e.code === "ArrowLeft" || e.code === "ArrowUp" || e.code === "ArrowDown") {
                e.preventDefault();
                dotNetRef.invokeMethodAsync("HandleGlobalKey", e.code, e.key, e.ctrlKey, e.shiftKey).catch(() => {});
            }
        };
        window.addEventListener("keydown", keyHandler);
    }

    function unbindKeys() {
        if (keyHandler) {
            window.removeEventListener("keydown", keyHandler);
            keyHandler = null;
        }
    }

    return { init, setConfig, renderFrame, renderChannelScope, bindKeys, unbindKeys, dispose };
})();

// Pointer-driven In-Stage Drag & Drop across all floating StudioWindow surfaces
window.mcpDnd = (() => {
    let ref = null;
    let bound = false;
    let pending = null;
    let lastInspect = null;
    let cloneMode = false;
    let suppressNextClick = false;
    let suppressTimer = null;
    let ghostEl = null;
    let copyPrefix = "+ Kopyala: ";
    let movePrefix = "↳ Taşı: ";

    function setLabels(labels) {
        if (!labels) return;
        if (typeof labels.copyPrefix === "string" && labels.copyPrefix.length > 0) copyPrefix = labels.copyPrefix;
        if (typeof labels.movePrefix === "string" && labels.movePrefix.length > 0) movePrefix = labels.movePrefix;
        if (typeof labels.cloneMode === "boolean") cloneMode = labels.cloneMode;
    }

    function ensureGhost() {
        if (ghostEl && document.body.contains(ghostEl)) return ghostEl;
        ghostEl = document.createElement("div");
        ghostEl.id = "mcp-drag-ghost";
        ghostEl.style.display = "none";
        ghostEl.style.pointerEvents = "none";
        document.body.appendChild(ghostEl);
        return ghostEl;
    }

    function clearDrag() {
        document.querySelectorAll(".dnd-before, .dnd-after, .dnd-over, .dnd-dragging").forEach(el => {
            el.classList.remove("dnd-before", "dnd-after", "dnd-over", "dnd-dragging");
        });
        if (ghostEl) ghostEl.style.display = "none";
    }

    function onPointerDown(e) {
        if (e.button !== 0 || !ref) return;
        if (e.target.closest("[data-resize-edge]")) return;
        const el = e.target.closest("[data-dnd-kind]");
        if (!el) return;
        if (el.dataset.dndKind !== "btn" && e.target.closest("button")) return;

        const panelBox = el.closest("[data-panel-id]");
        pending = {
            el,
            pointerId: e.pointerId,
            startX: e.clientX,
            startY: e.clientY,
            started: false,
            payload: {
                kind: el.dataset.dndKind || "",
                sourcePanel: panelBox ? (panelBox.dataset.panelId || "") : "",
                zone: el.dataset.dndZone || "",
                instanceId: el.dataset.dndInstance || "",
                actionId: el.dataset.dndAction || "",
                index: parseInt(el.dataset.dndIndex || "-1", 10),
                itemId: el.dataset.dndId || "",
                filePath: el.dataset.dndPath || "",
                label: el.dataset.dndLabel || el.innerText?.trim() || el.dataset.dndAction || ""
            }
        };
        lastInspect = null;
    }

    function onPointerMove(e) {
        if (!pending) return;
        if ((e.buttons & 1) === 0) {
            finishDnd(e, false);
            return;
        }
        if (!pending.started) {
            const dist = Math.hypot(e.clientX - pending.startX, e.clientY - pending.startY);
            if (dist < 6) return;
            pending.started = true;
            suppressNextClick = true;
            pending.el.classList.add("dnd-dragging");
            try { pending.el.setPointerCapture(pending.pointerId); } catch { }
            ref.invokeMethodAsync("NotifyInteractionLockFromJs", true).catch(() => {});
            ref.invokeMethodAsync("StartPointerDrag", JSON.stringify(pending.payload)).catch(() => {});
        }

        const isCopy = !!(e.altKey || cloneMode);
        const resJson = inspectAt(e.clientX, e.clientY, pending.payload.kind, isCopy, pending.payload.label);
        try {
            const parsed = JSON.parse(resJson);
            parsed.isCopy = isCopy;
            lastInspect = parsed;
        } catch {
            lastInspect = null;
        }
    }

    function finishDnd(e, commitDrop) {
        if (!pending) return;
        const wasStarted = pending.started;
        const finishedPayload = pending.payload;
        const dropTarget = lastInspect;
        if (wasStarted) {
            try { pending.el.releasePointerCapture(pending.pointerId); } catch { }
            if (suppressTimer) clearTimeout(suppressTimer);
            suppressTimer = setTimeout(() => { suppressNextClick = false; suppressTimer = null; }, 120);
        }
        pending = null;
        lastInspect = null;
        clearDrag();

        if (wasStarted && ref) {
            ref.invokeMethodAsync("NotifyInteractionLockFromJs", false).catch(() => {});
            if (commitDrop && dropTarget && dropTarget.targetKind) {
                ref.invokeMethodAsync("CompletePointerDrag", JSON.stringify({
                    payload: finishedPayload,
                    targetKind: dropTarget.targetKind,
                    targetId: dropTarget.targetId || "",
                    targetIndex: typeof dropTarget.targetIndex === "number" ? dropTarget.targetIndex : -1,
                    isCopy: !!(e?.altKey || dropTarget.isCopy || cloneMode)
                })).catch(() => {});
            }
        }
    }

    function onPointerUp(e) {
        finishDnd(e, true);
    }

    function onCancelOrBlur(e) {
        if (suppressTimer) { clearTimeout(suppressTimer); suppressTimer = null; }
        suppressNextClick = false;
        finishDnd(e, false);
    }

    function onClickCapture(e) {
        if (!suppressNextClick) return;
        suppressNextClick = false;
        if (suppressTimer) { clearTimeout(suppressTimer); suppressTimer = null; }
        e.preventDefault();
        e.stopPropagation();
    }

    function inspectAt(clientX, clientY, payloadKind, isCopy, label) {
        clearDrag();
        const ghost = ensureGhost();
        ghost.textContent = (isCopy ? copyPrefix : movePrefix) + (label || payloadKind);
        ghost.className = isCopy ? "mcp-drag-ghost copy" : "mcp-drag-ghost";
        ghost.style.left = Math.max(4, Math.min(window.innerWidth - 150, clientX + 12)) + "px";
        ghost.style.top = Math.max(4, Math.min(window.innerHeight - 28, clientY + 12)) + "px";
        ghost.style.display = "block";

        const hit = document.elementFromPoint(clientX, clientY);
        if (!hit) return JSON.stringify({ targetKind: "", targetId: "", targetIndex: -1 });

        const btnTarget = hit.closest("[data-dnd-kind='btn']");
        const zoneTarget = hit.closest("[data-zone-id]");
        const plTarget = hit.closest("[data-dnd-kind='playlist']");
        const trackTarget = hit.closest("[data-dnd-kind='track']");

        if (payloadKind === "btn") {
            if (btnTarget) {
                const r = btnTarget.getBoundingClientRect();
                const after = clientX > r.left + r.width / 2;
                btnTarget.classList.add(after ? "dnd-after" : "dnd-before");
                const baseIdx = parseInt(btnTarget.dataset.dndIndex || "0", 10);
                return JSON.stringify({
                    targetKind: "zone",
                    targetId: btnTarget.dataset.dndZone || zoneTarget?.dataset.zoneId || "",
                    targetIndex: after ? baseIdx + 1 : baseIdx
                });
            }
            if (zoneTarget) {
                zoneTarget.classList.add("dnd-over");
                return JSON.stringify({
                    targetKind: "zone",
                    targetId: zoneTarget.dataset.zoneId || "",
                    targetIndex: 9999
                });
            }
        } else if (payloadKind === "track") {
            if (plTarget) {
                plTarget.classList.add("dnd-over");
                return JSON.stringify({
                    targetKind: "playlist-add",
                    targetId: plTarget.dataset.dndId || "",
                    targetIndex: parseInt(plTarget.dataset.dndIndex || "0", 10)
                });
            }
            if (trackTarget) {
                const r = trackTarget.getBoundingClientRect();
                const after = clientY > r.top + r.height / 2;
                trackTarget.classList.add(after ? "dnd-after" : "dnd-before");
                const baseIdx = parseInt(trackTarget.dataset.dndIndex || "0", 10);
                return JSON.stringify({
                    targetKind: "track-reorder",
                    targetId: trackTarget.dataset.dndId || "",
                    targetIndex: after ? baseIdx + 1 : baseIdx
                });
            }
        } else if (payloadKind === "playlist" && plTarget) {
            plTarget.classList.add("dnd-over");
            return JSON.stringify({
                targetKind: "playlist-reorder",
                targetId: plTarget.dataset.dndId || "",
                targetIndex: parseInt(plTarget.dataset.dndIndex || "0", 10)
            });
        }

        return JSON.stringify({ targetKind: "", targetId: "", targetIndex: -1 });
    }

    function init(dotNetRef, labels) {
        ref = dotNetRef;
        setLabels(labels);
        if (bound) return;
        bound = true;
        document.addEventListener("pointerdown", onPointerDown, true);
        window.addEventListener("pointermove", onPointerMove, true);
        window.addEventListener("pointerup", onPointerUp, true);
        window.addEventListener("pointercancel", onCancelOrBlur, true);
        window.addEventListener("blur", onCancelOrBlur);
        document.addEventListener("click", onClickCapture, true);
    }

    function dispose() {
        onCancelOrBlur();
        if (bound) {
            document.removeEventListener("pointerdown", onPointerDown, true);
            window.removeEventListener("pointermove", onPointerMove, true);
            window.removeEventListener("pointerup", onPointerUp, true);
            window.removeEventListener("pointercancel", onCancelOrBlur, true);
            window.removeEventListener("blur", onCancelOrBlur);
            document.removeEventListener("click", onClickCapture, true);
            bound = false;
        }
        if (ghostEl && ghostEl.parentNode) {
            ghostEl.parentNode.removeChild(ghostEl);
        }
        ghostEl = null;
        ref = null;
    }

    return { init, setLabels, dispose, inspectAt, clearDrag };
})();

// Single-stage frameless HTML windowing: zero-jump hydration, Winamp magnetic edge snapping,
// atomic magnetic group dragging, and 8-edge synchronous pointer-captured resizing.
window.mcpStage = (() => {
    const SNAP_GAP = 6;
    const SNAP_THRESHOLD = 14;
    const GROUP_ATTACH_THRESHOLD = 16;
    const MIN_Z = 30;
    const MAX_NORMAL_Z = 880;

    let dotNetRef = null;
    let initialized = false;
    let observer = null;
    let topZ = MIN_Z;
    let pendingFrontId = null;
    let activeDrag = null;
    let activeResize = null;

    function readBoxRect(box) {
        const x = parseFloat(box.style.left) || parseFloat(box.dataset.initX) || 0;
        const y = parseFloat(box.style.top) || parseFloat(box.dataset.initY) || 0;
        const r = box.getBoundingClientRect();
        const w = Math.round(r.width) || parseFloat(box.style.width) || parseFloat(box.dataset.initW) || 320;
        const h = Math.round(r.height) || parseFloat(box.style.height) || parseFloat(box.dataset.initH) || 220;
        return { el: box, id: box.dataset.panelId || box.id || "", x, y, w, h };
    }

    function hydrateWindowBoxes(root, isDynamicMount) {
        const boxes = (root || document).querySelectorAll("[data-window-box]");
        for (let i = 0; i < boxes.length; i++) {
            const box = boxes[i];
            if (box.dataset.geomHydrated === "1" && box.style.left !== "") continue;
            box.dataset.geomHydrated = "1";
            if (box.dataset.initX !== undefined) box.style.left = box.dataset.initX + "px";
            if (box.dataset.initY !== undefined) box.style.top = box.dataset.initY + "px";
            if (box.dataset.initW !== undefined) box.style.width = box.dataset.initW + "px";
            if (box.dataset.initH !== undefined && box.dataset.initH !== "") box.style.height = box.dataset.initH + "px";
            if (isDynamicMount || (pendingFrontId && box.dataset.panelId === pendingFrontId)) {
                if (pendingFrontId && box.dataset.panelId === pendingFrontId) pendingFrontId = null;
                bumpWindowZ(box);
            } else if (box.dataset.initZ !== undefined) {
                box.style.zIndex = box.dataset.initZ;
                const parsedZ = parseInt(box.dataset.initZ, 10);
                if (!Number.isNaN(parsedZ) && box.dataset.panelId !== "dialog" && parsedZ > topZ) {
                    topZ = parsedZ;
                }
            }
        }
    }

    function bumpWindowZ(box) {
        if (!box) return;
        if (box.dataset.panelId === "dialog") {
            box.style.zIndex = "950";
            return;
        }
        if (topZ >= MAX_NORMAL_Z) {
            const all = Array.from(document.querySelectorAll("[data-window-box]"))
                .filter(b => b.dataset.panelId !== "dialog")
                .sort((a, b) => (parseInt(a.style.zIndex || "30", 10)) - (parseInt(b.style.zIndex || "30", 10)));
            topZ = MIN_Z;
            for (let i = 0; i < all.length; i++) {
                all[i].style.zIndex = (++topZ).toString();
            }
        }
        box.style.zIndex = (++topZ).toString();
    }

    function areAdjacentOrDocked(a, b) {
        const aRight = a.x + a.w, aBottom = a.y + a.h;
        const bRight = b.x + b.w, bBottom = b.y + b.h;
        const horizOverlap = Math.min(aRight, bRight) - Math.max(a.x, b.x) >= -GROUP_ATTACH_THRESHOLD;
        const vertOverlap = Math.min(aBottom, bBottom) - Math.max(a.y, b.y) >= -GROUP_ATTACH_THRESHOLD;
        const touchVert = horizOverlap && (Math.abs(aBottom - b.y) <= GROUP_ATTACH_THRESHOLD || Math.abs(bBottom - a.y) <= GROUP_ATTACH_THRESHOLD);
        const touchHoriz = vertOverlap && (Math.abs(aRight - b.x) <= GROUP_ATTACH_THRESHOLD || Math.abs(bRight - a.x) <= GROUP_ATTACH_THRESHOLD);
        return touchVert || touchHoriz;
    }

    function collectDockedGroup(anchorBox) {
        const boxes = Array.from(document.querySelectorAll("[data-window-box]")).map(readBoxRect);
        const anchor = boxes.find(b => b.el === anchorBox);
        if (!anchor) return [];
        const visited = new Set([anchor.el]);
        const result = [anchor];
        const queue = [anchor];
        while (queue.length > 0) {
            const cur = queue.shift();
            for (let i = 0; i < boxes.length; i++) {
                const cand = boxes[i];
                if (visited.has(cand.el)) continue;
                if (cand.id === "dialog" || cand.id === "palette") continue;
                if (areAdjacentOrDocked(cur, cand)) {
                    visited.add(cand.el);
                    result.push(cand);
                    queue.push(cand);
                }
            }
        }
        return result;
    }

    function applyMagneticSnap(movingEl, nx, ny, w, h) {
        let bestXDist = SNAP_THRESHOLD + 1;
        let bestX = nx;
        let bestYDist = SNAP_THRESHOLD + 1;
        let bestY = ny;

        function tryX(cand) {
            const d = Math.abs(nx - cand);
            if (d < bestXDist) { bestXDist = d; bestX = cand; }
        }
        function tryY(cand) {
            const d = Math.abs(ny - cand);
            if (d < bestYDist) { bestYDist = d; bestY = cand; }
        }

        // Viewport edge snap
        tryX(8);
        tryX(window.innerWidth - w - 8);
        tryY(8);
        tryY(window.innerHeight - h - 8);

        const others = document.querySelectorAll("[data-window-box]");
        for (let i = 0; i < others.length; i++) {
            const ob = others[i];
            if (ob === movingEl) continue;
            const o = readBoxRect(ob);
            const nearVert = Math.min(ny + h, o.y + o.h) - Math.max(ny, o.y) >= -SNAP_THRESHOLD * 3;
            const nearHoriz = Math.min(nx + w, o.x + o.w) - Math.max(nx, o.x) >= -SNAP_THRESHOLD * 3;
            if (nearVert) {
                tryX(o.x + o.w + SNAP_GAP);
                tryX(o.x - w - SNAP_GAP);
                tryX(o.x);
                tryX(o.x + o.w - w);
            }
            if (nearHoriz) {
                tryY(o.y + o.h + SNAP_GAP);
                tryY(o.y - h - SNAP_GAP);
                tryY(o.y);
                tryY(o.y + o.h - h);
            }
        }
        return { x: Math.round(bestX), y: Math.round(bestY) };
    }

    function onPointerDown(e) {
        const box = e.target.closest("[data-window-box]");
        if (box) bumpWindowZ(box);
        if (!box || e.button !== 0) return;

        const resizeEdgeEl = e.target.closest("[data-resize-edge]");
        if (resizeEdgeEl) {
            const edge = resizeEdgeEl.dataset.resizeEdge || "se";
            e.preventDefault();
            e.stopPropagation();
            try { resizeEdgeEl.setPointerCapture(e.pointerId); } catch { }
            const rect = readBoxRect(box);
            const cs = getComputedStyle(box);
            const minW = parseFloat(box.dataset.minW) || parseFloat(cs.minWidth) || 240;
            const minH = parseFloat(box.dataset.minH) || parseFloat(cs.minHeight) || 44;
            const maxW = parseFloat(cs.maxWidth) || 3840;
            const maxH = parseFloat(box.dataset.maxH) || parseFloat(cs.maxHeight) || 2160;
            box.style.left = rect.x + "px";
            box.style.top = rect.y + "px";
            box.style.width = rect.w + "px";
            box.style.height = rect.h + "px";
            activeResize = {
                el: box,
                id: rect.id,
                handle: resizeEdgeEl,
                pointerId: e.pointerId,
                edge,
                startX: e.clientX,
                startY: e.clientY,
                origX: rect.x,
                origY: rect.y,
                origW: rect.w,
                origH: rect.h,
                minW,
                minH,
                maxW,
                maxH,
                moved: false
            };
            if (dotNetRef) dotNetRef.invokeMethodAsync("NotifyInteractionLockFromJs", true).catch(() => {});
            return;
        }

        const dragHandle = e.target.closest("[data-drag-handle]");
        if (dragHandle && !e.target.closest("button, input, textarea, select, a, [data-dnd-kind='btn'], [data-resize-edge], [data-no-drag], .no-drag")) {
            const rect = readBoxRect(box);
            const isMainGroup = rect.id === "player" && !e.altKey;
            const members = isMainGroup ? collectDockedGroup(box) : [rect];
            activeDrag = {
                el: box,
                id: rect.id,
                handle: dragHandle,
                pointerId: e.pointerId,
                startX: e.clientX,
                startY: e.clientY,
                origX: rect.x,
                origY: rect.y,
                w: rect.w,
                h: rect.h,
                members,
                captured: false,
                moved: false
            };
        }
    }

    function onPointerMove(e) {
        if (activeResize) {
            const dx = e.clientX - activeResize.startX;
            const dy = e.clientY - activeResize.startY;
            if (!activeResize.moved && Math.abs(dx) < 1 && Math.abs(dy) < 1) return;
            activeResize.moved = true;
            const ed = activeResize.edge;
            const left = ed.includes("w");
            const right = ed.includes("e");
            const top = ed.includes("n");
            const bottom = ed.includes("s");

            let newW = activeResize.origW + (right ? dx : (left ? -dx : 0));
            let newH = activeResize.origH + (bottom ? dy : (top ? -dy : 0));
            newW = Math.round(Math.min(activeResize.maxW, Math.max(activeResize.minW, newW)));
            newH = Math.round(Math.min(activeResize.maxH, Math.max(activeResize.minH, newH)));

            const newX = left ? Math.round(activeResize.origX + activeResize.origW - newW) : activeResize.origX;
            const newY = top ? Math.round(activeResize.origY + activeResize.origH - newH) : activeResize.origY;

            activeResize.el.style.left = newX + "px";
            activeResize.el.style.top = newY + "px";
            activeResize.el.style.width = newW + "px";
            activeResize.el.style.height = newH + "px";
            return;
        }

        if (activeDrag) {
            const dx = Math.round(e.clientX - activeDrag.startX);
            const dy = Math.round(e.clientY - activeDrag.startY);
            if (!activeDrag.moved && Math.abs(dx) < 2 && Math.abs(dy) < 2) return;
            if (!activeDrag.captured) {
                activeDrag.captured = true;
                try { activeDrag.handle.setPointerCapture(activeDrag.pointerId); } catch { }
                if (dotNetRef) dotNetRef.invokeMethodAsync("NotifyInteractionLockFromJs", true).catch(() => {});
            }
            activeDrag.moved = true;
            if (activeDrag.members.length > 1 && !e.altKey) {
                for (let i = 0; i < activeDrag.members.length; i++) {
                    const m = activeDrag.members[i];
                    m.el.style.left = Math.round(m.x + dx) + "px";
                    m.el.style.top = Math.round(m.y + dy) + "px";
                }
            } else {
                const snapped = applyMagneticSnap(activeDrag.el, activeDrag.origX + dx, activeDrag.origY + dy, activeDrag.w, activeDrag.h);
                activeDrag.el.style.left = snapped.x + "px";
                activeDrag.el.style.top = snapped.y + "px";
            }
        }
    }

    function commitChangedBoxes(boxes) {
        if (!dotNetRef || !boxes || boxes.length === 0) return;
        const payload = [];
        for (let i = 0; i < boxes.length; i++) {
            const r = readBoxRect(boxes[i]);
            if (r.id) payload.push({ id: r.id, x: r.x, y: r.y, w: r.w, h: r.h });
        }
        if (payload.length > 0) {
            dotNetRef.invokeMethodAsync("CommitWindowBoundsFromJs", JSON.stringify(payload)).catch(() => {});
        }
    }

    function finishInteraction(e) {
        if (!activeResize && !activeDrag) return;
        let touched = [];
        let shouldUnlock = false;
        if (activeResize) {
            if (activeResize.moved) touched = [activeResize.el];
            shouldUnlock = true;
            try { if (e) activeResize.handle.releasePointerCapture(e.pointerId); } catch { }
            activeResize = null;
        }
        if (activeDrag) {
            if (activeDrag.moved) touched = activeDrag.members.map(m => m.el);
            if (activeDrag.captured) {
                shouldUnlock = true;
                try { if (e) activeDrag.handle.releasePointerCapture(e.pointerId); } catch { }
            }
            activeDrag = null;
        }
        if (touched.length > 0) commitChangedBoxes(touched);
        if (shouldUnlock && dotNetRef) dotNetRef.invokeMethodAsync("NotifyInteractionLockFromJs", false).catch(() => {});
    }

    function syncBounds(boundsList) {
        if (!Array.isArray(boundsList)) return;
        for (let i = 0; i < boundsList.length; i++) {
            const item = boundsList[i];
            if (!item || !item.id) continue;
            const box = document.querySelector(`[data-window-box][data-panel-id="${CSS.escape(item.id)}"]`);
            if (!box) continue;
            box.dataset.geomHydrated = "1";
            if (typeof item.x === "number") box.style.left = Math.round(item.x) + "px";
            if (typeof item.y === "number") box.style.top = Math.round(item.y) + "px";
            if (typeof item.w === "number") box.style.width = Math.round(item.w) + "px";
            if (typeof item.h === "number" && item.h > 0) box.style.height = Math.round(item.h) + "px";
        }
    }

    function bringToFront(panelId) {
        if (!panelId) return;
        const box = document.querySelector(`[data-window-box][data-panel-id="${CSS.escape(panelId)}"]`);
        if (box) {
            bumpWindowZ(box);
        } else {
            pendingFrontId = panelId;
        }
    }

    function endInteractionFromHost() {
        finishInteraction(null);
    }

    function scrollSelectorIntoView(selector) {
        if (!selector) return;
        const el = document.querySelector(selector);
        if (el && el.scrollIntoView) el.scrollIntoView({ block: "nearest" });
    }

    function init(ref) {
        dotNetRef = ref;
        hydrateWindowBoxes(document, false);
        if (initialized) return;
        initialized = true;
        observer = new MutationObserver(() => hydrateWindowBoxes(document, true));
        observer.observe(document.body, { childList: true, subtree: true });
        window.addEventListener("pointerdown", onPointerDown, true);
        window.addEventListener("pointermove", onPointerMove, true);
        window.addEventListener("pointerup", finishInteraction, true);
        window.addEventListener("pointercancel", finishInteraction, true);
    }

    function dispose() {
        dotNetRef = null;
    }

    return { init, syncBounds, bringToFront, endInteractionFromHost, scrollSelectorIntoView, dispose };
})();
