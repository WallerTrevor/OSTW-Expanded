// The editor inside VS Code. There it runs in a VS Code tab (a webview) and talks to the OSTW-Expanded extension
// with messages instead of to the compiler's web server. The files it edits are VS Code's own documents, so the
// text editor and this page always show the same text.

// eslint-disable-next-line no-undef -- VS Code defines it in its webviews.
const vscodeApi = typeof acquireVsCodeApi === 'function' ? acquireVsCodeApi() : null;

/** True when the editor runs inside VS Code. */
export const inVsCode = vscodeApi !== null;

let nextId = 1;
const waiting = new Map();
const listeners = new Map();

if (vscodeApi) {
  window.addEventListener('message', event => {
    const message = event.data;
    if (!message || typeof message !== 'object') return;
    if (message.type === 'reply') {
      const pending = waiting.get(message.id);
      if (!pending) return;
      waiting.delete(message.id);
      if (message.error === undefined) pending.resolve(message.result);
      else {
        const error = new Error(message.error);
        error.status = message.status;
        error.data = message.data;
        pending.reject(error);
      }
      return;
    }
    for (const listener of listeners.get(message.type) || []) listener(message);
  });
}

/** Asks the extension to do something. Resolves with its answer; rejects with the error it reports. */
export function request(method, params = {}) {
  return new Promise((resolve, reject) => {
    const id = nextId++;
    waiting.set(id, { resolve, reject });
    vscodeApi.postMessage({ type: 'request', id, method, params });
  });
}

/** Runs `listener` for each message of this type the extension sends on its own (a document changed...). */
export function onHostMessage(type, listener) {
  if (!listeners.has(type)) listeners.set(type, []);
  listeners.get(type).push(listener);
}
