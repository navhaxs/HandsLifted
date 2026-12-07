// Runs the .NET web core off the UI thread. Protocol (all replies echo `id`):
//   {type:'init', fonts:[{family,weight,italic,url}]}            -> {ok, families, defaultTheme, runtimeMs, fontsMs, fontBytes}
//   {type:'render', kind:'song'|'title', themeJson, text, copyright, w} -> {pixels(ArrayBuffer, transferred), w, h (16:9), timing}
//   {type:'merge', kind:'song'|'theme', base, mine, theirs, choices}     -> {result: JSON string, see RecordMergeJson}
//   {type:'asset', path, bytes}                                           -> {ok}   an image for a theme background (path media://{id})
//   {type:'hasAsset', path}                                               -> {has}
// A failure is reported as {id, error}.
import { dotnet } from './_framework/dotnet.js';

let api = null;

async function init(fonts) {
  const t0 = performance.now();
  const { getAssemblyExports, getConfig } = await dotnet.withDiagnosticTracing(false).create();
  const exports = await getAssemblyExports(getConfig().mainAssemblyName);
  api = exports.HandsLiftedApp.WebCore.Api;
  const runtimeMs = performance.now() - t0;

  api.Init();
  const t1 = performance.now();
  let fontBytes = 0;
  await Promise.all(fonts.map(async f => {
    const r = await fetch(f.url);
    if (!r.ok) throw new Error(`font ${f.url}: ${r.status}`);
    const data = new Uint8Array(await r.arrayBuffer());
    fontBytes += data.length;
    api.AddFont(f.family, f.weight, f.italic, data);
  }));
  const fontsMs = performance.now() - t1;
  return { ok: true, families: api.FontFamilies(), defaultTheme: api.DefaultThemeJson(), runtimeMs, fontsMs, fontBytes };
}

self.onmessage = async ({ data: m }) => {
  try {
    if (m.type === 'init') {
      self.postMessage({ id: m.id, ...(await init(m.fonts)) });
    } else if (m.type === 'asset') {
      api.AddAsset(m.path, new Uint8Array(m.bytes));
      self.postMessage({ id: m.id, ok: true });
    } else if (m.type === 'hasAsset') {
      self.postMessage({ id: m.id, has: api.HasAsset(m.path) });
    } else if (m.type === 'merge') {
      const merge = m.kind === 'theme' ? api.MergeTheme : api.MergeSong;
      self.postMessage({ id: m.id, result: merge(m.base, m.mine, m.theirs, m.choices ?? '') });
    } else if (m.type === 'render') {
      const px = m.kind === 'title'
        ? api.RenderTitle(m.themeJson, m.text, m.copyright, m.w)
        : api.RenderSong(m.themeJson, m.text, m.w);
      const buffer = px.buffer.slice(px.byteOffset, px.byteOffset + px.byteLength);
      self.postMessage({ id: m.id, pixels: buffer, w: m.w, h: px.length / 4 / m.w, timing: JSON.parse(api.LastTiming()) }, [buffer]);
    }
  } catch (e) {
    self.postMessage({ id: m.id, error: String(e && e.message || e) });
  }
};
