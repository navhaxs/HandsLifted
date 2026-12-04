import { dotnet } from './_framework/dotnet.js';

const CHANNEL_TOLERANCE = 16;       // same as GoldenImage.cs
const MAX_FRACTION = 0.002;         // same as GoldenImage.cs
const status = document.getElementById('status');

async function bytes(url) {
  const r = await fetch(url);
  if (!r.ok) throw new Error(url + ' ' + r.status);
  return new Uint8Array(await r.arrayBuffer());
}

async function goldenPixels(name) {
  const blob = await (await fetch(`/golden/${name}.png`)).blob();
  const bmp = await createImageBitmap(blob, { colorSpaceConversion: 'none', premultiplyAlpha: 'none' });
  const c = new OffscreenCanvas(bmp.width, bmp.height);
  const ctx = c.getContext('2d', { willReadFrequently: true });
  ctx.drawImage(bmp, 0, 0);
  return { w: bmp.width, h: bmp.height, data: ctx.getImageData(0, 0, bmp.width, bmp.height).data };
}

async function main() {
  const t0 = performance.now();
  const { getAssemblyExports, getConfig } = await dotnet.withDiagnosticTracing(false).create();
  const exports = await getAssemblyExports(getConfig().mainAssemblyName);
  const api = exports.RealSpike.Api;
  const runtimeMs = performance.now() - t0;

  const [reg, bold, ital, boldItal] = await Promise.all(
    ['arial', 'arialbd', 'ariali', 'arialbi'].map(f => bytes(`/fonts/${f}.ttf`)));
  const tInit = performance.now();
  api.Init(reg, bold, ital, boldItal);
  const initMs = performance.now() - tInit;

  const names = api.Scenarios();
  const results = [];
  let warmFirst = null;
  for (const name of names) {
    // first call (cold for this scenario), then 3 warm calls
    const runs = [];
    let px = null, info = null;
    for (let i = 0; i < 4; i++) {
      const s = performance.now();
      px = api.Render(name);
      const total = performance.now() - s;
      info = JSON.parse(api.LastInfoJson());
      runs.push({ total, ...info });
    }
    const warm = runs.slice(1);
    const g = await goldenPixels(name);
    const bgra = info.colorType.startsWith('Bgra');
    let differing = 0, big = 0, maxDiff = 0, sumDiff = 0;
    if (g.w === info.width && g.h === info.height) {
      const n = g.w * g.h;
      for (let i = 0; i < n; i++) {
        const o = i * 4;
        const a = px[o + 3]; const k = a === 0 || a === 255 ? 1 : 255 / a; const r = Math.min(255, Math.round(px[o + (bgra ? 2 : 0)] * k)), gg = Math.min(255, Math.round(px[o + 1] * k)), b = Math.min(255, Math.round(px[o + (bgra ? 0 : 2)] * k));
        // golden decoded un-premultiplied; wasm pixels are premultiplied, but slides are opaque in all scenarios
        if (a === 0 && g.data[o + 3] === 0) continue; // both fully transparent: colour is meaningless
        const d = Math.max(Math.abs(r - g.data[o]), Math.abs(gg - g.data[o + 1]), Math.abs(b - g.data[o + 2]), Math.abs(a - g.data[o + 3]));
        if (d > CHANNEL_TOLERANCE) differing++;
        if (d > 96) big++;
        if (d > maxDiff) maxDiff = d;
        sumDiff += d;
      }
      const fraction = differing / n;
      results.push({ name, w: info.width, h: info.height, colorType: info.colorType, fraction, bigFraction: big / n, maxDiff, meanDiff: sumDiff / n,
        coldTotalMs: runs[0].total, warmTotalMs: Math.min(...warm.map(r => r.total)), warmDrawMs: Math.min(...warm.map(r => r.drawMs)),
        buildMs: Math.min(...warm.map(r => r.buildMs)), pass: fraction <= MAX_FRACTION });
    } else {
      results.push({ name, sizeMismatch: `${info.width}x${info.height} vs golden ${g.w}x${g.h}`, pass: false });
    }
    // show the wasm render
    const c = document.createElement('canvas'); c.width = info.width; c.height = info.height; c.title = name;
    const img = new ImageData(info.width, info.height);
    for (let i = 0; i < info.width * info.height; i++) {
      const o = i * 4;
      img.data[o] = px[o + (bgra ? 2 : 0)]; img.data[o + 1] = px[o + 1]; img.data[o + 2] = px[o + (bgra ? 0 : 2)]; img.data[o + 3] = px[o + 3];
    }
    c.getContext('2d').putImageData(img, 0, 0);
    document.getElementById('shots').appendChild(c);
  }

  const t = document.getElementById('t');
  t.innerHTML = '<tr><th>scenario</th><th>% px differ</th><th>% >96</th><th>max</th><th>mean</th><th>build ms</th><th>draw ms</th><th>cold total</th><th>pass</th></tr>' +
    results.map(r => r.sizeMismatch ? `<tr><td>${r.name}</td><td colspan=8 class=bad>${r.sizeMismatch}</td></tr>` :
      `<tr><td>${r.name}</td><td>${(r.fraction * 100).toFixed(3)}</td><td>${(r.bigFraction * 100).toFixed(3)}</td><td>${r.maxDiff}</td><td>${r.meanDiff.toFixed(3)}</td><td>${r.buildMs.toFixed(1)}</td><td>${r.warmDrawMs.toFixed(1)}</td><td>${r.coldTotalMs.toFixed(0)}</td><td class=${r.pass ? 'ok' : 'bad'}>${r.pass}</td></tr>`).join('');
  status.textContent = `runtime start ${runtimeMs.toFixed(0)} ms, Init ${initMs.toFixed(0)} ms, ${results.filter(r => r.pass).length}/${results.length} within golden tolerance`;
  let dataProbe = 'n/a'; try { dataProbe = exports.RealSpike.DataProbe.Run(); } catch (e) { dataProbe = 'THREW ' + e; }
  window.spikeResults = { runtimeMs, initMs, results, dataProbe };
  window.spikeDone = true;
}

main().catch(e => { status.textContent = 'ERROR ' + e + '\n' + (e.stack || ''); window.spikeError = String(e); });
