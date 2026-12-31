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
- **D6 stage frame (done):** the diagram sits on a rounded stage panel with two grids: a CSS dot grid on the panel, and an isometric 30° line grid at 6% ink inside the SVG, so it scales and zooms with the scene. Metric cards in the top left come from an optional `metrics` list on each step (label, value, an optional `risk`/`ok`/`warn` tone bar and icon). Each step shows only its own metrics (until December 2026 they carried forward to steps that set none, which showed stale numbers), and Boxing and Dictionary internals have them so far. The toolbar in the top right has "Zoom in" ↔ "Fit" (`aria-pressed`; since D8 a 1.6× camera zoom), "Replay" (moved here from the step controls) and "Pause" ↔ "Play", which freezes CSS and SVG animations. Below 1100 px the tools are icon-only at the bottom right, with a "Show the diagram full screen" button. The legend row combines the lesson's optional `legend` with entries for the connector styles the diagram actually uses (solid, dashed, moving dot). Measured: the diagram keeps the same aspect ratio at 1440 and 500 px.
- **D7 scene rendering (done):** every diagram now renders into one `<svg viewBox="0 0 1000 620" role="img">`, labelled "{Lesson} — {Step}" and described by a list of what is shown. A `Camera` record fits the lesson's own coordinates into the stage, uniformly scaled and centred, so lesson JSON keeps its coordinates. Each step is turned into a `SceneState` record (areas, links, nodes, tags, metrics, callout, camera), drawn as `g.camera > g.grid` (isometric grid plus zones), `g.links`, `g.nodes`, `g.tags` and `g.callouts`. Chips are now tags: JetBrains Mono 700 12px text in a `rx=8` rect with a 1.5px ink stroke over a 2px hard-offset ink rect, and long labels squeeze with `textLength` instead of overflowing. Isometric 30° sprites are defined once as `<symbol>`s and placed with `<use>` on an element's corner, each with a soft blurred ground shadow. The sprites are built in C# from one block helper: CLR, JIT, heap (generations), stack frames, thread pool, GC, Kestrel and request. An element opts in with `"sprite"`, and the content tests reject unknown names. Focused nodes show a dashed footprint. Callouts have a layer but no content yet.
- **D8 motion system (core done):** `wwwroot/js/stage.js` is an ES module loaded through `IJSObjectReference`. A C# `StagePlayer` diffs the old and new `SceneState` into exits, moves, enters (z-order: areas, nodes, tags, then links) and changed metrics. Only opacity, translate and scale are animated, with the Web Animations API. M1/M2: nodes enter 90 ms apart (fade, lift 14 px, scale .92→1, spring), tags follow 80 ms later, and links draw after both ends (420 ms). Removed parts fade and shrink to .94 over 240 ms, and moves use `--d-move` with `--ease-in-out`. M4: changed metrics flash a ring and scramble their number for 900 ms before settling. M5: step text slides in 6 px over 220 ms. Pause/Play pauses every animation and the SVG packets, is saved in `localStorage("uth.paused")` and kept across lessons, and while paused new content appears in its final state. Reduced motion swaps the movement for a 150 ms fade and hides packets. Checked in Playwright: frames at 0/150/400/900/1500 ms, everything paused, pause restored after a reload, no movement under reduced motion. Follow-ups (done): M3 tokens start 0–1200 ms late (stable per arrow) and stay hidden until they start. M7 "Zoom in" now scales the camera 1.6× around the step's focus (the focused parts, else everything shown), with a CSS transform transition over `--d-camera`, and "Fit" goes back. M9 checklist boxes fill and their tick draws over 220 ms. M10 sprites bob gently on 1.2–2 s loops, pause with everything else and stop under reduced motion. M8 timeline motion shipped with D10. M6 comes with the first lesson callouts.
- **D9 step panel (done):** the right-column card has an eyebrow row ("STEP n / N" and a SETUP / INSIGHT / RECAP pill), a 24px Source Serif title, and a case study on step 1 when the lesson has one (`caseStudy`: title, question, answer behind a native `<details>`). Below the body text comes a "What changed" list generated from the scene diff: new parts by label, then relabelled or recoloured parts. Then an optional "Key idea" callout (`keyIdea` per step), and the nav pinned to the card bottom: Back (secondary, disabled on step 1) and "Next: {short title of the next step}". Steps can set `kind`, otherwise it is setup for the first, recap for the last and insight in between. On the last step, Next reads "Next: Recap and quiz", because the recap and quiz stay part of every lesson, and an "Up next" link names the next lesson. The keycap hints (← → R Space) are backed by working keys now: R replays, and Space pauses unless a button, link or disclosure has focus. A visually hidden status line announces "Step n of N: Title". Boxing and CLR basics have case studies and key ideas so far.
- **D10 timeline (done):** an "IN THIS LESSON" card under the stage, with "Step n of N" on the right and a row of evenly spaced 24px numbered dots joined by a hairline, plus a final recap dot. Each dot is a `<button>` with `aria-label="Step n: Title"` and `aria-current="step"`; question steps keep a small "?" badge. Two-word labels sit under the dots, the current one in bold, and below 820px only the current dot keeps its label. M8: the current dot fills with "go" over 200ms, and visited segments fill with ink from the left (`scaleX 0→1`, 300ms). Forward jumps past an unanswered question are still gated.
- **D11 keyboard, routing and accessibility (done):** a whole lesson can be done by keyboard. ←/→ move between steps, R replays and Space pauses (except on a focused button, link or disclosure) through one JS listener calling a `[JSInvokable]` method, and Escape anywhere closes the course drawer or an open progress breakdown. Every step change pushes a hash route, so browser back/forward moves between steps, and reloading `#/clr-basics/5` opens step 5. The current lesson and step are remembered in `localStorage("uth.last")`, and opening the site with no hash reopens them, while the Home link (`#/`) still shows the home page. A visually hidden status line announces "Step n of N: Title". axe-core 4 found **no serious or critical issues** on home, a lesson step, a recap, glossary, a module, progress and search, in light and dark. Fixing it meant darker light-theme text tokens: `--ink-subtle` and the code number and comment colours, plus new `--warn-ink` and `--risk-ink` for amber and red text. All of these are now in the contrast tests. Also fixed: planned module cards faded their badges with opacity (now a flat muted fill), search results skipped a heading level, and the skip link's href.
- **D12 responsive (done):** at 1100px and wider, the three-column shell. From 700 to 1099px, one column (header block, stage capped at about 60vh, timeline, step card, checklist) with the drawer for the course, icon-only stage tools at the bottom right, and a fixed bottom step nav: Back 88px, Next fills the rest, on `--surface` with a top hairline, 10px padding plus the safe-area inset. Keyboard hints are hidden. Below 700px the chips wrap under the title, the header keeps only the hamburger, logo and theme toggle (search moves to the drawer), the legend becomes one scrolling row, and the stage sticks under the header while the step text scrolls beneath it, capped at 42vh on screens under 760px tall. Full screen is now a fixed overlay at every size, not the Fullscreen API. It has metrics top left, icon tools top right ("Exit full screen"), a bottom bar "← · STEP n / N · Title · →", Escape to leave, and a 2.5s "Turn sideways for a bigger view" toast in portrait. Orientation is never locked. Checked at 1440×900, 1024×768, 820×992, 390×844 and 360×740: no horizontal scroll, Next 10px above the bottom edge on all sizes below 1100px, and the sticky stage never overlaps the nav.
- **D13 dark pass (done):** every component reads its colours from tokens, and the test that rejects hex colours outside `tokens.css` still passes. New tokens: `--shadow-ink` (ink in light, 60% ink in dark) and `--sh-chip-1`, which every remaining hard shadow now uses, including the tags' offset rect, the chips, the kind pill and the timeline dot, so nothing glows in dark. Also `--grid-ink` (6% light, 8% dark) for the isometric stage grid. In dark, neutral tags use `--surface` with light outlines, sprite faces keep their hue with light ink outlines, and role fills use the dark tone values. axe-core found no serious or critical issues on 9 pages in dark mode. Screenshots: `d13-step-light.png`, `d13-step-dark.png` and `d13-side-by-side.png`.
- **D14 below the fold, footer and static pages (done):** a shared `CurriculumSection` sits below every lesson step and on the home page. It is `#curriculum`, the target of "Course outline ↓", which now scrolls there and focuses the current lesson. It has an eyebrow ("14 modules · 75 lessons"), a serif heading and intro, then module cards in 3/2/1 columns (`--surface-3`, hairline, radius 14, padding 20). Each card has the module number and level in 12px 700 accent ink, an Inter 700 18px title, a 14px muted description, a done count, and lesson links in 13px 600 `--link` separated by hairlines (planned lessons in plain muted text). After the cards come "How to study with it" and an FAQ of five native `<details>` with H3 summaries, hairline dividers and a ▶ marker that turns 90° over 150ms. The footer, now shown on lesson pages too, links About, Glossary, Your progress, GitHub and "Report a mistake" (GitHub issues), underlined in `--link`. The About page has the static-page hero card (radius 20, padding 40, `--surface-3` with a soft `--go` radial at 35% in the bottom right, serif H1 at 44px, sans lede, "Course outline" link) and a 700px column of H2 sections, and its Controls section now covers R, Space, Esc, Zoom/Fit, Pause and full screen. axe-core found nothing serious on lesson, About or home in either theme, and there is no horizontal scroll at 360px. On wide screens the lesson page now scrolls past the three-column shell to the curriculum.
- **D15 polish and performance (done, with a performance gap):** publishing now trims the app fully (`TrimMode=full`), drops time-zone data, and relinks `dotnet.native.wasm` with the WebAssembly build tools, which CI installs before publishing. Full trimming broke one JS call that passed an anonymous object to `stage.js`, so the step diff is now a `StagePlay` record serialized by the source-generated JSON context. A smoke test of every page on the trimmed build shows no console errors. The download fell from 2,807 KiB to 2,099 KiB (`dotnet.native.wasm` 1.16 MB → 583 KB gzipped). Lighthouse on a local server that gzips like GitHub Pages: accessibility, best practices and SEO are 100 on home and a lesson. Performance is 46 on a lesson and 47 on home with mobile throttling, and 46 on desktop, against a target of 90. That gap is Blazor WebAssembly start-up: the page paints in 1.2–1.5 s (desktop LCP 0.5 s), but downloading and starting the .NET runtime blocks the main thread for 2–3 s on a throttled phone and about 1.2 s on desktop, and Lighthouse's mobile LCP waits for the rendered lesson. Reaching 90 would need prerendering the pages to static HTML, which is a larger change. The loading screen now shows the site name and tagline while the runtime starts. Also new: a 1200×630 share image (`og.png`, drawn from `tools/visual/share-card.html` with the site's own fonts and tokens and isometric blocks) with Open Graph and Twitter tags; `tools/visual/screens.js`, which takes 70 screenshots (7 pages × 5 sizes × 2 themes) and fails on page errors or sideways scrolling (see README, "Visual checks"). Its first run found the recap scrolling sideways below 852px because its code block widened the grid column; fixed with `minmax(0, 1fr)`.

## Module 4 complete

- **IEnumerable vs IQueryable (done):** the last Module 4 lesson, in the redesigned format, so modules 1–4 are complete (21 of 75 lessons). Seven steps (setup, five insights, recap) on one diagram of "Your process" and "Database": `Queryable.Where` wrapping the `DbSet`, the lambda as an expression tree (`o => …`, `GreaterThan`, `o.Total`, `100`), the EF Core provider sending one SQL command, and only the 1,200 matching rows coming back. Then the same `Where` on a `DbSet` typed `IEnumerable<Order>`, which binds to `Enumerable.Where`, sends `SELECT * FROM Orders` and filters a million rows in memory, then `AsEnumerable()` as the deliberate switch point and EF Core's "could not be translated" exception. Metrics track rows sent to the app (0 → 1,200 → 1,000,000) and where the filter runs. It has a legend, a CLR sprite, a key idea, a case study ("The repository that downloads the whole table"), three in-lesson questions, an interview answer, six traps and a four-question quiz. The EF Core code sample needs a NuGet package, so it is marked `codeStandalone: false`; I compiled it separately against EF Core 9 and checked every behaviour the lesson states with EF Core 9 (SQL Server `ToQueryString()` and SQLite in memory): the SQL for each path, `Count()` on `IEnumerable` loading every row, `Count()` on `IQueryable` becoming `SELECT COUNT(*)`, the untranslatable-method exception, and client methods allowed in the final `Select`. New tests: modules 1–4 are complete, and the lesson's tree step, metrics and case study are in place.

## Module 5 complete: memory and garbage collection

All five lessons are written in the redesigned format, so modules 1–5 are complete (26 of 75 lessons). Each has 7 steps (setup, insights, recap) with stage metrics, a legend, sprites, a key idea, a case study, three or more in-lesson questions, an interview answer, a code sample, six traps and a four-question quiz. Every code sample compiles in the test suite and was also run, and the outputs the lessons quote come from those runs.

