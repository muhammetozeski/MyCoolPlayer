// 60 FPS WebGL2 GPU Video Enhancement Engine synchronized to AudioEngine.Position
window.mcpVideo = (() => {
    const instances = new Map();

    const VERT_SRC = `#version 300 es
        in vec2 aPos;
        out vec2 vUv;
        void main() {
            vUv = vec2(aPos.x * 0.5 + 0.5, 0.5 - aPos.y * 0.5);
            gl_Position = vec4(aPos, 0.0, 1.0);
        }`;

    const FRAG_SRC = `#version 300 es
        precision highp float;
        uniform sampler2D uTex;
        uniform vec2 uTexelSize;
        uniform float uSharpness;
        uniform float uDeband;
        uniform float uHdrTone;
        uniform float uDenoise;
        in vec2 vUv;
        out vec4 fragColor;

        float luma(vec3 c) {
            return dot(c, vec3(0.2126, 0.7152, 0.0722));
        }

        float hash12(vec2 p) {
            vec3 p3 = fract(vec3(p.xyx) * 0.1031);
            p3 += dot(p3, p3.yzx + 33.33);
            return fract((p3.x + p3.y) * p3.z);
        }

        void main() {
            vec3 c = texture(uTex, vUv).rgb;
            vec2 px = uTexelSize;

            // 1) 4-tap Edge-Preserving Bilateral Luma Denoise
            if (uDenoise > 0.005) {
                vec3 dN = texture(uTex, vUv + vec2(0.0, -px.y * 1.2)).rgb;
                vec3 dS = texture(uTex, vUv + vec2(0.0,  px.y * 1.2)).rgb;
                vec3 dE = texture(uTex, vUv + vec2( px.x * 1.2, 0.0)).rgb;
                vec3 dW = texture(uTex, vUv + vec2(-px.x * 1.2, 0.0)).rgb;
                float cL = luma(c);
                float sigma = mix(0.015, 0.10, uDenoise);
                float inv2s = 1.0 / max(0.0001, 2.0 * sigma * sigma);
                float wN = exp(-pow(luma(dN) - cL, 2.0) * inv2s);
                float wS = exp(-pow(luma(dS) - cL, 2.0) * inv2s);
                float wE = exp(-pow(luma(dE) - cL, 2.0) * inv2s);
                float wW = exp(-pow(luma(dW) - cL, 2.0) * inv2s);
                float wSum = 1.0 + wN + wS + wE + wW;
                vec3 smoothCol = (c + dN * wN + dS * wS + dE * wE + dW * wW) / wSum;
                c = mix(c, smoothCol, uDenoise * 0.78);
            }

            // 2) 4-tap Gradient Debanding + Triangular Dither
            if (uDeband > 0.005) {
                float r1 = hash12(gl_FragCoord.xy + vUv * 37.0);
                float r2 = hash12(gl_FragCoord.yx * 1.37 + 19.19);
                float radius = mix(4.0, 18.0, uDeband);
                float ang = r1 * 6.2831853;
                vec2 o1 = vec2(cos(ang), sin(ang)) * radius * px;
                vec2 o2 = vec2(-o1.y, o1.x);
                vec3 s1 = texture(uTex, clamp(vUv + o1, vec2(0.0), vec2(1.0))).rgb;
                vec3 s2 = texture(uTex, clamp(vUv - o1, vec2(0.0), vec2(1.0))).rgb;
                vec3 s3 = texture(uTex, clamp(vUv + o2, vec2(0.0), vec2(1.0))).rgb;
                vec3 s4 = texture(uTex, clamp(vUv - o2, vec2(0.0), vec2(1.0))).rgb;
                vec3 avg = 0.25 * (s1 + s2 + s3 + s4);
                vec3 diff = abs(c - avg);
                float thr = mix(0.008, 0.038, uDeband);
                vec3 mask = 1.0 - smoothstep(vec3(thr * 0.6), vec3(thr * 1.4), diff);
                c = mix(c, avg, mask * uDeband * 0.85);
                float triDither = (r1 - r2) * (mix(0.4, 1.35, uDeband) / 255.0);
                c += vec3(triDither);
            }

            // 3) 5-tap Contrast Adaptive Sharpening (CAS-inspired, halo-controlled)
            if (uSharpness > 0.005) {
                vec3 n = texture(uTex, vUv + vec2(0.0, -px.y)).rgb;
                vec3 s = texture(uTex, vUv + vec2(0.0,  px.y)).rgb;
                vec3 e = texture(uTex, vUv + vec2( px.x, 0.0)).rgb;
                vec3 w = texture(uTex, vUv + vec2(-px.x, 0.0)).rgb;
                vec3 mn = min(min(min(n, s), min(e, w)), c);
                vec3 mx = max(max(max(n, s), max(e, w)), c);
                vec3 amp = clamp(min(mn, 1.0 - mx) / max(mx, vec3(0.0001)), 0.0, 1.0);
                amp = sqrt(amp);
                float peak = mix(-0.125, -0.22, uSharpness);
                vec3 weight = amp * peak;
                vec3 sharp = (c + (n + s + e + w) * weight) / max(vec3(0.0001), 1.0 + 4.0 * weight);
                c = mix(c, clamp(sharp, mn, mx), clamp(uSharpness, 0.0, 1.0));
            }

            // 4) Dynamic HDR / Tone Contrast & Luma-Preserving Vibrance
            if (uHdrTone > 0.005) {
                float t = clamp(uHdrTone, 0.0, 1.0);
                // Gentle shadow lift + soft highlight rolloff S-curve
                vec3 lifted = pow(max(c, vec3(0.0)), vec3(1.0 - 0.12 * t));
                vec3 sCurve = lifted * lifted * (3.0 - 2.0 * lifted);
                vec3 toned = mix(lifted, sCurve, 0.34 * t);
                // Luma-preserving vibrance avoiding oversaturated skin tones
                float y = luma(toned);
                float sat = max(toned.r, max(toned.g, toned.b)) - min(toned.r, min(toned.g, toned.b));
                float vibBoost = 1.0 + (0.42 * t) * (1.0 - clamp(sat * 1.15, 0.0, 1.0));
                c = mix(vec3(y), toned, vibBoost);
            }

            fragColor = vec4(clamp(c, 0.0, 1.0), 1.0);
        }`;

    function compileShader(gl, type, src) {
        const shader = gl.createShader(type);
        if (!shader) return null;
        gl.shaderSource(shader, src);
        gl.compileShader(shader);
        if (!gl.getShaderParameter(shader, gl.COMPILE_STATUS)) {
            gl.deleteShader(shader);
            return null;
        }
        return shader;
    }

    function createProgram(gl) {
        const vs = compileShader(gl, gl.VERTEX_SHADER, VERT_SRC);
        const fs = compileShader(gl, gl.FRAGMENT_SHADER, FRAG_SRC);
        if (!vs || !fs) {
            if (vs) gl.deleteShader(vs);
            if (fs) gl.deleteShader(fs);
            return null;
        }
        const prog = gl.createProgram();
        if (!prog) {
            gl.deleteShader(vs);
            gl.deleteShader(fs);
            return null;
        }
        gl.attachShader(prog, vs);
        gl.attachShader(prog, fs);
        gl.linkProgram(prog);
        gl.deleteShader(vs);
        gl.deleteShader(fs);
        if (!gl.getProgramParameter(prog, gl.LINK_STATUS)) {
            gl.deleteProgram(prog);
            return null;
        }
        return prog;
    }

    function clamp01(v) {
        const n = Number(v);
        if (!Number.isFinite(n)) return 0;
        return Math.max(0, Math.min(1, n));
    }

    function hasActiveEnhancements(inst) {
        return inst.sharpness >= 0.01 || inst.deband >= 0.01 || inst.hdrTone >= 0.01 || inst.denoise >= 0.01;
    }

    function applyAspectStyle(inst) {
        const mode = (inst.aspectMode || "Fit").trim();
        let fit = "contain";
        let ratio = "";
        if (mode === "Fill") fit = "cover";
        else if (mode === "Original") fit = "none";
        else if (mode === "16:9") { fit = "fill"; ratio = "16 / 9"; }
        else if (mode === "4:3") { fit = "fill"; ratio = "4 / 3"; }

        if (ratio) {
            inst.stage.style.aspectRatio = ratio;
            inst.stage.style.width = "auto";
            inst.stage.style.height = "auto";
            inst.stage.style.maxWidth = "100%";
            inst.stage.style.maxHeight = "100%";
        } else {
            inst.stage.style.aspectRatio = "";
            inst.stage.style.width = "100%";
            inst.stage.style.height = "100%";
            inst.stage.style.maxWidth = "";
            inst.stage.style.maxHeight = "";
        }
        inst.video.style.objectFit = fit;
        inst.canvas.style.objectFit = fit;
    }

    function renderGlFrame(inst) {
        if (!inst || inst.disposed) return;
        const { video, canvas, gl } = inst;
        if (!gl || !inst.program || video.readyState < 2 || video.videoWidth <= 0 || video.videoHeight <= 0) return;

        if (canvas.width !== video.videoWidth || canvas.height !== video.videoHeight) {
            canvas.width = video.videoWidth;
            canvas.height = video.videoHeight;
            gl.viewport(0, 0, canvas.width, canvas.height);
        }

        gl.useProgram(inst.program);
        gl.activeTexture(gl.TEXTURE0);
        gl.bindTexture(gl.TEXTURE_2D, inst.texture);
        try {
            gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, video);
        } catch {
            return;
        }
        gl.uniform1i(inst.uTex, 0);
        gl.uniform2f(inst.uTexelSize, 1.0 / canvas.width, 1.0 / canvas.height);
        gl.uniform1f(inst.uSharpness, inst.sharpness);
        gl.uniform1f(inst.uDeband, inst.deband);
        gl.uniform1f(inst.uHdrTone, inst.hdrTone);
        gl.uniform1f(inst.uDenoise, inst.denoise);
        gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
    }

    function applyPipelineMode(inst) {
        const active = hasActiveEnhancements(inst);
        if (inst.gl && inst.program) {
            inst.video.style.filter = "none";
            if (active) {
                inst.canvas.style.display = "block";
                inst.video.style.visibility = "hidden";
                renderGlFrame(inst);
                scheduleNextFrame(inst);
            } else {
                stopLoop(inst);
                inst.canvas.style.display = "none";
                inst.video.style.visibility = "visible";
            }
        } else {
            // Graceful CSS filter fallback when WebGL2 is unavailable
            stopLoop(inst);
            inst.canvas.style.display = "none";
            inst.video.style.visibility = "visible";
            if (active) {
                const contrast = 1 + inst.hdrTone * 0.18 + inst.sharpness * 0.08;
                const sat = 1 + inst.hdrTone * 0.24;
                const bright = 1 + inst.hdrTone * 0.04;
                inst.video.style.filter = `contrast(${contrast.toFixed(3)}) saturate(${sat.toFixed(3)}) brightness(${bright.toFixed(3)})`;
            } else {
                inst.video.style.filter = "none";
            }
        }
    }

    function stopLoop(inst) {
        if (inst.rafId) {
            cancelAnimationFrame(inst.rafId);
            inst.rafId = 0;
        }
        if (inst.vfcId && typeof inst.video.cancelVideoFrameCallback === "function") {
            try { inst.video.cancelVideoFrameCallback(inst.vfcId); } catch { }
            inst.vfcId = 0;
        }
    }

    function scheduleNextFrame(inst) {
        if (!inst || inst.disposed || !inst.gl || !hasActiveEnhancements(inst)) return;
        if (inst.rafId || inst.vfcId) return;

        if (typeof inst.video.requestVideoFrameCallback === "function" && !inst.video.paused) {
            inst.vfcId = inst.video.requestVideoFrameCallback(() => {
                inst.vfcId = 0;
                if (inst.disposed || !hasActiveEnhancements(inst)) return;
                renderGlFrame(inst);
                scheduleNextFrame(inst);
            });
        } else if (!inst.video.paused) {
            inst.rafId = requestAnimationFrame(() => {
                inst.rafId = 0;
                if (inst.disposed || !hasActiveEnhancements(inst)) return;
                renderGlFrame(inst);
                scheduleNextFrame(inst);
            });
        }
    }

    function updateSubtitleOverlay(inst) {
        if (!inst || !inst.subtitleEl) return;
        const tracks = inst.video.textTracks;
        if (!tracks || tracks.length === 0) {
            inst.subtitleEl.textContent = "";
            inst.subtitleEl.style.display = "none";
            return;
        }
        const track = tracks[0];
        const cues = track.activeCues;
        if (!cues || cues.length === 0) {
            inst.subtitleEl.textContent = "";
            inst.subtitleEl.style.display = "none";
            return;
        }
        const parts = [];
        for (let i = 0; i < cues.length; i++) {
            const txt = cues[i].text;
            if (txt) parts.push(txt);
        }
        const merged = parts.join("\n").trim();
        inst.subtitleEl.textContent = merged;
        inst.subtitleEl.style.display = merged ? "block" : "none";
    }

    function mount(containerId, dotNetRef, options) {
        unmount(containerId);
        const container = document.getElementById(containerId);
        if (!container) return false;

        container.innerHTML = "";
        container.style.display = "flex";
        container.style.alignItems = "center";
        container.style.justifyContent = "center";
        container.style.position = "relative";
        container.style.overflow = "hidden";

        const stage = document.createElement("div");
        stage.style.position = "relative";
        stage.style.width = "100%";
        stage.style.height = "100%";
        stage.style.overflow = "hidden";
        stage.style.display = "flex";
        stage.style.alignItems = "center";
        stage.style.justifyContent = "center";

        const video = document.createElement("video");
        video.muted = true;
        video.playsInline = true;
        video.crossOrigin = "anonymous";
        video.preload = "auto";
        video.style.width = "100%";
        video.style.height = "100%";
        video.style.display = "block";
        video.style.objectFit = "contain";

        const canvas = document.createElement("canvas");
        canvas.style.position = "absolute";
        canvas.style.inset = "0";
        canvas.style.width = "100%";
        canvas.style.height = "100%";
        canvas.style.display = "none";
        canvas.style.pointerEvents = "none";
        canvas.style.objectFit = "contain";

        const subtitleEl = document.createElement("div");
        subtitleEl.className = "CoreVideoSubtitleOverlay";
        subtitleEl.style.display = "none";

        stage.appendChild(video);
        stage.appendChild(canvas);
        container.appendChild(stage);
        container.appendChild(subtitleEl);

        let gl = null;
        let program = null;
        let texture = null;
        let vbo = null;
        let vao = null;
        let uTex = null, uTexelSize = null, uSharpness = null, uDeband = null, uHdrTone = null, uDenoise = null;

        try {
            gl = canvas.getContext("webgl2", {
                alpha: false,
                antialias: false,
                depth: false,
                stencil: false,
                preserveDrawingBuffer: false,
                powerPreference: "high-performance"
            });
            if (gl) {
                program = createProgram(gl);
                if (program) {
                    const posLoc = gl.getAttribLocation(program, "aPos");
                    vao = gl.createVertexArray();
                    gl.bindVertexArray(vao);
                    vbo = gl.createBuffer();
                    gl.bindBuffer(gl.ARRAY_BUFFER, vbo);
                    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 1, -1, -1, 1, 1, 1]), gl.STATIC_DRAW);
                    gl.enableVertexAttribArray(posLoc);
                    gl.vertexAttribPointer(posLoc, 2, gl.FLOAT, false, 0, 0);

                    texture = gl.createTexture();
                    gl.bindTexture(gl.TEXTURE_2D, texture);
                    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
                    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
                    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
                    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);

                    uTex = gl.getUniformLocation(program, "uTex");
                    uTexelSize = gl.getUniformLocation(program, "uTexelSize");
                    uSharpness = gl.getUniformLocation(program, "uSharpness");
                    uDeband = gl.getUniformLocation(program, "uDeband");
                    uHdrTone = gl.getUniformLocation(program, "uHdrTone");
                    uDenoise = gl.getUniformLocation(program, "uDenoise");
                }
            }
        } catch {
            gl = null;
            program = null;
        }

        const fsRoot = container.closest("[data-fullscreen-root]") || container.closest(".PlayerPanelDeck") || container.parentElement || container;
        const inst = {
            containerId,
            container,
            fsRoot,
            stage,
            video,
            canvas,
            subtitleEl,
            dotNetRef,
            gl,
            program,
            texture,
            vbo,
            vao,
            uTex,
            uTexelSize,
            uSharpness,
            uDeband,
            uHdrTone,
            uDenoise,
            sharpness: clamp01(options?.sharpness),
            deband: clamp01(options?.deband),
            hdrTone: clamp01(options?.hdrTone),
            denoise: clamp01(options?.denoise),
            aspectMode: options?.aspectMode || "Fit",
            videoUrl: "",
            subtitleUrl: "",
            usesLiveStream: false,
            streamBaseOffsetSec: 0,
            lastReseekMs: 0,
            rafId: 0,
            vfcId: 0,
            fsIdleTimer: 0,
            fsPointerOverControls: false,
            disposed: false,
            onFrameReady: null,
            onPlay: null,
            onPause: null,
            onFsChange: null,
            onFsActivity: null,
            onFsLeave: null
        };

        const FS_IDLE_MS = 2400;
        const isFullscreenActive = () => document.fullscreenElement === inst.fsRoot;

        const clearFsIdleTimer = () => {
            if (inst.fsIdleTimer) {
                clearTimeout(inst.fsIdleTimer);
                inst.fsIdleTimer = 0;
            }
        };

        const shouldKeepHudVisible = () => {
            if (!inst.fsRoot) return true;
            if (inst.video.paused) return true;
            if (inst.fsPointerOverControls) return true;
            if (inst.fsRoot.querySelector(".PlayerPanelQualityDrawer, [data-fs-keep-open='true']")) return true;
            return false;
        };

        const scheduleFsIdleHide = () => {
            clearFsIdleTimer();
            if (!isFullscreenActive() || inst.disposed) return;
            inst.fsIdleTimer = setTimeout(() => {
                inst.fsIdleTimer = 0;
                if (inst.disposed || !isFullscreenActive()) return;
                if (shouldKeepHudVisible()) {
                    scheduleFsIdleHide();
                    return;
                }
                inst.fsRoot.classList.remove("VideoPanelFullscreenHudActive");
                inst.fsRoot.classList.add("VideoPanelFullscreenIdle");
            }, FS_IDLE_MS);
        };

        const revealFsHud = () => {
            if (!inst.fsRoot) return;
            if (!isFullscreenActive()) {
                clearFsIdleTimer();
                inst.fsRoot.classList.remove("VideoPanelFullscreenHudActive", "VideoPanelFullscreenIdle");
                inst.fsPointerOverControls = false;
                return;
            }
            inst.fsRoot.classList.add("VideoPanelFullscreenHudActive");
            inst.fsRoot.classList.remove("VideoPanelFullscreenIdle");
            scheduleFsIdleHide();
        };

        inst.onFsActivity = (e) => {
            if (!isFullscreenActive()) return;
            const t = e && e.target && typeof e.target.closest === "function" ? e.target : null;
            inst.fsPointerOverControls = !!(t && t.closest("[data-fs-hud], .PlayerPanelSeekRow, .PlayerPanelTransportRow, .PlayerPanelNowRow, .PlayerPanelQualityDrawer"));
            revealFsHud();
        };

        inst.onFsLeave = () => {
            inst.fsPointerOverControls = false;
        };

        inst.onFsChange = () => {
            revealFsHud();
        };

        inst.onFrameReady = () => { if (hasActiveEnhancements(inst)) renderGlFrame(inst); };
        inst.onPlay = () => {
            scheduleNextFrame(inst);
            if (isFullscreenActive()) scheduleFsIdleHide();
        };
        inst.onPause = () => {
            stopLoop(inst);
            if (isFullscreenActive()) revealFsHud();
        };

        video.addEventListener("loadeddata", inst.onFrameReady);
        video.addEventListener("seeked", inst.onFrameReady);
        video.addEventListener("play", inst.onPlay);
        video.addEventListener("pause", inst.onPause);
        document.addEventListener("fullscreenchange", inst.onFsChange);
        if (inst.fsRoot) {
            inst.fsRoot.addEventListener("pointermove", inst.onFsActivity, { passive: true });
            inst.fsRoot.addEventListener("pointerdown", inst.onFsActivity, { passive: true });
            inst.fsRoot.addEventListener("wheel", inst.onFsActivity, { passive: true });
            inst.fsRoot.addEventListener("keydown", inst.onFsActivity);
            inst.fsRoot.addEventListener("pointerleave", inst.onFsLeave, { passive: true });
        }

        applyAspectStyle(inst);
        applyPipelineMode(inst);
        instances.set(containerId, inst);
        return true;
    }

    function loadSource(containerId, videoUrl, subtitleUrl, startOffsetSec, usesLiveStream) {
        const inst = instances.get(containerId);
        if (!inst || inst.disposed) return;

        inst.usesLiveStream = !!usesLiveStream;
        inst.streamBaseOffsetSec = Number(startOffsetSec) || 0;

        const nextUrl = videoUrl || "";
        if (inst.videoUrl !== nextUrl) {
            inst.videoUrl = nextUrl;
            inst.lastReseekMs = 0;
            if (nextUrl) {
                inst.video.src = nextUrl;
                inst.video.load();
            } else {
                inst.video.pause();
                inst.video.removeAttribute("src");
                inst.video.load();
            }
        }

        const nextSub = subtitleUrl || "";
        if (inst.subtitleUrl !== nextSub) {
            inst.subtitleUrl = nextSub;
            const oldTracks = inst.video.querySelectorAll("track");
            oldTracks.forEach(t => t.remove());
            inst.subtitleEl.textContent = "";
            inst.subtitleEl.style.display = "none";

            if (nextSub) {
                const track = document.createElement("track");
                track.kind = "subtitles";
                track.default = true;
                track.src = nextSub;
                track.addEventListener("load", () => {
                    if (inst.disposed || !inst.video.textTracks || inst.video.textTracks.length === 0) return;
                    const tt = inst.video.textTracks[0];
                    tt.mode = "hidden";
                    tt.oncuechange = () => updateSubtitleOverlay(inst);
                    updateSubtitleOverlay(inst);
                });
                inst.video.appendChild(track);
                setTimeout(() => {
                    if (inst.disposed || !inst.video.textTracks || inst.video.textTracks.length === 0) return;
                    const tt = inst.video.textTracks[0];
                    tt.mode = "hidden";
                    tt.oncuechange = () => updateSubtitleOverlay(inst);
                }, 0);
            }
        }
    }

    function syncState(containerId, masterPosSec, isPlaying, speed, usesLiveStream, streamBaseOffsetSec) {
        const inst = instances.get(containerId);
        if (!inst || inst.disposed) return;

        const { video } = inst;
        if (!video.src) return;

        const safeSpeed = Math.max(0.25, Math.min(4.0, Number(speed) || 1.0));
        const pos = Math.max(0, Number(masterPosSec) || 0);
        const live = !!usesLiveStream;
        const baseOff = Number(streamBaseOffsetSec) || 0;

        if (video.readyState >= 1) {
            if (live) {
                const effectivePos = baseOff + (video.currentTime || 0);
                const diff = pos - effectivePos;
                if (Math.abs(diff) > 1.35) {
                    const now = Date.now();
                    if (inst.dotNetRef && now - inst.lastReseekMs > 900) {
                        inst.lastReseekMs = now;
                        inst.dotNetRef.invokeMethodAsync("OnLiveStreamReseekNeeded", pos).catch(() => {});
                    }
                    video.playbackRate = safeSpeed;
                } else if (isPlaying && Math.abs(diff) > 0.15) {
                    const nudge = Math.max(-0.06, Math.min(0.06, diff * 0.25));
                    video.playbackRate = safeSpeed * (1 + nudge);
                } else {
                    video.playbackRate = safeSpeed;
                }
            } else {
                const diff = pos - (video.currentTime || 0);
                if (Math.abs(diff) > 0.28) {
                    if (!video.seeking) {
                        try { video.currentTime = pos; } catch { }
                    }
                    video.playbackRate = safeSpeed;
                } else if (isPlaying && Math.abs(diff) > 0.06) {
                    const nudge = Math.max(-0.06, Math.min(0.06, diff * 0.35));
                    video.playbackRate = safeSpeed * (1 + nudge);
                } else {
                    video.playbackRate = safeSpeed;
                }
            }
        }

        if (isPlaying) {
            if (video.paused && video.readyState >= 2) {
                video.play().catch(() => {});
            }
            if (hasActiveEnhancements(inst)) scheduleNextFrame(inst);
        } else {
            if (!video.paused) video.pause();
            stopLoop(inst);
        }
    }

    function setEnhancements(containerId, sharpness, deband, hdrTone, denoise, aspectMode) {
        const inst = instances.get(containerId);
        if (!inst || inst.disposed) return;

        inst.sharpness = clamp01(sharpness);
        inst.deband = clamp01(deband);
        inst.hdrTone = clamp01(hdrTone);
        inst.denoise = clamp01(denoise);
        if (typeof aspectMode === "string" && aspectMode.length > 0) {
            inst.aspectMode = aspectMode;
        }
        applyAspectStyle(inst);
        applyPipelineMode(inst);
    }

    async function toggleFullscreen(containerId) {
        const inst = instances.get(containerId);
        const container = inst ? inst.container : document.getElementById(containerId);
        const target = inst
            ? (inst.fsRoot || (container && container.closest("[data-fullscreen-root]")) || container?.parentElement || container)
            : ((container && container.closest("[data-fullscreen-root]")) || (container && container.closest(".PlayerPanelDeck")) || container);
        if (!target) return false;

        try {
            if (document.fullscreenElement) {
                await document.exitFullscreen();
                return false;
            }
            if (typeof target.requestFullscreen === "function") {
                await target.requestFullscreen();
                return true;
            }
        } catch { }
        return false;
    }

    function unmount(containerId) {
        const inst = instances.get(containerId);
        if (!inst) return;
        inst.disposed = true;
        instances.delete(containerId);
        stopLoop(inst);
        if (inst.fsIdleTimer) {
            clearTimeout(inst.fsIdleTimer);
            inst.fsIdleTimer = 0;
        }

        try {
            if (inst.onFsChange) document.removeEventListener("fullscreenchange", inst.onFsChange);
            if (inst.fsRoot) {
                if (inst.onFsActivity) {
                    inst.fsRoot.removeEventListener("pointermove", inst.onFsActivity);
                    inst.fsRoot.removeEventListener("pointerdown", inst.onFsActivity);
                    inst.fsRoot.removeEventListener("wheel", inst.onFsActivity);
                    inst.fsRoot.removeEventListener("keydown", inst.onFsActivity);
                }
                if (inst.onFsLeave) inst.fsRoot.removeEventListener("pointerleave", inst.onFsLeave);
                inst.fsRoot.classList.remove("VideoPanelFullscreenHudActive", "VideoPanelFullscreenIdle");
            }
            if (inst.onFrameReady) {
                inst.video.removeEventListener("loadeddata", inst.onFrameReady);
                inst.video.removeEventListener("seeked", inst.onFrameReady);
            }
            if (inst.onPlay) inst.video.removeEventListener("play", inst.onPlay);
            if (inst.onPause) inst.video.removeEventListener("pause", inst.onPause);
            inst.video.pause();
            inst.video.removeAttribute("src");
            inst.video.load();
        } catch { }

        if (inst.gl) {
            try {
                if (inst.texture) inst.gl.deleteTexture(inst.texture);
                if (inst.vbo) inst.gl.deleteBuffer(inst.vbo);
                if (inst.vao) inst.gl.deleteVertexArray(inst.vao);
                if (inst.program) inst.gl.deleteProgram(inst.program);
            } catch { }
        }

        if (inst.container) inst.container.innerHTML = "";
        inst.dotNetRef = null;
    }

    return { mount, loadSource, syncState, setEnhancements, toggleFullscreen, unmount };
})();
