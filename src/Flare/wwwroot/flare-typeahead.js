// Shared JS interop for FlareTypeahead and FlareTagBox components.

const instances = new Map();

/**
 * Initialise click-outside detection for a typeahead/tagbox root element.
 * Returns an id that must be passed to `dispose` to clean up.
 */
export function init(dotnetRef, root) {
    if (!root) return null;
    const id = crypto.randomUUID();

    // Only an open dropdown has anything to close: don't call into .NET on every click on the
    // page. The component renders data-flare-open while its dropdown is open.
    function onPointerDown(e) {
        if (!root.hasAttribute('data-flare-open') || root.contains(e.target)) return;
        dotnetRef.invokeMethodAsync('OnClickOutside');
    }

    // Prevent default for Enter and comma so the browser doesn't insert ","
    // into the input or trigger form submission. Blazor's @onkeydown still fires.
    const input = root.querySelector('input');
    function onKeyDown(e) {
        if (e.key === 'Enter' || e.key === ',') {
            e.preventDefault();
        }
        if (e.key === 'Escape' && root.querySelector('[role="listbox"]')) {
            e.stopPropagation();
            dotnetRef.invokeMethodAsync('OnClickOutside');
        }
    }
    input?.addEventListener('keydown', onKeyDown);

    // A focused tag removes itself on these keys (handled in Blazor). Cancel only those,
    // so the browser neither scrolls nor navigates back — Tab keeps moving focus.
    function onTagKeyDown(e) {
        if (!e.target.closest?.('[data-flare-tag]')) return;
        if (e.key === 'Enter' || e.key === ' ' || e.key === 'Backspace' || e.key === 'Delete') {
            e.preventDefault();
        }
    }
    root.addEventListener('keydown', onTagKeyDown);

    document.addEventListener('pointerdown', onPointerDown, true);
    instances.set(id, { onPointerDown, onKeyDown, onTagKeyDown, input, dotnetRef, root });
    return id;
}

/**
 * Scroll an option into view inside its scrollable listbox.
 */
export function scrollIntoView(element) {
    if (!element) return;
    element.scrollIntoView({ block: 'nearest' });
}

/**
 * Focus the input element inside the given container.
 */
export function focusInput(container) {
    if (!container) return;
    const input = container.querySelector('input');
    input?.focus();
}

/**
 * Set the input value programmatically (avoids Blazor Server roundtrip jitter).
 */
export function setText(container, text) {
    if (!container) return;
    const input = container.querySelector('input');
    if (input) input.value = text;
}

/**
 * Called by the tag box a moment after its input lost focus, to drop unfinished text.
 * Returns "cleared" when focus moved elsewhere on the page (the input is cleared),
 * "focused" when focus came straight back (e.g. after a click on the box around the input),
 * and "window" when only the window lost focus: the input keeps its text for the user's return.
 */
export function dropUnfinishedText(container) {
    const input = container?.querySelector('input');
    if (!input) return 'focused';
    if (document.activeElement === input) return document.hasFocus() ? 'focused' : 'window';
    input.value = '';
    return 'cleared';
}

/**
 * Clean up event listeners.
 */
export function dispose(id) {
    const entry = instances.get(id);
    if (!entry) return;
    document.removeEventListener('pointerdown', entry.onPointerDown, true);
    entry.input?.removeEventListener('keydown', entry.onKeyDown);
    entry.root?.removeEventListener('keydown', entry.onTagKeyDown);
    instances.delete(id);
}
