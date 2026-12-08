import { Core } from './core.js';
import { FONTS } from './fonts.js';
import { initLibrary } from './library.js';
import { initPlans } from './plans.js';
import { initGate } from './gate.js';
import { initMedia } from './media.js';
import { pickableImages, refOf, serverIdOf, assetPathOf, cleanDrivePath, driveRefOf, drivePathOf } from './media-model.js';

const $ = id => document.getElementById(id);
const PREVIEW = { w: 1280 }, THUMB = { w: 320 };

const core = new Core();
let theme = null;          // the ThemeRecord (camelCase JSON) being edited
let current = 0;           // selected slide
let dirty = false, busy = false;
let media = null;         // the media panel's handle (items, bytesOf), once signed in
const loadedAssets = new Set(); // media:// paths already handed to the renderer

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
  ['backgroundOpacity', 'backgroundOpacity', 'number'],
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
  fillPictures();
  $('songThemeName').textContent = theme.name || '(unnamed)';
}

// ---- tabs: plans / songs / themes / media each get their own view; the preview shows for songs and themes ----
const TABS = ['plans', 'songs', 'themes', 'media'];
function showTab(name) {
  if (!TABS.includes(name)) name = 'songs';
  document.querySelector('main').dataset.tab = name;
  for (const b of document.querySelectorAll('#tabs button')) b.setAttribute('aria-current', String(b.dataset.tab === name));
  if (location.hash.slice(1) !== name) history.replaceState(null, '', '#' + name);
  if (theme && (name === 'songs' || name === 'themes')) request(); // the canvas was hidden: draw it again at its new size
}
function initTabs() {
  for (const b of document.querySelectorAll('#tabs button')) b.addEventListener('click', () => showTab(b.dataset.tab));
  addEventListener('hashchange', () => showTab(location.hash.slice(1)));
  showTab(location.hash.slice(1));
}

// The background picture: the images in the media library, plus the one the theme already uses even when it is not in the list
// (deleted, or not loaded yet) so that saving the theme does not change it.
const KEEP = '__keep__'; // picker value for a reference this page cannot load: it is kept untouched
function fillPictures() {
  const select = $('backgroundPicture');
  $('drivePath').value = drivePathOf(theme.backgroundGraphic);
  const other = theme.backgroundGraphic && !serverIdOf(theme.backgroundGraphic) && !drivePathOf(theme.backgroundGraphic); // a Local reference set on the desktop
  const wanted = other ? KEEP : serverIdOf(theme.backgroundGraphic) ?? '';
  const images = media ? pickableImages(media.items.values()) : [];
  const options = [new Option('(none)', ''), ...images.map(i => new Option(i.name, i.id))];
  if (other) options.push(new Option(`${theme.backgroundGraphic.name} (set on the desktop)`, KEEP));
  else if (wanted && !images.some(i => i.id === wanted)) options.push(new Option(`${theme.backgroundGraphic.name} (not in the library)`, wanted));
  select.replaceChildren(...options);
  select.value = wanted;
}

/** What the picture select says, as the reference to store: kept as is when unchanged, otherwise built from the library item. */
function pictureRef() {
  const drive = $('drivePath').value.trim();
  if (drive) { // a Drive file wins over the picker; the picker clears the box when it is used (see wiring)
    if (drivePathOf(theme.backgroundGraphic) === cleanDrivePath(drive)) return theme.backgroundGraphic;
    return driveRefOf(drive) ?? theme.backgroundGraphic;
  }
  const id = $('backgroundPicture').value;
  if (!id) return null;
  if (id === KEEP) return theme.backgroundGraphic;
  if (serverIdOf(theme.backgroundGraphic) === id) return theme.backgroundGraphic;
  const item = media?.items.get(id);
  return item ? refOf(item) : theme.backgroundGraphic;
}

/** Makes sure the renderer has the theme's background picture (fetched once, checked against its checksum). A failure draws the colour. */
async function ensureBackground() {
  const ref = theme.backgroundGraphic, path = assetPathOf(ref);
  if (!path || loadedAssets.has(path) || !media) return;
  try {
    const data = await media.bytesOf(serverIdOf(ref), ref.md5);
    await core.addAsset(path, data.slice(0));
    loadedAssets.add(path);
  } catch (e) {
    $('status').textContent = `Background picture: ${e.message}`;
  }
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
  theme.backgroundGraphic = pictureRef();
  $('songThemeName').textContent = theme.name || '(unnamed)';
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

      await ensureBackground();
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
  initTabs();
  const info = await core.init(FONTS);
  theme = JSON.parse(info.defaultTheme);
  // Desktop defaults are tuned for 1920x1080 church screens; keep them. Pick the first loaded font.
  const select = $('fontFamily');
  for (const family of info.families) select.add(new Option(family, family));
  themeToControls();

  for (const el of document.querySelectorAll('#themeControls input, #themeControls select')) {
    el.addEventListener('input', () => {
      if (el.id === 'backgroundPicture' && el.value) $('drivePath').value = ''; // picking a library picture replaces a Drive file
      controlsToTheme(); request();
    });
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
  media = initMedia(library);
  media.onChange(() => { fillPictures(); request(); }); // the library listing arrived or changed: refill the picker, redraw
  const plans = initPlans(library, media);
  media.onChange(() => plans.refreshSlots()); // the media library loaded or changed: refill the announcement pickers

  request();
  await new Promise(r => { const t = setInterval(() => { if (!busy && !dirty) { clearInterval(t); r(); } }, 20); });

  // nothing of the editor shows until signed in and the server's data has loaded (gate.js); the steps run in this order
  initGate(library, [
    { label: 'Songs and themes', run: () => library.refresh() },
    { label: 'Service plans', run: () => plans.refresh() },
    { label: 'Media library', run: () => media.refresh() },
  ], request); // the canvas was hidden until now: draw it at its real size
  const total = performance.now() - t0;
  $('status').textContent = `ready in ${total.toFixed(0)} ms (runtime ${info.runtimeMs.toFixed(0)}, fonts ${info.fontsMs.toFixed(0)} for ${(info.fontBytes / 1048576).toFixed(1)} MB)`;
  window.portalReady = { totalMs: total, ...info, defaultTheme: undefined };
}

main().catch(e => { $('status').textContent = 'Failed to start: ' + e.message; window.portalError = String(e); console.error(e); });
