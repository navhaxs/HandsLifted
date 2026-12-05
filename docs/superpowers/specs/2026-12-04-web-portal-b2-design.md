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

1. **Decouple `HandsLiftedApp.Data` from Avalonia (decided 2026-12-05).** `Data` has 33 files that use Avalonia/ReactiveUI. The decision is that `Data` becomes truly Avalonia-free, so the web core and the desktop share one set of song/theme/item models (no parallel record types for the models themselves). Staged: (a) Avalonia value types (`Color`, `FontFamily`, `FontWeight`, `Bitmap`, layout/animation enums) are replaced by `Data`-owned types with conversions in Core; (b) Avalonia-only members (`LogoSlide` transitions, `Playlist` design-mode use, cached bitmaps) move to Core; (c) the `Avalonia` / `ReactiveUI.Avalonia` / `XTransitioningContentControl` references are dropped. Plain `ReactiveUI` (no UI framework) may stay for now; dropping it is a separate, later decision. A thin `HandsLiftedApp.Portal` project still holds only what is new: `MediaRef`, record metadata/versions, and pull/push messages. The desktop already keeps songs as shared UUID-keyed library entries (`SongLibraryIndex`), matching section 6. See `docs/superpowers/plans/2026-12-04-phase2-portal-contract.md`.
2. **`IMediaStore`** with content-hash `MediaRef`, local-disk implementation first (desktop behaviour unchanged), cloud implementation later.
3. **Font strategy** (section 6, Fonts): `IFontProvider` implementations backed by font files loaded from bytes, in the browser and on the desktop, fed by the server's font library.
4. **WASM golden tests**: baselines rendered in WASM, run in CI with tolerance, alongside the existing desktop goldens.

Each step must keep the existing test projects green (`tools\test.ps1`), and the Rendering library must stay free of Avalonia (CLAUDE.md rule).

## 6. Data model: the service plan

The portal needs slots that different people fill independently, which a playlist folder does not model. Proposed:

