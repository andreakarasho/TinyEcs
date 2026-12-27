# TaffySharp

> Vendored from https://github.com/HanJaeJoon/TaffySharp at commit 36c4372 (0.3.0, 2026-12-24) with the two commits
> of https://github.com/HanJaeJoon/TaffySharp/pull/1 on top (3ba7f28): `src/TaffySharp`, its tests and their
> converter. The library targets net9.0/net10.0 only and the tests net10.0.

[![NuGet](https://img.shields.io/nuget/v/TaffySharp)](https://www.nuget.org/packages/TaffySharp)
[![NuGet Downloads](https://img.shields.io/nuget/dt/TaffySharp)](https://www.nuget.org/packages/TaffySharp)
[![Build](https://github.com/HanJaeJoon/TaffySharp/actions/workflows/nuget-publish.yml/badge.svg)](https://github.com/HanJaeJoon/TaffySharp/actions/workflows/nuget-publish.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

TaffySharp is a UI layout engine implementing CSS Flexbox, CSS Grid and block layout (with floats).
It is a pure C# port of [taffy](https://github.com/DioxusLabs/taffy) (Rust, MIT), ported from
[v0.15.1](https://github.com/DioxusLabs/taffy/tree/v0.15.1) (commit `0064bd5`), with the layout bug fixes of taffy 0.16.0 to 0.17.0 applied. The port is released under the MIT license.

[Chorizite/TaffySharp](https://github.com/Chorizite/TaffySharp) on GitHub is a native binding to the Rust library;
this project is an unrelated, fully managed port with no native dependency.

Targets `netstandard2.0`, `netstandard2.1`, `net8.0`, and `net10.0`, so it can be used from .NET Framework 4.6.2+, .NET Core 2.0+, .NET 5+, Unity 2021.2+, and Mono.

## Installation

``` bash
dotnet add package TaffySharp
```

## Usage

``` c#
using TaffySharp;

TaffyTree tree = new();

NodeId child = tree.NewLeaf(new Style
{
    Size = new Size<Dimension>(Dimension.Percent(0.5f), Dimension.Auto),
});

NodeId root = tree.NewWithChildren(new Style
{
    Display = Display.Flex,
    Size = new Size<Dimension>(Dimension.Length(100f), Dimension.Length(100f)),
    JustifyContent = AlignContent.Center,
}, child);

tree.ComputeLayout(root, new Size<AvailableSpace>(AvailableSpace.Definite(100f), AvailableSpace.Definite(100f)));

Layout layout = tree.Layout(child); // Location = (25, 0), Size = 50 x 100
```

Leaves with intrinsic content (text, images) get a node context and a measure function:

``` c#
TaffyTree<string> tree = new();
NodeId text = tree.NewLeafWithContext(new Style(), "Hello");
tree.ComputeLayoutWithMeasure(text, Size.MaxContent, (inputs, node, context, style) =>
    Compute.ComputeLeafLayout(inputs, style, (_, _) => 0f, (known, available) =>
        new Size<float>(known.Width ?? context!.Length * 8f, known.Height ?? 16f)));
```

The API mirrors taffy's: `Style` has the same properties (in PascalCase), percentages are fractions (`0.5f` is 50%),
and the low-level `Compute.*` functions and tree interfaces let you run the algorithms on your own tree type.
Not ported: serde support.

`Rect.FromLength`/`FromPercent` and `Size.FromLengths`/`FromPercent` build `Dimension` values (for `Size`, `MinSize`,
`MaxSize`). The other length types have their own helpers: `Rect.LengthPercentageFromLength` for `Padding` and `Border`,
`Rect.LengthPercentageAutoFromLength` for `Margin` and `Inset`, `Size.LengthPercentageFromLengths` for `Gap`
(plus the `...FromPercent` variants).

### Parsing CSS values

`Css` builds style values from CSS text, like taffy's `parse` feature:

``` c#
NodeId item = tree.NewLeaf(new Style
{
    GridColumn = new Line<GridPlacement>(Css.Parse<GridPlacement>("main"), Css.Parse<GridPlacement>("span 2")),
});

NodeId grid = tree.NewWithChildren(new Style
{
    Display = Css.Parse<Display>("grid"),
    Size = new Size<Dimension>(Css.Parse<Dimension>("300px"), Css.Parse<Dimension>("auto")),
    GridTemplateColumns = Css.ParseGridTemplate("[side] 100px [main] repeat(2, 1fr)", out List<List<string>> columnNames),
    GridTemplateColumnNames = columnNames,
    GridAutoRows = Css.ParseGridAutoTracks("40px"),
}, item);
```

`Css.Parse<T>` throws `CssParseException` (a `FormatException`) for text that is not a value of the type, and
`Css.TryParse<T>` returns `false`. It parses one value at a time, not declarations or stylesheets, and the grammar is
taffy's, which is narrower than CSS:

- Lengths need the unit `px`: `"10px"` and `"50%"` parse, `"0"` and `"1em"` do not. There is no `calc()`.
- `px`, `fr`, the length and track keywords (`auto`, `min-content`, `auto-fill`, ...) and `fit-content()` must be
  lowercase. The keywords of the enum types, the alignment types and `GridPlacement`, and `minmax()` and `repeat()`,
  are matched without regard to case.
- `AlignItems` also parses `justify-items`, `align-self` and `justify-self`, and `AlignContent` also parses
  `justify-content`. `auto` is not a value of either: leave the property `null`.
- `Css.Parse<AvailableSpace>` takes a number, `min-content` or `max-content`. A unit is allowed and ignored
  (`"100"`, `"100px"` and `"100vh"` are all 100).
- Each type has only taffy's keywords: `TextAlign` has no `left` or `center`, `Overflow` has no `auto`, and `none`
  is not a size (`max-width: none` is `Dimension.Auto`). Shorthands (`margin: 10px auto`, `grid-column: 2 / span 2`)
  are yours to split.
- Values are not checked beyond the grammar: negative lengths parse everywhere but in track sizes, and a number too
  large for a `float` (`"1e39px"`) becomes infinite, which makes layout return infinite or NaN positions. Check the
  values of text you do not trust.

### Things to know

- **Styles are stored by reference.** `NewLeaf`, `NewWithChildren` and `SetStyle` keep the `Style` instance you pass.
  Use one instance per node (or `style.Clone()`): two nodes sharing an instance both change when it is mutated, but
  only the node you pass to `MarkDirty` is re-laid out. To change a style in place, mutate `tree.Style(node)` and call
  `tree.MarkDirty(node)`, or pass a new instance to `SetStyle`.
- **`Position` defaults to `Static`,** as in CSS (older taffy versions defaulted to relative). An absolute box is
  positioned against its containing block, the nearest ancestor with a non-static `Position` (or the root), and its
  `Layout.Location` is relative to that ancestor, not to its parent. A renderer that sums parent offsets must use
  `tree.HoistedChildren(node)`, which lists the out-of-flow boxes each containing block positioned.
- **The layout cache does not know about floats** (as in taffy). A `TaffyTree` therefore lays out the boxes that share
  floats with their siblings again in every `ComputeLayout`. In a tree of your own that uses `ComputeCachedLayout`,
  a box beside a changed float keeps its old position and width until you clear its cache and those of its ancestors.
- **Floats in a custom tree.** A node of your own tree gets the `BlockContext` of its block formatting context in
  `ILayoutBlockContainer.ComputeBlockChildLayout`. It places floats with `PlaceFloatedBox` and finds the space for
  each line beside the floats with `FindContentSlot`; the remarks on `BlockContext` have the details. A `TaffyTree`
  measure function does not get the context, so text measured there does not wrap around floats.
- **Nesting depth is limited by the thread's stack.** Layout is recursive and uses about 8 KB of stack per nesting
  level, so a 1 MB thread handles roughly 100-120 levels. A deeper tree overflows the stack, which terminates the
  process. Lay out deep trees (generated UIs, nested comment threads, tree views) on a thread with a larger stack:

  ``` c#
  Thread thread = new(() => tree.ComputeLayout(root, Size.MaxContent), 16 * 1024 * 1024);
  thread.Start();
  thread.Join();
  ```

## Credits

Algorithm and original implementation: [taffy](https://github.com/DioxusLabs/taffy) by the Taffy Authors and Visly Inc. (MIT).
The conformance tests in `tests/TaffySharp.Tests/Generated` are converted from taffy's Chrome-generated XML fixtures
by `tests/tools/convert_generated.py`.
