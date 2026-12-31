# Under the Hood .NET

An interactive .NET interview-prep course. Every lesson is a short sequence of steps over an animated diagram
that builds up as you press **Next**: the host starting the runtime, IL turning into native code, objects moving
between GC generations, requests flowing through middleware. Each lesson ends with how to answer the topic in an
interview, a C# sample, common traps and a short quiz.

- **Stack:** Blazor WebAssembly on .NET 10, published as a static site to GitHub Pages by GitHub Actions.
- **No backend, no login.** Progress and theme live in the browser's `localStorage`.
- **Linkable steps:** hash routing, so any step has its own URL, e.g. `#/clr-basics/3` or `#/clr-basics/recap`.
- **Data-driven:** lessons are JSON files. Adding one needs no UI code.
- **Simulations:** some steps carry a playable animation (play, scrub, speed, guess first, a code stepper, and sliders
  backed by small C# models). Their numbers come from local .NET 10 runs.
- **Scenarios** (`#/scenarios`): production incidents to work through, with charts, logs and traces as evidence, a
  decision at each stage, and a debrief that shows the program the evidence came from.
- **Daily practice** (`#/practice/today`): five interview questions a day. "Again" brings a question back tomorrow,
  "Knew it" brings it back later each time, and a finished scenario comes back as a story to tell out loud.

Curriculum: 40 modules from the .NET platform and C# basics through SQL, security, Redis, messaging, real-time and push notifications,
observability, Docker and Kubernetes, Azure and AI, to the frontend (the browser, JavaScript, TypeScript, React and Blazor), networking,
production debugging, NoSQL and search, APIs, cloud infrastructure, and a Redis server written again in C#, ending with interview drills. On top of that, 42 scenarios from production.
See [`docs/PROGRESS.md`](docs/PROGRESS.md) for what is live, and [`docs/SOURCES.md`](docs/SOURCES.md) for the pages behind limits and prices.

## Screenshots

| Home | A lesson step: the stack and the heap after an `await` |
| --- | --- |
| ![Home page](docs/screenshots/home.png) | ![Lesson step with the stack, the heap and the references between them](docs/screenshots/lesson-step.png) |
| **A simulation with sliders** | **A scenario: read the evidence, then decide** |
| ![Kafka simulation: four consumers share three partitions](docs/screenshots/simulation.png) | ![Scenario stage with a chart, a log, a table and four choices](docs/screenshots/scenario.png) |
| **Daily practice** | **On a phone, dark theme** |
| ![Daily practice with an interview question and its answer](docs/screenshots/daily-practice.png) | ![Circuit breaker simulation on a phone](docs/screenshots/phone-dark.png) |

## Run it on a Mac

1. Install the .NET 10 SDK, either from <https://dotnet.microsoft.com/download/dotnet/10.0> (pick the Arm64
   installer on Apple silicon, x64 on Intel) or with Homebrew:

   ```sh
   brew install --cask dotnet-sdk
   dotnet --list-sdks                 # should show a 10.0.x SDK
   ```

