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

## Next

- M2: modules 2 (C# fundamentals) and 3 (OOP and SOLID).
