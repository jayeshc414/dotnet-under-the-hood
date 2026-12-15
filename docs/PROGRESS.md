# Under the Hood .NET — progress

## M1 — skeleton, lesson player, module 1 (done)

- Blazor WebAssembly (.NET 9) static site with hash routing (`#/`, `#/module/{id}`, `#/{lesson}/{step}`, `#/{lesson}/recap`, `#/search?q=`, `#/glossary`, `#/progress`, `#/about`).
- Lesson player: animated SVG diagram that builds up step by step (show/hide/move/relabel, focus, packets flowing along arrows), Next/Back/Replay, clickable step timeline, zoom, arrow-key navigation, in-step questions that gate Next, and a recap with interview answer, highlighted C# sample, traps and a 3–5 question quiz.
- Lessons are JSON files in `src/UnderTheHood/wwwroot/content/lessons`; the outline (all 14 modules, 75 planned lessons) is `content/course.json`.
- Progress in `localStorage` (export/import/reset), light/dark theme, search across lessons, glossary (38 terms), about page.
- Module 1 complete: `clr-basics`, `il-and-jit`, `cts-and-cls`, `assemblies`, `dotnet-versions`.
- Tests: 145 xUnit + bUnit tests, including content validation that checks every lesson's references, bounds and quizzes.
- CI builds, tests and publishes on every push; the default branch deploys to GitHub Pages.

Notes:
- Blazor's `NavigationManager.NavigateTo` does not raise `LocationChanged` for hash-only changes, so the app navigates by setting `location.hash` (`INavigator`).
- .NET 9 reached end of support in November 2026 (STS, 24 months). Moving to .NET 10 LTS is a one-line change in `Directory.Build.props` plus package versions.

## M2 — modules 2 and 3 (done)

- Module 2, C# fundamentals: `value-vs-reference`, `stack-and-heap`, `boxing`, `strings`, `nullable-types`.
- Module 3, OOP and SOLID: `classes-encapsulation`, `interfaces-vs-abstract`, `polymorphism` (method-table slots, `override` vs `new`, devirtualization), `solid-srp-ocp`, `solid-lsp`, `solid-isp-dip`.
- Every lesson's C# sample is now compiled with Roslyn in the tests, so samples can't drift into code that doesn't build (`codeStandalone: false` opts out for fragments).
- Glossary: 67 terms. Tests: 205.

## Restyle (between M2 and M3)

- Calm, paper-like look: warm cream pages, muted ink and tones, serif headings, generous spacing, and a matching warm dark mode.
- Diagrams are flat with thin strokes and soft fills; outlines are slightly irregular paths (`Services/Sketch.cs`, seeded by element id) with a faint second pencil line, so they look hand-drawn without an SVG filter.
- On each step, newly shown parts fade and slide in one after another, and arrows draw themselves along their path (an SVG mask whose stroke grows from start to end, so dashed arrows draw too). Moving parts glide to their new position.
- Replay rewinds instantly to the previous step and plays the current step again. Everything respects `prefers-reduced-motion`.
- Lesson layout: the diagram leads at full width with the step text underneath like a page, without boxes; the recap reads as one column with hairline separators.
- Screenshots in `docs/screenshots` were retaken.

## Redesign brief (D1–D15)

Jayesh's 16-part design brief, with his own colour palette in place of the brief's hex values.

