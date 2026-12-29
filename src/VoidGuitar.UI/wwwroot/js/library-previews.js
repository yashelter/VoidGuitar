document.addEventListener('keydown', event => {
    if (event.key !== '/' || event.ctrlKey || event.altKey || event.metaKey ||
        event.target.closest('input,textarea,select,[contenteditable=true]') ||
        document.querySelector('dialog[open],.vg-overlay-backdrop,:popover-open')) return;
    const search = document.querySelector('.vl-search input');
    if (search) {
        event.preventDefault();
        search.focus();
    }
});

export function readPreviews(keys) {
    const previews = {};
    for (const key of keys) {
        try {
            const value = localStorage.getItem(`vg:player:${key}`);
            if (value) {
                previews[key] = JSON.parse(value);
            }
        } catch {
            // An invalid or unavailable browser entry should not hide the library.
        }
    }
    return previews;
}