2. Clone and run:

   ```sh
   git clone https://github.com/jayeshc414/dotnet-under-the-hood.git
   cd dotnet-under-the-hood
   dotnet watch --project src/UnderTheHood
   ```

   `dotnet watch` opens the site (usually <http://localhost:5000> or the port it prints) and reloads when you edit
   files. Use `dotnet run --project src/UnderTheHood` if you don't want hot reload.

3. Run the tests:

   ```sh
   dotnet test
   ```

4. Optional: build what GitHub Pages serves. Publishing trims the app fully and relinks the WebAssembly
   runtime, which needs the WebAssembly build tools once (CI installs them too):

   ```sh
   sudo dotnet workload install wasm-tools
   dotnet publish src/UnderTheHood -c Release -o publish
   cd publish/wwwroot && python3 -m http.server 8080   # then open http://localhost:8080
   ```

`global.json` asks for a .NET 10 SDK and takes the newest one of version 10 (`rollForward: latestFeature`).
It doesn't move on to .NET 11 by itself: the WebAssembly build tools have to belong to the version the app is
built for. With the wrong ones, publishing succeeds too, but the runtime is 3.0 MB instead of 1.3 MB.

## Visual checks

`tools/visual/screens.js` takes 80 screenshots: the home, lesson step, a tall lesson scene, recap, module, glossary, progress and
about pages at 1440×900, 1024×768, 820×992, 390×844 and 360×740, in light and dark. Motion is paused so runs
are repeatable. It fails if a page throws an error, scrolls sideways or crops the diagram.

```sh
npm install --no-save playwright && npx playwright install chromium   # once
cd publish/wwwroot && python3 -m http.server 8080 &                    # from step 4 above
cd ../.. && node tools/visual/screens.js http://localhost:8080/ artifacts/visual/after
```

To review a change, run it once on the old build into `artifacts/visual/before` and once on the new one, then
compare the two folders side by side or with an image diff tool. `artifacts/` is ignored by git.

The social share image `src/UnderTheHood/wwwroot/og.png` comes from `tools/visual/share-card.html`;
regenerate it with `node tools/visual/share-card.js` after changing the card.

## Project layout

```
src/UnderTheHood/            Blazor WebAssembly app
  App.razor                  hash router: picks the page from #/...
  Pages/                     Home, Module, Lesson (player + recap), Scenarios, Scenario, Practice, Daily (today's
                             practice), Progress, Glossary, Search, About
  Components/                DiagramView, SimPlayer, EvidenceView, StepTimeline, QuestionCard, Quiz, CodeBlock…
  Components/Scenes/         drawings of one kind of thing: stack and heap, hash table, joins, boxes and sequences
  Services/                  HashRoute, DiagramEngine, SimEngine, SimModels, ScenarioRules, ContentService,
                             ProgressService, PracticeService, ReviewSchedule, SearchService, BrowserClock,
                             CSharpHighlighter, InlineText, ThemeService, INavigator; SceneText, SceneFit,
                             EdgeRoutes and PointerRoute lay out the scenes
  Models/                    Course, Lesson, Diagram, Sim, Scenario, ProgressData (+ source-generated JSON context)
  wwwroot/content/
    course.json              the outline: every module and lesson
    glossary.json            glossary terms
    lessons/<id>.json        one file per lesson
    scenarios.json           the scenario list
    scenarios/<id>.json      one file per scenario
tests/UnderTheHood.Tests/    xUnit + bUnit tests, including content validation
tools/runs/                  the programs behind the simulations and scenarios, and how to run them
.github/workflows/ci.yml     build, test, publish; deploy to Pages from the default branch
```

## Add a lesson

1. **Outline.** In `src/UnderTheHood/wwwroot/content/course.json`, find the module and the lesson entry (or add
   one). Ids are lowercase words joined by hyphens, unique across the course, and must not be `module`,
   `progress`, `glossary`, `search` or `about`. Set `"available": true`. The optional `"topics"` list holds the
   lesson's key subtopics, shown on the module page; planned lessons must list 3 to 7.

2. **Lesson file.** Create `wwwroot/content/lessons/<id>.json`. The title must match the outline.

   ```jsonc
   {
     "id": "gc-generations",
     "title": "GC generations",
     "intro": "One or two sentences shown on step 1.",
     "diagram": {
       "width": 800, "height": 420,               // the SVG coordinate space
       "elements": [
         { "id": "gen0", "kind": "zone", "x": 20, "y": 40, "w": 240, "h": 300, "label": "Gen 0", "tone": "green" },
         { "id": "obj",  "kind": "chip", "x": 40, "y": 100, "w": 90, "h": 28, "label": "order", "tone": "pink" },
         { "id": "gen1", "kind": "zone", "x": 280, "y": 40, "w": 240, "h": 300, "label": "Gen 1", "tone": "amber" },
         { "id": "a1",   "kind": "arrow", "from": "gen0", "to": "gen1", "label": "promote", "dashed": true }
       ]
     },
     "steps": [
       {
         "title": "Objects start in gen 0",
         "text": "Paragraphs are separated by a blank line (\\n\\n). Use **bold**, *italic* and `code`.",
         "show": ["gen0", "obj"],                 // visible from this step on
         "focus": ["obj"]                         // emphasised on this step only
       },
       {
         "title": "Survivors are promoted",
         "text": "…",
         "show": ["gen1", "a1"],
         "flow": ["a1"],                          // a packet runs along this arrow on this step only
         "change": [{ "id": "obj", "x": 300, "label": "order (gen 1)", "tone": "amber" }],  // moves animate
         "question": {                            // optional; must be answered before Next
           "prompt": "Why…?",
           "options": ["A", "B", "C", "D"],
           "answer": 1,                           // zero-based
           "explanation": "Shown after answering."
         }
       }
     ],
     "wrapUp": {
       "interviewAnswer": "How you would say it in an interview.",
       "codeCaption": "Program.cs",
       "code": "Console.WriteLine(\"C# sample\");",
       "traps": ["At least three common mistakes."]
     },
     "quiz": [ { "prompt": "…", "options": ["…", "…"], "answer": 0, "explanation": "…" } ]  // 3 to 5
   }
   ```

   Element kinds: `box` (label + optional `sub`), `zone` (dashed container), `chip` (small pill, good for objects
   that move), `text` (centred at x, y) and `arrow` (joins two non-arrow elements and follows them when they move;
   `curve` bends it). Labels may contain `\n` for extra lines. Tones: `slate`, `teal`, `blue`, `violet`, `amber`,
   `red`, `green`, `pink`. Elements are hidden until a step shows them, unless they have `"visible": true`.

   Step changes are cumulative (`show`, `hide`, `change`); `focus` and `flow` apply only to their own step.
   Positions animate with CSS transitions, so moving a chip is all it takes to animate an object.

   Instead of a diagram a lesson can have a **scene** (`"scene"` with a type, and a frame in each step; see
   `Models/Scene.cs`, and `stack-and-heap.json` or `sql-joins.json` for examples). Any step can carry a **simulation**
   (`"sim"`; see `Models/Sim.cs`, and `gc-generations.json`). Both give a position for wide and for tall screens. Long
   code and long table cells break into lines, lines between boxes find their own way, and the tests fail when a text
   has too little room, two boxes touch or a line runs over a box.

3. **Glossary (optional).** Add terms to `content/glossary.json` with the lesson id in `lessons`.

4. **Check it.** Run `dotnet test`. The content validation tests fail with the lesson id and the problem if an
   element id is wrong, something is outside the canvas or never shown, a quiz has the wrong size, or a file is
   missing. The code sample is also **compiled with Roslyn** (C# 13, implicit usings, nullable on); if it needs
   NuGet packages or ASP.NET Core, set `"codeStandalone": false` in `wrapUp` to skip that check. Then
   `dotnet watch` and step through the lesson at `#/<id>/1`.

## Deployment

`.github/workflows/ci.yml` runs on every push and pull request. Two jobs run side by side: `test` builds the
app and runs the tests; `publish` installs the WebAssembly build tools, publishes, and fails if the runtime
got too big. When both are green on the default branch, `deploy` puts the site on GitHub Pages. One-time
setup: in the repository's **Settings → Pages**, set **Source** to **GitHub Actions**. The workflow rewrites
`<base href>` to `/<repository-name>/` at publish time.

## Content accuracy

Lessons describe current .NET (runtime, C# and ASP.NET Core as they ship today) and call out where .NET Framework
differs. Corrections are welcome as issues or pull requests.

Under the Hood .NET is an independent project, not affiliated with or endorsed by Microsoft.
