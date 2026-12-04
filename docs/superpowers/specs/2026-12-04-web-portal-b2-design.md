# VisionScreens web contributor portal: B2 design

Date: 2026-12-04. Status: **draft for approval**. No product code written; the rendering extraction (phase 1) and a WASM feasibility spike are done.
Background: `2026-12-03-cloud-slides-brainstorm-summary.md`. Spike: `spikes/RealRendererWasm/RESULTS.md` (branch `worktree-skia-wasm-spike`).

## 1. Problem and goals

The slides volunteer prepares the Sunday playlist about 30 minutes before the service, at the AV computer, and every contributor needs VisionScreens Desktop plus Google Drive Desktop installed.

Goals:

1. Song leaders add song lyric slides, pastors add or link talk slides, and announcements and media are added earlier in the week, all from a browser with no install.
2. Contributors see an accurate preview of what the projector will show.
3. Theme editing is available in the browser.
4. Elvanto service runsheets can be imported with songs filled in (later: replace Elvanto with a custom ChMS).
5. The desktop app keeps native rendering (libmpv, NDI, multi-output) and works offline on the AV machine.

## 2. Non-goals

- Rewriting the desktop app as Electron or a web hybrid.
- A custom-slide designer, PowerPoint/PDF import or any heavy authoring in the browser (stays on desktop).
- Live projection from the browser.
- Choosing the ChMS design now; this document only avoids blocking it.

## 3. Decision: B2, a TypeScript UI over a headless .NET WASM core

| Option | Verdict |
|---|---|
| A. Avalonia WASM | Rejected: user prefers a native web UI. |
| B1. Pure TypeScript + CanvasKit | Fallback only. Would duplicate the layout, autofit, reflow and XML code. |
| **B2. TypeScript UI + .NET WASM core** | **Chosen.** One implementation of layout and rendering shared with desktop. |
| C. Server-side .NET rendering | Rejected: no .NET server wanted. |

**Evidence from the spike** (real `HandsLiftedApp.Rendering`, unmodified, Chromium, interpreter, no AOT):

- It compiles, trims and runs; every golden scenario renders (song, title, scripture, custom slide, image backgrounds, transition, thumbnail). Runtime font loading and the asset seam work.
- Layout matches desktop (same wraps, same autofit size). Pixels differ by 0.5-2.9% (anti-aliasing), so WASM needs its own golden baselines.
- Download: native wasm 1.8 MB brotli, CoreLib 0.36 MB brotli, library and Skia about 0.2 MB. Runtime start 165-300 ms.
- Full-size draw is 50-130 ms for a typical song slide but 450-520 ms for autofit and image-background slides; a 320 px thumbnail is about 10 ms.

**Consequence:** previews are drawn at reduced scale (about 480-640 px wide) from raw pixels; full 1080p drawing in the browser is not on any hot path.

**Fallback trigger:** B2 is dropped for B1 only if AOT/trimming work (section 8) cannot get startup under about 1 s on a mid-range laptop and draw within budget, or if the core cannot be made Avalonia-free (section 5).

## 4. Architecture

```
Browser (TypeScript UI)  <--JSExport-->  .NET WASM core  --> SkiaSharp (WASM)
        |                                  (Rendering lib, parsers, XML)
        v
 Backend (non-.NET, undecided)  <--sync-->  Desktop app (local cache)
```

Components:

- **Rendering library** (`HandsLiftedApp.Rendering`, done): UI-free spec builders, layout, `SlideRenderer`, snapshots, `IFontProvider` and `IAssetSource` seams.
- **Web core** (new, `HandsLiftedApp.WebCore`): references Rendering plus a headless data library; exposes a small `[JSExport]` surface: build slide specs from lyrics and a theme, return preview pixels, parse and write playlist/plan XML, validate.
- **Web UI** (new, TypeScript): plan view, song editor, talk/announcement/media slots, theme editor, preview canvas. Framework choice deferred (section 9).
- **Backend** (new, non-.NET): auth, storage and sync (section 7).
- **Desktop**: unchanged rendering; gains a cloud sync client and Elvanto import.

Rules carried over from the spike:

- Bytes in, bytes out through `[JSExport]`; **no `System.Text.Json` reflection** (trimming disables it, hit in the spike); use source-generated or hand-written serialisation.
- Previews use raw pixel copy, not PNG encode (a PNG encode was about 76 ms at full size in the first spike).
- The core runs in a Web Worker so layout never blocks typing (not yet tested).

