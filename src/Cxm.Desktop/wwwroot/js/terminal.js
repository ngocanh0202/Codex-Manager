const panes = new Map();
let nextId = 1;

const toBase64 = bytes => {
    let text = "";
    for (let i = 0; i < bytes.length; i += 0x8000) text += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
    return btoa(text);
};
const fromBase64 = text => Uint8Array.from(atob(text), c => c.charCodeAt(0));

export function create(element, owner) {
    const term = new Terminal({
        fontFamily: '"Cascadia Mono", Consolas, monospace',
        fontSize: 14,
        scrollback: 10000,
        allowProposedApi: false,
        windowsPty: { backend: "conpty", buildNumber: 26100 },
        theme: { background: "#111827", scrollbarSliderBackground: "#475061", scrollbarSliderHoverBackground: "#a0a9b6", scrollbarSliderActiveBackground: "#4cc3a5" },
    });
    const fitter = new FitAddon.FitAddon();
    term.loadAddon(fitter);
    term.open(element);
    fitter.fit();

    const encoder = new TextEncoder();
    const send = text => owner.invokeMethodAsync("OnInput", toBase64(encoder.encode(text)));
    term.onData(send);
    term.onBinary(data => owner.invokeMethodAsync("OnInput", btoa(data)));
    term.onResize(size => owner.invokeMethodAsync("OnResize", size.cols, size.rows));

    term.attachCustomKeyEventHandler(event => {
        if (event.type !== "keydown") return true;
        const ctrl = event.ctrlKey && !event.altKey;
        if (ctrl && event.code === "KeyC" && term.hasSelection()) {
            navigator.clipboard.writeText(term.getSelection());
            term.clearSelection();
            event.preventDefault();
            return false;
        }
        // The browser raises a paste event that xterm handles, including bracketed paste.
        if (ctrl && event.code === "KeyV") return false;
        if (event.key === "Enter" && event.shiftKey) {
            send("\n");
            event.preventDefault();
            return false;
        }
        return true;
    });

    let pending = 0;
    const observer = new ResizeObserver(() => {
        clearTimeout(pending);
        pending = setTimeout(() => { if (element.clientWidth > 0) fitter.fit(); }, 50);
    });
    observer.observe(element);

    const id = nextId++;
    panes.set(id, { term, fitter, observer });
    term.focus();
    return { id, columns: term.cols, rows: term.rows };
}

export const write = (id, base64) => new Promise(done => {
    const pane = panes.get(id);
    if (pane) pane.term.write(fromBase64(base64), done); else done();
});
export const fit = id => panes.get(id)?.fitter.fit();
export const reset = id => panes.get(id)?.term.reset();
export const focus = id => panes.get(id)?.term.focus();
export function dispose(id) {
    const pane = panes.get(id);
    if (!pane) return;
    panes.delete(id);
    pane.observer.disconnect();
    pane.term.dispose();
}
