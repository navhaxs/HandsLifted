# Pinned item header (sticky arrangement bar) - design

Date: 2026-12-20. Status: approved, implemented (plan: `docs/superpowers/plans/2026-12-20-pinned-item-header.md`).

## Intent

Operators should always see the verse arrangement (order of stanzas) of the song they are looking at, and be able to change it on the fly. Today the arrangement pills (`SongArrangementControl`, shown via `ItemInfo`) live inside each item's card in `PlaylistSlidesView` and scroll away with it. Seeing the order gives operators confidence; reordering without scrolling back makes live changes quick.

## Goals

- Pin the whole header block of the topmost real item: icon, title, edit buttons (`ItemEditDockRoot`) and the `ItemInfo` row (arrangement pills for songs; status views for PPT/PDF/etc. come free from the existing template selector).
- "The song you're looking at" = the topmost item in the playlist scroller (the spy-scroll index that `PlaylistSlidesView` already computes).
- Arrangement edits (drag, insert, repeat, remove, reset) work in the pinned copy exactly as in the card.

## Non-goals / anti-goals

- No pinning of `SectionHeadingItem`s: pin real items only; when a section heading is topmost, keep showing the last real item above it.
- No live-stanza highlight (which pill is on screen). Possible follow-up.
- No change to the data model, undo recording or slide generation.
- Must not move or restyle the real header (no regression of the existing card, flash overlay, scroll-to-item).

## Approaches considered

- **A. Overlay copy of the header (chosen).** Extract header + `ItemInfo` into one control; a second instance sits above the `ScrollViewer`, bound to the topmost real item, visible only when that item's real header is scrolled above the viewport top. Scroll code and item template stay mostly untouched. Cost: two live views over one item.
- B. Translate the real header on scroll (true sticky). Rejected: later items paint over it, clipping/hit-testing outside the container, invasive change to the shared item template.

## Design

1. Extract the Fallback template's header `Grid` (icon, `TextBoxToggleButton` title, `ItemEditDockRoot`, flash overlay) plus `<item:ItemInfo>` into a new `ItemHeaderView` UserControl (Core/Views). `ItemSlidesView` uses it in place of the inline XAML, so card and pin cannot drift.
2. `PlaylistSlidesView.axaml`: wrap the `CustomScrollViewer` in a `Grid`; add an overlay `ItemHeaderView` (top-aligned, opaque background, bottom border/shadow, `IsVisible` driven from code-behind). `DataContext` = pinned item.
3. `PlaylistSlidesView.axaml.cs`: in the existing offset subscription, compute the pinned index = topmost realized item whose container top is at or above the offset, walking back past `SectionHeadingItem`s to the last real item. Pin is visible when offset > that container's top + its header height (real header out of view) and the item exists. Update on item add/remove/reorder and thumbnail-size changes (same triggers that already re-run spy-scroll).
4. Scroll maths: the overlay covers the top of the viewport. `BringDescendantIntoView` subtracts the pin's height (`PinReserve`). `NavigateToItem` is left alone: the push-up (`PinnedHeaderResolver.Resolve` -> `OffsetY`) keeps the target's header clear instead.
5. Ignore the pin while `_isScrollAnimating` for selection flicker purposes only if the existing flag already does (spy-scroll early-returns there); the pin itself should still update on the final frame.

## Constraints and risks

- Two live views over one item: title `TextBoxToggleButton` editing state, `ItemEditDockRoot` buttons, flyouts and `StanzaDragControlBehavior` must work from either copy. Flyouts/menus opened from the pin need a real click-through (CLAUDE.md popup trap: `TopLevel.GetTopLevel` does not cross a Popup).
- `ItemHeaderView` bindings: `ItemSlidesView` is `x:CompileBindings="False"`; keep the extracted control consistent.
- Pin height varies by item type (PPT/PDF status views are taller than the pill row); cap or let it size naturally, builder's call.
- The flash overlay (`ItemSlidesView.Flash()`) finds `.flash-overlay` inside the card; the pinned copy must not break that lookup.

## Tests

- Headless UI test (`HandsLiftedApp.UiTests`): playlist with several songs, scroll past song 1's header, assert the pin is visible and shows song 1's title and pills; scroll back, assert hidden; section heading topmost keeps the previous real item pinned; click a pill action in the pin and assert the item's `Arrangement` changed. Screenshot and read it.
- Manual click-through in the live app (devtools): title edit, Edit button, pill drag, insert flyout, context menu Repeat/Remove from the pin.

## Left to the builder

Exact styling (shadow/border), whether the pin animates in, and the pin height cap. The push-up effect (pin slides up as the next item's header arrives) is REQUIRED, not optional: without it a scroll-to-item lands the target's header under the previous item's pin.
