// Talks to the compiler's --ui server. In a browser, every call carries the token the server printed in the
// address it opened, so other websites in the browser cannot use the server. Inside VS Code, the extension makes
// the calls for the page.

import { inVsCode, request } from './host.js';

let token = '';

/** Reads the token from the address (#token) once, then keeps it for this tab. Returns false when there is none. */
export function initToken() {
  if (inVsCode) return true;
  const fromAddress = location.hash.slice(1);
  if (/^[0-9a-f]{32}$/.test(fromAddress)) {
    sessionStorage.setItem('ostw-ui-token', fromAddress);
    history.replaceState(null, '', location.pathname);
  }
  token = sessionStorage.getItem('ostw-ui-token') || '';
  return token !== '';
}

export async function api(name, body = {}) {
  if (inVsCode) return request('api', { name, body });
  let response;
  try {
    response = await fetch('/api/' + name, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'X-OSTW-Token': token },
      body: JSON.stringify(body),
    });
  } catch {
    throw new Error('The editor lost its connection to the compiler. It stops when VS Code closes, or when its --ui '
      + 'command stops. Unsaved changes are still on this page: copy them from the Code view before closing it.');
  }
  let data;
  try {
    data = await response.json();
  } catch {
    throw new Error('The compiler sent a reply the editor could not read (' + response.status + ').');
  }
  if (!response.ok) {
    const error = new Error(data.error || 'Request failed (' + response.status + ').');
    error.status = response.status;
    error.data = data;
    throw error;
  }
  return data;
}
