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

  /** Renders one slide. Resolves {pixels: ArrayBuffer (RGBA), w, h, timing:{buildMs, drawMs}}. */
  render({ kind = 'song', theme, text = '', copyright = '', w = 960 }) {
    return this.#call({ type: 'render', kind, themeJson: JSON.stringify(theme), text, copyright, w });
  }
}
