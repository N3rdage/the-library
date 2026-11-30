// Keeps a chosen file from being lost when the phone's camera took the page away.
//
// Opening the camera from a file input puts the page in the background, and a phone may
// freeze it there; the connection to the server is often gone by the time the photo comes
// back. The input's change event then fires into a dead connection and the server never
// hears about the file, although the input still holds it. So the change is sent again
// every couple of seconds until the server says it has it: the handler on the .NET side
// calls claim() first thing, which stops the retries.
//
// Any element marked data-file-pick is watched; nothing has to be attached. A page the
// phone discarded outright comes back reloaded with an empty input, and nothing here
// can help with that.

window.FilePickReplay = (function () {
    const RETRY_MS = 2000;
    const MAX_TRIES = 90; // three minutes, as long as the server keeps a disconnected circuit
    const states = new WeakMap();
    let replaying = false;

    document.addEventListener('change', e => {
        if (replaying) return;
        const input = e.target;
        if (!(input instanceof HTMLInputElement) || input.type !== 'file' || !input.files || !input.files[0]) return;
        const root = input.closest('[data-file-pick]');
        if (!root) return;

        const old = states.get(root);
        if (old) clearInterval(old.timer);
        const st = { handled: false, tries: 0, timer: 0 };
        states.set(root, st);
        st.timer = setInterval(() => {
            if (st.handled || ++st.tries > MAX_TRIES || !input.isConnected || !input.files || !input.files[0]) {
                clearInterval(st.timer);
                return;
            }
            replaying = true;
            try {
                input.dispatchEvent(new Event('change', { bubbles: true }));
            } finally {
                replaying = false;
            }
        }, RETRY_MS);
    }, true);

    return {
        // Called by the server when it starts on a chosen file. Returns true when this pick
        // was already claimed, which happens when a retry crossed with the first delivery.
        claim(root) {
            const st = root && states.get(root);
            if (!st) return false;
            const already = st.handled;
            st.handled = true;
            clearInterval(st.timer);
            return already;
        },
    };
})();