- A **Plan** is one service on a date: an ordered list of **slots** (type, title, owner, status, content reference), e.g. Song, Talk, Announcements, Media, Scripture.
- Content lives in separate versioned objects (a song's lyrics, an uploaded talk deck or link, an announcement image), so two contributors never edit the same file.
- The desktop **builds the playlist** from a plan: each slot becomes the existing playlist item types, using the existing `playlist.xml` format. The playlist format is not changed for the portal.
- Slots have a status (empty, draft, ready) so the AV volunteer can see what is missing before Sunday.

**Songs are shared library entries (decided 2026-12-04).** A song slot references a library song by ID; plans never hold copies of lyrics. Every edit, from the web or the desktop, changes the one library record, and every plan that uses it sees the change. Consequences:

- Concurrency is per song, not per plan: two people editing the same song can collide, so the push/pull version check applies to song records. Section 7's "keep mine / take theirs" prompt is the resolution path.
- A past service is not frozen: editing a song changes how it would show if re-opened. Accepted; if history matters later, add an automatic version history per song (restore, not copies).
- The offline pull must include every library song a plan references (and, if the desktop offers search or add-song while offline, the whole library).
- A song created on the desktop is a new library record (client-generated UUID) added on push.
- Themes follow the same rule: shared library entries referenced by ID. A theme record stores the plain values of `ThemeSnapshot` (fonts, sizes, colours, alignment, shadow, autofit, background settings); derived values such as the calculated font weights are never stored. Backgrounds are media references (motion backgrounds and videos in Google Drive, small images in PocketBase storage). Editing a shared theme changes every song using it, so the theme editor shows the usage count before saving.
- **Theme choice lives on the plan's song slot (decided 2026-12-04).** A song may carry a default theme, used when the slot sets none; otherwise the app default applies. The same song can therefore look different in different services without being copied. The default song and scripture themes become server settings the desktop pulls and can push.

**Fonts (decided 2026-12-04).** The server holds a font library with two sources: Google Fonts (downloaded and stored on our server, never hotlinked, so the desktop can work offline) and custom fonts uploaded by an admin. A font record has family, weight, italic, source, a license note and the file reference. Themes refer to a family; the renderer asks `IFontProvider` for family/weight/italic.
- **Web:** the web core's `IFontProvider` loads the font files from bytes (as in the spike).
- **Desktop:** the pull downloads the font files into the local cache and a desktop `IFontProvider` serves them with `SKTypeface.FromData`, falling back to system fonts. The pull report lists any theme font that is missing or could not be loaded, so it shows up on Saturday.
- **Licensing:** Google Fonts are open licensed; uploading custom fonts is an admin-only action and the uploader is responsible for the license (the license note is a required field).
- **Unverified:** variable-font weight handling in SkiaSharp (static font files per weight are the safe choice), and whether Avalonia-drawn views (slide-list thumbnails, the stage display's next-slide view, which use `CustomSlideRender`) can use fonts that are not installed in the system; they may need the same loading or a switch to the Skia path.

## 7. Backend and storage (not decided; this section sets the criteria)

Constraints: not .NET; cheap to run; auth for a small number of church users with roles (contributor, AV, admin); media stored by content hash; desktop must sync a plan and its media to a local cache and keep working offline.

Candidates:

| Candidate | For | Against |
|---|---|---|
| Supabase | Auth, Postgres, storage, row-level security in one; good TypeScript client | Hosting/vendor dependency; desktop needs a client |
| Cloudflare (Workers + R2 + D1) | Cheap, content-addressed media fits R2, serverless functions also solve Elvanto key custody | More assembly of auth and permissions |
| Google Drive API only | No server; matches today's workflow | Weak per-slot permissions, awkward sync and conflict handling, quota and auth consent screens |

**Decision (2026-12-04): self-hosted PocketBase** (one container: database, login with roles, file storage, realtime, TypeScript client), chosen over Drive-only because per-slot ownership and status are core to the portal, and over hosted Supabase/Cloudflare because a Dokploy VPS is already available.

- **Dev:** a VM/LXC with Docker on the dev Proxmox homelab, LAN-only (`deploy/dev/`). **Production:** the same container on the Dokploy VPS, with Dokploy's scheduled backups to off-server storage (restore tested once).
- **Media:** large files (motion backgrounds, videos) stay in **Google Drive** and are never stored in PocketBase; the backend holds only a reference (Drive file ID plus Drive's `md5Checksum`, used as the `MediaRef` hash so the desktop downloads only files it lacks). Small files (images, logos, thumbnails) may be uploaded to PocketBase's disk storage. S3-compatible storage stays an option if that grows.
- **Sync model: push/pull, no live sync (for now).** The web editor is for midweek preparation; songs, plans and themes live in PocketBase. On Sunday the desktop **pulls a full snapshot** (plan, songs, themes, media list; later pulls fetch only what changed since a stored marker) and downloads all referenced media, so it runs **100% offline**. The desktop can **push** edits back, each record carrying the version it was pulled at; if the server copy changed meanwhile, that record is rejected and the AV volunteer chooses keep mine / take theirs. Deletes are soft deletes. The pull reports any referenced media that is missing or not yet downloaded so problems show on Saturday, not during the service. No Yjs or realtime co-editing in the MVP; the browser may show a soft "someone is editing" marker.
- The web core must not depend on the backend: it only reads and writes bytes handed to it, so PocketBase stays swappable. Collections are defined once phase 3 fixes the fields.

## 8. Phases

1. **Rendering extraction**: done (library, seams, goldens).
2. **Headless data + `IMediaStore`** on desktop (section 5, steps 1-2). No user-visible change.
3. **Vertical slice**: web core compiled with the headless data library; a minimal page that takes lyrics and a theme and shows a live slide preview, hosted statically. Includes AOT and trimming measurements, Web Worker setup, WASM goldens, a second real font, and a mobile browser check. Gate: startup and draw budgets from section 3.
   **Status (2026-12-05): first slice running** (`HandsLiftedApp.WebCore`, `tools\web.ps1`; see CLAUDE.md "Web core"): lyrics + theme controls + live preview and thumbnails, rendering in a Web Worker, three real font families (dev-only Windows fonts), ready in ~0.9 s, 1280-wide draw 55-130 ms, 4.0 MB brotli download, mobile layout checked in an emulated viewport only. Not yet done: AOT comparison, WASM goldens against the desktop PNGs through this page, OFL fonts, a real-device mobile check, hosting.
4. **Portal MVP**: backend chosen, auth, a plan with song slots and a lyrics editor with preview; desktop fetches a plan into a playlist.
   **Status (2026-12-05): backend started** (`HandsLiftedApp.Server`, CLAUDE.md "Portal backend"): PocketBase with versioned pull/push endpoints, roles, and the web page signs in and saves/opens songs and themes. Plans/song-slot UI and a pull-only desktop sync client (menu "Portal Sync": pull, then open a plan as a playlist) now exist (2026-12-06). Still to do: push from the desktop, incremental pulls, media/Drive refs, hosting.
5. **Talk, announcement and media slots**, uploads and the status view; theme editing.
6. **Elvanto import**: through the desktop app or a serverless function (the API key never reaches the browser). Verify auth model, rate limits and Elvanto's future before committing.
7. **Later**: headless Skia-direct NDI output, custom ChMS.

## 9. Open questions

- Backend host and language (section 7).
- Fonts: decided (Google Fonts plus admin-uploaded custom fonts, stored on the server). Still open: how Google Fonts files are fetched into the server (the Google Fonts repository or API), variable versus static fonts, and Avalonia-drawn thumbnails using non-installed fonts.
- Web UI framework (React, Svelte, Lit or none); not constrained by the WASM core.
- AOT versus interpreter: size, startup and draw trade-off, to be measured in phase 3.
- Whether themes edited in the browser are the same files as desktop themes or a shared synced library.
- Decided: the desktop keeps using the existing Drive mount for large media for now (Drive API with a Google sign-in is a later option). Still open: how web contributors get Drive access (a service account with the media folder shared to it is the likely answer) and whether Drive thumbnails can drive web previews.
- Decided: a desktop push may create new songs and plans, not only edit existing ones (so records need client-generated UUIDs and the server must accept creates).
- Decided: songs are shared library entries, no per-plan copies (section 6). Still open: whether to keep a per-song version history for restore, and whether the desktop pulls the whole library or only referenced songs.
- Whether NDI causes problems today (not currently reported).

## 10. Risks

- **Pixel differences** between desktop and browser previews: mitigated by identical layout, tolerance goldens and calling the preview "accurate layout" rather than pixel-exact.
- **Draw cost** of shadows and image backgrounds in WASM: mitigated by half-scale previews, caching decoded images, AOT.
- **Data library extraction** touches a large, Avalonia-coupled area: mitigated by doing it first, in small steps, behind the existing tests.
- **Scope growth** toward a full web editor: the non-goals above and the desktop-only list are the guard.
