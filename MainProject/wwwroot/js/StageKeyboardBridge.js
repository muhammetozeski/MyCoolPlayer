// Global Stage Keyboard Bridge: Unconstrained Multi-Key Chords, Turkish-Q/AltGr Normalization & Hotkey Capture Modal
window.mcpKeyboard = (() => {
    let keyHandler = null;
    // Global Deck Keyboard Bridge (Unconstrained Multi-Key Chords + Capture Modal)
    // -------------------------------------------------------------------------
    let keyUpHandler = null;
    let keyBlurHandler = null;
    let sideMouseDownHandler = null;
    let sideMouseBlockHandler = null;
    const heldKeys = new Set();
    let captureHeldMods = new Set();
    let captureHeldKeys = new Set();
    let capturePeakMods = new Set();
    let capturePeakKeys = new Set();
    let capturePeakChord = "";

    const TURKISH_UPPER_MAP = {
        "ç": "Ç", "Ç": "Ç",
        "ğ": "Ğ", "Ğ": "Ğ",
        "ı": "I",
        "İ": "İ",
        "ö": "Ö", "Ö": "Ö",
        "ş": "Ş", "Ş": "Ş",
        "ü": "Ü", "Ü": "Ü"
    };

    function isTextEntryElement(el) {
        if (!el || !el.tagName) return false;
        const tag = el.tagName.toLowerCase();
        if (tag === "textarea" || tag === "select" || el.isContentEditable) return true;
        if (tag === "input") {
            const t = (el.type || "text").toLowerCase();
            return t !== "range" && t !== "checkbox" && t !== "radio" && t !== "button" && t !== "submit";
        }
        return !!(el.closest && el.closest('[data-hotkey-capture="true"], [data-hotkey-capture-modal="true"], [contenteditable="true"]'));
    }

    function isModifierEvent(e) {
        const c = e.code || "";
        const k = e.key || "";
        return c === "ControlLeft" || c === "ControlRight"
            || c === "ShiftLeft" || c === "ShiftRight"
            || c === "AltLeft" || c === "AltRight"
            || c === "AltGraph"
            || c === "MetaLeft" || c === "MetaRight"
            || k === "Control" || k === "Shift" || k === "Alt" || k === "AltGraph" || k === "Meta";
    }

    function detectAltGr(e) {
        return !!(e.getModifierState && e.getModifierState("AltGraph")) || (!!e.ctrlKey && !!e.altKey);
    }

    function normalizeKeyToken(e) {
        const key = e.key || "";
        const code = e.code || "";

        if (key.length === 1 && Object.prototype.hasOwnProperty.call(TURKISH_UPPER_MAP, key)) {
            return TURKISH_UPPER_MAP[key];
        }
        // Turkish Q keyboard maps dotted lowercase 'i' onto Quote key.
        if (code !== "KeyI" && (key === "i" || key === "İ")) {
            return "İ";
        }

        if (/^Key[A-Z]$/.test(code)) return code.slice(3);
        if (/^Digit[0-9]$/.test(code)) return code.slice(5);
        if (/^Numpad[0-9]$/.test(code)) return "Num" + code.slice(6);
        if (/^F([1-9]|1[0-9]|2[0-4])$/.test(code)) return code;

        switch (code) {
            case "Space": return "Space";
            case "Enter":
            case "NumpadEnter": return "Enter";
            case "Escape": return "Escape";
            case "Backspace": return "Backspace";
            case "Delete": return "Delete";
            case "Tab": return "Tab";
            case "Home": return "Home";
            case "End": return "End";
            case "PageUp": return "PageUp";
            case "PageDown": return "PageDown";
            case "ArrowUp": return "ArrowUp";
            case "ArrowDown": return "ArrowDown";
            case "ArrowLeft": return "ArrowLeft";
            case "ArrowRight": return "ArrowRight";
            case "BracketLeft": return "[";
            case "BracketRight": return "]";
            case "Backslash": return "\\";
            case "Comma": return ",";
            case "Period": return ".";
            case "Minus": return "-";
            case "Equal": return "=";
            case "Slash": return "/";
            case "Semicolon": return ";";
            case "Quote": return "'";
            case "Backquote": return "`";
            default:
                if (key.length === 1 && !/\s/.test(key)) return key.toUpperCase();
                return code || key;
        }
    }

    function formatChord(modSet, keySet) {
        const parts = [];
        const hasAltGr = modSet.has("AltGr");
        if (!hasAltGr && modSet.has("Ctrl")) parts.push("Ctrl");
        if (modSet.has("Shift")) parts.push("Shift");
        if (hasAltGr) parts.push("AltGr");
        else if (modSet.has("Alt")) parts.push("Alt");
        if (modSet.has("Win")) parts.push("Win");
        for (const k of keySet) {
            if (k) parts.push(k);
        }
        return parts.join("+");
    }

    function updateModsFromEvent(targetSet, e) {
        const altGr = detectAltGr(e);
        if (e.shiftKey) targetSet.add("Shift");
        if (altGr) {
            targetSet.add("AltGr");
        } else {
            if (e.ctrlKey) targetSet.add("Ctrl");
            if (e.altKey) targetSet.add("Alt");
        }
        if (e.metaKey) targetSet.add("Win");
        if (e.code === "ControlLeft" || e.code === "ControlRight") {
            if (!altGr) targetSet.add("Ctrl");
        } else if (e.code === "ShiftLeft" || e.code === "ShiftRight") {
            targetSet.add("Shift");
        } else if (e.code === "AltGraph") {
            targetSet.add("AltGr");
        } else if (e.code === "AltLeft" || e.code === "AltRight") {
            targetSet.add(altGr ? "AltGr" : "Alt");
        } else if (e.code === "MetaLeft" || e.code === "MetaRight") {
            targetSet.add("Win");
        }
    }

    function syncLiveHeldMods(targetSet, e) {
        targetSet.clear();
        const altGr = detectAltGr(e);
        if (altGr) {
            targetSet.add("AltGr");
        } else {
            if (e.ctrlKey) targetSet.add("Ctrl");
            if (e.altKey) targetSet.add("Alt");
        }
        if (e.shiftKey) targetSet.add("Shift");
        if (e.metaKey) targetSet.add("Win");
    }

    function bindKeys(dotNetRef) {
        unbindKeys();

        keyHandler = (e) => {
            const captureModal = document.querySelector('[data-hotkey-capture-modal="true"]');
            if (captureModal) {
                e.preventDefault();
                e.stopPropagation();

                // Start a fresh press wave only after all previous keys have been released.
                if (captureHeldMods.size === 0 && captureHeldKeys.size === 0) {
                    capturePeakMods = new Set();
                    capturePeakKeys = new Set();
                    capturePeakChord = "";
                }

                updateModsFromEvent(captureHeldMods, e);
                updateModsFromEvent(capturePeakMods, e);
                if (!isModifierEvent(e)) {
                    const token = normalizeKeyToken(e);
                    if (token) {
                        captureHeldKeys.add(token);
                        capturePeakKeys.add(token);
                    }
                }

                const chordStr = formatChord(capturePeakMods, capturePeakKeys);
                if (chordStr && chordStr !== capturePeakChord) {
                    capturePeakChord = chordStr;
                    dotNetRef.invokeMethodAsync("HandleHotkeyCaptureDraft", chordStr).catch(() => {});
                }
                return;
            }

            if (document.querySelector('[data-hotkey-capture="true"]')) return;

            const tag = (e.target && e.target.tagName) ? e.target.tagName.toLowerCase() : "";
            const isTextEntry = isTextEntryElement(e.target) || isTextEntryElement(document.activeElement);
            const hasModalPanel = !!(document.querySelector('[data-panel-id="dialog"]') || document.querySelector('[data-panel-id="palette"]'));
            const hasConfirmDestructive = !!document.querySelector('[data-confirm-destructive-modal="true"]');
            const altGr = detectAltGr(e);

            if (e.code === "Escape" && (hasModalPanel || document.querySelector(".StudioContextMenu, .core-popup-layer.is-transient"))) {
                e.preventDefault();
                e.stopPropagation();
                dotNetRef.invokeMethodAsync("HandleGlobalKeyChord", "Escape", "Escape", "Escape", false, false, false).catch(() => {});
                return;
            }

            if (e.ctrlKey && !e.altKey && !altGr && (e.key === "f" || e.key === "F")) {
                if (hasModalPanel) return;
                e.preventDefault();
                dotNetRef.invokeMethodAsync("HandleGlobalKeyChord", e.shiftKey ? "Ctrl+Shift+F" : "Ctrl+F", "KeyF", e.key, true, false, !!e.shiftKey).catch(() => {});
                return;
            }

            if (isTextEntry) return;

            if (hasModalPanel) {
                if (hasConfirmDestructive && e.code === "Enter" && !e.ctrlKey && !e.altKey && !e.shiftKey) {
                    e.preventDefault();
                    e.stopPropagation();
                    dotNetRef.invokeMethodAsync("HandleGlobalKeyChord", "Enter", "Enter", "Enter", false, false, false).catch(() => {});
                }
                return;
            }

            if (isModifierEvent(e)) return;

            const token = normalizeKeyToken(e);
            if (!token) return;
            heldKeys.add(token);

            // Preserve native Enter activation on focused buttons and links when pressed alone.
            if (e.code === "Enter" && !e.ctrlKey && !e.altKey && !e.shiftKey && !altGr && heldKeys.size === 1 && (tag === "button" || tag === "a")) {
                return;
            }

            const modSet = new Set();
            syncLiveHeldMods(modSet, e);
            const chordStr = formatChord(modSet, heldKeys);
            const lowerKey = (e.key || "").toLowerCase();
            const isBrowserConflict = (e.ctrlKey && !altGr && (lowerKey === "f" || lowerKey === "p" || lowerKey === "r" || lowerKey === "s" || lowerKey === "w"))
                || /^F([13567])$/.test(e.code)
                || (e.altKey && !altGr)
                || e.code === "Space"
                || e.code === "ArrowUp" || e.code === "ArrowDown" || e.code === "ArrowLeft" || e.code === "ArrowRight"
                || e.code === "PageUp" || e.code === "PageDown" || e.code === "Home" || e.code === "End";

            if (isBrowserConflict) {
                e.preventDefault();
            }

            dotNetRef.invokeMethodAsync("HandleGlobalKeyChord", chordStr, e.code || "", e.key || "", !!e.ctrlKey, !!e.altKey, !!e.shiftKey).catch(() => {});
        };

        keyUpHandler = (e) => {
            const captureModal = document.querySelector('[data-hotkey-capture-modal="true"]');
            if (captureModal) {
                e.preventDefault();
                e.stopPropagation();
                if (e.code === "ControlLeft" || e.code === "ControlRight") {
                    captureHeldMods.delete("Ctrl");
                    captureHeldMods.delete("AltGr");
                } else if (e.code === "ShiftLeft" || e.code === "ShiftRight") {
                    captureHeldMods.delete("Shift");
                } else if (e.code === "AltLeft" || e.code === "AltRight" || e.code === "AltGraph") {
                    captureHeldMods.delete("Alt");
                    captureHeldMods.delete("AltGr");
                } else if (e.code === "MetaLeft" || e.code === "MetaRight") {
                    captureHeldMods.delete("Win");
                } else {
                    const token = normalizeKeyToken(e);
                    if (token) captureHeldKeys.delete(token);
                }
                // Keep capturePeakChord frozen after release until a new key press wave starts.
                return;
            }

            const token = normalizeKeyToken(e);
            if (token) heldKeys.delete(token);
        };

        keyBlurHandler = () => {
            heldKeys.clear();
            captureHeldMods.clear();
            captureHeldKeys.clear();
        };

        // Mouse 4 (button === 3) decreases speed precision step; Mouse 5 (button === 4, front thumb button) increases it.
        // Suppress Chromium default Back/Forward history navigation across pointerdown, mousedown, mouseup, and auxclick.
        sideMouseDownHandler = (e) => {
            if (e.button === 3 || e.button === 4) {
                e.preventDefault();
                e.stopPropagation();
                dotNetRef.invokeMethodAsync("HandleMouseSideButton", e.button === 4 ? 5 : 4).catch(() => {});
            }
        };
        sideMouseBlockHandler = (e) => {
            if (e.button === 3 || e.button === 4) {
                e.preventDefault();
                e.stopPropagation();
            }
        };

        window.addEventListener("keydown", keyHandler, true);
        window.addEventListener("keyup", keyUpHandler, true);
        window.addEventListener("blur", keyBlurHandler);
        window.addEventListener("pointerdown", sideMouseDownHandler, true);
        window.addEventListener("mousedown", sideMouseBlockHandler, true);
        window.addEventListener("mouseup", sideMouseBlockHandler, true);
        window.addEventListener("auxclick", sideMouseBlockHandler, true);
    }

    function unbindKeys() {
        if (keyHandler) {
            window.removeEventListener("keydown", keyHandler, true);
            keyHandler = null;
        }
        if (keyUpHandler) {
            window.removeEventListener("keyup", keyUpHandler, true);
            keyUpHandler = null;
        }
        if (keyBlurHandler) {
            window.removeEventListener("blur", keyBlurHandler);
            keyBlurHandler = null;
        }
        if (sideMouseDownHandler) {
            window.removeEventListener("pointerdown", sideMouseDownHandler, true);
            sideMouseDownHandler = null;
        }
        if (sideMouseBlockHandler) {
            window.removeEventListener("mousedown", sideMouseBlockHandler, true);
            window.removeEventListener("mouseup", sideMouseBlockHandler, true);
            window.removeEventListener("auxclick", sideMouseBlockHandler, true);
            sideMouseBlockHandler = null;
        }
        heldKeys.clear();
        captureHeldMods.clear();
        captureHeldKeys.clear();
        capturePeakMods.clear();
        capturePeakKeys.clear();
        capturePeakChord = "";
    }

    return { bindKeys, unbindKeys };
})();
