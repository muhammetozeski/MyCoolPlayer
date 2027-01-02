// Pointer-Driven Universal In-Stage Drag & Drop across all StudioWindow Headers, Toolbars, Dock Zones,
// Built-in Element Slots, Context Menus, Inspector Badges, ButtonFactory & Multi-Visualizer Canvas Slots.
window.mcpDnd = (() => {
    let ref = null;
    let bound = false;
    let pending = null;
    let activeVizEdit = null;
    let lastInspect = null;
    let cloneMode = false;
    let customizeMode = false;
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
        if (typeof labels.customizeMode === "boolean") customizeMode = labels.customizeMode;
    }

    function setCustomizeMode(enabled) {
        customizeMode = !!enabled;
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

    function restoreHiddenMenu(menuState) {
        if (!menuState || !menuState.el) return;
        menuState.el.style.opacity = menuState.prevOpacity;
        menuState.el.style.pointerEvents = menuState.prevPointerEvents;
    }

    function clearDrag() {
        document.querySelectorAll(".dnd-before, .dnd-after, .dnd-over, .dnd-dragging").forEach(el => {
            el.classList.remove("dnd-before", "dnd-after", "dnd-over", "dnd-dragging");
        });
        if (ghostEl) ghostEl.style.display = "none";
    }

    function findBindableTarget(node) {
        const el = node && typeof node.closest === "function" ? node : node?.parentElement;
        if (!el || typeof el.closest !== "function") return null;
        return el.closest("[data-hotkey-action], [data-dnd-action]");
    }

    function computeIsCopy(payload, altHeld) {
        if (payload.kind !== "btn") return false;
        const zone = payload.zone || "";
        const isPureCatalogSource = !payload.instanceId
            && !zone.startsWith("dock:")
            && zone !== "slot";
        return !!(isPureCatalogSource || altHeld || cloneMode);
    }

    function onPointerDown(e) {
        if (e.button !== 0 || !ref) return;
        const target = e && e.target && typeof e.target.closest === "function"
            ? e.target
            : (e && e.target && e.target.parentElement && typeof e.target.parentElement.closest === "function" ? e.target.parentElement : null);
        if (!target) return;

        // Ctrl + LeftClick on ANY button/badge in Customize Mode opens unrestricted chord HotkeyCapture
        if (customizeMode && e.ctrlKey) {
            const bindTarget = findBindableTarget(target);
            if (bindTarget) {
                const actionId = (bindTarget.dataset.hotkeyAction || bindTarget.dataset.dndAction || "").trim();
                const label = (bindTarget.dataset.dndLabel || bindTarget.getAttribute("aria-label") || bindTarget.getAttribute("data-tooltip") || bindTarget.textContent || "").trim();
                if (actionId) {
                    e.preventDefault();
                    e.stopPropagation();
                    suppressNextClick = true;
                    if (suppressTimer) clearTimeout(suppressTimer);
                    suppressTimer = setTimeout(() => { suppressNextClick = false; suppressTimer = null; }, 280);
                    ref.invokeMethodAsync("HandleCtrlClickHotkeyBind", actionId, label).catch(() => {});
                    return;
                }
            }
        }

        // Multi-visualizer slot drag or resize handle inside the Player stage
        if (customizeMode) {
            const vizResizeEl = target.closest("[data-viz-resize]");
            const vizDragEl = !vizResizeEl ? target.closest("[data-viz-drag]") : null;
            if ((vizResizeEl || vizDragEl) && !target.closest("button, select, input")) {
                const slotBox = (vizResizeEl || vizDragEl).closest("[data-viz-slot]");
                const stageBox = slotBox ? slotBox.parentElement : null;
                if (slotBox && stageBox) {
                    const sr = stageBox.getBoundingClientRect();
                    if (sr.width > 20 && sr.height > 20) {
                        e.preventDefault();
                        e.stopPropagation();
                        const handleEl = vizResizeEl || vizDragEl;
                        try { handleEl.setPointerCapture(e.pointerId); } catch { }
                        activeVizEdit = {
                            slotId: slotBox.dataset.vizSlot || "",
                            slotBox,
                            handleEl,
                            pointerId: e.pointerId,
                            mode: vizResizeEl ? (vizResizeEl.dataset.vizResize || "se") : "move",
                            stageW: sr.width,
                            stageH: sr.height,
                            startX: e.clientX,
                            startY: e.clientY,
                            origX: parseFloat(slotBox.dataset.xPct || "0") || 0,
                            origY: parseFloat(slotBox.dataset.yPct || "0") || 0,
                            origW: parseFloat(slotBox.dataset.wPct || "100") || 100,
                            origH: parseFloat(slotBox.dataset.hPct || "100") || 100,
                            curX: parseFloat(slotBox.dataset.xPct || "0") || 0,
                            curY: parseFloat(slotBox.dataset.yPct || "0") || 0,
                            curW: parseFloat(slotBox.dataset.wPct || "100") || 100,
                            curH: parseFloat(slotBox.dataset.hPct || "100") || 100,
                            moved: false
                        };
                        ref.invokeMethodAsync("NotifyInteractionLockFromJs", true).catch(() => {});
                        return;
                    }
                }
            }
        }

        if (target.closest("[data-resize-edge]")) return;
        const el = target.closest("[data-dnd-kind]");
        if (!el) return;

        const dndKind = el.dataset.dndKind || "";
        const dndZone = el.dataset.dndZone || "";
        // Allow dragging buttons whenever CustomizeMode is ON, from ButtonFactory, OR anytime Alt is held for quick drag!
        if (dndKind === "btn" && !customizeMode && !e.altKey && dndZone !== "factory") {
            return;
        }
        if (dndKind !== "btn" && target.closest("button")) return;

        const panelBox = el.closest("[data-panel-id]");
        const ctxMenuEl = dndKind === "btn" ? (el.closest(".core-popup-layer") || el.closest("#mcp-ctx-menu")) : null;
        pending = {
            el,
            pointerId: e.pointerId,
            startX: e.clientX,
            startY: e.clientY,
            started: false,
            hiddenMenu: ctxMenuEl ? {
                el: ctxMenuEl,
                prevOpacity: ctxMenuEl.style.opacity,
                prevPointerEvents: ctxMenuEl.style.pointerEvents
            } : null,
            payload: {
                kind: dndKind,
                sourcePanel: panelBox ? (panelBox.dataset.panelId || "") : "",
                zone: dndZone,
                instanceId: el.dataset.dndInstance || "",
                actionId: el.dataset.dndAction || "",
                index: parseInt(el.dataset.dndIndex || "-1", 10),
                itemId: el.dataset.dndId || el.dataset.dockWidget || "",
                filePath: el.dataset.dndPath || "",
                label: el.dataset.dndLabel || el.innerText?.trim() || el.dataset.dndAction || ""
            }
        };
        lastInspect = null;
    }

    function onPointerMove(e) {
        if (activeVizEdit) {
            const dxPct = ((e.clientX - activeVizEdit.startX) / activeVizEdit.stageW) * 100.0;
            const dyPct = ((e.clientY - activeVizEdit.startY) / activeVizEdit.stageH) * 100.0;
            if (!activeVizEdit.moved && Math.abs(dxPct) < 0.4 && Math.abs(dyPct) < 0.4) return;
            activeVizEdit.moved = true;

            let nx = activeVizEdit.origX;
            let ny = activeVizEdit.origY;
            let nw = activeVizEdit.origW;
            let nh = activeVizEdit.origH;

            if (activeVizEdit.mode === "move") {
                nx = Math.max(0, Math.min(100 - nw, nx + dxPct));
                ny = Math.max(0, Math.min(100 - nh, ny + dyPct));
                // Magnetic snap to 0%, 50%, and right/bottom edges
                if (Math.abs(nx) < 1.8) nx = 0;
                else if (Math.abs(nx - 50) < 1.8) nx = 50;
                else if (Math.abs(nx + nw - 100) < 1.8) nx = 100 - nw;
                if (Math.abs(ny) < 1.8) ny = 0;
                else if (Math.abs(ny - 50) < 1.8) ny = 50;
                else if (Math.abs(ny + nh - 100) < 1.8) ny = 100 - nh;
            } else {
                const ed = activeVizEdit.mode;
                if (ed.includes("e")) nw = Math.max(12, Math.min(100 - nx, nw + dxPct));
                if (ed.includes("s")) nh = Math.max(14, Math.min(100 - ny, nh + dyPct));
                if (ed.includes("w")) {
                    const maxLeftShift = nw - 12;
                    const shift = Math.max(-nx, Math.min(maxLeftShift, dxPct));
                    nx += shift;
                    nw -= shift;
                }
                if (ed.includes("n")) {
                    const maxTopShift = nh - 14;
                    const shift = Math.max(-ny, Math.min(maxTopShift, dyPct));
                    ny += shift;
                    nh -= shift;
                }
                if (Math.abs(nx + nw - 100) < 1.8) nw = 100 - nx;
                if (Math.abs(ny + nh - 100) < 1.8) nh = 100 - ny;
                if (Math.abs(nw - 50) < 1.5) nw = 50;
                if (Math.abs(nh - 50) < 1.5) nh = 50;
            }

            activeVizEdit.curX = nx;
            activeVizEdit.curY = ny;
            activeVizEdit.curW = nw;
            activeVizEdit.curH = nh;
            activeVizEdit.slotBox.style.left = nx.toFixed(2) + "%";
            activeVizEdit.slotBox.style.top = ny.toFixed(2) + "%";
            activeVizEdit.slotBox.style.width = nw.toFixed(2) + "%";
            activeVizEdit.slotBox.style.height = nh.toFixed(2) + "%";
            return;
        }

        if (!pending) return;
        if (!pending.started) {
            const dist = Math.hypot(e.clientX - pending.startX, e.clientY - pending.startY);
            if (dist < 6) return;
            pending.started = true;
            suppressNextClick = true;
            pending.el.classList.add("dnd-dragging");
            if (pending.hiddenMenu && pending.hiddenMenu.el) {
                pending.hiddenMenu.el.style.opacity = "0";
                pending.hiddenMenu.el.style.pointerEvents = "none";
            }
            try { pending.el.setPointerCapture(pending.pointerId); } catch { }
            ref.invokeMethodAsync("NotifyInteractionLockFromJs", true).catch(() => {});
            ref.invokeMethodAsync("StartPointerDrag", JSON.stringify(pending.payload)).catch(() => {});
        }

        const isCopy = computeIsCopy(pending.payload, !!e.altKey);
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
        if (activeVizEdit) {
            const ve = activeVizEdit;
            activeVizEdit = null;
            try { if (e) ve.handleEl.releasePointerCapture(ve.pointerId); } catch { }
            if (ref) {
                ref.invokeMethodAsync("NotifyInteractionLockFromJs", false).catch(() => {});
                if (commitDrop && ve.moved && ve.slotId) {
                    ref.invokeMethodAsync("CommitVisualizerSlotBoundsFromJs", ve.slotId, ve.curX, ve.curY, ve.curW, ve.curH).catch(() => {});
                }
            }
            return;
        }

        if (!pending) return;
        const wasStarted = pending.started;
        const finishedPayload = pending.payload;
        const dropTarget = lastInspect;
        const hiddenMenu = pending.hiddenMenu;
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
                const finalCopy = computeIsCopy(finishedPayload, !!(e?.altKey || dropTarget.isCopy));
                ref.invokeMethodAsync("CompletePointerDrag", JSON.stringify({
                    payload: finishedPayload,
                    targetKind: dropTarget.targetKind,
                    targetId: dropTarget.targetId || "",
                    targetIndex: typeof dropTarget.targetIndex === "number" ? dropTarget.targetIndex : -1,
                    isCopy: finalCopy
                })).catch(() => {}).finally(() => restoreHiddenMenu(hiddenMenu));
                return;
            }
        }
        restoreHiddenMenu(hiddenMenu);
    }

    function onPointerUp(e) {
        finishDnd(e, true);
    }

    function onCancelOrBlur() {
        if (suppressTimer) { clearTimeout(suppressTimer); suppressTimer = null; }
        suppressNextClick = false;
        finishDnd(null, false);
    }

    function onClickCapture(e) {
        if (customizeMode && e.ctrlKey && e.button === 0) {
            const bindTarget = findBindableTarget(e.target);
            if (bindTarget) {
                const actionId = (bindTarget.dataset.hotkeyAction || bindTarget.dataset.dndAction || "").trim();
                if (actionId) {
                    e.preventDefault();
                    e.stopPropagation();
                    suppressNextClick = false;
                    return;
                }
            }
        }
        if (!suppressNextClick) return;
        suppressNextClick = false;
        if (suppressTimer) { clearTimeout(suppressTimer); suppressTimer = null; }
        e.preventDefault();
        e.stopPropagation();
    }

    function resolveNearestZoneContainer(hit) {
        if (!hit || !hit.closest) return null;
        const directZone = hit.closest("[data-zone-id]");
        if (directZone) return directZone;

        // Forgiving container snap: dropping anywhere on a window header bar, panel toolbar row, or window surface
        // automatically resolves that bar's embedded [data-zone-id] so the user never misses a narrow flex target.
        const barContainer = hit.closest("header, .StudioWindowHeaderBar, .TracksPanelToolbar, .PlaylistsPanelToolbar, .PlayerPanelNowRow, .PlayerPanelTransportRow, [data-zone-host]");
        if (barContainer) {
            const hosted = barContainer.querySelector("[data-zone-id]");
            if (hosted) return hosted;
        }

        const winBox = hit.closest("[data-window-box]");
        if (winBox) {
            // If dropped near top 42px of any window, snap into its header:<panelId> zone; otherwise primary toolbar zone if present
            const wr = winBox.getBoundingClientRect();
            const headerZone = winBox.querySelector("header [data-zone-id]");
            if (headerZone && (!hit.closest("[data-dock-zone]"))) {
                const bodyZones = winBox.querySelectorAll("[data-zone-id]");
                if (bodyZones.length === 1) return headerZone;
            }
        }
        return null;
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

        const btnTarget = hit.closest("[data-dnd-kind='btn'][data-dnd-instance]");
        const dockZoneTarget = hit.closest("[data-dock-zone]");
        const zoneTarget = resolveNearestZoneContainer(hit);
        const plTarget = hit.closest("[data-dnd-kind='playlist']");
        const trackTarget = hit.closest("[data-dnd-kind='track']");

        if (payloadKind === "btn") {
            if (btnTarget && btnTarget.dataset.dndZone && !btnTarget.dataset.dndZone.startsWith("dock:")) {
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
            if (dockZoneTarget) {
                dockZoneTarget.classList.add("dnd-over");
                return JSON.stringify({
                    targetKind: "dock-zone",
                    targetId: dockZoneTarget.dataset.dockZone || "",
                    targetIndex: 9999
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

            // Fallback: dropping anywhere inside any open StudioWindow snaps to that window's header zone!
            const anyWindow = hit.closest("[data-window-box]");
            if (anyWindow) {
                const fallbackHeaderZone = anyWindow.querySelector("header [data-zone-id]");
                if (fallbackHeaderZone) {
                    fallbackHeaderZone.classList.add("dnd-over");
                    return JSON.stringify({
                        targetKind: "zone",
                        targetId: fallbackHeaderZone.dataset.zoneId || "",
                        targetIndex: 9999
                    });
                }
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
            const playerWin = hit.closest('[data-panel-id="player"]');
            if (playerWin) {
                playerWin.classList.add("dnd-over");
                return JSON.stringify({
                    targetKind: "stage-play",
                    targetId: "player",
                    targetIndex: 0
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

    return { init, setLabels, setCustomizeMode, dispose, inspectAt, clearDrag };
})();