- **GC generations:** pointer-bump allocation, the gen 0 budget and thread suspension, marking from roots, compaction and promotion (animated as objects moving into gen 1), the write barrier and card table, background gen 2 GCs, Workstation vs Server GC and DATAS (on by default with Server GC since .NET 9). Case study: a cache whose mid-life entries cause regular full GCs.
- **The large object heap:** the 85,000-byte threshold including the object header (checked: `byte[84_975]` is gen 0 and `byte[84_976]` is the LOH), the LOH as part of gen 2, sweeping rather than compacting, fragmentation, `ArrayPool<T>`, `CompactOnce` and the pinned object heap. Case study: `MemoryStream` growth fragmenting the LOH.
- **Finalizers:** the finalization and f-reachable queues, the single finalizer thread, the extra GC and promotion, no ordering, no finalization at process exit, crashes from exceptions in finalizers, `SuppressFinalize` and `SafeHandle`. Case study: descriptor exhaustion from undisposed wrappers.
- **IDisposable and using:** `using` as try/finally, reverse-order disposal, `await using` and `IAsyncDisposable`, cleanup on exceptions, an idempotent `Dispose` with `ObjectDisposedException.ThrowIf`, and ownership with DI and `HttpClient`. Case study: a SqlClient connection pool running dry.
- **Span<T> and Memory<T>:** views versus copies, span parsing APIs and `MemoryExtensions.Split`, `stackalloc`, the `ref struct` rules (including C# 13 allowing span locals in async methods between awaits, checked by compiling), and `Memory<T>` for async I/O. Case study: a log parser that spends its time in the GC.

Also: 17 glossary terms for modules 4 and 5 (expression tree, `IQueryable<T>`, GC, generations, roots, card table, Server GC, LOH, POH, `ArrayPool<T>`, finalizer, `SafeHandle`, `IDisposable`, `IAsyncDisposable`, `Span<T>`, `Memory<T>`, `ref struct`), a test that module 5 is complete, and the "planned lesson" tests now use module 6. The visual check (`tools/visual/screens.js`) passes on all 70 shots with the new content.

## Fix: diagrams cut off on wide screens

Reported by Jayesh with a screenshot of CLR basics step 8: the bottom of the scene (the CoreCLR box) was cropped, and "Fit" couldn't help because the stage was already at fit. Cause: at 1100px and wider, the lesson's centre column has a fixed height, so the stage was squeezed vertically while the SVG kept sizing itself to the full width, and the overflow was hidden. Measured before the fix at 1440×900: 16px cut off on CLR basics step 8 and 37px on Boxing step 2, and much more on shorter screens such as 1280×720, where the stage was only 367px tall. Now the stage keeps its size there and the SVG is capped to the height left on screen (`max(300px, 100dvh − header − 300px)`), scaling down to fit. Checked across six lessons at nine sizes from 360×740 to 1920×1080: nothing is cropped, the stage fits on screen at every wide size, and Zoom in / Fit still work. `tools/visual/screens.js` now also shoots CLR basics step 8 and fails if any diagram is cropped. That check fails on the old CSS and passes on the new.

## Module 6 complete: async and threading

All five lessons are written in the redesigned format, so modules 1–6 are complete (31 of 75 lessons). Each has 7 steps with stage metrics, a legend, sprites, a key idea, a case study, in-lesson questions, an interview answer, a code sample, traps and a four-question quiz. Every code sample compiles in the test suite and was also run, and the outputs the lessons quote come from those runs.

- **The async state machine:** what the compiler generates, `MoveNext`, the state field, boxing onto the heap at the first incomplete `await`, the continuation on the thread pool, and exceptions stored in the task until the `await`. Case study: an async method that still froze the UI because it did its work before the first `await`.
- **Task vs ValueTask:** allocation on the synchronous path (in our run, 1,000 cache hits cost 81,888 bytes with `Task<decimal>` and 0 with `ValueTask<decimal>`), the await-once rules and `PoolingAsyncValueTaskMethodBuilder`.
- **SynchronizationContext and deadlocks:** how `await` captures the context, how `.Result` on a UI thread deadlocks with the posted continuation, the fixes (async all the way, `ConfigureAwait(false)` in libraries), and why ASP.NET Core doesn't deadlock but still starves the pool. The sample reproduces the deadlock with a one-thread context and shows both fixes.
- **Locks and synchronization:** a measured lost-update race (552,492 of 1,000,000 in our run), `Interlocked`, `lock`/`Monitor`, the .NET 9 `Lock` type (C# 13 compiles `lock` on it to `EnterScope()`, and upcasting it to `object` gives warning CS9216, both checked), `SemaphoreSlim` for async code (CS1996 for `await` in `lock`, checked) and lock ordering.
- **Concurrent collections and channels:** `ConcurrentDictionary`, check-then-act races, `AddOrUpdate`, the `GetOrAdd` trap (the factory ran 8 times for one key in our run; with `Lazy<T>` once), bounded `Channel<T>` back-pressure (never more than 2 queued with capacity 2), and when to use frozen or immutable collections.

Also: 10 glossary terms for module 6, a test that module 6 is complete, and headings now wrap long single words such as "SynchronizationContext" instead of widening the page on phones (the page scrolled sideways by 5px at 390px before). The visual check (`tools/visual/screens.js`) passes on all 80 shots.

## Module 7 complete: delegates, lambdas and reflection

All five lessons are written in the redesigned format, so modules 1–7 are complete (36 of 75 lessons). Each code sample compiles in the test suite and was also run; the numbers the lessons quote come from those runs, and timings are given as ranges across runs.

- **Delegates and events:** delegates as heap objects with a target and a method, immutable invocation lists, the last return value only (`3` from three handlers), a throwing handler stopping the rest, what `event` restricts (CS0070, checked), `?.Invoke`, `-=` with a new lambda removing nothing, and a long-lived publisher keeping a subscriber alive until `-=` (checked with a `WeakReference` across full GCs). Case study: dashboard views leaking through a price feed.
- **Lambdas and closures:** display classes and shared captured variables, `for` (3, 3, 3) vs `foreach` (0, 1, 2), measured allocations (0 B per call non-capturing, 88 B capturing), a closure allocated at method entry even when the lambda never runs (24 B per call vs 0), and `static` lambdas (CS8820, checked). Case study: a hot path allocating because of a lambda in a rare branch.
- **Expression trees:** `Func` vs `Expression<Func>`, the node tree, a 15-line SQL translator, captured variables as closure field reads, building and compiling trees (1,000 `Compile()` calls took 114–178 ms vs about 0.3 ms for 1,000 calls), and the CS0834/CS8072 limits (checked). Case study: a repository taking `Func` and filtering in memory.
- **Reflection:** metadata, `MemberInfo` lookups and `BindingFlags`, reading a private field, .NET 8 `[UnsafeAccessor]`, measured call costs per million calls (direct 10–15 ms and 0 B; `MethodInfo.Invoke` 82–97 ms and 96 B per call; `MethodInvoker` 64 B; cached delegate 12–26 ms and 0 B), and trimming and Native AOT. Case study: a reflection-based mapper at the top of the profile.
- **Attributes:** attributes as metadata, constant-only arguments (CS0182, checked), a new instance per `GetCustomAttribute` read (3 reads, 3 constructor runs), `[AttributeUsage]`, the positional-record target trap (`[property: …]`), compiler-read attributes (`[Conditional]`, `[CallerMemberName]`, `[Obsolete]`), source generators and generic attributes. Case study: a validation attribute lost on a record.

Also: 10 new glossary terms for module 7 (and "Closure" and "Expression tree" now link to the new lessons), a test that module 7 is complete, and the "planned lesson" tests now use module 8.

## Module 8 complete: design patterns

All five lessons are written in the redesigned format, so modules 1–8 are complete (41 of 75 lessons). Each code sample was run, and the numbers the lessons quote come from those runs. The BCL-only samples compile in the test suite; the two that need packages (EF Core with SQLite, and Microsoft.Extensions Hosting/Options) are marked `codeStandalone: false` and were built and run in a scratch project.

- **Creational patterns:** factory method, abstract factory (`DbProviderFactory`), builder (`WebApplication.CreateBuilder`) and singleton. Measured: eight threads created 8 instances of a `??=` singleton in every run, and 1 with `Lazy<T>`. DI's `AddSingleton` as the modern owner. Case study: a config cache loaded several times after each deploy.
- **Structural patterns:** adapter, stacked decorators (5 requests logged, 1 call to the slow source), a lazy proxy, a facade and a composite (gift bundle priced 10), with BCL examples (`Stream` wrappers, `DelegatingHandler`, `File.ReadAllText`). Case study: adding caching, logging and retries without touching the client.
- **Behavioral patterns:** strategy, observer (`IObservable<T>` with disposable subscriptions), command with undo, chain of responsibility (401/429/200, like middleware) and template method (`BackgroundService`). Case study: a 400-line pricing switch.
- **Repository and Unit of Work:** checked with EF Core on in-memory SQLite: a failed `SaveChanges` saved 0 orders, saving inside each repository left 1 order without its payment, and a generic `IEnumerable` `GetAll()` sent SQL with no `WHERE` while `db.Orders.Count(...)` sent `COUNT … WHERE`. When repositories add value, and testing against a relational provider.
- **Options and Mediator:** after a configuration reload `IOptions` still read 10 while `IOptionsMonitor` and `IOptionsSnapshot` read 25 and `OnChange` fired; resolving the snapshot from the root failed scope validation; `ValidateOnStart` rejected a bad value at startup. A small mediator with a logging behaviour, and the lifetime bug we hit (a singleton mediator couldn't resolve a handler needing a scoped service).

Also: 11 glossary terms for module 8, a test that module 8 is complete, and the "planned lesson" tests now use module 9 (which has 7 lessons, so the badge count changed to 7).

## Module 9 complete: ASP.NET Core

All seven lessons are written in the redesigned format, so modules 1–9 are complete (48 of 75 lessons). Every sample runs a real ASP.NET Core app in memory with `Microsoft.AspNetCore.TestHost`, so they are marked `codeStandalone: false`; each was built and run in a scratch project, and the outputs the lessons quote come from those runs.

- **Middleware pipeline:** in/out order, a `/health` branch placed before an API-key check, a 401 short-circuit, the "response has already started" exception from a late header, and conventional middleware constructed once for three requests. Case study: a header added after the response started.
- **Dependency injection lifetimes:** numbered instances across two requests (singleton #1 shared, scoped #2 per request, transient #3 and #4 per resolve), a singleton capturing scoped Cart #5, Development's scope validation rejecting it at `Build()` while Production ran it, and `IServiceScopeFactory` for background work. Case study: one DbContext shared by every request.
- **Routing:** `GetEndpoint()` null before `UseRouting` and set after it, precedence over registration order (`/orders/latest`, `{id:int}`, `{slug}`), a catch-all, a failed constraint giving 404, `AmbiguousMatchException` on the first request to a duplicate route, and `LinkGenerator`. Case study: order numbers that started returning 404.
- **Filters:** five requests logging every filter kind: nesting order across global, controller and action scopes, a 401 from an authorization filter, a resource-filter cache hit skipping the action and result filters, an exception filter handling an action error, and a result-stage exception reaching middleware instead. Case study: errors an exception filter let through.
- **Model binding and validation:** four sources in one request, data-annotation errors and conversion errors in ModelState, the automatic 400 from `[ApiController]`, a cross-field `IValidatableObject` rule, and an over-posting attempt ignored by an input DTO. Found while writing it: `[FromQuery]` on a property inside a body model is ignored, so the lesson lists it as a trap.
- **JWT authentication:** decoded header and payload, a forged payload, an expired token and a wrong audience all rejected with 401, a policy returning 403 then 200, and the default 5-minute clock skew (checked: a token that expired 2 minutes earlier got a 200 with the default and a 401 with 30 seconds). Case study: tokens that outlived a disabled account.
- **Minimal APIs vs controllers:** both styles in one routing table, typed results, a route group with an endpoint filter that ran only for minimal calls, and different 404 bodies (empty vs ProblemDetails; checked that `AddProblemDetails()` with `UseStatusCodePages()` makes them match). Case study: a migration that changed error responses.

Also: 14 glossary terms for module 9 and a test that module 9 is complete.

## Module 10 complete: EF Core and SQL

All six lessons are written in the redesigned format, so modules 1–10 are complete (54 of 75 lessons). Every sample needs packages or a database, so they are marked `codeStandalone: false`. The EF Core samples on SQLite were run in a scratch project. The isolation-level, index and raw-SQL samples were run against SQL Server 2022 in a local container, so their numbers (waits, logical reads, error codes) are real.

- **Change tracking:** snapshots and `DetectChanges` (a property set stayed `Unchanged` until changes were detected), Added/Modified/Deleted turning into one `UPDATE` of only `Price`, identity resolution returning the same instance with unsaved values, `AsNoTracking` (5,002 tracked entries vs 0) and `Update()` writing all 3 columns. Case study: an import job slowing down on one long-lived context.
- **The N+1 query problem:** an interceptor counted 11 queries for lazy loading over 10 customers, 1 for `Include`, 200 rows from two collection includes vs 3 queries with `AsSplitQuery`, and 1 for a projection. Case study: a page that was fast on a laptop.
- **Migrations:** generated with the dotnet-ef tool against a SQLite database holding data. Splitting `Name` into `FirstName`/`LastName` was generated as a rename, putting "Ana Silva" in `LastName`; the hand-edited migration moved the data correctly. Also checked: EF Core 9's pending-model-changes error, its migration lock, SQLite's table rebuild for a dropped column, and that idempotent scripts aren't supported on SQLite.
- **Transactions and isolation levels:** a dirty read of a rolled-back 0, a read-committed reader waiting 1,006 ms, a changed value (300 → 400), a phantom (2 → 3 rows) blocked under serializable, snapshot reads in 1 ms with update-conflict error 3960, RCSI, and a deadlock (1205). Found while writing it: an isolation level stayed on a pooled connection, which the lesson lists as a trap.
- **Indexes:** logical reads on 200,000 rows: 3 by primary key, 6,085 scanning, 32 with key lookups, 3 covering, 380 with a non-sargable predicate, 5 vs 715 for composite key order, and an insert going from 3 to 31 reads with three extra indexes.
- **Raw SQL and stored procedures:** `FromSql` parameters vs an injection through concatenated `FromSqlRaw` (all 3 rows), composition as a subquery, `EXEC` not being composable (`InvalidOperationException`), `SqlQuery<T>` for scalars and DTOs, and `ExecuteSql` leaving a tracked entity stale.

Also: 14 glossary terms for module 10, a test that module 10 is complete, and the "planned lesson" tests now use module 11.

## Module 11 complete: Architecture

All six lessons are written in the redesigned format, so modules 1–11 are complete (60 of 75 lessons). Every sample needs packages, so they are marked `codeStandalone: false`. Each was run in a scratch project and the numbers in the lessons come from those runs.

- **Clean architecture:** a four-project solution (Domain, Application, Infrastructure, Api). The same use case ran through EF Core + SQLite and through in-memory fakes; the project references point only inward, and using EF Core or Application types inside Domain fails to compile (CS0234).
- **CQRS:** a command returning an id, a query projecting to a DTO in one SQL statement, an invalid command rejected by the write model, and a read model updated from an event that lagged the write by a few hundred milliseconds.
- **Microservices:** two services over in-memory HTTP with 40 ms of simulated latency: a local call in 0.02 ms vs 43 ms over HTTP, 5 chatty calls (205 ms) vs one batched call (65 ms), and an order saga that confirmed, compensated (409) and was left pending when Inventory was down.
- **Messaging:** an in-memory broker with queues, topics and redelivery, plus SQLite: competing consumers (3 and 3), a topic fan-out to 3 subscribers, a duplicate charge from at-least-once delivery, an idempotent consumer (1 charge, 1 duplicate skipped), a dual write losing an event, and a transactional outbox with a relay.
- **Caching:** cache-aside with `IMemoryCache` (63 ms miss, 0.11 ms hit), a stale price until `Remove`, 50 concurrent misses making 50 queries vs 1 with `HybridCache`, a shared store standing in for Redis, tag invalidation, and a second server still reading its local copy after the key was removed elsewhere.
- **Resilience with Polly:** Polly v8 pipelines against a fake service: retry with backoff and jitter (200 after 3 calls, 400 not retried), a timeout at about 220 ms, a circuit breaker (4 calls reached the service, 6 rejected, then half-open and closed), and `AddStandardResilienceHandler`, which retried a POST into 2 orders until `DisableForUnsafeHttpMethods` was set.

Also: 21 glossary terms for module 11, a test that module 11 is complete, and the "planned lesson" tests now use module 12.

## Module 12 complete: Testing and performance

All five lessons are written in the redesigned format, so modules 1–12 are complete (65 of 75 lessons). Each sample was run in a scratch project and the numbers in the lessons come from those runs. The test and benchmark samples need packages, so they are marked `codeStandalone: false`; the profiling sample is a plain console app and is compiled by the code-sample test.

- **Unit testing with xUnit:** `dotnet test` on a project from the `dotnet new xunit` template (xUnit 2.9): 17 tests from 13 facts and a 4-row theory, a new class instance per test (instances 1, 2 and 3), a class fixture created once for 3 tests, test classes running in parallel (about 1.0 s vs 1.5 s sequential), and a test that passed alone but failed alongside another because of a static list.
- **Mocking and test doubles:** one checkout service tested with a fake repository, a stubbed payment gateway, a mocked email sender (NSubstitute) and `FakeTimeProvider`. A test verifying internal call counts failed after a behaviour-preserving refactor while an outcome-based test passed (7 passed, 1 failed), and setting up a non-virtual method silently applied the setup to the previous virtual call.
- **Integration tests:** `WebApplicationFactory<Program>` against SQL Server 2022 started by Testcontainers (about 8 s once, then 82–279 ms per test) and against EF Core's in-memory provider, which accepted a duplicate SKU and an over-long SKU (201) where SQL Server returned 409. Also found and used as traps: EF Core 9 needing `IDbContextOptionsConfiguration<T>` removed when swapping providers, and an in-memory database name created per request.
- **Benchmarking with BenchmarkDotNet:** a hand-timed first call (1,258 µs) against later calls (9.6–35.4 µs), BenchmarkDotNet refusing a Debug build, string building with `+=`, `StringBuilder` and `string.Join` (3,953 / 667 / 921 ns; 20,856 / 1,280 / 448 B), and `List` vs `HashSet` lookups that only differ beyond the noise at 1,000 items. The run used the .NET 10 runtime in the container and reported a multimodal-distribution warning, which the lesson discusses.
- **Profiling:** dotnet-counters (allocation rate 3.65 vs 1.73 GB/s), dotnet-trace (39.5% of worker time in the `Regex` constructor; fixing it took throughput from 959,399 to 3,303,780 orders/s), and a leaking static cache found with dotnet-gcdump (2,462,421 `byte[]`) and dotnet-dump `gcroot`. The 4.7 GB full dump took 17.6 s to write and paused the process.

Also: 18 glossary terms for module 12, a test that module 12 is complete, and the "planned lesson" tests now use module 13.

## Module 13 complete: Advanced C#

All five lessons are written in the redesigned format, so modules 1–13 are complete (70 of 75 lessons). Each sample was run in a scratch project and the numbers in the lessons come from those runs. The records and pattern-matching samples are plain console apps compiled by the code-sample test; the others need packages, several projects or publish settings, so they are marked `codeStandalone: false`.

- **Records:** value equality against a class, the generated members listed by reflection (copy constructor, `<Clone>$`, `EqualityContract`, `PrintMembers` and more), `with` making a shallow copy that shared a list with the original, equal-looking records with separate lists not being equal, a base record never equal to a derived one, a mutated record lost in a `HashSet`, and `readonly record struct`.
- **Pattern matching:** shipping rules as a switch expression with property, extended property, relational, logical and list patterns, where arm order sent a customer with no address to the "no lines" arm; type patterns with `when`; `is null` ignoring an overloaded `==`; and the compiler's CS8509 warning, CS8510 error and run-time `SwitchExpressionException`.
- **Source generators:** an incremental enum-names generator using `ForAttributeWithMetadataName`, the System.Text.Json and `[GeneratedRegex]` generators (with reflection-based JSON disabled and failing), and a `GeneratorDriver` harness showing cached steps for unrelated edits and comment-only changes, against a model holding an `ISymbol` that was regenerated every time.
- **System.IO.Pipelines:** 100,000 messages read in chunks of up to 1 KB: naive per-read parsing produced 2,394 broken fragments and a wrong total, `StreamReader` allocated 25.7 MB, and `PipeReader` 11 KB. A `Pipe` with a 64 KB pause threshold paused the writer 49 times, and a second `ReadAsync` without `AdvanceTo` threw.
- **Native AOT in practice:** one .NET 9 app published self-contained JIT (79.7 MB, 94 ms median startup, 35 MB peak memory), trimmed (23.5 MB, but 171 ms because ReadyToRun code was stripped; 56 ms with ReadyToRun) and Native AOT (2.7 MB, 4 ms, 13 MB). The IL2026, IL3050 and IL2057 warnings matched the run-time failures: reflection JSON threw and a type loaded by name was trimmed.

Also: 13 glossary terms for module 13, a test that module 13 is complete, and the "planned lesson" tests now use module 14.

## Syllabus: 27 modules with key topics

An audit of modules 1 to 13 against the topics requested next found them missing or too thin:

- **Covered well:** SOLID (module 3), design patterns (8), clean architecture, CQRS and microservices (11).
- **Too thin:** SQL only went as deep as EF Core needs (10); JWT was one lesson with no OAuth, OpenID Connect, Entra ID, Auth0, cookies or encryption (9); Redis and the message broker were in-memory stand-ins (11).
- **Missing:** Azure Service Bus, Key Vault and Functions; WebSockets, SignalR and Firebase push; logging and monitoring; Docker and Kubernetes; Semantic Kernel and agentic AI.

Thirteen planned modules now sit between module 13 and the interview drills, which moved to module 27. Every planned lesson lists its key subtopics (`topics` in course.json), shown on the module page. 86 new lessons, 156 in total, 70 live.

- 14 SQL queries in depth (5 lessons)
- 15 SQL Server programming and tuning (6)
- 16 SOLID and patterns in practice (6)
- 17 Authentication and authorization (6)
- 18 OAuth, identity providers and encryption (5)
- 19 Caching and Redis (6)
- 20 Messaging and event-driven systems (7)
- 21 Real-time and push notifications (6)
- 22 Architecture in depth (6)
- 23 Logging and observability (7)
- 24 Docker and Kubernetes (7)
- 25 Azure for .NET developers (6)
- 26 AI and agents in .NET (8)
- 27 Interview drills (5)

SQL and identity are split across two modules each to keep the 4 to 8 lessons-per-module rule.

## Module 14 complete: SQL queries in depth

All five lessons are written in the same format, so modules 1–14 are complete (75 of 156 lessons). Every query ran against SQL Server 2022 in a local container through Microsoft.Data.SqlClient, and every row count, value and error number in the lessons comes from those runs. The first four lessons share one small shop database (5 customers, 8 orders including a guest order with a NULL customer, 11 order lines, 6 employees); the samples need a server, so they are marked `codeStandalone: false`.

- **Joins and set operations:** inner (7 rows) vs left (8, with NULLs for the customer with no orders), the anti-join, a status filter in WHERE (3 rows) vs ON (5), full, cross (40) and self joins, revenue of 645 turning into 1,165 after joining order lines, and UNION ALL (7) vs UNION (4), INTERSECT and EXCEPT.
- **Grouping and aggregates:** COUNT(*), COUNT(column) and COUNT(DISTINCT) giving 8, 7 and 4, NULL keys forming one group, error 8120, WHERE vs HAVING changing which customers pass, error 207 for an alias in WHERE, `AVG` of an int returning 1 instead of 1.36, `SUM` over no rows returning NULL, ROLLUP subtotals and GROUPING SETS.
- **Window functions:** ROW_NUMBER, RANK and DENSE_RANK on tied totals, per-customer shares with PARTITION BY, running totals, the default RANGE frame giving 400 and 400 where ROWS gave 200 and 400, LAG and FIRST_VALUE, error 4108 and the top-N-per-group CTE, and OFFSET/FETCH paging with `COUNT(*) OVER ()`.
- **Subqueries and CTEs:** scalar and correlated subqueries, IN and EXISTS agreeing, `NOT IN` returning 0 rows because of one NULL while `NOT EXISTS` found the customer, CROSS and OUTER APPLY, a CTE referenced twice, a recursive org chart four levels deep, and error 530 at the default recursion limit.
- **Keys, constraints and normalization:** errors 2627, 547, 2601 and 515 produced on purpose, identity ids 3, 6 and 7 after failed and rolled-back inserts, a UNIQUE constraint allowing one NULL vs a filtered unique index, CHECK accepting NULL, `= NULL` vs `IS NULL` vs `IS DISTINCT FROM`, and an update anomaly giving one customer two cities.

Also: 13 glossary terms for module 14 (208 in total) and a test that module 14 is complete.

## Module 15 complete: SQL Server programming and tuning

All six lessons are written in the same format, so modules 1–15 are complete (81 of 156 lessons). As in module 14, every number, plan operator and error in the lessons comes from runs against SQL Server 2022 in a local container through Microsoft.Data.SqlClient; the samples need a server, so they are marked `codeStandalone: false`. The indexing and plan lessons use a million-row Orders table.

- **Views and functions:** a `SELECT *` view keeping 3 columns until `sp_refreshview`, errors 1033 and 550, an indexed view taking a query from 508 reads to 2, scalar UDF inlining (about 0.25 s vs 13 s CPU with inlining disabled), inline vs multi-statement TVFs and their row estimates at compatibility levels 110, 130 and 160, and `TRY_CAST` vs `CAST`.
- **Stored procedures:** return codes vs result sets, a failed procedure committing half an order without `XACT_ABORT`, TRY/CATCH with THROW, concatenated dynamic SQL leaking 3 rows where `sp_executesql` returned 0, QUOTENAME with an allow-list, and 3 cached plans vs 1.
- **Triggers:** a single-row trigger auditing 1 of 3 rows, a trigger firing for a 0-row UPDATE, THROW rolling back a price cut, `SCOPE_IDENTITY` 4 vs `@@IDENTITY` 1006, error 334 for OUTPUT without INTO (and EF Core's `HasTrigger`), an INSTEAD OF soft delete, and a temporal table's history.
- **Indexes in depth:** heap forwarding (55 reads to 10,131), clustered keys over 200,000 inserts (IDENTITY 2,817 pages; NEWID and .NET 9 `Guid.CreateVersion7()` both about 4,520 pages, 68% full), the key-lookup tipping point at about 0.5% of rows, a datetime/datetime2 mismatch (2,049 reads vs 3), column order (1,439 vs 4), a filtered index with a literal vs a parameter, columnstore, and an index with 0 reads and 50 writes.
- **Execution plans and query tuning:** nested loops, hash and merge joins, an estimated plan vs an actual one, stale statistics (91,955 reads vs 19,054 after an update), parameter sniffing on skewed data (325 reads vs 1,578,010) at levels 150 and 160, where parameter-sensitive plan optimization fixed it, RECOMPILE, OPTIMIZE FOR UNKNOWN and plan forcing in Query Store.
- **ADO.NET and Dapper:** reader basics, 200 opens taking 166 ms pooled vs 2,447 ms unpooled (2 server logins vs 201), pool exhaustion, injection (100,000 rows vs 0), `AddWithValue` and Dapper strings scanning a varchar index (349 reads vs 3, 4 cached plans vs 1), multi-mapping and `QueryMultiple`, and reading 10,000 rows: reader 12.1 ms, Dapper 12.2, EF Core 20.9 without tracking and 39.4 with it.

Also: 16 glossary terms for module 15 (224 in total) and a test that module 15 is complete.

## Module 16 complete: SOLID and patterns in practice

All six lessons are written in the same format, so modules 1–16 are complete (87 of 156 lessons). Each lesson's sample is a runnable program, and every count, timing and message in the lessons comes from running it: a real Kestrel server on localhost for the framework patterns, and EF Core 9 with in-memory SQLite for the query examples. Samples that need packages or the ASP.NET Core shared framework are marked `codeStandalone: false`.

- **Refactoring with SOLID:** a checkout god service (5 methods, no constructor parameters) that a test can't run because of an unreachable SMTP server, split into a one-method orchestrator with 4 dependencies, discount rules as strategies (a student rule with no edits, 81.60), a read-only store that throws from `Add` (LSP) fixed by a reader interface (ISP), and `TimeProvider` giving 108.00 on 3 March and 86.40 on Black Friday.
- **Patterns inside .NET:** middleware order (A in > B in > endpoint > B out > A out) and a 401 short-circuit, 20 TCP connections with `new HttpClient()` against 1 with `IHttpClientFactory`, IOptions (10) vs IOptionsSnapshot (25 in a new scope) vs IOptionsMonitor (25) after a reload, `ValidateOnStart`, an invalid reload throwing from `Reload()` itself, `StringBuilder` at 85 KB against 35,843 KB for `+=`, and observers.
- **Decorators and pipelines with DI:** logging outside caching logging 5 calls and inside it 1, Scrutor's `Decorate` resolving Logging > Caching > SqlProducts, a cache in a scoped decorator field making 3 database calls against 1 with `IMemoryCache`, and a minimal mediator with open generic logging, validation and transaction behaviors (an invalid request: log > validate > log failed).
- **Specification and Result patterns:** composed specifications becoming one SQL WHERE clause (59 rows loaded) while the same rule as a `Func` loaded all 1,000, a `Result<T>` with `Bind`, 100,000 failures costing 589 ms as exceptions and 3.0 ms as results, and mapping errors to 200, 400, 404 and 409.
- **State and state machines:** a plain enum refunding a shipped order, a transition table (5 legal of 20 pairs), state-pattern classes, Stateless with a guard, entry actions and state stored on the entity, and a version check refusing the second of two conflicting saves.
- **Anti-patterns:** a god class (14 methods, 9 dependencies), a service locator that passes `ValidateOnBuild` and fails on first use, anemic vs rich order models, a generic `IEnumerable` repository loading 5,000 rows to count 100, and 5 types for 1 price implementation.

Also: 16 glossary terms for module 16 (240 in total) and a test that module 16 is complete.

## Module 17 complete: Authentication and authorization

All six lessons are written in the same format, so modules 1–17 are complete (93 of 156 lessons). Each lesson's sample is a runnable ASP.NET Core 9 program on TestServer (Identity uses EF Core with in-memory SQLite), and every status code, size, timing and error code in the lessons comes from running it. All six samples are marked `codeStandalone: false`.

- **Authentication vs authorization:** no token 401 with `WWW-Authenticate: Bearer`, a user on an admin endpoint 403, a wrong signing key 401 `invalid_token`, a bad token on a public endpoint still 200 (anonymous), a cookie app redirecting with 302 to `/login` and `/denied`, and reversed middleware order turning a valid token into a 401.
- **Claims and principals:** `IsAuthenticated` depending only on the authentication type, short claim names leaving `Name` null and `IsInRole` false until the claim types are configured, two identities in one principal, `MapInboundClaims` renaming `sub` and `role` to long URIs, and claims transformation running twice in one request.
- **Cookies and user login:** a 411-character cookie with `secure; samesite=lax; httponly`, a tampered cookie and a different key ring both redirecting to login while a shared key ring works, sliding expiration (no renewal at 5 minutes, renewed at 12, expired after 25 idle), remember me, sign-out, and antiforgery (400 without the token, 200 with it).
- **ASP.NET Core Identity:** default password rules, a 61-byte PBKDF2-HMACSHA512 hash with 100,000 iterations and a 16-byte salt (89 ms per check), lockout after 5 failures for 5 minutes, 6-digit codes and a 32-character authenticator key, two-factor enforced only once a provider is set up (200 without one, 401 `RequiresTwoFactor` with one), the security stamp, and `MapIdentityApi` issuing a 710-character opaque bearer token or a cookie.
- **JWT in depth:** a 293-character HS256 token decoded, tampering (IDX10511), `alg: none` (IDX10504) and a 16-byte key (IDX10720) rejected, RS256 at 601 characters (724 µs to issue, 56 µs to validate), algorithm confusion accepted by a validator that trusts the public key as an HMAC secret and stopped by `ValidAlgorithms`, JWKS rotation (IDX10503 once the old key is gone), the 5-minute default clock skew, issuer and audience checks, and refresh-token rotation revoking the family on reuse.
- **Authorization policies:** a fallback policy turning a forgotten attribute into a 401, roles versus claim policies, requirements combined with AND and handlers with OR, `Fail()` as a veto (3 handlers per request), resource-based checks with `IAuthorizationService` (own order 200, someone else's 403), a policy scheme choosing between user and API-key handlers, per-policy schemes (401 for a user from the wrong scheme), and route-group authorization.

Also: 17 glossary terms for module 17 (257 in total), the existing JWT and authorization policy terms linked to the new lessons, and a test that module 17 is complete.

## Module 18 complete: OAuth, identity providers and encryption

All five lessons are written in the same format, so modules 1–18 are complete (98 of 156 lessons). The samples run the real ASP.NET Core handlers (OpenIdConnect, JwtBearer, Microsoft.Identity.Web 4) on TestServer. Entra ID, Auth0 and Keycloak can't be reached from the build environment, so their metadata and signing keys are simulated in-process with the same issuer formats and claim shapes; everything the handlers do with them is measured.

- **OAuth 2.0 and OpenID Connect:** a minimal authorization server, a web app and an API in one process, with a simulated browser. The challenge carries PKCE (a 43-character S256 challenge), a 115-character nonce and a 390-character state with `form_post`; the code is redeemed on the back channel; the ID token (aud shop-web) gets 401 at the API while the access token gets 200; a stolen code, a reused code and a tampered state are all rejected; client credentials work for a job; discovery and JWKS are cached.
- **Microsoft Entra ID:** `AddMicrosoftIdentityWebApi` with Entra-shaped tokens. The audience is the client ID for v2 tokens and `api://` for v1, `Identity.Name` is empty because `name` isn't mapped, `RequireScopeOrAppPermission` accepts `scp` and app-only `roles` (200, 403, 200), and a single-tenant API rejects another tenant (IDX40001) while `organizations` accepts any tenant.
- **Auth0 and other identity providers:** an `aud` array (API plus /userinfo), permissions as repeated claims, a namespaced role from an Action, the missing-audience mistake (opaque token or /userinfo-only audience, both 401), a hand-typed issuer without the trailing slash (401), and one API serving Auth0 and Keycloak tokens through a claims transformation (Keycloak's nested `realm_access` gives 403 when read naively).
- **Encryption and hashing:** Base64 vs SHA-256 (126 of 256 bits flip), 884,473 SHA-256 hashes per second vs 401 ms per PBKDF2 guess at 600,000 iterations, AES-GCM tamper detection at 760 MB/s, a reused nonce revealing a second message, RSA-2048's 190-byte limit and key wrapping, HMAC vs ECDSA, and Data Protection purposes, expiry and its plain-XML key ring.
- **Web security essentials:** a 307 to HTTPS and a 30-day HSTS header, CORS preflights from allowed and hostile origins, a hostile form POST that still executes, AllowAnyOrigin with credentials throwing, XSS with concatenated vs encoded HTML, SQL injection leaking every row and dropping a table vs parameters, and a rate limiter returning 429 (the default is 503).

Also: 19 glossary terms for module 18 (276 in total), the SQL injection term linked to the new lesson, and a test that module 18 is complete.

## Module 19 complete: Caching and Redis

All six lessons are written in the same format, so modules 1–19 are complete (104 of 156 lessons). The samples run against a real Redis 7 server (port 6380, plus throwaway servers for persistence, eviction and replication) with StackExchange.Redis and ASP.NET Core 9 on TestServer.

- **Redis fundamentals:** a 96 µs round trip, 121 bytes per small key, atomic INCR (10,000 of 10,000) vs GET/SET (1,667), KEYS blocking another client for 402 ms vs SCAN, TTL expiry, eviction policies at a 4 MB limit (noeviction OOM, allkeys-lru, volatile-lru with no TTLs), persistence (none, RDB, AOF) after a crash, and a replica with WAIT.
- **Redis data structures:** MGET vs 100 GETs (0.25 vs 10.4 ms), hashes and the listpack threshold, a BRPOP queue, sets, a sorted-set leaderboard (ZREVRANK in 0.11 ms), HyperLogLog (0.71% off in 14 KB vs a 46 MB set) and the cost of long key names.
- **StackExchange.Redis in .NET:** a multiplexer per request (139 ms, 200 connections) vs a shared one (12.4 ms), awaited vs pipelined vs fire-and-forget, a timeout behind a slow script, conditional transactions, a Lua stock decrement that stops overselling, serialization size, IDistributedCache's hash layout and HybridCache (one factory call for 100 requests).
- **Cache patterns:** cache-aside (95% hits), its stale read and write race, write-through, write-behind losing 300 updates in a crash, versioned keys vs SCAN+DEL, a stampede (200 queries vs 1 with a lock), TTL jitter and a two-level cache kept in sync with pub/sub.
- **Output and response caching:** response caching bypassed by client headers, output caching (0.36 ms vs 95 ms) and its careful default policy, vary-by-query (2 entries instead of 4), tag eviction, a Redis store shared by two instances, and a cache-everything policy leaking one user's page to another.
- **Redis beyond caching:** pub/sub losing messages for an offline subscriber, a stream with a consumer group, pending entries and XAUTOCLAIM, locks with owner-checked release and fencing tokens, a sliding-window rate limit vs a fixed window (10 vs 20 passing), and session state shared by two instances.

Also: 20 glossary terms for module 19 (296 in total), existing caching and messaging terms linked to the new lessons, and a test that module 19 is complete.

## Module 20 complete: Messaging and event-driven systems

All seven lessons are written in the same format, so modules 1–20 are complete (111 of 156 lessons). The samples run against a local RabbitMQ 3.12 broker and a single Kafka 4.1 broker in KRaft mode, with RabbitMQ.Client 7, Confluent.Kafka 2 and MassTransit 8.5 (the Apache-licensed line); the event-driven, saga and event-sourcing samples run in-process on MassTransit's in-memory transport and SQLite.

- **RabbitMQ fundamentals:** the default exchange, an unroutable message dropped silently vs returned with mandatory (312 NO_ROUTE), direct, topic (`*` vs `#`), fanout and headers routing, durability across a broker restart (non-durable queue gone, durable queue with transient messages 0 of 1,000, persistent 1,000 of 1,000), persistence cost, and a quorum queue with a delivery limit.
- **RabbitMQ from .NET:** a connection per message (4.73 ms) vs a shared one, publisher confirms awaited one by one (1,547/s) vs 100 in flight (22,811/s), autoAck losing 90 jobs in a crash vs manual acks, prefetch (765 ms vs 4,065 ms), a requeue hot loop vs a TTL retry queue and dead-letter exchange, and an idempotent consumer.
- **Kafka basics:** key hashing and partition skew, per-key but not global ordering, a consumer group with cooperative-sticky rebalancing and an idle fourth member, commits across a crash and the session timeout, auto.offset.reset, awaited vs batched producing (164 vs 346,781 msg/s), compaction and retention.
- **MassTransit:** the RabbitMQ topology it creates, publish vs send, retries, the _error queue and Fault<T>, ghost events without an outbox, the EF Core transactional outbox on SQLite, and the in-memory test harness.
- **Event-driven design:** commands vs events, domain events inside a transaction vs integration events, choreography leaving a declined order with no owner vs orchestration, a read model 160 ms behind, and contract versioning (an added field is safe, a rename silently gives 0).
- **Sagas in practice:** TransactionScope across two resource managers throwing PlatformNotSupportedException on Linux, an order saga state machine with compensation, a scheduled timeout, 200 interleaved orders and duplicate or unknown events.
- **Event sourcing:** a minimal SQLite event store with replay, optimistic concurrency, time travel, snapshots (185 ms vs 4.7 ms), projections over 150,005 events and upcasting.

Also: 22 glossary terms for module 20 (318 in total), existing messaging terms linked to the new lessons, and a test that module 20 is complete.

## Module 21 complete: Real-time and push notifications

All six lessons are written in the same format, so modules 1–21 are complete (117 of 156 lessons). The WebSocket, SSE and SignalR samples run ASP.NET Core on real local Kestrel ports (SignalR with JWT bearer and a Redis backplane on a local Redis). No Firebase project is reachable from the sandbox, so the Firebase sample makes one real unauthenticated call to fcm.googleapis.com (401) and then captures the Admin SDK's requests with in-process stand-ins that return FCM's documented responses. The notification-delivery sample uses EF Core with SQLite and fake providers.

- **WebSockets:** a hand-written upgrade request and the Sec-WebSocket-Accept check, HTTP vs WebSocket round trips (180 µs vs 118 µs), a fragmented 100 KB message, two concurrent writers corrupting frames, clean close vs abort, KeepAliveTimeout dropping a silent client in 3.5 s, and 2,000 idle connections at about 27 KB each.
- **Server-sent events and long polling:** short polling (448 ms late, 60 of 80 responses empty), long polling, the raw text/event-stream format from TypedResults.ServerSentEvents, reconnection with Last-Event-ID (12 of 12 events), and 1,000 open streams.
- **SignalR hubs:** negotiation and the three transports, All/Others/Caller/groups, transient hubs, a misspelt client method silently ignored vs a compile error with Hub<T>, client results and the 32 KB message limit.
- **Securing and scaling SignalR:** access_token in the query string and OnMessageReceived, tokens in request logs, Clients.User with unmapped claims (0 delivered, no error) and IUserIdProvider, CloseOnAuthenticationExpiration, two servers with and without a Redis backplane (0 vs 2 messages), and negotiate on the wrong server (404) vs SkipNegotiation.
- **Push notifications with Firebase:** service-account OAuth (1 token request for 22 sends), notification vs data bodies, the 500-token multicast limit and one HTTP request per token, 48 unregistered tokens out of 1,200, 503 retried by the SDK vs 429 thrown, and topic sends.
- **Designing notification delivery:** dual writes losing or inventing a notification vs an outbox, fan-out into delivery rows, backoff with jitter and dead letters, duplicates after a lost response and collapse tags, stale-token cleanup (72 deleted), opt-outs, quiet hours in the user's time zone, a daily cap, coalescing and a token-bucket rate limiter.

Also: 23 glossary terms for module 21 (341 in total), existing outbox, retry, access-token and JWT terms linked to the new lessons, and a test that module 21 is complete.

## Module 22 complete: Architecture in depth

All six lessons are written in the same format, so modules 1–22 are complete (123 of 156 lessons). The samples run on .NET with EF Core and SQLite, and the HTTP ones on real local Kestrel ports: a legacy ERP and pricing service for bounded contexts, a minimal API with 20,000 orders for vertical slices, a two-module app for the modular monolith, Grpc.AspNetCore with JSON transcoding, and YARP 2.3 in front of three backend services.

- **DDD building blocks:** entity vs value-object equality, a Money value object, an anemic model (Total 999, lines summing to -60) vs an Order aggregate enforcing its invariants, complex-property columns, loading without the lines, two users with and without a concurrency token (1,400 EUR against a 1,000 EUR limit), domain events on a failed save, and a 5,000-order aggregate (179 ms vs 0.9 ms).
- **Bounded contexts:** three models of a customer, a conformist reading a legacy ERP (7,525.00 EUR for a 1.5 kg parcel) vs an anti-corruption layer (7.00 EUR), a new upstream status code, an integration event with an added and a renamed field caught by a consumer contract test, and 40 remote pricing calls vs in-process.
- **Vertical slices:** slices discovered through IEndpoint, a generic repository loading 20,000 orders (326 ms) vs a slice's projection (8 ms), a shared validation filter, a slice tested over HTTP, and a copied shipping rule drifting apart (0.00 vs 4.99 EUR).
- **Modular monoliths:** an architecture test catching a boundary violation, separate data per module, a public API, in-process events with a failing handler and an outbox relay, and the same interface over HTTP (237 µs vs 1,557 µs per call).
- **gRPC:** protobuf vs JSON sizes (182 vs 583 bytes), unary vs REST (677 µs vs 424 µs sequentially on localhost), 2,000 multiplexed calls, three kinds of streaming, deadlines propagating to the server, status codes and trailers, an HTTP/1.1 client refused, field renumbering, and a transcoded GET.
- **API gateways and YARP:** routes, clusters and transforms, forwarded headers, RoundRobin (50/50), a dead instance with and without active health checks (0 vs 50 of 100 failed), 401/403 at the edge with 0 backend requests, a per-client rate limit, a BFF endpoint, and the gateway hop (+531 µs).

Also: 24 glossary terms for module 22 (365 in total), existing repository, clean architecture, microservice, anemic model, domain event and endpoint filter terms linked to the new lessons, and a test that module 22 is complete.

## Module 23 complete: Logging and observability

All seven lessons are written in the same format, so modules 1–23 are complete (130 of 156 lessons). The samples run on real local Kestrel ports: ASP.NET Core 9 with the built-in logging providers and Serilog 9, ASP.NET Core 10 with OpenTelemetry 1.22 and EF Core, health checks against a real Redis, and the Azure Monitor OpenTelemetry distro 1.6 exporting to a local stand-in for the Application Insights ingestion endpoint (no Azure subscription was used).

- **ILogger basics:** providers, 50 lines for 10 requests at Information (40 from the framework), an appsettings change applied after 577 ms (10 lines), scopes, the JSON console formatter, LogError(ex) vs ex.Message, and 0 ToString() calls for filtered entries.
- **Structured logging:** 1 template vs 1,000 interpolated messages, querying Amount > 250 (164 vs 0 matches), CLEF output, a correlation ID, {Order} vs {@Order}, a password and token leaked and then masked, and a buffered sink with 962 of 1,000 lines written before the flush.
- **High-performance logging:** disabled LogDebug 184 ns and 96 B vs generated 14 ns and 0 B, an expensive argument (992 ns vs 13 ns guarded), LoggerMessage.Define, console Wait vs DropWrite (627 ms blocked vs 2,747 of 20,000 lines kept), and log sampling (100,000 to 100).
- **OpenTelemetry tracing:** 5 spans per request, traceparent and baggage, the trace ID in logs, a background job split into 2 traces and joined into 1, error status, StartActivity without a listener (null, 51 ns), OTLP batching (1,000 spans in 2 POSTs), and parent-based sampling.
- **Metrics:** a MeterListener, a /metrics endpoint with 106 series, RED metrics, default vs advised histogram buckets, a user ID tag adding 1,000 series, an UpDownCounter, and Counter.Add at 67 ns.
- **Health checks:** liveness vs readiness with Redis paused (200 vs 503 after 1,662 ms), a slow payments API as Degraded (200), 200 probes running 200 Redis checks vs a cached background check (8 ms), and details only on a management port (404 vs 200).
- **Application Insights:** one request as a Request, 2 dependencies and a log sharing one operation_Id, a failure recorded as 2 exceptions by log-and-rethrow, framework logs (2,286 KB vs 427 KB filtered), ratio sampling (63 kept, estimate 252 with sum(itemCount)) and the default 5 traces/s sampler (10 of 200 kept).

Also: 29 glossary terms for module 23 (394 in total), the active health check term linked to the new lesson, and a test that module 23 is complete.

## Concept scenes pilot

The card-and-arrow diagrams are replaced, for three lessons, by scenes drawn for the concept itself. Each step stores the complete state to show, and the scene animates from the previous state to the new one.

- **Memory** (stack-and-heap): stack frames push and pop, locals hold values or reference dots, pointers draw into heap objects, unreachable objects fade to garbage, a closure becomes a display-class object plus a delegate.
- **Hash table** (dictionary-internals): the key goes through GetHashCode() and % buckets; the buckets array and entries table fill in; collisions chain through next; Remove puts a slot on the free list; resize to 17 rehashes every entry; a mutated key lands in an empty bucket.
- **Join grids** (sql-joins): real Customers and Orders tables, matched rows linked, the result grid building row by row; outer rows padded with NULL; ON vs WHERE; FULL; row duplication through a second join; UNION and the other set operations.

Each scene has a wide layout (1000×620) and a tall phone layout (600×820), works in both themes, and supports Back and Replay. Other lessons keep the existing diagram engine. A content test checks every scene step: memory references resolve, every chained entry's hash modulo the bucket count matches its bucket, and every join link and result row is in range.

## Concept scenes, group 1: memory lessons

Seven more lessons now use the memory scene instead of card diagrams:

- **Value types vs reference types:** a struct's fields sit inside the variable and are copied on assignment; a class variable holds a reference, two variables share one Person, and changing Name repoints it at a new string.
- **Boxing and unboxing:** the box appears on the heap with its header and MethodTable, keeps 42 after `n = 7`, unboxes by copy, throws for `(long)o`, hides in `params object[]`, disappears with `List<int>`, and a loop leaves garbage boxes (24 B each).
- **Strings and immutability:** two literals share one interned object, `+` allocates a new string, `+=` in a loop leaves a trail of garbage, StringBuilder appends into one buffer, `==` compares content, and a span points into the middle of a string.
- **GC generations:** the heap is split into gen 0, 1 and 2; roots mark the live objects, garbage fades, survivors slide into gen 1, a write from gen 2 to a young object marks a card, and mid-life objects die in gen 2.
- **Span<T> and Memory<T>:** Split's array and three strings, against three spans pointing into the string's fields; parsing keeps one string; stackalloc lives in a frame; a span field is CS8345; Memory survives an await inside the boxed state machine; ArrayPool reuses an array.
- **Inside async/await:** the stub with the state machine struct, MoveNext running synchronously, the box and incomplete Task at the first await, the pool thread picking up the continuation, state -2 and SetResult, the never-suspending fast path, and a Faulted task holding its exception.
- **Lambdas and closures:** the captured local moves into a display-class object, the cached delegate of a non-capturing lambda against a closure and delegate per call, one shared closure for `for` against three for `foreach`, a closure created at method entry, a static lambda with state, and an event handler keeping a form alive.

The memory scene gained heap bands (generations), pointers that land on a field (slices), labelled references, captions per step, and pointers that enter an object from above or below instead of crossing titles. "What changed" under each step is now worked out from the scene: frames called and returning, locals set, objects allocated, promoted, unreachable or reclaimed.

## Concept scenes, group 2: data structures

Four more lessons now use scenes:

- **LINQ and deferred execution** (memory scene): adjacent Where and Select merge into one ListWhereSelectIterator on the heap wrapping its source (checked on .NET 9.0.23); MoveNext frames show the pull from the consumer back to the list; one item passes all the way through before the next is read; a second loop re-runs everything; ToList stores a snapshot; OrderBy buffers and a captured variable is read when the query runs.
- **Concurrent collections and channels:** two threads corrupting a Dictionary bucket; ConcurrentDictionary buckets mapped to 4 locks with lock-free reads; AddOrUpdate's retry giving exactly 50,000 / 50,000; GetOrAdd running its factory 8 times for 8 threads; Lazy<T> bringing that to 1; a bounded channel of 2 making the producer wait; how to choose.
- **Redis data structures:** a counter and an NX lock with GET vs MGET bars; a listpack hash with HINCRBY, and 513 fields jumping to a hashtable; a list queue and BRPOP; set intersection; a sorted set re-ranking ana from 49,727 to 9,944; HyperLogLog's 14.1 KB against a 46.1 MB set; key name size and whole-key TTLs.
- **Indexes in depth:** heap pages with forwarded rows; IDENTITY appending against NEWID() splitting pages; page density before and after REBUILD; key lookups from a nonclustered index into the clustered one and the tipping point; a datetime/datetime2 mismatch reading the wrong range; equality-first column order; filtered indexes with literals vs parameters; columnstore segments and an index that is only written.

A new **structure** scene draws these: boxes of rows, cells or chips placed for both layouts, fill bars for sizes and page density, and arrows between boxes or rows (arrows from above into a row run down the box's side instead of across it). Items keep their identity, so a re-ranked row slides to its new place. The content test checks that every box fits both canvases and every arrow's ends exist; "What changed" lists added, changed and removed items.

## Concept scenes, group 3: SQL

Five SQL lessons now use structure scenes, with every value taken from the recorded SQL Server 2022 runs:

- **Grouping and aggregates:** the three COUNTs over the orders, rows coloured by group with NULL as its own group, error 8120 on an ungrouped column, WHERE removing a row before HAVING removes groups, the logical order with the alias error 207, integer AVG and NULL SUM, ROLLUP subtotals and GROUPING SETS.
- **Window functions:** ROW_NUMBER, RANK and DENSE_RANK on a tie; a customer total on every row; a running total with the frame for one row; RANGE against ROWS on tied values; LAG and FIRST_VALUE; top N per group from a CTE (error 4108 in WHERE); OFFSET/FETCH page 2 with COUNT(*) OVER ().
- **The N+1 query problem:** the commands EF Core sends fill a list: 1 + 10 with lazy loading, 1 with Include, a 200-row cartesian join against three split queries, one projected query; logging and a query-count test.
- **Transactions and isolation levels:** a writer, a reader and the rows and locks between them for each level, with a matrix of dirty reads, changed values, phantoms and wait times that fills in one level per step; snapshot versions in tempdb; a deadlock between two transfers and the pooled-connection trap.
- **Execution plans and query tuning:** plan trees read right to left, each operator with estimated and actual rows; nested loops, hash and merge joins; stale statistics and the fix; parameter sniffing in both orders; the PSP dispatcher at level 160; RECOMPILE, OPTIMIZE FOR UNKNOWN and a plan forced in Query Store.

Structure scenes gain a **grid** node (column headings, one cell per column, highlighted cells), so tables and result sets animate row by row; the content test checks each row has one cell per column. Box captions with capitals are squeezed before they overflow, and arrows leaving a row towards a box above or below no longer cross the rows.

## Concept scenes, group 4: request flow and messaging

Eleven lessons now use structure scenes, with values from each lesson's recorded run:

- **Middleware pipeline:** a request travelling in through A, Timing, the health branch and the key check and back out, short-circuits, the late header, and endpoint routing.
- **DI lifetimes:** instance numbers per request for transient, scoped and singleton services, the captive dependency (PriceCache #6 holding Cart #5), scope validation and a background job with its own scope.
- **Cookies and login:** sign-in and the ticket in the cookie, SameSite and HttpOnly, tamper detection, a shared key ring, sliding expiry and the defences.
- **JWT in depth:** header, payload and signature, validation steps that fail one by one, key rotation and refresh tokens.
- **OAuth and OIDC:** the authorization code flow with PKCE, discovery and JWKS, tokens and their audiences.
- **Cache patterns:** cache-aside (1,000 queries → 50), the invalidation race, write-through and write-behind, versioned keys, a stampede lock, TTL jitter and a two-level cache with pub/sub.
- **RabbitMQ from .NET:** one connection, publisher confirms (22,811/s with 100 in flight), manual acks, prefetch, a TTL retry queue ending in a DLQ, idempotent consumers.
- **Kafka basics:** keys to partitions, per-key order, consumer groups and rebalancing, committed offsets, batched producing, compaction and retention, and a comparison with RabbitMQ and Service Bus.
- **Sagas in practice:** no 2PC on Linux, the order saga completing, compensating, timing out after 510 ms, 200 correlated orders, duplicate and unknown events.
- **SignalR hubs:** negotiation and transports, who receives with All, Others, Caller and a group, transient hubs, typed hubs, client results and the 32 KB limit.
- **Distributed tracing:** the five-span trace, custom spans, traceparent and baggage, context lost and carried into background work, errors, OTLP export and sampling.

Structure scenes gain a **sequence chart** (actors with lifelines and numbered messages that draw in order, self messages, failed messages marked ✗); the description and the "what changed" line list its messages, and the content test checks actors, message ends, states and that the chart fits both canvases.

## Concept scenes, group 5: containers and gRPC

The last three shortlisted lessons now use structure scenes, with values from their recorded runs:

- **Dockerfiles for .NET:** the build stage handing only the publish output to the aspnet stage (1.32 GB → 342 MB), two layer stacks showing which steps rerun after a source edit, the build context with bin/, obj/ and .git/ ignored (300 KB → 360 bytes), who the app runs as, the trimmed image that crashed and the fix (63.9 MB), and `/t:PublishContainer` as a sequence.
- **Docker Compose:** a request through api, redis and sql on shop_default (miss, then hit), what `down` and `down -v` do to the volume, the API crashing before SQL accepts logins against healthchecks with service_healthy, `up --wait` returning before the API listens, env vars visible in `docker inspect` against a mounted secret, and two isolated test stacks on random ports.
- **gRPC:** the .proto, the generated types and the bytes on the wire (182 vs 583), unary calls and 2,000 multiplexed calls, server, client and bidirectional streams, a deadline cancelling the server at 125 ms, NotFound with a trailer and field-number evolution, and HTTP/1.1 rejected against JSON transcoding.

All 33 shortlisted lessons now have concept scenes.

Then, as asked, the Dockerfiles lesson moved from the .NET 9 images to .NET 10 (sdk:10.0, aspnet:10.0, aspnet:10.0-noble-chiseled, runtime-deps:10.0-noble-chiseled; the app targets net10.0), with every number re-measured on Docker Engine 29.9: 1.32 GB single stage, 342 MB multi-stage, 182 MB chiseled, 300 KB context without .dockerignore, rebuilds 4.9 s vs 3.9 s, PublishContainer 3.6 s. The self-contained trimmed image (59.7 MB) published with no trim warnings but crashed at startup with a `TypeLoadException` (`X509Certificate2Collection.GetEnumerator` trimmed away, with the 10.0.16 runtime packs from both SDK 10.0.116 and 10.0.405); keeping `System.Security.Cryptography` whole with `TrimmerRootAssembly` gave a working 63.9 MB image that answered in 650 ms. Step 5 now teaches that.

### Fixes after group 4

- Sagas, step 5: stock 819 is 999 (after order A) minus 180 kept reservations, not 1,000 minus 180.
- OAuth and OIDC, step 7: the cached second sign-in now reads "fetched neither discovery nor the JWKS again" instead of printing raw `False` values.
- Distributed tracing: the sample's header comment now says ASP.NET Core 10. A probe (two Kestrel apps, OpenTelemetry tracing, HttpClient) sent `traceparent` flags `01` on .NET 9.0.23 and `03` on .NET 10.0.16, so the recorded `03` came from .NET 10, as step 3 says.
- Metric cards: a step with no metrics no longer repeats the previous step's.

## Module 24 complete: Docker and Kubernetes

The four remaining lessons are written and measured. Containers ran on Docker Engine 29.9 and Kubernetes on a local three-node kind cluster (Kubernetes 1.37). Every app targets .NET 10. Each lesson has structure scenes from its own run:

- **Orchestrating with Aspire:** Aspire 17.0.2 AppHost with Redis, SQL Server, a catalog and an API. Everything was healthy at 24.9 s, with WaitFor holding the services until shopdb was healthy. It covers the injected `ConnectionStrings:cache` and `services:catalog` values, a 503 retried by the standard resilience handler (2,426 ms request, about 20 ms of work), a 6-span trace in the dashboard, `/health` and `/alive`, `aspire stop`, and `aspire publish` to Compose, where WaitFor became `service_started`.
- **Kubernetes basics:** a bare Pod is not recreated; a deleted Deployment Pod is replaced in 0.6 s. A rolling update failed 127 requests without a readiness probe and 9 with one. Service spread was 88 / 88 / 123, with DNS across namespaces and no isolation without a NetworkPolicy. Ingress through Traefik routed host names and returned 404 for unknown hosts. A ConfigMap file updated in 62 s, while env vars changed only on restart; Secrets are only base64.
- **Running .NET on Kubernetes:**
  - Probes: a startup probe got an 8 s warm-up to Ready in 9.6 s with no restarts. Readiness took a Pod out of the Service in 3.6 s; liveness restarted one after 6.9 s.
  - CPU: ProcessorCount, GC mode and thread-pool minimum follow the CPU limit. A busy loop at 500m got 516 ms of CPU per second.
  - Memory: the GC heap limit is 75% of the container limit. Over it, the app threw OutOfMemoryException; with the heap limit set above the container limit, it was OOMKilled (exit 137).
  - Shutdown: in-flight requests finished on SIGTERM; a 5 s grace period cut one off. A preStop sleep took rollout failures from 8 to 0.
  - Autoscaling: the HPA went from 3 to 8 replicas in 31 s, and back to 2 after 122 s.
- **CI/CD pipelines:**
  - This site's GitHub Actions: median run 111 s over 100 runs, with step timings from the API.
  - Restore took 8.5 s with a cold cache and 1.4 s with a warm one. A failing test gate exited with code 1.
  - One image was tagged with the version and the commit SHA. A tag was overwritten while the digest still served the tested image.
  - Staging smoke test, then releases: blue-green switched in 125 ms with 0 failures (and rolled back in 98 ms); a canary got 22% of traffic, then 100%.
  - Azure Pipelines is described but was not run.

The glossary gained 37 module 24 terms (431 in all), and modules 1 to 24 are now checked as complete.

Slips found along the way: the Dockerfiles lesson's earlier .NET 9 images (moved to .NET 10), and `aspire publish` dropping health-based waits. The second is taught in the Aspire lesson, not fixed.

## Module 25 complete: Azure for .NET developers

All six lessons are written and measured. There was no Azure subscription, so each lesson runs the real Azure SDKs or the real Functions host against local emulators and stand-ins, and its code caption says which. Every app targets .NET 10. Each lesson has structure scenes from its own run:

- **Hosting .NET on Azure:** one minimal API packaged as a 160 kB publish folder and as aspnet, chiseled and Native AOT images (342, 182 and 64 MB). All three run as non-root user 1654 on port 8080. Start to the first healthy probe: 401 ms, 399 ms and 157 ms; working set 64 MB with JIT and 19 MB with AOT. Behind a forwarded-headers front end the app saw http and the proxy IP until `ASPNETCORE_FORWARDEDHEADERS_ENABLED`, then https and the client IP. `SQLAZURECONNSTR_Orders` read back through `GetConnectionString`. SIGTERM mid-request: a 10 s grace period finished it with exit 0; 1 s killed it with exit 137. The host comparison is descriptive, with no prices.
- **Managed identity:** Azure.Identity 1.21 against a local token endpoint. DefaultAzureCredential tried 9 credentials and failed after 27.3 s. A managed identity token came back in 190 ms, and user-assigned requests add client_id. The token cache made 0 requests across 100 calls. A role check went from 403 to 200 after the assignment. `AZURE_TOKEN_CREDENTIALS=prod` cut the chain to 3 credentials (21.5 s to fail), and `dev` to 6 (6 ms).
- **Key Vault:** the Secrets, Keys and Certificates clients against Lowkey Vault, pinned to API 7.6. The first call went 401, then 200 in 767 ms; the next took 13 ms. The configuration provider loaded in 89 ms with 7 requests, and a rotation was seen after 3.0 s.
- **Service Bus:** Azure.Messaging.ServiceBus 7.21 against the Service Bus emulator.
  - Sends: 234 per second one at a time; 2,000 batched in 82 ms.
  - Locks and duplicates: a lock expiry redelivered after 5.0 s. Duplicate detection: 3 sent, 2 received.
  - Dead-letter reasons: MaxDeliveryCountExceeded, the handler's own reason, and TTL.
  - Filters and sessions: subscription filters delivered 10, 4 and 2. Sessions kept per-order sequence.
  - Processor concurrency: 7.6 s at 1, 0.60 s at 32. Lock renewal turned 3 deliveries into 1.
- **Azure Functions:** an isolated-worker app (Worker 2.52) in the official host image with Azurite.
  - Cold start: 2.2 s to the first 200, against 2.4 ms for a warm request.
  - Processes: the host uses 182 MB and the worker 108 MB.
  - DI: one singleton, but a new function class per invocation.
  - Keys and bindings: 401 without a function key. HTTP to queue to blob took 921 ms.
  - Poison: a failing message reached the poison queue after 3 tries.
  - Queues: batchSize was overridden by an app setting, and polling backed off after the queue sat idle.
- **Durable Functions:** DurableTask extension 1.24.0 on the same host.
  - Replay: the orchestrator's first line ran 4 times; each activity ran once (16 history events).
  - Determinism: `DateTime.UtcNow` changed on each replay while `ctx.CurrentUtcDateTime` stayed fixed. The DURABLE0001 analyzer flagged it at build time.
  - Fan-out: 20 one-second activities took 1.2 s.
  - Retries: one activity succeeded on attempt 3; another's failure was caught as TaskFailedException.
  - Approval: approved at 2.1 s, or escalated by the timer at 9.9 s.
  - Crash: a container killed mid-chain re-ran only the in-flight step, 5 min later by default and 20.5 s with a shorter work-item visibility timeout.
  - Entities: 100 concurrent signals gave 100.

The glossary gained 37 module 25 terms (468 in all), and modules 1 to 25 are now checked as complete.

Slips found along the way:
- The sandbox blocks the real instance metadata address, so the managed identity lesson points the SDK at a local token endpoint.
- Lowkey Vault needs API version 7.6.
- The Functions host image found no keys until a file-based secrets store was mounted.
- Durable's built-in status URLs need `WEBSITE_HOSTNAME` outside Azure.
- Emulator timings are local only, and no lesson claims cloud latencies or prices.

## Module 26 complete: AI and agents in .NET

All eight lessons are written and measured. No language model was run: the sandbox blocked building a local one, and the user chose not to use a hosted API. So every lesson talks to a **scripted stand-in**: a small OpenAI-compatible server with fixed rules for replies, tool calls, citations and obeying injected instructions, with scripted latency and hashed bag-of-words embeddings. Each intro and code caption says so. Everything else is real: tokenizers, the client libraries, middleware, the MCP SDK, the vector store, the Agent Framework, evaluators and metrics. Every app targets .NET 10.

- **LLMs for .NET developers:** o200k and cl100k token counts (German 11 vs 16, Japanese 14 vs 21). A 20-turn chat sent 958 tokens on turn 20 and 10,040 in total. Sampling demos: at T=0.2, Friday 98.1 %; top-p 0.9 kept 4 of 7. Cosine scan of 100k vectors: TensorPrimitives 231 ms, plain loop 359 ms.
- **Microsoft.Extensions.AI:** MaxOutputTokens became max_completion_tokens on the wire. First streamed text at 200 ms (scripted). Pipeline: a cache hit in 8.6 ms with 0 requests, email redaction, and a `chat scripted-chat` span with gen_ai tags.
- **Semantic Kernel:** filters blocked Cancel (0 runs); auto function calling took 2 requests, with tools sent as Orders-GetStatus. A KernelFunction works as an AIFunction.
- **Function calling:** manual mode ran our code 0 times, automatic 1. Parallel calls took 525 vs 824 ms. A 5-iteration cap stopped a looping model at 6 requests. An approval gave 0 refunds on reject and 1 on approve.
- **RAG:** 10 help pages became 22 to 23 chunks in a VectorData in-memory store. Recall@3: 92 % fixed vs 83 % by heading; paraphrased recall@1: 25 %. Scores were 0.41 in scope and 0.08 out of scope ("I don't know"), and citations were checked in code.
- **Agentic AI:** Microsoft Agent Framework 1.29. A tool loop answered in 2 requests with 1 tool call. Session history grew 2, 4, 6, 8 messages, serialized to 1,281 characters and restored to 10. Workflows: sequential 497 ms vs concurrent 143 ms, and a handoff in 2 requests. Agent as tool: 4 requests. Approval: 0 refunds, then 1 after a session round-trip.
- **MCP in C#:** ModelContextProtocol 2.5.0. Schemas came from C# signatures. Connect: stdio 376 ms, HTTP 178 ms. 401 without a token, path traversal refused, and McpException messages reached the client.
- **Evaluating and securing AI features:** an email injection was obeyed with and without delimiters. Containment worked: read-only tools gave 0 deletions, approval left 1 pending. An output check blocked the phishing link. A pattern filter caught 3 of 8 attacks, with 2 false positives. BLEU/GLEU/F1 scored a wrong answer at 0.70/0.74/0.95 and a correct paraphrase at 0.05/0.08/0.25. A stand-in judge gave no score. OTel metrics: 379/319 tokens, p95 63 ms.

The glossary gained 40 module 26 terms (508 in all), and modules 1 to 26 are now checked as complete.

Slips found along the way:
- No real model: replies, tool choices and timings in this module are scripted, and hashed embeddings match words, not meaning.
- The Semantic Kernel InMemory connector (preview) needs VectorData abstractions 10.1; pinning 11.1 failed to load.
- Semantic Kernel's `AsAIFunction` is obsolete; a KernelFunction is already an AIFunction.
- MCP tools hide exception messages unless they throw McpException.
- An MCP server that wrote to stdout still worked with the C# client, which skipped the bad line.
- In Agent Framework workflows, every streamed update is a WorkflowOutputEvent, so stopping on the first one ends the run early.

## Module 27 complete: Interview drills

All five lessons are written and measured on .NET 10. Each answers interview questions by running them, and each has structure scenes from its own run. No language model was involved.

- **Junior-level questions:** override vs new (Woof vs "an animal"); struct copies (1 vs 99); boxing an int allocated 24 bytes, ArrayList 24,000 bytes for 1,000 ints; 20,000 string appends took 401 MB with += against 89 kB with StringBuilder; HashSet lookups 0.022 ms against 5.0 ms for List.Contains; LINQ re-ran a predicate 8 times for two counts; `throw e;` lost a stack frame; int.Parse with catch cost 1.7 µs per failure.
- **Mid-level questions:** 200 waits took 511 ms with await and 21 s with Thread.Sleep (the pool grew from 4 to 18 threads); `.Result` deadlocked on a single-threaded context; count++ lost about 4.7 million of 8 million updates; DI lifetimes and a captive dependency caught by validation; EF Core on SQLite took 52 commands (N+1) against 1; concatenated SQL returned 51 rows against 0; TestServer served 100 requests in 16 ms; JWT 401/403 and a token 2 minutes past expiry still accepted (5-minute ClockSkew); PasswordHasher v3 with 100,000 PBKDF2 iterations.
- **Senior-level questions:** the LOH starts at 85,000 bytes; ArrayPool removed 314 gen 0 collections; workstation 305 MB, server GC with DATAS 44 MB, without DATAS 1.3 GB; an HTTP hop cost about 800 times an in-process call; deterministic simulations of duplicate payments, outbox vs dual writes and retry jitter (155 against 1,000 retries in 10 ms); one W3C trace across two services; mean 61 ms vs p99 1,341 ms.
- **System design walk-through:** a URL shortener built on a minimal API and SQLite. Estimates (39 writes/s, 3,858 redirects/s, 3 TB, 7-character base62 codes); 201 and 302 responses; a memory cache took database reads from 20,000 to 0; click events in 35 batched transactions, with 11,039 dropped by a too-slow writer; server-sent events; 429 from rate limiting; 302 from cache and 503 with the database down.
- **Coding exercises:** 13 checks pass. Two-sum took 105 ms with nested loops and 0.80 ms with a dictionary; the same queries in LINQ and SQL (DENSE_RANK kept a tie); a bounded channel pipeline (2.4 s with 1 consumer, 0.16 s with 16); a thread-safe LRU cache at 69 ns per operation; a buggy snippet with double money, overflow, captured loop variables and async void (exit code 134).

The glossary gained 17 module 27 terms (525 in all), and modules 1 to 27 are now checked as complete. The tests of planned-lesson states now mark module 27 as planned through a test content source, since every real lesson is written.

Slips found along the way:
- `BoundedChannelFullMode.DropWrite` makes `TryWrite` return true even when it drops the item, so drops can't be counted that way.
- Server GC with DATAS (the default since .NET 9) used far less memory than workstation GC in this test.
- All timings are from one 4-core container; throughput figures are local, not production numbers, and the lessons say so.

## Module 28 complete: Interview drills II

Eight lessons with **124 interview drills** for a senior .NET developer, and a practice mode. Each drill has a 30-second spoken-style answer hidden until tapped, 2–3 follow-ups, a proof from a local .NET 10 run where one helps, and the trap: the answer that sounds mid-level. Every lesson also has its own runner and structure scenes. No language model was involved.

- **Practice mode:** each drill can be marked "knew it" or "again", saved in the progress store under `lesson/drill`. The recap lists the lesson's drills, and `#/practice` brings back the "again" drills (filters: Again, Not tried, All).
- **C# and runtime internals (16):** async allocated 72 bytes against 0 for ValueTask; sync-over-async took 3,036 ms against 214 ms; Span and stackalloc took 3,952 bytes to 0; structs took 31.3 MB to 8.1 MB.
- **ASP.NET Core and API design (16):** swapping authentication and authorization gave 401; 401 against 403; silent renames in versioning (Name=null); idempotency keys; liveness against readiness.
- **EF Core and SQL Server tuning (16):** run on a real SQL Server 2022 container. Covering index 317 to 4 reads; sargable 452 to 17; matching parameter types 627 to 3; parameter sniffing 306,435 against 1,687 reads; 200 plans against 1; deadlock 1205 and RCSI.
- **Low-level design (15):** a payment retry flow. Transient-only retries took captures from 761 to 944; the same idempotency key took double charges from 53 to 0; a circuit breaker took 233 calls to 7 during an outage.
- **Code review round (16):** fire-and-forget, `using` with a returned task, shared Random, culture and money, path traversal, off-by-one paging, each with a measured failure.
- **System design: rate limiter and notifications (15):**
  - Rate limiter: a fixed window admitted 200 at a boundary; 4 instances admitted 400; GET-then-SET admitted 371 against 100 with an atomic increment; 1 M token buckets took 139 MB.
  - Notifications: an urgent lane took login codes from 2,508 ms to 5 ms; dedupe took duplicates from 29 to 0; a bounded queue held at 1,000 where the unbounded one reached 19,950.
- **Microservices, Azure and production (16):** two Kestrel services, Polly.Core 8.9.1 and HybridCache.
  - Retries in three layers sent 27 calls to the database; a 300 ms timeout cut 100 requests in flight to 26.
  - Retry, a circuit breaker and a timeout let only 10 of 200 requests reach a failing service.
  - Ordering by key took out-of-order events from 842 to 0; a poison message was dead-lettered after 10 deliveries.
  - A stampede took 100 database calls, against 1 with HybridCache; a leak grew 11 MB per 10,000 requests, against a flat 12 MB with a bounded cache.
  - Spans traced a slow request: 331 ms, against 138 ms after the fix.
- **Leadership and project stories (14):** a STAR template and a C# story checker. On a generic outage story, the draft got 5 flags (53 % situation, 0 "I" against 7 "we") and the rewrite got 0 (45 % action, about 50 s spoken). The lesson includes no employer details.

The glossary gained 14 terms (539 in all), and modules 1 to 28 are now checked as complete. Content tests require each module 28 lesson to have 12–18 well-formed drills.

Slips found along the way:
- `Parallel.For(0, n, _ => { _ = ... })`: the `_` is the lambda's parameter, not a discard.
- `Task.Delay(1)` takes about 4 ms here, so a delay per item made a channel test take 76 s.
- SQL Server's parameter-sensitive plan optimization didn't trigger in this test, and the lesson says so.
- All timings are from one 4-core container and are local numbers, not production ones.

## Overhaul, phases 0 to 2 (done)

The plan is in [`OVERHAUL_PLAN.md`](OVERHAUL_PLAN.md). The programs behind the numbers are in [`tools/runs`](../tools/runs).

**Phase 0 and 1: engine and pilot.** The app runs on .NET 10. A simulation player (`SimPlayer`, `SimEngine`) plays, pauses, scrubs and steps through keyframes with a caption for each, asks for a guess first, can step through code next to the animation, and shows still frames when the reader prefers reduced motion. The pilot covered GC generations, inside async/await and resilience, plus the scenario engine with three incidents.

**Phase 2: the core backend.**
- **39 simulations in 31 lessons.** Seven have sliders, backed by small C# models (`SimModels`) that the tests compare with the measured runs.
- **22 scenarios**, 8 to 12 minutes each: slow after a deploy, thread-pool starvation, a memory leak, a regex at 100% CPU, a CPU limit, deadlocks, a blocking migration, parameter sniffing, double charges, stale prices, hourly expiry, a growing queue, duplicate and out-of-order messages, a hanging dependency, a rollout that breaks the old version, a restart loop, a flaky pipeline and more. Every chart, log and table comes from a local run, and each debrief shows the part of the program that matters.
- **Daily practice** (`#/practice/today`): five questions a day, due ones first. "Again" comes back tomorrow. "Knew it" comes back after 7 days, then after 16, 35 and 90; after an "Again" it starts with 3. A finished scenario returns the next day as a two-minute story to tell. The plan, the marks and the finished days stay in the browser.
- The scenario pages show the evidence and the decision side by side on wide screens and below each other on phones.
- **The player**: full screen on every screen size, with a side layout for phones held sideways, for simulations and diagrams alike. Space plays and pauses, R restarts, the arrow keys step in full screen and Escape leaves it.
- **Readable scenes**: code above a scene breaks into lines where a reader would break it, long table cells use two lines, and labels share the room by need. A picture ends where its drawing ends. References and arrows keep to the gaps between boxes. 2,025 tests, among them checks of all this for every scene in both layouts.

Slips found along the way:
- In the three pilot scenarios the best choice was always listed first. The order is mixed now, and a test checks it.
- The first CPU-limit run measured the warm-up, not the limit. With one processor .NET waits ten times as long before it optimises busy code, so a service limited to half a CPU stayed slow for 18 seconds after each start.
- Liveness checks that ask the database restart healthy pods. Moving the check to readiness brought the restarts from 6 to 0, although more requests failed while the database was away.
- Reading the whole table beat the covering index on the clock (27 against 44 ms) and lost on CPU time (74 against 41 ms), so the scenario shows both.
- On phones, pictures taller than the screen stuck to its top and covered the text below them, since redesign step D12. Only plain diagrams stick now, and they always leave room to read.
- Going in full screen from a diagram to a simulation left the page unable to scroll until a reload.
- Code and labels in scenes were squeezed on phones, in 181 steps to two thirds of their width or less, and 49 pairs of boxes overlapped. One note in the dictionary lesson ran under the buckets on wide screens.
- The circuit breaker simulation kept the label "closed" while the breaker was open.

## Overhaul, phase 3 (done)

**Frontend for .NET developers** (module 27): eight lessons with 35 simulations. The player learned new things to draw: a browser window with page elements in it, a timeline with bars and marks, and code in JavaScript, TypeScript, TSX, CSS and HTML. Everything was measured in Chromium with the programs in [`tools/runs`](../tools/runs).

- **How a browser renders:** one loop that reads and writes in turns took 1,607 ms against 8.6 ms in two passes; `transform` drew 30 of 30 frames while the page was busy, `left` none.
- **HTML and accessibility:** a clickable `div` answers 0 of 2 keys; a skip link takes 41 key presses to 3; axe-core found 6 of 12 planted mistakes.
- **CSS layout:** why a button stays grey, why the ellipsis needs `min-width: 0`, and why `z-index: 9999` loses.
- **The event loop:** a click during an export waited 311 ms, 16 ms with the work in pieces, and 4 ms with a worker. In Blazor WebAssembly `Task.Run` doesn't help: 304 ms.
- **JavaScript and TypeScript for C# developers:** large ids that change on the way, closures and `this`, dates that move by a day, and types that vanish at run time. An OpenAPI document turns C# records into TypeScript.
- **React rendering:** one letter ran 204 functions for a single change on the page; with the state moved down it was 1, with the React Compiler 2. The same page in Blazor rendered 200 rows with an object as parameter and none with plain values.
- **Effects and loading data:** two answers in the wrong order, five connections after five visits, a waterfall of 618 ms against 208 ms, and an error that takes seven seconds to show with the default retries. Blazor has the same race.

**Full-stack web apps with .NET** (module 28): eight lessons with 45 simulations, on Blazor and React side by side.

- **Forms:** the same rule in the page and in the API, field names that don't fit together, double submits with and without an idempotency key.
- **Signing in from a single-page app:** what an injected script can take from `localStorage` and what it can still do with a cookie; a backend for frontend with YARP.
- **Blazor render modes:** in every prerendered mode there is text after 0.32 s, but a click counts after 1.3 s (Server), 2.6 s (Auto) or 3.2 s (WebAssembly). A component that works on the first visit with Auto fails on the second.
- **Blazor components:** a timer without `InvokeAsync` ends the whole server process; `Action` leaves the parent at 0 where `EventCallback` shows 3; 50 visits without `Dispose` leave 50 listeners and 29 MB.
- **Blazor state and JavaScript:** a singleton shows Ada's basket to Grace; 100 JavaScript calls take 10.2 s one by one and 0.1 s in one; a pasted text over 32 KB ends the circuit.
- **Core Web Vitals:** the biggest picture after 2.7 s drawn by a script, after 0.7 s in the HTML and in a fitting size; 0.4 s on a fast computer is 6.4 s for others.
- **Bundles, compression and caching:** a start page from 428 KB to 58 KB, a second visit from 26 questions to one, an empty Blazor app from 7.6 MB to 2.2 MB by trimming, and AOT with six times the speed for nearly twice the size.
- **Testing a web app:** seven faults on four levels; `Task.Delay` turns 24 of 100 tests red, a shared customer 83 of 100.

**Three frontend scenarios** (25 in all):

- An order list with 10,000 rows: 19.2 s until it's there and 7.4 s of standstill per letter; with only the visible rows in the page 4.6 s and 0.14 s, with 50 rows from the server 2.8 s and 0.15 s.
- Signing in works on localhost and nowhere else: the same app under seven host names, the CORS rules with their messages, a browser that blocks cookies of other sites, and an attacking page.
- A Blazor portal that takes 37.4 s to open: 12.7 s with compressed files, 9.5 s with the Excel export on demand, half a second as a static page. Full trimming made the app half as big and cut out its own pages.

**Networking for .NET developers** (module 29): eight lessons with 44 simulations. A small program builds a line between two private networks on one computer, with the delay, the bandwidth and the loss of a real one, and everything runs over it: Kestrel, `HttpClient`, nginx, YARP, Caddy and a browser.

- **A request, from the name to the answer:** 437 ms for the first one on a line of 100 ms, 109 ms for the second. Twenty requests with a new client each take 8.5 s, with one client 2.4 s.
- **DNS:** a static client stays with the old server until it's switched off; a name without a dot at the end costs four questions in a pod.
- **TLS and certificates:** TLS 1.3 saves a trip; new files are in use after about 4 s if Kestrel knows their path, and never if the code loaded them.
- **HTTP/1.1, HTTP/2 and HTTP/3:** a hundred files take 2.0, 0.8 and 0.6 s; with one lost packet in a hundred, 36 % of the files are held up over HTTP/2 and 1.7 % over HTTP/3.
- **HttpClient in depth:** 2,000 ports are used up after 1.3 s; one shared client hands Ada's cookie to Ben; what the standard resilience handler does with a server that never answers.
- **CORS:** a token doubles the way to another origin (211 instead of 105 ms), for every address again; a 500 looks like a CORS error; an order from a foreign page arrives although it was "blocked".
- **Proxies, load balancers and time limits:** with round robin 48 of 60 callers stand at the one slow instance; an order is saved three seconds after the user has seen a 504; 51 of 600 orders fail if the app hangs up before the proxy does.
- **Connections that stay open:** nginx cuts a silent WebSocket after 59.8 s and holds back events until the end; without a pong nobody notices a cut cable; 3,000 people who come back at once make a normal page wait 6.3 s, and 52 ms if they throw dice.

**Three networking scenarios** (28 in all):

- The first day at a customer's: a firewall, a proxy, `NO_PROXY` that curl and .NET read differently, and a proxy that opens HTTPS.
- Payments that fail only in the evening: 300 new connections a second hold for hours, 700 for 24 seconds. The limit is 28,232 ports ÷ 60 s = 470 a second.
- A certificate that had been renewed and still ran out: the partners drop out one by one, and every dashboard stays green.

**Performance and production debugging** (module 30): eight lessons with 50 simulations. A small shop in `tools/runs/perf` can be given an illness by path: a hot processor, garbage, a leak, blocked threads, a lock, a missing connection. The official .NET tools are attached to it, and every number comes from there.

- **Slow: where do you look first?** five illnesses with the same complaint. The server says 4 ms, the customer waits 48: the time lies in the queue in front of it.
- **Vital signs with dotnet-counters:** `int.Parse` with a `catch` makes 228,000 exceptions a second and halves the throughput; an `UpDownCounter` shows 0 although 40 requests are waiting, because it only reports what has changed since the tool was attached; an observable gauge shows 40.
- **Traces and flame graphs:** one regular expression that's built anew for each request; 7,152 answers a second become 19,441.
- **Memory leaks and dumps:** a leak and a cache look the same for the first minutes. Five ways to forget an object, each with 1,000 of 1,000 still there; native memory grows by 600 MB while the heap stays at 1 MB.
- **Hangs, deadlocks and a starving thread pool:** four threads more a second, no answer for 43 seconds. 200 prepared threads hold for 200 callers and collapse with 400.
- **Less garbage on the hot path:** an export with `+=` makes 201 MB of garbage for a file with 104 KB, written straight into the response 1.4 KB, and 240 times as many a second.
- **Load tests and performance budgets:** a pause of two seconds; ten callers who wait for their answer report a p99 of 9 ms, 250 new ones a second 1,910 ms.
- **Diagnosing in production:** who gets in through the diagnostic port, what each look costs (a trace nothing, a gcdump of ten million objects 1.6 s of standstill), tools for a container without tools, and a password in plain text in a crash dump.

**NoSQL and search** (module 31): six lessons with 35 simulations. The same shop in PostgreSQL, Redis, the Cosmos DB emulator and Lucene, with a million products for the search (`tools/runs/nosql`). What the emulator can't show, prices, several partitions and several regions, comes from a model with the numbers of the documentation, and is labelled as one.

- **Choosing a data store:** a page takes 0.17 ms with joins, 0.11 ms as a document and 0.12 ms from Redis, so speed isn't the reason; a new name changes 1 row or 3,336 documents. Writing into two stores loses 60 of 5,000 orders without an error, an outbox none.
- **Modelling documents:** five reads 18 ms, one document 3.7 ms; a product with all its reviews in it sends 7.7 GB until it hits the 2 MB limit; without an ETag half of all changes are lost.
- **Cosmos DB: partition keys and request units:** the day as a key turns 64 % of the writes away, shop and customer none; a question without the key gets dearer with every partition.
- **Cosmos DB: consistency and the change feed:** 100 ms after a write three of four readers still see the old state in another region; five changes are one entry in the feed and a delete is none.
- **How search works:** `LIKE '%lamp%'` finds clamps as well and "lamps" not at all; an inverted index answers in 4.6 instead of 601 ms; the wrong analyzer on one side finds 0 of 33, without an error.
- **Search in practice:** page 50,001 takes 2,124 ms, or 76 ms with "after the last one"; rebuilding in place gives wrong answers for four seconds, an alias for none; six judged questions raise a mark from 0.64 to 0.94, and one change that sounded good lowered it.

**One data scenario** (29 in all): a database bill that tripled although nobody had changed the code. A throughput raised for Black Friday had divided the container into 20 partitions, and one question without its key pays for each of them.

**EF Core and SQL** (module 10, two new lessons with 12 simulations; `tools/runs/schema`, SQL Server 2025 in both editions):

- **Zero-downtime migrations:** a renamed column costs 464 of 2,106 requests during a deploy; in steps that fit both versions, none. A required column with a default takes 8 ms in the Enterprise edition and 24 seconds in Standard, with five million rows. A million rows filled in by number: 5.6 seconds, and nobody waits more than 0.15.
- **Temporal tables and auditing:** a sale that changes one number copies the whole row into the history, 563 MB for 60 MB of products. A version counts from the beginning of its transaction, so the history shows a price that no customer ever saw.

**Security** (module 18, one new lesson with eight simulations; `tools/runs/owasp`, `tools/runs/secrets`): **the OWASP Top 10 of 2025 in one small shop**, each of the ten as something a customer named Nora really does. Forbidding words such as `localhost` doesn't stop three of the addresses that lead inside; a sign-in without an account answers in 0.5 instead of 69 ms and so gives away who has one.

**APIs in practice** (module 32): four lessons with 29 simulations (`tools/runs/versions`, `background`, `uploads`, `graphql`).

- **API versioning and contracts:** twelve changes against three old clients. Five of them come out wrong without a word in C#.
- **Work in the background:** 100 mails and a deploy: 4 arrive with a forgotten task, all 100 with a queue that finishes, and after a power cut only what was written down. In .NET 10, `ExecuteAsync` no longer holds up the start (0.26 instead of 3.3 seconds).
- **Files: uploading and streaming:** a film of 200 MB needs 1,045 MB of memory as base64 and 72 MB as a stream. After a break at 180 MB, blocks send 202 MB in all instead of 380.
- **GraphQL with Hot Chocolate:** 20 products make 41 SQL commands, with a DataLoader 3. A question of 157 characters gets an answer of 73 MB.

**Testing** (module 12, three new lessons with 20 simulations; `tools/runs/containers`, `contracts`, `playwright`):

- **Real databases in your tests:** of ten real mistakes, the in-memory provider lets all through, SQLite four, PostgreSQL two, and two good lines of code turn red on a stand-in. 48 tests against a real SQL Server take 1.4 seconds.
- **Contract tests between services:** a contract finds six of nine breaking changes without a false alarm, comparing the OpenAPI files five with two false alarms, a typed-in answer none.
- **Playwright in depth:** the shop runs inside the test program, so a test can wait half an hour in 59 ms. Failing requests on purpose finds "Thank you! Order undefined".

**Cloud infrastructure and delivery** (module 33): six lessons with 32 simulations. Terraform and Docker, Bicep and the Azure SDKs are real; what only exists in Azure comes from the documentation and is labelled.

- **GitHub Actions in depth:** the pipeline of this very site. It had installed the build tools for the wrong .NET version since 15 December and still ended green: 1,187 instead of 499 kB for the runtime, mentioned in line 3,212 of a log. Repaired, and faster: 109 instead of 140 seconds.
- **A pipeline that nobody can hijack:** a pull request whose title turns into three commands; eight findings in this repository's own pipeline, now none.
- **Terraform:** a disk gets a new name, and 500 orders are gone. Fourteen mistakes: `validate` finds six, `test` four more.
- **Bicep:** one line less in the file, and a setting somebody made in the portal disappears. Fourteen mistakes: four stop the build, five are only a warning with exit code 0.
- **Azure networking for developers:** one name with two answers, rules that are read in order, and why a private endpoint doesn't close the front door.
- **What does it cost?** 44 log lines for an answer of 45 bytes, 887 GB a month instead of 185. With a buffer per request, 116 lines instead of 1,400 tell more about the two that failed.

**Logging and observability** (module 23, one new step in **Metrics**): how much may go wrong. A month's error budget, day by day: twelve minutes with everything down cost 39 % of it, one faulty server of many 34 %, and nobody had noticed that one.

**Six more scenarios** (35 in all):

- **Two on security:** a payment key that comes back after the history was cleaned, because a colleague still had an old copy; and an invoice number that's one digit further.
- **Two on Azure:** a cold start that sends the first customer of the day two invoices (6.5 seconds, 3.3 with less to do), and a `Contributor` who may do everything except read a file.
- **One on observability:** 138 alerts in a month, 120 of them at night, and the one that mattered was turned off. Rules on what customers feel ring four times, each time for a reason (`tools/runs/alerts`).
- **One on AI:** an assistant that quotes a rule that's no longer valid. With the same questions, 19, 38 or 48 of 60 answers can be right, depending only on what the search hands over (`tools/runs/answers`). There's no language model in it, only a stand-in that reads perfectly.

The glossary has 331 new terms in this phase (870 in all).

Slips found along the way:
- The share card still said "14 modules" and ".NET 9". It names no numbers of its own any more, and a test compares the ones in the README with the course.
- The first measurements of a click looked instant, because the time of the event was taken when the page woke up. Now one clock covers both.
- `scheduler.yield()` lets clicks in but no timers, so a timer can't end the work. The lesson shows that.
- Without a caching rule a browser asked for all files in one run and for none in the next. It takes a tenth of the file's age as its lifetime, so both are right; the run now sets the date of the files.
- `MapFallbackToFile` sends no caching rule, not even with `MapStaticAssets`. A page opened by a deep link can get stuck in a cache.
- The helper that pretends to be a slow line hung up before its last bytes had arrived. Large downloads broke off; now it delivers them first.
- A browser that is told to ignore certificate errors doesn't remember the answer to a preflight. The first run therefore showed six questions for six calls to one address; with the certificate accepted properly it was one.
- The first comparison of HTTP/2 and HTTP/3 was unfair: TCP used BBR and QUIC used Reno. Both use Reno now.
- `dotnet-counters` shows totals in its live view and changes per second in its file. A file is therefore no place to read the number of threads from.
- A helper container that sees the app's processes but not its `/tmp` can't connect with `-p`. It works through `/proc/1/root/tmp` with `--diagnostic-port`.
- A rule for `dotnet-monitor` that should react to slow requests never fired in two runs. The lesson only shows the one that did.
- The lesson on documents first said that there's no transaction over two partitions in Cosmos DB. That has changed: distributed transactions are a public preview. The lesson says both now.
- The Cosmos DB emulator reports a price of 1 for everything and has a single partition. No lesson takes a price from it.
- Boxes in the drawings showed `**` and backticks literally in five places, and two boxes covered the edge of their neighbour. Two new checks look for both in all lessons.

- The pipeline of this site ran green for ten days with the wrong build tools. It now fixes the SDK version, and checks the size of the result instead of trusting that no command has failed.
- One commit took 668 files of build output into the repository. They're gone from the tree and the folder names are ignored, but the history still carries them. Before each commit, the list of files and its size are looked at now.
- A folder for a new run had the name of an old one, and two files were overwritten. Git had them; the new run got another name.
- The stand-in for the assistant was first given a limit, "only answer if enough of the question was found". It threw away 18 right answers to avoid 8 wrong ones. The scenario shows that instead of recommending it.
- Customers' words on the help pages brought 22 of 22 right, as long as the same questions were asked. With other questions about the same things: 16 before, 16 after.
- In the log view of the scenarios, the time wrapped on a phone when the message was long. And the bars of a trace had a different scale in each row; they share one now.
- Code inside bold text had shown its backticks since the first lessons, and 19 new texts showed `\n\n` instead of a new paragraph. The checks had looked at sizes and overlaps, but never at the words. A walk over all 1,998 pages found 446 places; a test now looks at every text of the course.
- Eleven pages were wider than a phone's screen, because a long name such as `ASPNETCORE_FORWARDEDHEADERS_ENABLED` couldn't wrap. Now it can.

## Module 34: How I built Redis in .NET (done)

Four lessons on the code of `redis-clone-dotnet`, with every number from a run of that code (`tools/runs/redisclone`). In the course the module comes before the drills, which are 35 and 36 now.

- **Parsing RESP with Pipelines and Span:** `SET` in 38 bytes, cut at all 37 places, is read correctly every time; strings cost 190 ns and 329 bytes per command, slices 54 ns and none; a kept slice shows somebody else's bytes; starting again with every read makes 100,000 arguments take 675 instead of 1.2 ms; 100 commands per write bring 709,950 a second instead of 21,183.
- **A skip list for sorted sets:** three visits instead of seven to find Gus; 31 comparisons among 100,000 members and 40 among a million; spans give the place in 0.93 µs, a `SortedSet<T>` needs 298 because it counts, but it inserts twice as fast.
- **Surviving a crash: log and snapshot:** after `kill -9` the log misses nothing, whatever the fsync setting, and a snapshot every second misses 13,571 of 57,362 writes; `always` gives 4,178 writes a second to one client and 59,848 to 50, because one fsync serves 16; copying the references of a million keys stops everybody for 232 ms; a rewrite makes 61 bytes out of 2.5 MB.
- **Waiting without a thread: BLPOP and streams:** 5,000 clients in `BLPOP` need 24 threads; in 2,000 races between job and timeout nothing is lost; workers that crash lose 10 of 100 jobs with `BLPOP` and none with `BLMOVE` or a consumer group.

Notes:
- A power cut wasn't tried out. The lesson says so, and says what follows from the page cache.
- The first runs of `lost`, `race` and `kill` used the same ports side by side and mixed up their numbers. Every server takes a free port of its own now.

## Module 35: FDE I: Discovery and scoping (done)

The first of six modules for forward deployed engineers: people who build at the customer's, with the customer's systems and data. All of them tell one story, an ordering portal for a wholesaler of spare parts whose order system is from 2009. The customer, the data and the assumptions are made up; the programs behind the numbers are real (`tools/runs/discovery`). The drills are modules 36 and 37 now.

- **The first meeting:** seven people say how things are, and 78,187 orders say something else in almost every point; averaged over a day there are 13 orders an hour, and between 8 and 9 on the worst Monday 181; what to ask, whom, and what goes out in writing the same evening.
- **From a wish to a plan:** 31 wishes, cut into slices that somebody can use; with the risky piece first you know after 17 days instead of 32 whether it works, with single days of trying after two; one day of trying shows that reading all prices takes 2:25 hours one by one and 3:14 minutes by the hundred; the order of the work alone saves twice as many hours.
- **How long will it take?** Seven pieces add up to 34 days, and not one project in a hundred is done by then: half need 46, 85 of 100 are done in 52, or 58 if the bad luck comes together. Four people who are each 80% sure make 41%. Three sliders to try it out.
- **Saying no, with options:** fourteen "half days" are almost 24; a correction of one line, merged into seven copies of the code with real git, is right in three of them; the same wishes as settings are right in all seven.
- Scenario in the new area "At the customer's": *Live in two weeks, and the handbook is from 2014*. Three of ten calls answer as described, and a price as text turns 12.40 into 1,240 on a computer that is set to English.

Notes:
- The histogram first said that 34 days are kept in 0.6% of all cases, because every piece was independent. That's too kind to the plan and too hard on it at once: with pieces that go wrong together it's 13%, but the late end is six days later. The lesson shows both.
- `git merge` went through in one copy and left the mistake in it, because this copy did its own rounding. That wasn't planned, and it's the best part of the lesson.
- Code in four more languages has colours now: SQL, XML, shell and ini files.

## Module 36: FDE II: Connecting to customer systems (done)

The portal from module 35 has to talk to what's already there: a SOAP service, a file in a folder, messages in both directions, the customer's own logins, and an API that wants to be left in peace. Everything ran for real, each time against a stand-in for the other side (`tools/runs/soap`, `nightlyfiles`, `webhooks`, `sso`, `limits`). The drills are modules 37 and 38 now.

- **The old system speaks SOAP:** an envelope looked at on the wire; fields in the wrong order arrive as zero without an error; errors with their text inside; what a client costs that's made anew for each call; dates without a time zone.
- **A file in a folder, every night:** a file that's still being written gives you 1,197 of 48,041 lines and says nothing; the wrong encoding breaks 10,696 names; cutting at semicolons makes 296 articles wrong without an error; an import that dies at 30,000; five questions at the door stop eight of eight accidents.
- **Webhooks, in and out:** the signature belongs to the bytes that came; answer first and work afterwards, but only after writing it down; twice at the same moment; an old message that arrives late; and as the sender: ten attempts over three days, a queue for each customer, and no way to addresses inside. With a model to try out attempts and outages.
- **Their login, your app:** the four hops of a sign-in; why an e-mail address isn't an identity; the day on which the customer changes their keys; three letters that a self-written SAML check lets in; a cookie that grows until the proxy says 502; and who tells you that somebody has left.
- **They allow 50 calls a second:** 1,191,457 calls for 48,000 articles aren't a second faster than 48,000; `Retry-After` makes everybody come back at the same time; a brake of your own, in one place for all servers; lists and changes instead of single calls: five calls instead of a million. With a model of a night.
- Scenarios: *Their API gives up at 50 calls a second, and our sync wants 500* (a server with ten places that doesn't tell anybody), *Cancelled on Tuesday, at the door on Wednesday* (a late message isn't a duplicate), *3,112 articles are gone, and every import says "success"* (a new column, and 344 articles that had been missing for two years).

Notes:
- The brake that goes by the time of the answers first got stuck at one call at a time: a single lucky answer had set its idea of what's normal. It goes by the middle of 20 now, and the scenario says why.
- After 20 minutes of far too many calls, the stand-in needed almost five more minutes until it was usable again: 14,000 calls were still in its queue, and nobody was waiting for them.
- The 344 articles weren't planned. The old import in the scenario skipped every name with a semicolon in it, from the first day on, and the comparison of the two imports found them.

## Module 37: FDE III: Moving their data (done)

An order system from 2009 has to move: 12,359 customers, 1.3 million orders, 4.6 million lines, with everything that collects in 17 years. The old system is made up, everything that happens to it ran for real on SQL Server 2025 in a container (`tools/runs/moving`). The drills are modules 38 and 39 now.

- **What's really in the old system:** asking the data before anybody writes a loader; four seconds of questions find nineteen kinds of surprises, the other way needs twenty starts; dates that never were, 270 customers with the address x@x.de, a status that's in no handbook.
- **From the old fields to the new ones:** eleven rules on a list that the customer can read, each with the name of whoever decided it; what no rule fits is put aside and not guessed; the same company twice; a price for a hundred pieces; ids that stay the same in each rehearsal.
- **Six million rows, and the plug is pulled:** 67 minutes or 35 seconds; 1,770 MB or 205; a bulk copy that doesn't ask foreign keys; a loader that's killed twelve times and still has everything exactly once, because rows and bookmark are written together. With a model of a line that keeps breaking.
- **Is it all there?** Eight mistakes built in on purpose, and which check sees which one; the sum is right to the cent and 205 of 207 months are wrong; one cent in 1.3 million orders found with two queries; `CHECKSUM_AGG` that doesn't notice 9,996 wrong customers. With a model of what 100 samples are worth.
- **The weekend on which it happens:** at once or bit by bit, with the case of the bank TSB; three rehearsals; 888 of 3,972 changes that the column CHANGED doesn't know about; 491 rows written after the freeze; the last decision, worked out backwards; and a way back that gets longer with each hour.
- Scenario: *Halfway through the weekend, the totals are off by 0.3%*. 27.8 million too little and 34.9 million too much, and an explanation that fits to 0.2% and is wrong.

Notes:
- That explanation wasn't planned. The totals that two people have typed over for years make up almost exactly the difference that two quite different mistakes leave behind. It came out when the difference was taken apart for the scenario.
- February stays right when all times go through UTC, and so did February 2015: the 1st of February and the 1st of March were Sundays in both years, and nobody orders on Sundays.
- In the animations, two plans (which warehouse changes when, and the weekend by the clock) are marked as models. Everything else in the module was measured.

## Module 38: FDE IV: Installing at the customer’s (done)

The portal leaves the office. It's installed behind somebody else's firewall, in a house without internet, as a service on somebody else's server, and in the end at forty customers at once. Everything ran for real (`tools/runs/onsite`): network namespaces with a firewall, a server with a real systemd in a container, the OWASP core rule set, five kinds of Linux, and forty databases on SQL Server 2025. The drills are modules 39 and 40 now.

- **Behind their firewall:** a call that's refused after 56 ms, and one that takes 100 seconds; ten errors in the words of the network team; a "doctor" that asks eight questions in five seconds; a firewall that takes 6 of 40 honest remarks for an attack, and refuses PUT.
- **A delivery without internet:** "self-contained" runs on none of five bare Linux systems; an image with one wrong byte is "loaded", with exit code 0; a list, a signature, and a key that takes another way; 14.7 MB or 0.2 for the next version; 283 findings or 26.
- **Your program as a service:** the same files, and 12,5 kg becomes 125; five starts in 2.5 seconds and then never again; a worker that throws and ends with exit code 0; what an intruder can do, as root, with an account of its own, and locked in. With a model of a database that comes later.
- **Their settings, their secrets:** an update that overwrites their address; "Proxi" is ignored, "30" means thirty days, two lists become a mixture; four places for a password, and Anna can read two of them; a semicolon in it; five ways to get rid of a certificate error, and what each of them is worth.
- **One for all, or one for each?** Ten ways to read the orders of forty customers in one table, and five of them show those of others, up to 984,616; the same with a rule in the database; a page takes 4.2 seconds while somebody else runs reports, and 3 ms with a limit for each customer; giving one customer yesterday back.
- **Forty customers, one update:** ask the databases and not the list; numbered steps; one customer whose data doesn't fit, found in 33 ms a week before; an index that stops the shop, and an edition that can't do it any other way; rings, with a model to try them out; a setting instead of a copy.
- Scenarios: *Some orders come back with a 403, and your log is empty* (an honest remark has 15 points, a real attack 10), and *Their security team blocks your container registry* (the direction is what was forbidden, and the same image has ten findings more after four days).

Notes:
- "Runs anywhere" first looked better than it was: on two of the five systems the program printed six lines before it died, and only those had been looked at.
- The update program in the last lesson first had a mistake that only its own test found. A lock that belongs to the session stays on the connection when that goes back into the pool, and the next one waited for a minute, for nothing. It's one of the traps now.
- Libraries in a layer of their own only stay the same if the dates of the files are fixed. With a build cache you don't notice that, on an empty build machine you do.
- Marked as models: two examples (whose file is it, and a copy for each wish), one comparison (three ways to keep customers apart), and the two with sliders. Everything else in the module was measured.

## Module 39: FDE V: Debugging on a machine you can’t touch (done)

Now it runs in forty houses, and something breaks in one of them. You can't get in, and the only witness is a crooked photo. Everything ran for real (`tools/runs/afar`), with a made-up customer: a week of logs with 14 secrets in them, SQL Server 2025, two containers, real browsers. The drills are modules 40 and 41 now.

- **"It doesn't work, see photo":** from a photo to eight lines in 138,755; seven refusals and five buyers behind one complaint; five patterns that leave 9 of 14 secrets in the log, and an allowlist that leaves none and still answers all six questions; two clocks that are 220 seconds apart, put right with a single call.
- **Here it works, there it doesn't:** 32 differences, and two of them have to come together. One at a time finds nothing, always the half finds them in 12 tries. With a model of how long you'll be on the phone, and commands that break on the way because a chat turns the signs into nicer ones.
- **"It hangs again. We'll restart it":** three looks at the threads, half a second each; four sizes of dumps, 9 to 638 MB; what's in them that nobody expects; an address that becomes a line, with the files of the right version only; and the cure, a queue and a time limit.
- **"From the 13th on, it's broken":** a report that's wrong from the 1st to the 12th and only fails from the 13th on; 583 countries and languages; a Swedish minus; three languages that find all nine faults when no two can; a strict German database in seconds.
- **Here fast, there slow:** 401 questions, 0.2 seconds or 4.1; seven megabytes that don't mind the distance; eight numbers, here and there; a name server that says nothing for five seconds; and a test that counts instead of measuring time. With a model to try out.
- Scenarios: *Every delivery in India comes a day early* (the right repair would have made 56 of 88 orders wrong, because people had helped themselves), and *Since Monday, every page takes four seconds* ("we haven't changed anything").

Notes:
- A password that comes from an environment variable is even in the smallest kind of dump, the one that's documented as the one without personal data. In the first try it was there for a silly reason: the made-up log had it as a text in the program itself. So the run was repeated with random passwords, one from a file and one from a variable. The one from the file is only in the large dumps.
- `dotnet-stack symbolicate` 11.0 answers "line 20e" for an address with a letter in it. That looked like a mistake in the run, but it's one in the tool: its pattern only reads digits. The lesson says so, and there's a small lookup of its own in the run.
- No pair of languages finds all nine faults. All 583 were tried against each other.
- Marked as models: the two with sliders, and six examples. Everything else was measured.

## Next

- Phase 4 goes on: demos and handover, and the interview drills for this job. See the plan.
