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
        const target = e && e.target && typeof e.target.closest === "function"
            ? e.target
            : (e && e.target && e.target.parentElement && typeof e.target.parentElement.closest === "function" ? e.target.parentElement : null);
        if (!target) return;

        const box = target.closest("[data-window-box]");
        if (box) bumpWindowZ(box);
        if (!box || e.button !== 0 || box.dataset.maximized === "true") return;

        const resizeEdgeEl = target.closest("[data-resize-edge]");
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

        const dragHandle = target.closest("[data-drag-handle]");
        if (dragHandle && !target.closest("button, input, textarea, select, a, [data-dnd-kind='btn'], [data-resize-edge], [data-no-drag], .no-drag")) {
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
