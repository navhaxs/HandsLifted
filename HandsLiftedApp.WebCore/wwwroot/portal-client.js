// Talks to the portal backend (PocketBase + pb_hooks, see HandsLiftedApp.Server). Same origin: the dev server proxies /api/ to
// PocketBase, so there is no CORS. Everything about records is the Portal contract (Records.cs); this file only moves JSON.
const KEY = 'portal.auth';

export class PortalClient {
  #auth = JSON.parse(sessionStorage.getItem(KEY) ?? 'null'); // {token, email, role}

  get user() { return this.#auth && { email: this.#auth.email, role: this.#auth.role }; }
  get canEditLibrary() { return this.#auth?.role === 'admin' || this.#auth?.role === 'editor'; }

  async #request(path, { method = 'GET', body } = {}) {
    const res = await fetch(path, {
      method,
      headers: { 'Content-Type': 'application/json', ...(this.#auth ? { Authorization: this.#auth.token } : {}) },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    const json = await res.json().catch(() => null);
    if (res.status === 401) this.#set(null);
    if (!res.ok) throw new Error(json?.message || `HTTP ${res.status}`);
    return json;
  }

  #set(auth) {
    this.#auth = auth;
    auth ? sessionStorage.setItem(KEY, JSON.stringify(auth)) : sessionStorage.removeItem(KEY);
  }

  async signIn(email, password) {
    const r = await this.#request('/api/collections/users/auth-with-password', { method: 'POST', body: { identity: email, password } });
    this.#set({ token: r.token, email: r.record.email, role: r.record.role });
    return this.user;
  }

  /** Re-validates a token kept from an earlier visit; resolves the user or null. */
  async restore() {
    if (!this.#auth) return null;
    try {
      const r = await this.#request('/api/collections/users/auth-refresh', { method: 'POST' });
      this.#set({ token: r.token, email: r.record.email, role: r.record.role });
      return this.user;
    } catch { this.#set(null); return null; }
  }

  signOut() { this.#set(null); }

  /** PullResponse. `since` (ISO) limits to records changed since then; null = everything. */
  pull(collections, since = null) {
    const q = new URLSearchParams({ collections: collections.join(',') });
    if (since) q.set('since', since);
    return this.#request('/api/portal/pull?' + q);
  }

  // ---- media files (pb_hooks/portal_media.js) ----

  /** The media items on the server: [{id, name, mime, size, md5, updatedAt, deleted}], deleted ones included. */
  async listMedia(since = null) {
    const r = await this.#request('/api/portal/media' + (since ? '?since=' + encodeURIComponent(since) : ''));
    return r.items;
  }

  /**
   * Uploads one file under a client-chosen id (the same id and md5 again is a no-op). `onProgress(fraction)` is optional.
   * Resolves the item; rejects with the server's message (type not accepted, too large, id taken with other content ...).
   */
  uploadMedia({ id, name, md5, file }, onProgress) {
    return new Promise((resolve, reject) => {
      const form = new FormData();
      form.set('id', id); form.set('name', name); form.set('md5', md5); form.set('file', file, name);
      const xhr = new XMLHttpRequest();
      xhr.open('POST', '/api/portal/media');
      if (this.#auth) xhr.setRequestHeader('Authorization', this.#auth.token);
      xhr.upload.onprogress = e => { if (e.lengthComputable) onProgress?.(e.loaded / e.total); };
      xhr.onerror = () => reject(new Error('Server not reachable.'));
      xhr.onload = () => {
        let json = null;
        try { json = JSON.parse(xhr.responseText); } catch { /* not JSON */ }
        if (xhr.status === 401) this.#set(null);
        xhr.status >= 200 && xhr.status < 300 ? resolve(json) : reject(new Error(json?.message || `HTTP ${xhr.status}`));
      };
      xhr.send(form);
    });
  }

  /** The file's bytes (ArrayBuffer). */
  async downloadMedia(id) {
    const res = await fetch('/api/portal/media/' + encodeURIComponent(id), { headers: this.#auth ? { Authorization: this.#auth.token } : {} });
    if (res.status === 401) this.#set(null);
    if (!res.ok) throw new Error(res.status === 404 ? 'That file is no longer on the server.' : `HTTP ${res.status}`);
    return res.arrayBuffer();
  }

  deleteMedia(id) { return this.#request('/api/portal/media/' + encodeURIComponent(id), { method: 'DELETE' }); }

  /** Pushes one record; resolves its PushItemResult ({outcome:'Accepted', newVersion} or {outcome:'Rejected', message, serverCopy}). */
  async push(collection, record, version) {
    const envelope = { collection, meta: { id: record.meta.id, version, updatedAt: new Date().toISOString(), deleted: false }, data: record };
    const r = await this.#request('/api/portal/push', { method: 'POST', body: { records: [envelope], schemaVersion: 1 } });
    return r.results[0];
  }
}
