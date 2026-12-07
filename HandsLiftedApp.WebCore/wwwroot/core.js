// Promise API over worker.js. The page never talks to .NET directly.
export class Core {
  #worker = new Worker(new URL('./worker.js', import.meta.url), { type: 'module' });
  #next = 1;
  #pending = new Map();

  constructor() {
    this.#worker.onmessage = ({ data }) => {
      const p = this.#pending.get(data.id);
      if (!p) return;
      this.#pending.delete(data.id);
      data.error ? p.reject(new Error(data.error)) : p.resolve(data);
    };
    this.#worker.onerror = e => { for (const p of this.#pending.values()) p.reject(new Error(e.message)); this.#pending.clear(); };
  }

  #call(message) {
    return new Promise((resolve, reject) => {
      const id = this.#next++;
      this.#pending.set(id, { resolve, reject });
      this.#worker.postMessage({ id, ...message });
    });
  }

  /** Starts .NET and loads the fonts. Resolves {families, defaultTheme (ThemeRecord JSON), runtimeMs, fontsMs, fontBytes}. */
  init(fonts) { return this.#call({ type: 'init', fonts }); }

  /**
   * Three-way merge by the same .NET code the desktop uses. `base` is the record both edits started from, `mine` the page's copy,
   * `theirs` the server's. `choices` maps a conflicting part's key to 'mine' | 'theirs' (omitted parts keep mine).
   * Resolves {merged, conflicts: [{key, label, mine, theirs}], tookTheirs: [], keptMine: []}.
   */
  async merge(kind, base, mine, theirs, choices = null) {
    const r = await this.#call({ type: 'merge', kind, base: JSON.stringify(base), mine: JSON.stringify(mine), theirs: JSON.stringify(theirs), choices: choices ? JSON.stringify(choices) : '' });
    return JSON.parse(r.result);
  }

  /** Gives the renderer an image under `path` (media://{id}); the bytes are transferred, so the caller loses the buffer. */
  async addAsset(path, bytes) {
    const id = this.#next++;
    await new Promise((resolve, reject) => {
      this.#pending.set(id, { resolve, reject });
      this.#worker.postMessage({ id, type: 'asset', path, bytes }, [bytes]);
    });
  }

  async hasAsset(path) { return (await this.#call({ type: 'hasAsset', path })).has; }

  /** Renders one slide. Resolves {pixels: ArrayBuffer (RGBA), w, h, timing:{buildMs, drawMs}}. */
  render({ kind = 'song', theme, text = '', copyright = '', w = 960 }) {
    return this.#call({ type: 'render', kind, themeJson: JSON.stringify(theme), text, copyright, w });
  }
}
