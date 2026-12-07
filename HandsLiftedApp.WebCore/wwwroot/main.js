import { Core } from './core.js';
import { FONTS } from './fonts.js';
import { initLibrary } from './library.js';
import { initPlans } from './plans.js';

const $ = id => document.getElementById(id);
const PREVIEW = { w: 1280 }, THUMB = { w: 320 };

const core = new Core();
let theme = null;          // the ThemeRecord (camelCase JSON) being edited
let current = 0;           // selected slide
let dirty = false, busy = false;

// ---- slides from the text boxes -------------------------------------------------------------------------
function slides() {
  const list = [];
  if ($('titleSlide').checked && $('title').value.trim()) list.push({ kind: 'title', label: 'Title' });
  $('lyrics').value.split(/\n\s*\n/).map(s => s.trim()).filter(Boolean)
    .forEach((text, i) => list.push({ kind: 'song', text, label: `Slide ${i + 1}` }));
  return list;
}

// ---- theme <-> controls ---------------------------------------------------------------------------------
const hex = argb => '#' + argb.slice(3);            // '#aarrggbb' -> '#rrggbb' (alpha kept separately)
const argb = (rgb, alphaFrom) => '#' + alphaFrom.slice(1, 3) + rgb.slice(1);

const bindings = [
  ['themeName', 'name', 'value'],
  ['fontFamily', 'fontFamily', 'value'],
  ['fontSize', 'fontSize', 'number'],
  ['titleFontSize', 'titleFontSize', 'number'],
  ['lineHeightEm', 'lineHeightEm', 'number'],
  ['textAlignment', 'textAlignment', 'value'],
  ['autofit', 'autofitEnabled', 'check'],
  ['shadow', 'dropShadowEnabled', 'check'],
  ['shadowBlur', 'dropShadowBlurRadius', 'number'],
];

function themeToControls() {
  // a theme from the server may name a font this page has not loaded: keep it selectable so saving does not change it
  const fonts = $('fontFamily');
  if (![...fonts.options].some(o => o.value === theme.fontFamily)) fonts.add(new Option(`${theme.fontFamily} (not loaded)`, theme.fontFamily));
  for (const [id, key, kind] of bindings) {
    const el = $(id);
    if (kind === 'check') el.checked = !!theme[key]; else el.value = theme[key];
  }
  $('textColour').value = hex(theme.textColour);
  $('backgroundColour').value = hex(theme.backgroundColour);
  $('bold').checked = theme.fontWeight >= 600;
  $('italic').checked = theme.fontStyle === 'Italic';
}

function controlsToTheme() {
  for (const [id, key, kind] of bindings) {
    const el = $(id);
    theme[key] = kind === 'check' ? el.checked : kind === 'number' ? Number(el.value) : el.value;
  }
  theme.textColour = argb($('textColour').value, theme.textColour);
  theme.backgroundColour = argb($('backgroundColour').value, theme.backgroundColour);
  theme.fontWeight = $('bold').checked ? 700 : 400;
  theme.fontStyle = $('italic').checked ? 'Italic' : 'Normal';
}

// ---- drawing --------------------------------------------------------------------------------------------
function paint(canvas, result) {
  canvas.width = result.w; canvas.height = result.h;
  canvas.getContext('2d').putImageData(new ImageData(new Uint8ClampedArray(result.pixels), result.w, result.h), 0, 0);
}

function renderRequest(slide, size) {
  return { kind: slide.kind, theme, text: slide.kind === 'title' ? $('title').value : slide.text, copyright: $('copyright').value, ...size };
}

async function refresh() {
  if (busy) return;
  busy = true;
  try {
    while (dirty) {
      dirty = false;
      const list = slides();
      current = Math.min(current, Math.max(0, list.length - 1));
      $('themeJson').textContent = JSON.stringify(theme, null, 2);
      $('position').textContent = list.length ? `${list[current].label} (${current + 1} / ${list.length})` : 'No slides';
      if (!list.length) continue;

      const main = await core.render(renderRequest(list[current], PREVIEW));
      paint($('canvas'), main);
      $('timing').textContent = `draw ${main.timing.drawMs} ms, layout ${main.timing.buildMs} ms`;

      // thumbnails: one at a time so a new keystroke can interrupt the run
      const holder = $('thumbs');
      while (holder.children.length > list.length) holder.lastChild.remove();
      while (holder.children.length < list.length) {
        const c = document.createElement('canvas');
        const index = holder.children.length;
        c.addEventListener('click', () => { current = index; request(); });
        holder.appendChild(c);
      }
      for (let i = 0; i < list.length && !dirty; i++) {
        paint(holder.children[i], await core.render(renderRequest(list[i], THUMB)));
        holder.children[i].classList.toggle('active', i === current);
      }
    }
  } catch (e) {
    $('status').textContent = 'Error: ' + e.message;
    console.error(e);
  } finally {
    busy = false;
    if (dirty) refresh();
  }
}

function request() { dirty = true; refresh(); }

// ---- start ----------------------------------------------------------------------------------------------
async function main() {
  const t0 = performance.now();
  const info = await core.init(FONTS);
  theme = JSON.parse(info.defaultTheme);
  // Desktop defaults are tuned for 1920x1080 church screens; keep them. Pick the first loaded font.
  const select = $('fontFamily');
  for (const family of info.families) select.add(new Option(family, family));
  themeToControls();

  for (const el of document.querySelectorAll('#themeControls input, #themeControls select')) {
    el.addEventListener('input', () => { controlsToTheme(); request(); });
  }
  for (const id of ['title', 'copyright', 'lyrics', 'titleSlide']) $(id).addEventListener('input', request);
  $('prev').addEventListener('click', () => { current = Math.max(0, current - 1); request(); });
  $('next').addEventListener('click', () => { current += 1; request(); });
  addEventListener('keydown', e => {
    if (e.target.matches('input, textarea, select')) return;
    if (e.key === 'ArrowLeft') $('prev').click(); else if (e.key === 'ArrowRight') $('next').click();
  });

  const library = await initLibrary({
    getEditor: () => { controlsToTheme(); return { title: $('title').value, copyright: $('copyright').value, lyrics: $('lyrics').value, theme }; },
    setSong: s => { $('title').value = s.title; $('copyright').value = s.copyright; $('lyrics').value = s.lyrics; current = 0; request(); },
    setTheme: t => { theme = t; themeToControls(); request(); },
    merge: (kind, base, mine, theirs, choices) => core.merge(kind, base, mine, theirs, choices),
  });
  initPlans(library);

  request();
  await new Promise(r => { const t = setInterval(() => { if (!busy && !dirty) { clearInterval(t); r(); } }, 20); });
  const total = performance.now() - t0;
  $('status').textContent = `ready in ${total.toFixed(0)} ms (runtime ${info.runtimeMs.toFixed(0)}, fonts ${info.fontsMs.toFixed(0)} for ${(info.fontBytes / 1048576).toFixed(1)} MB)`;
  window.portalReady = { totalMs: total, ...info, defaultTheme: undefined };
}

main().catch(e => { $('status').textContent = 'Failed to start: ' + e.message; window.portalError = String(e); console.error(e); });
