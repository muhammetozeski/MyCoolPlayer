// Pointer-Driven In-Stage Drag & Drop across all StudioWindow surfaces, Dock Zones, Context Menus, Inspector Badges & ButtonFactory
window.mcpDnd = (() => {
    let ref = null;
    let bound = false;
    let pending = null;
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
        if (!node || !node.closest) return null;
        return node.closest("[data-hotkey-action], [data-dnd-action]");
    }

    function onPointerDown(e) {
        if (e.button !== 0 || !ref) return;

        if (customizeMode && e.ctrlKey) {
            const bindTarget = findBindableTarget(e.target);
            if (bindTarget) {
                const actionId = (bindTarget.dataset.hotkeyAction || bindTarget.dataset.dndAction || "").trim();
                const label = (bindTarget.dataset.dndLabel || bindTarget.getAttribute("aria-label") || bindTarget.textContent || "").trim();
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

        if (e.target.closest("[data-resize-edge]")) return;
        const el = e.target.closest("[data-dnd-kind]");
        if (!el) return;

        const dndKind = el.dataset.dndKind || "";
        const dndZone = el.dataset.dndZone || "";
        if (dndKind === "btn" && !customizeMode && dndZone !== "factory") {
            return;
        }
        if (dndKind !== "btn" && e.target.closest("button")) return;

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

        const isExternalSource = pending.payload.kind === "btn" && !pending.payload.instanceId && !pending.payload.zone.startsWith("dock:");
        const isCopy = !!(isExternalSource || e.altKey || cloneMode);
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
                const isExternalSource = finishedPayload.kind === "btn" && !finishedPayload.instanceId && !finishedPayload.zone.startsWith("dock:");
                ref.invokeMethodAsync("CompletePointerDrag", JSON.stringify({
                    payload: finishedPayload,
                    targetKind: dropTarget.targetKind,
                    targetId: dropTarget.targetId || "",
                    targetIndex: typeof dropTarget.targetIndex === "number" ? dropTarget.targetIndex : -1,
                    isCopy: !!(isExternalSource || e?.altKey || dropTarget.isCopy || cloneMode)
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
        const dockZoneTarget = hit.closest("[data-dock-zone]");
        const plTarget = hit.closest("[data-dnd-kind='playlist']");
        const trackTarget = hit.closest("[data-dnd-kind='track']");

        if (payloadKind === "btn") {
            if (btnTarget && btnTarget.dataset.dndZone && btnTarget.dataset.dndZone !== "factory" && btnTarget.dataset.dndZone !== "ctx-menu" && btnTarget.dataset.dndZone !== "inspector" && !btnTarget.dataset.dndZone.startsWith("dock:")) {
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
            if (dockZoneTarget) {
                dockZoneTarget.classList.add("dnd-over");
                return JSON.stringify({
                    targetKind: "dock-zone",
                    targetId: dockZoneTarget.dataset.dockZone || "",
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

    return { init, setLabels, setCustomizeMode, dispose, inspectAt, clearDrag };
})();
