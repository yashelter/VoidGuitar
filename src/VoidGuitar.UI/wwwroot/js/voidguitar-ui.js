const STORAGE_KEY = 'voidguitar.theme';

let mediaQuery = null;
let mediaListener = null;
let dotNetObserver = null;

export function getSavedTheme() {
    try {
        return window.localStorage ? window.localStorage.getItem(STORAGE_KEY) : null;
    } catch {
        return null;
    }
}

export function getSystemPrefersDark() {
    if (!window.matchMedia) {
        return false;
    }
    return window.matchMedia('(prefers-color-scheme: dark)').matches;
}

export function applyTheme(theme, persist = true) {
    const normalized = theme === 'dark' || theme === 'light' || theme === 'system' ? theme : 'system';
    const root = document.documentElement;
    if (root) {
        root.dataset.theme = normalized;
        const effective = normalized === 'system'
            ? (getSystemPrefersDark() ? 'dark' : 'light')
            : normalized;
        root.style.colorScheme = effective;
    }

    if (persist) {
        try {
            window.localStorage?.setItem(STORAGE_KEY, normalized);
        } catch {
            // Ignore storage access errors in restricted WebViews.
        }
    }
}

export function subscribeSystemTheme(dotNetRef) {
    unsubscribeSystemTheme();
    if (!window.matchMedia) {
        return;
    }

    dotNetObserver = dotNetRef;
    mediaQuery = window.matchMedia('(prefers-color-scheme: dark)');
    mediaListener = (event) => {
        const root = document.documentElement;
        if (root && (root.dataset.theme === 'system' || !root.dataset.theme)) {
            root.style.colorScheme = event.matches ? 'dark' : 'light';
        }
        if (dotNetObserver) {
            dotNetObserver.invokeMethodAsync('OnSystemThemeChanged', event.matches).catch(() => {});
        }
    };

    if (mediaQuery.addEventListener) {
        mediaQuery.addEventListener('change', mediaListener);
    } else if (mediaQuery.addListener) {
        mediaQuery.addListener(mediaListener);
    }
}

export function unsubscribeSystemTheme() {
    if (mediaQuery && mediaListener) {
        if (mediaQuery.removeEventListener) {
            mediaQuery.removeEventListener('change', mediaListener);
        } else if (mediaQuery.removeListener) {
            mediaQuery.removeListener(mediaListener);
        }
    }
    mediaQuery = null;
    mediaListener = null;
    dotNetObserver = null;
}

export function downloadBase64File(fileName, mimeType, base64) {
    const binary = atob(base64);
    const bytes = new Uint8Array(binary.length);
    for (let i = 0; i < binary.length; i++) {
        bytes[i] = binary.charCodeAt(i);
    }

    const blob = new Blob([bytes], { type: mimeType || 'application/octet-stream' });
    const url = URL.createObjectURL(blob);
    try {
        const anchor = document.createElement('a');
        anchor.href = url;
        anchor.download = fileName || 'backup.bin';
        anchor.style.display = 'none';
        document.body.appendChild(anchor);
        anchor.click();
        document.body.removeChild(anchor);
    } finally {
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    }
}

let desktopShortcutHandler = null;
let dialogObserver;
let currentDialog;
const returnFocus = new WeakMap();

function visibleDialogs() {
    return [...document.querySelectorAll('.vg-overlay-backdrop')].filter(el =>
        el.getClientRects().length && getComputedStyle(el).visibility !== 'hidden');
}

function focusable(dialog) {
    return [...dialog.querySelectorAll('button, a[href], input, select, textarea, [tabindex]')]
        .filter(el => el.tabIndex >= 0 && !el.disabled && el.getClientRects().length);
}

function syncDialogFocus() {
    const next = visibleDialogs().at(-1);
    if (next === currentDialog) return;
    if (currentDialog && !currentDialog.isConnected) {
        returnFocus.get(currentDialog)?.focus();
    }
    currentDialog = next;
    if (!next || next.contains(document.activeElement)) return;
    returnFocus.set(next, document.activeElement);
    focusable(next)[0]?.focus();
}

function isEditableElement(target) {
    if (!target || !(target instanceof Element)) {
        return false;
    }

    const tag = target.tagName;
    if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') {
        return true;
    }

    if (target.isContentEditable) {
        return true;
    }

    return Boolean(target.closest('[contenteditable="true"]'));
}

