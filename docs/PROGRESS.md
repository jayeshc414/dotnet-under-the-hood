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

## Next

- M3: modules 4 (generics, collections and LINQ) and 5 (memory and GC).
