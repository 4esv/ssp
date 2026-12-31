// Stops the browser acting on the editor shortcut keys (Ctrl+K, Ctrl+Z, ...). The table comes from Shortcuts.All.
export function typing() {
    const el = document.activeElement;
    return !!el && (el.isContentEditable || ["INPUT", "TEXTAREA", "SELECT"].includes(el.tagName));
}

let handler;

export function guard(table) {
    if (handler) document.removeEventListener("keydown", handler);
    handler = e => {
        const mod = e.ctrlKey || e.metaKey;
        const hit = table.find(s => s.key.toLowerCase() === e.key.toLowerCase()
            && (s.bare ? !mod && !e.altKey : mod && !e.altKey && e.shiftKey === s.shift));
        // NOTE: A field keeps its own undo and its own ? key.
        if (hit && !((hit.bare || hit.plain) && typing())) e.preventDefault();
    };
    document.addEventListener("keydown", handler);
}

// Keeps the control that has the focus before a dialog opens, and gives the focus back when the dialog closes.
let opener;
export function remember() { opener = document.activeElement; }

export function restore(page) {
    opener?.focus();
    // NOTE: A control that is gone or hidden takes no focus.
    if (!opener?.isConnected || document.activeElement !== opener || opener === document.body) page.focus();
    opener = null;
}

// Gives the page the focus when no control has it, so the editor keys keep working.
export function keep(page) {
    if (!document.activeElement || document.activeElement === document.body) page.focus();
}