- **D1 design tokens (done):** `wwwroot/css/tokens.css` loads first and is the only file with colour values (a test fails on any hex colour elsewhere). It has light and dark blocks, the type, layout, shape, hard-shadow and motion tokens, and aliases for the older variable names. The fonts are self-hosted OFL `.woff2` files in `wwwroot/fonts` (Inter 400–700, Source Serif 4 700, JetBrains Mono 400/700) with their licences, using `font-display: swap`, and Inter 400/600 are preloaded. Contrast tests check body, muted and subtle text, links, and ink on the green "go" fill at 4.5:1 or better in both themes. `theme-color` follows the page colour.
- **D2 app shell (done):** on screens 1100 px and wider, a lesson step fills the viewport under the 46 px header with three columns: the course tree (`CourseNav`), a centre card (breadcrumb, title, diagram, timeline) and a right column (step card, controls, "You'll learn" checklist). The centre and right columns scroll on their own and the page itself doesn't scroll. Measured at 1440×900: 0–214, 226–1106 and 1118–1428 px. Below 1100 px everything stacks in one column. Each module has its own folder colour token.
- **D3 header controls (done):** the header is surface-coloured with a hairline underneath. The logo lockup has a 27 px tile in the .NET purple and an Inter 700 18 px wordmark. The nav pills are centred, with the active one in "go" with an ink border and hard chip shadow, and the 32 px outlined controls sit on the right. The theme toggle shows a moon in light mode and a sun in dark, with matching `aria-label`s, is saved in `uth.theme`, defaults to the OS setting, and is applied by an inline script before Blazor boots (checked: `data-theme` is already set at DOMContentLoaded). Every control shows a 1 px focus ring.
- **D4 course sidebar and drawer (done):** the left column lists all 14 modules as folders in their own colours, with done/total counts. Only the current lesson's module starts open, the current lesson is highlighted in "go" with `aria-current="page"`, finished lessons get a check, and planned lessons are plain text. A Progress card sits at the bottom of the column and opens a per-module breakdown. Below 1100 px a hamburger opens the same tree in a 330 px drawer with the nav pills, a scrim and a close button. The drawer is a modal dialog: it traps focus, Escape or the scrim closes it, focus goes back to the hamburger, and choosing a lesson closes it. Checked in Playwright at 820 px. Progress is still stored under `uth.progress.v1` so nobody loses their progress.
- **D5 lesson header (done):** the breadcrumb ("01. The .NET platform / Lesson 1 of 5") is Inter 600 12 px in the accent ink. The title is Source Serif 4 700 at 32 px. Three 24 px pill chips sit to its right and wrap underneath below 600 px: time (clock), level and step count, each with its own fill, a 35% ink border and a 1 px hard shadow. Under them are the lesson summary as a 14 px muted lede and a "Course outline ↓" link. That link scrolls to and focuses the current lesson in the sidebar (`#curriculum`), or opens the course drawer on narrower screens, until D14 adds the curriculum grid below the fold. The title stays an `h1` because it is the page's main heading.
- **D6 stage frame (done):** the diagram sits on a rounded stage panel with two grids: a CSS dot grid on the panel, and an isometric 30° line grid at 6% ink inside the SVG, so it scales and zooms with the scene. Metric cards in the top left come from an optional `metrics` list on each step (label, value, an optional `risk`/`ok`/`warn` tone bar and icon). They carry forward until a later step sets new ones, and Boxing and Dictionary internals have them so far. The toolbar in the top right has "Zoom in" ↔ "Fit" (`aria-pressed`, 160%), "Replay" (moved here from the step controls) and "Pause" ↔ "Play", which freezes CSS and SVG animations. Below 1100 px the tools are icon-only at the bottom right, with a "Show the diagram full screen" button. The legend row combines the lesson's optional `legend` with entries for the connector styles the diagram actually uses (solid, dashed, moving dot). Measured: the diagram keeps the same aspect ratio at 1440 and 500 px.
- **D7 scene rendering (done):** every diagram now renders into one `<svg viewBox="0 0 1000 620" role="img">`, labelled "{Lesson} — {Step}" and described by a list of what is shown. A `Camera` record fits the lesson's own coordinates into the stage, uniformly scaled and centred, so lesson JSON keeps its coordinates. Each step is turned into a `SceneState` record (areas, links, nodes, tags, metrics, callout, camera), drawn as `g.camera > g.grid` (isometric grid plus zones), `g.links`, `g.nodes`, `g.tags` and `g.callouts`. Chips are now tags: JetBrains Mono 700 12px text in a `rx=8` rect with a 1.5px ink stroke over a 2px hard-offset ink rect, and long labels squeeze with `textLength` instead of overflowing. Isometric 30° sprites are defined once as `<symbol>`s and placed with `<use>` on an element's corner, each with a soft blurred ground shadow. The sprites are built in C# from one block helper: CLR, JIT, heap (generations), stack frames, thread pool, GC, Kestrel and request. An element opts in with `"sprite"`, and the content tests reject unknown names. Focused nodes show a dashed footprint. Callouts have a layer but no content yet.

## Next

- M3: modules 4 (generics, collections and LINQ) and 5 (memory and GC).