function clickVisibleShortcut(selector) {
    const candidates = document.querySelectorAll(selector);
    for (const el of candidates) {
        if (el instanceof HTMLElement && !el.hasAttribute('disabled') && el.offsetParent !== null) {
            el.click();
            return true;
        }
    }
    return false;
}

export function registerDesktopShortcuts() {
    unregisterDesktopShortcuts();

    dialogObserver = new MutationObserver(syncDialogFocus);
    dialogObserver.observe(document.body, { childList: true, subtree: true });
    syncDialogFocus();
    desktopShortcutHandler = (event) => {
        if (event.code === 'Tab' && currentDialog) {
            const items = focusable(currentDialog);
            if (!items.length) return;
            const index = items.indexOf(document.activeElement);
            if (index < 0 || (event.shiftKey ? index === 0 : index === items.length - 1)) {
                event.preventDefault();
                items.at(event.shiftKey ? -1 : 0).focus();
            }
            return;
        }
        if (event.defaultPrevented || event.repeat || event.ctrlKey || event.metaKey || event.altKey) {
            return;
        }

        if (window.innerWidth < 960) {
            return;
        }

        if (isEditableElement(event.target)) {
            return;
        }

        const hasOpenDialog = visibleDialogs().length > 0;
        if (!hasOpenDialog && event.key === '?') {
            event.preventDefault();
            window.alert('1–4 — выбрать ответ\n← / → — листать урок\nПробел — пауза\nH — подсказка, S — пропуск, R — повтор\nT — тюнер, M — метроном, Esc — закрыть');
            return;
        }
        if (!hasOpenDialog && /^[1-4]$/.test(event.key)) {
            const choices = [...document.querySelectorAll('.vg-choice-btn, .vg-theory-choice-btn')]
                .filter(el => el.getClientRects().length && !el.disabled);
            const choice = choices[Number(event.key) - 1];
            if (choice) {
                event.preventDefault();
                choice.click();
            }
            return;
        }
        if (!hasOpenDialog && ['ArrowLeft', 'ArrowRight'].includes(event.code)) {
            const direction = event.code === 'ArrowLeft' ? 'previous' : 'next';
            if (clickVisibleShortcut('[data-slide="' + direction + '"]')) event.preventDefault();
            return;
        }

        switch (event.code) {
            case 'Escape':
                if (hasOpenDialog) {
                    const close = visibleDialogs().at(-1)?.querySelector('.vg-close-btn, .vg-tuner-close, [aria-label="Закрыть"]');
                    if (close) {
                        event.preventDefault();
                        close.click();
                    }
                }
                break;

            case 'Space':
                event.preventDefault();
                if (hasOpenDialog) {
                    clickVisibleShortcut('[data-vg-shortcut="metro-toggle"]');
                } else if (!clickVisibleShortcut('[data-vg-shortcut="space"]')) {
                    clickVisibleShortcut('[data-vg-shortcut="m-global"]');
                }
                break;

            case 'KeyH':
                if (!hasOpenDialog && clickVisibleShortcut('[data-vg-shortcut="h"]')) {
                    event.preventDefault();
                }
                break;

            case 'KeyS':
                if (!hasOpenDialog && clickVisibleShortcut('[data-vg-shortcut="s"]')) {
                    event.preventDefault();
                }
                break;

            case 'KeyR':
                if (!hasOpenDialog && clickVisibleShortcut('[data-vg-shortcut="r"]')) {
                    event.preventDefault();
                }
                break;

            case 'KeyM':
                if (clickVisibleShortcut('[data-vg-shortcut="m"]') || clickVisibleShortcut('[data-vg-shortcut="m-global"]')) {
                    event.preventDefault();
                }
                break;

            case 'KeyT':
                if (clickVisibleShortcut('[data-vg-shortcut="t"]')) {
                    event.preventDefault();
                }
                break;
        }
    };

    window.addEventListener('keydown', desktopShortcutHandler);
}

export function unregisterDesktopShortcuts() {
    dialogObserver?.disconnect();
    currentDialog = null;
    if (desktopShortcutHandler) {
        window.removeEventListener('keydown', desktopShortcutHandler);
        desktopShortcutHandler = null;
    }
}
