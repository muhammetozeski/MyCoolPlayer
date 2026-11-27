// MyCoolPlayer High-Sensitivity 60FPS Canvas Visualizer + Global Deck Keyboard Bridge + Pointer Cross-Window Drag
window.mcpVisualizer = (() => {
    let canvas = null;
    let ctx = null;
    let width = 600;
    let height = 140;
    let dpr = 1;
    let mode = "PrecisionBars";
    let theme = {
        primary: "#38BDF8",
        secondary: "#A78BFA",
        accent: "#F59E0B",
        success: "#10B981",
        error: "#F43F5E",
        bg: "#090B10",
        showPeaks: true
    };
    let lastFrame = null;
    let resizeObserver = null;
    let keyHandler = null;
    let specCanvas = null;
    let specCtx = null;

    function syncSize() {
        if (!canvas) return;
        const rect = canvas.getBoundingClientRect();
        if (rect.width <= 0 || rect.height <= 0) return;
        dpr = Math.min(window.devicePixelRatio || 1, 2);
        width = rect.width;
        height = rect.height;
        const targetW = Math.round(width * dpr);
        const targetH = Math.round(height * dpr);
        if (canvas.width !== targetW || canvas.height !== targetH) {
            canvas.width = targetW;
            canvas.height = targetH;
        }
    }

    function init(canvasId, initialMode, initialTheme) {
        canvas = document.getElementById(canvasId);
        if (!canvas) return false;
        ctx = canvas.getContext("2d", { alpha: true });
        if (initialMode) mode = initialMode;
        if (initialTheme) theme = { ...theme, ...initialTheme };
        syncSize();

        if (resizeObserver) resizeObserver.disconnect();
        resizeObserver = new ResizeObserver(() => {
            syncSize();
            if (lastFrame) renderFrame(lastFrame);
        });
        resizeObserver.observe(canvas);
        drawIdle();
        return true;
    }

    function setConfig(newMode, newTheme) {
        if (newMode) mode = newMode;
        if (newTheme) theme = { ...theme, ...newTheme };
        if (lastFrame) renderFrame(lastFrame);
        else drawIdle();
    }

    function drawIdle() {
        if (!ctx || !canvas) return;
        syncSize();
        ctx.save();
        ctx.scale(dpr, dpr);
        ctx.clearRect(0, 0, width, height);
        ctx.strokeStyle = theme.primary + "33";
        ctx.lineWidth = 1;
        ctx.beginPath();
        ctx.moveTo(0, height * 0.5);
        ctx.lineTo(width, height * 0.5);
        ctx.stroke();
        ctx.restore();
    }

    function renderFrame(frame) {
        lastFrame = frame;
        if (!ctx || !canvas) return;
        syncSize();

        const bands = frame.bands;
        const peaks = frame.peaks;
        const wave = frame.waveform;
        const beat = frame.beatEnergy || 0;
        const leftRms = frame.leftRms || 0;
        const rightRms = frame.rightRms || 0;

        ctx.save();
        ctx.scale(dpr, dpr);
        ctx.clearRect(0, 0, width, height);

        if (beat > 0.04) {
            const bgGrad = ctx.createRadialGradient(width * 0.5, height * 0.6, 8, width * 0.5, height * 0.6, width * 0.65);
            bgGrad.addColorStop(0, hexAlpha(theme.primary, Math.min(0.22, beat * 0.28)));
            bgGrad.addColorStop(0.55, hexAlpha(theme.secondary, Math.min(0.12, beat * 0.16)));
            bgGrad.addColorStop(1, "rgba(0,0,0,0)");
            ctx.fillStyle = bgGrad;
            ctx.fillRect(0, 0, width, height);
        }

        switch (mode) {
            case "MirrorSpectrum": drawMirrorSpectrum(bands, peaks); break;
            case "Oscilloscope": drawOscilloscope(wave, beat, 0, height); break;
            case "RadialPulse": drawRadialPulse(bands, peaks, beat); break;
            case "KeygenPixels":
                drawKeygenPixels(bands, peaks, 6, height - 10);
                break;
            case "StereoMeters":
                drawOscilloscope(wave, beat, 2, height * 0.44);
                drawStereoMeters(leftRms, rightRms, height * 0.48, height * 0.48);
                break;
            case "DualStudio":
                drawOscilloscope(wave, beat, 2, height * 0.38);
                drawPrecisionBars(bands, peaks, height * 0.42, height * 0.54);
                drawStereoVu(leftRms, rightRms);
                break;
            case "Spectrogram":
                drawSpectrogram(bands);
                drawStereoVu(leftRms, rightRms);
                break;
            case "PhaseScope":
                drawPhaseScope(frame.leftWave, frame.rightWave, frame.phaseCorrelation || 0, leftRms, rightRms);
                break;
            case "StereoScope":
                drawStereoScope(frame.leftWave, frame.rightWave, leftRms, rightRms);
                break;
            default:
                drawPrecisionBars(bands, peaks, 8, height - 14);
                drawStereoVu(leftRms, rightRms);
                break;
        }
        ctx.restore();
    }

    function specHeatColor(v) {
        const x = Math.max(0, Math.min(1, v));
        if (x < 0.04) return "#07090E";
        if (x < 0.28) {
            const t = (x - 0.04) / 0.24;
            return `rgb(${Math.round(8 + t * 24)},${Math.round(16 + t * 72)},${Math.round(42 + t * 138)})`;
        }
        if (x < 0.56) {
            const t = (x - 0.28) / 0.28;
            return `rgb(${Math.round(32 + t * 135)},${Math.round(88 + t * 51)},${Math.round(180 + t * 68)})`;
        }
        if (x < 0.82) {
            const t = (x - 0.56) / 0.26;
            return `rgb(${Math.round(167 + t * 78)},${Math.round(139 + t * 19)},${Math.round(248 - t * 237)})`;
        }
        const t = (x - 0.82) / 0.18;
        return `rgb(${Math.round(245 + t * 10)},${Math.round(158 + t * 92)},${Math.round(11 + t * 224)})`;
    }

    function drawSpectrogram(bands) {
        const w = Math.max(20, Math.floor(width));
        const h = Math.max(20, Math.floor(height - 12));
        if (!specCanvas || specCanvas.width !== w || specCanvas.height !== h) {
            specCanvas = document.createElement("canvas");
            specCanvas.width = w;
            specCanvas.height = h;
            specCtx = specCanvas.getContext("2d", { alpha: false });
            specCtx.fillStyle = "#07090E";
            specCtx.fillRect(0, 0, w, h);
        }
        const shift = 2;
        specCtx.drawImage(specCanvas, -shift, 0);
        const count = bands ? bands.length : 0;
        if (count > 0) {
            const cellH = h / count;
            for (let i = 0; i < count; i++) {
                specCtx.fillStyle = specHeatColor(bands[i]);
                const y = h - (i + 1) * cellH;
                specCtx.fillRect(w - shift, y, shift, Math.ceil(cellH) + 0.5);
            }
        }
        ctx.drawImage(specCanvas, 0, 0, width, h);
    }

    function drawStereoScope(leftWave, rightWave, leftRms, rightRms) {
        const padX = 24;
        const usableW = Math.max(20, width - padX - 8);
        const halfH = height * 0.5;
        const amp = Math.max(10, halfH * 0.40);

        ctx.save();
        ctx.strokeStyle = "rgba(148,163,184,0.14)";
        ctx.lineWidth = 1;
        ctx.beginPath();
        ctx.moveTo(padX, halfH);
        ctx.lineTo(width - 8, halfH);
        ctx.stroke();

        const drawLane = (wave, midY, color, label, rms) => {
            ctx.strokeStyle = hexAlpha(color, 0.16);
            ctx.beginPath();
            ctx.moveTo(padX, midY);
            ctx.lineTo(width - 8, midY);
            ctx.stroke();

            ctx.font = "700 10px Consolas, monospace";
            ctx.textBaseline = "middle";
            ctx.fillStyle = color;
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
            ctx.strokeStyle = color;
            ctx.lineWidth = 1.65;
            ctx.stroke();

            const vuW = Math.min(44, Math.max(0, rms * 44));
            ctx.fillStyle = hexAlpha(color, 0.35);
            ctx.fillRect(width - 52, midY - 2, vuW, 4);
        };

        drawLane(leftWave, halfH * 0.5, theme.primary, "L", leftRms);
        drawLane(rightWave, halfH * 1.5, theme.accent, "R", rightRms);
        ctx.restore();
    }

    function drawPhaseScope(leftWave, rightWave, corr, leftRms, rightRms) {
        const radius = Math.max(22, Math.min(width * 0.25, height * 0.39));
        const cx = Math.max(radius + 18, width * 0.34);
        const cy = height * 0.54;

        ctx.save();
        ctx.strokeStyle = hexAlpha(theme.primary, 0.22);
        ctx.lineWidth = 1;
        ctx.beginPath();
        ctx.arc(cx, cy, radius, 0, Math.PI * 2);
        ctx.stroke();

        ctx.beginPath();
        ctx.arc(cx, cy, radius * 0.5, 0, Math.PI * 2);
        ctx.stroke();

        const diag = radius * 0.7071;
        ctx.strokeStyle = hexAlpha(theme.secondary, 0.22);
        ctx.beginPath();
        ctx.moveTo(cx - diag, cy - diag); ctx.lineTo(cx + diag, cy + diag);
        ctx.moveTo(cx + diag, cy - diag); ctx.lineTo(cx - diag, cy + diag);
        ctx.moveTo(cx, cy - radius); ctx.lineTo(cx, cy + radius);
        ctx.moveTo(cx - radius, cy); ctx.lineTo(cx + radius, cy);
        ctx.stroke();

        ctx.font = "700 9px Consolas, monospace";
        ctx.fillStyle = hexAlpha(theme.accent, 0.78);
        ctx.textAlign = "center";
        ctx.textBaseline = "middle";
        ctx.fillText("L", cx - diag - 7, cy - diag - 4);
        ctx.fillText("R", cx + diag + 7, cy - diag - 4);
        ctx.fillText("M", cx, cy - radius - 6);

        if (leftWave && rightWave && leftWave.length > 1) {
            ctx.strokeStyle = hexAlpha(theme.success, 0.38);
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

            ctx.strokeStyle = theme.primary;
            ctx.lineWidth = 1.4;
            ctx.stroke();
        }

        const panelX = cx + radius + 24;
        const panelW = Math.max(80, width - panelX - 14);
        if (panelW >= 70) {
            ctx.textAlign = "left";
            ctx.fillStyle = "#94A3B8";
            ctx.font = "700 9.5px Consolas, monospace";
            const corrSign = corr >= 0 ? "+" : "";
            ctx.fillText(`FAZ KORELASYON  ${corrSign}${corr.toFixed(2)}`, panelX, height * 0.24);

            const barY = height * 0.35;
            const barH = 10;
            ctx.fillStyle = hexAlpha(theme.primary, 0.14);
            ctx.fillRect(panelX, barY, panelW, barH);

            const midX = panelX + panelW * 0.5;
            const clampedCorr = Math.max(-1, Math.min(1, corr));
            const fillW = Math.abs(clampedCorr) * (panelW * 0.5);
            ctx.fillStyle = clampedCorr < -0.15 ? theme.error : (clampedCorr < 0.25 ? theme.accent : theme.success);
            if (clampedCorr >= 0) ctx.fillRect(midX, barY, fillW, barH);
            else ctx.fillRect(midX - fillW, barY, fillW, barH);

            ctx.fillStyle = "#E2E8F0";
            ctx.fillRect(midX - 0.5, barY - 2, 1, barH + 4);

            ctx.font = "600 8.5px Consolas, monospace";
            ctx.fillStyle = "#64748B";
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
                ctx.fillStyle = theme.accent;
                ctx.fillText(m.lbl, panelX, m.y + 4);
                ctx.fillStyle = hexAlpha(theme.primary, 0.14);
                ctx.fillRect(panelX + 14, m.y, lrW, 7);
                ctx.fillStyle = m.v > 0.85 ? theme.error : theme.primary;
                ctx.fillRect(panelX + 14, m.y, lrW * m.v, 7);
            }
        }
        ctx.restore();
    }

    function drawPrecisionBars(bands, peaks, topY, drawH) {
        const count = bands.length;
        const padX = 6;
        const usableW = Math.max(10, width - padX * 2);
        const step = usableW / count;
        const barW = Math.max(2, step * 0.72);
        const baseY = topY + drawH;

        const barGrad = ctx.createLinearGradient(0, baseY, 0, topY);
        barGrad.addColorStop(0, theme.primary);
        barGrad.addColorStop(0.62, theme.secondary);
        barGrad.addColorStop(0.92, theme.accent);
        barGrad.addColorStop(1, theme.error);

        ctx.fillStyle = barGrad;
        for (let i = 0; i < count; i++) {
            const v = Math.max(0, Math.min(1, bands[i]));
            const h = Math.max(1.5, v * drawH);
            const x = padX + i * step + (step - barW) * 0.5;
            const y = baseY - h;
            ctx.fillRect(x, y, barW, h);

            const p = Math.max(0, Math.min(1, peaks[i]));
            if (theme.showPeaks !== false && p > 0.02) {
                const py = baseY - p * drawH - 2;
                ctx.fillStyle = p > 0.86 ? theme.error : theme.accent;
                ctx.fillRect(x, Math.max(topY, py), barW, 2.2);
                ctx.fillStyle = barGrad;
            }
        }
    }

    function drawMirrorSpectrum(bands, peaks) {
        const count = bands.length;
        const midY = height * 0.5;
        const maxHalf = height * 0.44;
        const padX = 6;
        const usableW = Math.max(10, width - padX * 2);
        const step = usableW / count;
        const barW = Math.max(2, step * 0.7);

        const gradUp = ctx.createLinearGradient(0, midY, 0, midY - maxHalf);
        gradUp.addColorStop(0, theme.primary);
        gradUp.addColorStop(0.65, theme.secondary);
        gradUp.addColorStop(1, theme.accent);

        const gradDown = ctx.createLinearGradient(0, midY, 0, midY + maxHalf);
        gradDown.addColorStop(0, hexAlpha(theme.primary, 0.75));
        gradDown.addColorStop(1, hexAlpha(theme.secondary, 0.12));

        for (let i = 0; i < count; i++) {
            const v = Math.max(0, Math.min(1, bands[i]));
            const h = Math.max(1.5, v * maxHalf);
            const x = padX + i * step + (step - barW) * 0.5;

            ctx.fillStyle = gradUp;
            ctx.fillRect(x, midY - h, barW, h);
            ctx.fillStyle = gradDown;
            ctx.fillRect(x, midY + 1, barW, h * 0.78);

            const p = Math.max(0, Math.min(1, peaks[i]));
            if (theme.showPeaks !== false && p > 0.03) {
                ctx.fillStyle = theme.accent;
                ctx.fillRect(x, midY - p * maxHalf - 2.5, barW, 2);
            }
        }
    }

    function drawOscilloscope(wave, beat, topY, drawH) {
        if (!wave || wave.length < 2) return;
        const midY = topY + drawH * 0.5;
        const amp = drawH * 0.44;
        const stepX = width / (wave.length - 1);

        ctx.strokeStyle = hexAlpha(theme.primary, 0.16);
        ctx.lineWidth = 1;
        ctx.beginPath();
        ctx.moveTo(0, midY);
        ctx.lineTo(width, midY);
        ctx.stroke();

        ctx.save();
        ctx.strokeStyle = hexAlpha(theme.secondary, 0.35 + beat * 0.35);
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
        beamGrad.addColorStop(0, theme.primary);
        beamGrad.addColorStop(0.5, theme.accent);
        beamGrad.addColorStop(1, theme.secondary);
        ctx.strokeStyle = beamGrad;
        ctx.lineWidth = 2;
        ctx.stroke();
        ctx.restore();
    }

    function drawRadialPulse(bands, peaks, beat) {
        const cx = width * 0.5;
        const cy = height * 0.52;
        const baseR = Math.min(width, height) * (0.20 + beat * 0.07);
        const maxLen = Math.min(width, height) * 0.27;
        const count = bands.length;

        ctx.strokeStyle = hexAlpha(theme.primary, 0.45 + beat * 0.45);
        ctx.lineWidth = 2;
        ctx.beginPath();
        ctx.arc(cx, cy, baseR, 0, Math.PI * 2);
        ctx.stroke();

        for (let i = 0; i < count; i++) {
            const angle = (i / count) * Math.PI * 2 - Math.PI * 0.5;
            const v = Math.max(0.03, Math.min(1, bands[i]));
            const p = Math.max(0, Math.min(1, peaks[i]));
            const cos = Math.cos(angle);
            const sin = Math.sin(angle);

            ctx.strokeStyle = i % 2 === 0 ? theme.primary : theme.secondary;
            ctx.lineWidth = 2.4;
            ctx.beginPath();
            ctx.moveTo(cx + cos * (baseR + 2), cy + sin * (baseR + 2));
            ctx.lineTo(cx + cos * (baseR + 2 + v * maxLen), cy + sin * (baseR + 2 + v * maxLen));
            ctx.stroke();

            if (theme.showPeaks !== false && p > 0.05) {
                const px = cx + cos * (baseR + 4 + p * maxLen);
                const py = cy + sin * (baseR + 4 + p * maxLen);
                ctx.fillStyle = theme.accent;
                ctx.fillRect(px - 1.5, py - 1.5, 3, 3);
            }
        }
    }

    function drawKeygenPixels(bands, peaks, topY, drawH) {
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
                ctx.fillStyle = ratio > 0.80 ? theme.error : (ratio > 0.52 ? theme.accent : theme.success);
                const y = baseY - (s + 1) * (segH + gap);
                ctx.fillRect(x, y, barW, segH);
            }

            const p = Math.max(0, Math.min(1, peaks[i]));
            if (theme.showPeaks !== false && p > 0.04) {
                const pSeg = Math.min(maxSegs - 1, Math.floor(p * maxSegs));
                ctx.fillStyle = "#F8FAFC";
                const py = baseY - (pSeg + 1) * (segH + gap);
                ctx.fillRect(x, py, barW, 2);
            }
        }
    }

    function drawStereoMeters(leftRms, rightRms, topY, drawH) {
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
            ctx.fillStyle = theme.accent;
            ctx.fillText(r.lbl, 8, r.y + rowH * 0.5);
            const lit = Math.round(r.val * segs);
            for (let s = 0; s < segs; s++) {
                const x = padX + s * (segW + segGap);
                const ratio = s / segs;
                if (s < lit) {
                    ctx.fillStyle = ratio > 0.82 ? theme.error : (ratio > 0.58 ? theme.accent : theme.success);
                } else {
                    ctx.fillStyle = hexAlpha(theme.primary, 0.12);
                }
                ctx.fillRect(x, r.y, segW, rowH);
            }
        }
    }

    function drawStereoVu(leftRms, rightRms) {
        const barH = 3;
        const yL = height - 8;
        const yR = height - 4;
        const padX = 6;
        const maxW = Math.max(10, width - padX * 2);

        ctx.fillStyle = hexAlpha(theme.primary, 0.16);
        ctx.fillRect(padX, yL, maxW, barH);
        ctx.fillRect(padX, yR, maxW, barH);

        const grad = ctx.createLinearGradient(padX, 0, padX + maxW, 0);
        grad.addColorStop(0, theme.success);
        grad.addColorStop(0.7, theme.accent);
        grad.addColorStop(1, theme.error);

        ctx.fillStyle = grad;
        ctx.fillRect(padX, yL, maxW * Math.min(1, leftRms), barH);
        ctx.fillRect(padX, yR, maxW * Math.min(1, rightRms), barH);
    }

    function hexAlpha(hex, alpha) {
        if (!hex || hex[0] !== "#" || hex.length < 7) return `rgba(56,189,248,${alpha})`;
        const r = parseInt(hex.slice(1, 3), 16);
        const g = parseInt(hex.slice(3, 5), 16);
        const b = parseInt(hex.slice(5, 7), 16);
        return `rgba(${r},${g},${b},${alpha})`;
    }

    function bindKeys(dotNetRef) {
        unbindKeys();
        keyHandler = (e) => {
            const tag = (e.target && e.target.tagName) ? e.target.tagName.toLowerCase() : "";
            const inputType = tag === "input" ? (e.target.type || "text").toLowerCase() : "";
            const isTextEntry = (tag === "input" && inputType !== "range" && inputType !== "checkbox" && inputType !== "radio" && inputType !== "button")
                || tag === "textarea"
                || tag === "select"
                || !!(e.target && e.target.isContentEditable);

            if (e.ctrlKey && !e.altKey && (e.key === "f" || e.key === "F")) {
                e.preventDefault();
                dotNetRef.invokeMethodAsync("HandleGlobalKey", "KeyF", e.key, true, e.shiftKey).catch(() => {});
                return;
            }
            if (isTextEntry) return;
            const isDigit = e.key >= "0" && e.key <= "9" && !e.ctrlKey && !e.altKey;
            const isRatingKey = e.ctrlKey && !e.altKey && e.key >= "0" && e.key <= "5";
            const hasTextSel = !!(window.getSelection && window.getSelection().toString());
            const isCopyKey = e.ctrlKey && !e.altKey && (e.key === "c" || e.key === "C") && (!hasTextSel || e.shiftKey);
            const isCtrlShortcut = isCopyKey || (e.ctrlKey && !e.altKey && (e.key === "a" || e.key === "A" || e.key === "z" || e.key === "Z" || e.key === "k" || e.key === "K" || e.key === "h" || e.key === "H" || e.key === "v" || e.key === "V"));
            const isAbKey = (!e.ctrlKey && !e.altKey && (e.key === "[" || e.key === "]" || e.key === "{" || e.key === "}" || e.key === "\\" || e.key === "," || e.key === "." || e.key === "<" || e.key === ">" || e.code === "BracketLeft" || e.code === "BracketRight"))
                || (e.ctrlKey && !e.altKey && (e.code === "BracketLeft" || e.code === "BracketRight"));
            const isNavEnter = e.code === "Enter" && !e.ctrlKey && !e.altKey && tag !== "button" && tag !== "a";
            const isSingleKey = !e.ctrlKey && !e.altKey && "cCmMnNpPbBgGrRjJkKqQsSlLiIeEvVtTxX".includes(e.key) && e.key.length === 1;
            const isSpeedKey = !e.ctrlKey && !e.altKey && (e.code === "Minus" || e.code === "Equal");
            const isAltMove = e.altKey && !e.ctrlKey && (e.code === "ArrowUp" || e.code === "ArrowDown" || e.code === "ArrowLeft" || e.code === "ArrowRight" || e.code === "Enter" || e.code === "KeyX" || e.code === "KeyT" || e.code === "KeyS" || e.code === "KeyA" || e.code === "KeyO" || e.code === "KeyW" || e.code === "KeyL" || e.code === "KeyF" || e.code === "KeyZ" || e.code === "KeyV" || e.code === "KeyP" || e.code === "KeyN");
            if (isAltMove) {
                e.preventDefault();
                dotNetRef.invokeMethodAsync("HandleGlobalKey", "Alt" + e.code, e.key, false, e.shiftKey).catch(() => {});
                return;
            }
            if (isDigit || isRatingKey || isCtrlShortcut || isAbKey || isNavEnter || isSingleKey || isSpeedKey || e.code === "F1" || e.code === "F2" || e.code === "Space" || e.code === "Delete" || e.code === "Backspace" || e.code === "Escape" || e.code === "Home" || e.code === "End" || e.code === "PageUp" || e.code === "PageDown" || e.code === "ArrowRight" || e.code === "ArrowLeft" || e.code === "ArrowUp" || e.code === "ArrowDown") {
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

    function dispose() {
        if (resizeObserver) {
            resizeObserver.disconnect();
            resizeObserver = null;
        }
        canvas = null;
        ctx = null;
        specCanvas = null;
        specCtx = null;
    }

    return { init, setConfig, renderFrame, bindKeys, unbindKeys, dispose };
})();

// Pointer-driven Cross-Window Drag & Drop (zero HTML5 native drag issues on <button> or WinUI AllowDrop!)
window.mcpDnd = (() => {
    let ref = null;
    let bound = false;
    let pending = null;
    let suppressNextClick = false;
    let suppressTimer = null;
    let ghostEl = null;
    let copyPrefix = "+ Kopyala: ";
    let movePrefix = "↳ Taşı: ";

    function setLabels(labels) {
        if (!labels) return;
        if (typeof labels.copyPrefix === "string" && labels.copyPrefix.length > 0) copyPrefix = labels.copyPrefix;
        if (typeof labels.movePrefix === "string" && labels.movePrefix.length > 0) movePrefix = labels.movePrefix;
    }

    function ensureGhost() {
        if (ghostEl && document.body.contains(ghostEl)) return ghostEl;
        ghostEl = document.createElement("div");
        ghostEl.id = "mcp-drag-ghost";
        ghostEl.style.display = "none";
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
        const el = e.target.closest("[data-dnd-kind]");
        if (!el) return;
        // Skip drag initiation if pressing small internal action buttons inside a track/playlist row
        if (el.dataset.dndKind !== "btn" && e.target.closest("button")) return;

        pending = {
            el,
            startX: e.clientX,
            startY: e.clientY,
            started: false,
            payload: {
                kind: el.dataset.dndKind || "",
                zone: el.dataset.dndZone || "",
                instanceId: el.dataset.dndInstance || "",
                actionId: el.dataset.dndAction || "",
                index: parseInt(el.dataset.dndIndex || "-1", 10),
                itemId: el.dataset.dndId || "",
                filePath: el.dataset.dndPath || "",
                label: el.dataset.dndLabel || el.innerText?.trim() || el.dataset.dndAction || ""
            }
        };
    }

    function onPointerMove(e) {
        if (!pending || pending.started) return;
        if ((e.buttons & 1) === 0) { pending = null; return; }
        const dist = Math.hypot(e.clientX - pending.startX, e.clientY - pending.startY);
        if (dist < 6) return;

        pending.started = true;
        suppressNextClick = true;
        pending.el.classList.add("dnd-dragging");
        ref.invokeMethodAsync("StartPointerDrag", JSON.stringify(pending.payload)).catch(() => {});
    }

    function onPointerUp() {
        if (pending && pending.started) {
            if (suppressTimer) clearTimeout(suppressTimer);
            suppressTimer = setTimeout(() => { suppressNextClick = false; suppressTimer = null; }, 120);
        }
        pending = null;
    }

    function onCancelOrBlur() {
        if (suppressTimer) { clearTimeout(suppressTimer); suppressTimer = null; }
        suppressNextClick = false;
        pending = null;
        clearDrag();
    }

    function onClickCapture(e) {
        if (!suppressNextClick) return;
        suppressNextClick = false;
        if (suppressTimer) { clearTimeout(suppressTimer); suppressTimer = null; }
        e.preventDefault();
        e.stopPropagation();
    }

    // Called from C# WindowsHostService on whichever open panel window the mouse is currently over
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