## 5. Required refactors (in order)

1. **Headless data library.** `HandsLiftedApp.Data` references Avalonia, ReactiveUI and `BaseSlideTheme` is a `ReactiveObject`. The web core needs plan/playlist XML read/write and theme data without them. Extract plain records plus serialisation into a UI-free project that Core and Data then use; `ThemeSnapshot` already exists for rendering.
2. **`IMediaStore`** with content-hash `MediaRef`, local-disk implementation first (desktop behaviour unchanged), cloud implementation later.
3. **Font strategy** (section 9, licensing): `IFontProvider` implementations backed by bundled font files in the browser.
4. **WASM golden tests**: baselines rendered in WASM, run in CI with tolerance, alongside the existing desktop goldens.

Each step must keep the existing test projects green (`tools\test.ps1`), and the Rendering library must stay free of Avalonia (CLAUDE.md rule).

## 6. Data model: the service plan

The portal needs slots that different people fill independently, which a playlist folder does not model. Proposed:

- A **Plan** is one service on a date: an ordered list of **slots** (type, title, owner, status, content reference), e.g. Song, Talk, Announcements, Media, Scripture.
- Content lives in separate versioned objects (a song's lyrics, an uploaded talk deck or link, an announcement image), so two contributors never edit the same file.
- The desktop **builds the playlist** from a plan: each slot becomes the existing playlist item types, using the existing `playlist.xml` format. The playlist format is not changed for the portal.
- Slots have a status (empty, draft, ready) so the AV volunteer can see what is missing before Sunday.

Open: how plan slots map onto existing song library entries and themes (section 9).

## 7. Backend and storage (not decided; this section sets the criteria)

Constraints: not .NET; cheap to run; auth for a small number of church users with roles (contributor, AV, admin); media stored by content hash; desktop must sync a plan and its media to a local cache and keep working offline.

Candidates:

| Candidate | For | Against |
|---|---|---|
| Supabase | Auth, Postgres, storage, row-level security in one; good TypeScript client | Hosting/vendor dependency; desktop needs a client |
| Cloudflare (Workers + R2 + D1) | Cheap, content-addressed media fits R2, serverless functions also solve Elvanto key custody | More assembly of auth and permissions |
| Google Drive API only | No server; matches today's workflow | Weak per-slot permissions, awkward sync and conflict handling, quota and auth consent screens |

Recommendation: decide after the first vertical slice (section 8, phase 3), but prefer Supabase or Cloudflare over Drive-only, because per-slot ownership and status are core to the portal. The web core must not depend on the backend: it only reads and writes bytes handed to it.

## 8. Phases

1. **Rendering extraction**: done (library, seams, goldens).
2. **Headless data + `IMediaStore`** on desktop (section 5, steps 1-2). No user-visible change.
3. **Vertical slice**: web core compiled with the headless data library; a minimal page that takes lyrics and a theme and shows a live slide preview, hosted statically. Includes AOT and trimming measurements, Web Worker setup, WASM goldens, a second real font, and a mobile browser check. Gate: startup and draw budgets from section 3.
4. **Portal MVP**: backend chosen, auth, a plan with song slots and a lyrics editor with preview; desktop fetches a plan into a playlist.
5. **Talk, announcement and media slots**, uploads and the status view; theme editing.
6. **Elvanto import**: through the desktop app or a serverless function (the API key never reaches the browser). Verify auth model, rate limits and Elvanto's future before committing.
7. **Later**: headless Skia-direct NDI output, custom ChMS.

## 9. Open questions

- Backend host and language (section 7).
- Font licensing and which fonts the web app may offer (bundled set versus a Google Fonts picker).
- Web UI framework (React, Svelte, Lit or none); not constrained by the WASM core.
- AOT versus interpreter: size, startup and draw trade-off, to be measured in phase 3.
- Whether themes edited in the browser are the same files as desktop themes or a shared synced library.
- Conflict handling when desktop and web edit the same song.
- Whether NDI causes problems today (not currently reported).

## 10. Risks

- **Pixel differences** between desktop and browser previews: mitigated by identical layout, tolerance goldens and calling the preview "accurate layout" rather than pixel-exact.
- **Draw cost** of shadows and image backgrounds in WASM: mitigated by half-scale previews, caching decoded images, AOT.
- **Data library extraction** touches a large, Avalonia-coupled area: mitigated by doing it first, in small steps, behind the existing tests.
- **Scope growth** toward a full web editor: the non-goals above and the desktop-only list are the guard.
