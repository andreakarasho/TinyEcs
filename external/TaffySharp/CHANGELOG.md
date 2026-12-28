# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- `Style.CopyFrom` makes a style equal to another one without allocating.
- `Compute.ComputeCachedLayout` and `AvailableSpace.MapDefiniteValue` have overloads that take a state, so that a
  static lambda can be passed.

### Changed

- Laying a tree out again allocates far less: flex items, lines and candidate lists are kept per thread and used again,
  and the algorithms pass no closures. A flex tree with one changed leaf allocates nothing.

### Fixed

These differ from taffy, whose cache has the same limits. A `TaffyTree` that is changed now lays out as a new tree with
the same styles does:

- Boxes beside a changed float move, and floats in a block that did not change still count for the boxes after it.
  `MarkDirty` is not needed for them any more.
- The cache compares the height of the parent too, not only its width.
- A node whose measurement was not cached still marks its ancestors as dirty.
- A node whose children were laid out while it was only measured (floats, baselines) is laid out again.
- A container that was a grid no longer places absolute boxes by its old tracks.
- A containing block smaller than its own border counts as 0 for the boxes in it, not as a negative size.

## [0.3.0] - 2026-12-24

### Added

- `Css`, a port of taffy's `parse` feature: `Css.Parse<T>` and `Css.TryParse<T>` build a style value from its CSS
  text (`Dimension`, `LengthPercentage`, `LengthPercentageAuto`, `AvailableSpace`, the keyword enums, `AlignItems`,
  `AlignContent`, `Contain`, `GridAutoFlow`, `GridPlacement` and the track sizing types), and `Css.ParseGridTemplate`
  and `Css.ParseGridAutoTracks` (with `TryParse...` forms) build track lists and their line names. Invalid text
  throws `CssParseException`, a `FormatException`. The grammar follows taffy's `main` branch, including the
  validation fixes made after 0.17.0 (#1526, #1527, #1528). The tokenizer is written from CSS Syntax Level 3; the
  `cssparser` crate taffy uses is not ported.
- The float layout API that taffy 0.16.0 and 0.17.0 made public, for custom trees that place floats or lay out
  content around them: `FloatInsets`, `FloatMark`, `BfcSlot.Height`, `PlacedFloatedBox.Id`,
  `FloatDirection.Opposite`, `FloatContext.Clone`, `BlockContext.FloatMark`/`FloatsPlacedSince`, and overloads that
  take a float id, the height the content needs beside the floats, and `FloatInsets` in place of `float[]`:
  `PlaceFloatedBox`, `FindContentSlot` and `FindBfcSlot` on `BlockContext` and `FloatContext`, `SubContext` and
  `ApplyContentBoxInset` on `BlockContext`. The 0.1.0 overloads stay.
- Package icon.

### Fixed

- `ToString()` of `Dimension`, `LengthPercentage`, `LengthPercentageAuto` and the track sizing types no longer
  depends on the current culture (`1,5px` under `de-DE`).

## [0.2.0] - 2026-12-22

Layout bug fixes ported from taffy 0.16.0, 0.16.1 and 0.17.0 (the pull request numbers are upstream's). New upstream
features (Grid Lanes, reversed scroll origins, `CalcHandle`) are not part of this release.

### Changed

- `Resolve.ResolveOrZero` for `LengthPercentage` and `LengthPercentageAuto` resolves a `calc()` value against an
  indefinite basis as if the basis were zero, keeping its absolute part instead of returning 0. Margin, padding and
  gap `calc()` values are affected (#1455).
- `ContentSlot.Height` returned by `FindContentSlot` is how far down the slot's width stays valid; it used to be
  always infinite (#1386).
- `GridTemplateComponent.Equals` compares `repeat()` components by value, as upstream does, instead of by reference.

### Fixed

- Flexbox: fall back to `flex-start` rather than `start` when overflowing lines or items are aligned with
  `align-content: stretch`/`normal` or `justify-content: stretch`, fixing `wrap-reverse` and reversed directions (#1363).
- Flexbox: treat flex item widths as definite so percentage widths inside them resolve (#1437), and don't resolve
  percentage heights against an indefinite cross size in a row container (#1440).
- Flexbox: return the same container size when measuring as when performing the full layout (#1446).
- Flexbox: don't give a `flex-grow: 0` item a positive contribution to the container's max-content size, and clamp
  contributions by min/max main sizes (#1459).
- Flexbox: measure wrapped stretch items against the definite cross space (#1454) and don't clamp the stretched cross
  size by min/max sizes transferred through `aspect-ratio` (#1458).
- Flexbox: don't subtract the gap twice when flex factors sum to less than one (#1466).
- Grid: leave room for an item's margins and baseline shim when clamping its content-based minimum size to the fixed
  max track sizes it spans (#1362).
- Grid and absolute positioning: don't resolve percentage heights inside grid items or absolutely positioned boxes
  whose height is measured from their content (#1438, #1439).
- Grid: keep document order for containers with more than 65,535 children (#1506).
- Leaf layout: return the same `aspect-ratio` sizing in size-only and full layout (#1447).
- Block: don't add the margins of leading children that collapse through a block to its height when it has a bottom
  but no top padding or border (#1397).
- Block: resolve percentage `width` and `max-width` against zero in the min-content contribution of compressible
  replaced children (#1401).
- Block/float: include the bottom padding and border of a block formatting context root below the floats it
  contains (#1384).
- Block/float: make a block formatting context root avoid floats beside its whole laid-out height, and move an
  `auto`-width one below a float when its padding and border don't fit beside it (#1385, #1396, #1417).
- Block/float: make zero-height floats affect content and block formatting context roots that cross them (#1387), and
  ignore floats whose margin box has zero or negative width (#1496).
- Block/float: place content after the last float segment below all floats (#1484), and place floats and block
  formatting context roots with `clear` directly below the float they clear rather than one segment lower (#1492, #1494).
- Block/float: make block-level replaced elements avoid floats, and check the laid-out width of tables and replaced
  boxes when fitting them beside floats (#1457, #1495).
- Block/float: don't let a negative margin opposite a float widen a block formatting context root beside it (#1497).
- Block/float: don't wrap floats early or overlap them when their containing block extends beyond its block formatting
  context (#1510).
- `TaffyTree.SetChildren`, `NewWithChildren` and `AddChild` validate their node ids (and a null `children` array) before
  changing the tree; a stale id or null used to throw half-way and leave detached children, a leaked node or a stale
  parent behind.
- `TaffyTree.ReplaceChildAtIndex` with the child that is already at that index no longer clears its parent.
- `TaffyTree.ComputeLayoutWithMeasure` throws `ArgumentNullException` for a null measure function, and
  `InsertChildAtIndex` reports a negative index as `childIndex` before touching the tree.
- A `NodeId` with an index of 2^31 or more throws `KeyNotFoundException` like any other unknown id, not
  `ArgumentOutOfRangeException`.

## [0.1.0] - 2026-11-01

### Added

- Initial C# port of [taffy](https://github.com/DioxusLabs/taffy) v0.15.1: `TaffyTree` with Flexbox
  (including `flex-wrap: balance`), CSS Grid (named lines and areas, auto-placement, `repeat()`, `minmax()`,
  `fit-content()`), block layout with margin collapsing and floats, absolute/fixed positioning, rounding,
  layout caching, scrollable overflow and detailed grid info, plus the low-level `Compute.*` functions
  for custom trees.
- `TaffyTree.NewLeaf`, `NewLeafWithContext`, `NewWithChildren` and `SetStyle` throw `ArgumentNullException`
  for a null `Style` instead of failing later inside `ComputeLayout`.
- `Rect.LengthPercentageFromLength`/`FromPercent`, `Rect.LengthPercentageAutoFromLength`/`FromPercent` and
  `Size.LengthPercentageFromLengths`/`FromPercent` helpers for `Padding`, `Border`, `Margin`, `Inset` and `Gap`
  (the existing `Rect.FromLength` and `Size.FromLengths` only build `Dimension` values).
- README and XML docs: the nesting depth limit (about 8 KB of stack per level), the `Position.Static` default and
  containing-block-relative locations of out-of-flow boxes, and that `Style` instances are stored by reference.

### Changed

- `TaffyTree` parameter names: `NewLeaf`, `NewLeafWithContext` and `NewWithChildren` take `style` (was `layout`),
  `SetNodeContext` takes `context` (was `measure`).

[Unreleased]: https://github.com/HanJaeJoon/TaffySharp/compare/v0.3.0...HEAD
[0.3.0]: https://github.com/HanJaeJoon/TaffySharp/compare/v0.2.0...v0.3.0
[0.2.0]: https://github.com/HanJaeJoon/TaffySharp/compare/v0.1.0...v0.2.0
[0.1.0]: https://github.com/HanJaeJoon/TaffySharp/releases/tag/v0.1.0
