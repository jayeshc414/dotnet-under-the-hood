# Under the Hood .NET: overhaul plan

A plan to turn the course from text plus diagrams into something you **watch, play with and get tested on like a real job**. It covers every area of a full-stack .NET developer's work, and adds a track for **forward deployed engineers (FDEs)**: engineers who build and ship inside a customer's environment.

**Status:** phases 0, 1 and 2 are built and live. Phase 3 is being built: the five new modules (two on the frontend, networking, production debugging, NoSQL and search) are live, and scenarios 21 to 27. Still to come: scenarios 28 to 33 and the new lessons in older modules. [`PROGRESS.md`](PROGRESS.md) lists what each part brought.

---

## 1. Where the course stands

**What's good and stays**
- 28 modules and 164 lessons, from the CLR to AI agents, with interview drills and a practice mode.
- Every claim is backed by a local .NET 10 run with real numbers, labelled as local.
- Static Blazor WebAssembly site: no backend, progress in localStorage, light and dark themes, mobile first. Over 1,200 tests.

**What holds it back**
1. **The diagrams don't move like the real thing.** Most scenes are boxes and tables that appear step by step. You read about the garbage collector compacting memory, but you never see it happen.
2. **Text first, visuals second.** A step is a block of text with a diagram beside it. The diagram should be the lesson, and the text should be the caption.
3. **No hands-on play.** You can't change a number, such as retries or timeouts, and watch what happens.
4. **Drills are one question, one answer.** Real interviews and real incidents unfold: evidence, a decision, a consequence, then "why?" and "what next?".
5. **Gaps for a full-stack role:** no frontend (HTML, CSS, JavaScript, TypeScript, React, deeper Blazor), no networking basics (HTTP versions, DNS, TLS, CORS), no production debugging tools (dumps, traces), no infrastructure as code, no NoSQL or search.
6. **Nothing for FDE work:** discovery with customers, integrating with their old systems, migrating their data, deploying into their networks, demos, security reviews and handover.

---

## 2. Principles for the overhaul

1. **Show it, then say it.** Every key idea gets an animation you can play, pause and scrub. The text explains what you just watched.
2. **Guess before you see.** Ask "how many database calls?" before showing 27. A wrong guess is what you remember.
3. **Let people break things.** Sliders for the numbers that matter: retries, timeouts, worker counts, cache hit rate, pool size.
4. **Real numbers stay real.** Animations replay data from the lesson's .NET run. Anything computed from a formula is labelled as a model.
5. **Scenarios, not trivia.** Interview prep centres on situations: "it's 2 a.m. and p99 latency is 4 s", not "define a deadlock".
6. **One look, one idea.** Every lesson opens with a one-minute version: one animation, one sentence, one number.
7. **Still original and still accurate.** No copied branding, wording, images or code. Content stays accurate to current .NET (.NET 10 for the runs, .NET 9 for the app until it's upgraded).

---

## 3. Platform changes: what gets built

### 3.1 Simulation engine (new scene type `sim`)

The core of the overhaul: a reusable animation player that every lesson can use.

**How it works**
- A sim is a list of **actors** (things on screen) and **keyframes** (what each actor is doing at a point in time).
- Blazor renders actors as SVG. Movement uses CSS transitions between keyframes, so no JavaScript animation library is needed.
- Controls: play and pause, step forward and back, a scrubber, speed (0.5×, 1×, 2×), and replay.
- Each keyframe has a one-line caption. Captions double as the accessible text version, and they're what shows when reduced motion is on.

**A shared library of actors**, drawn once in one consistent style, so every lesson speaks the same visual language:

| Actor | Looks like | Used for |
|---|---|---|
| Thread | a lane with a worker | thread pool, async, locks |
| Object | a block sized by bytes, coloured by generation | heap, GC, LOH, boxing |
| Request | a moving token with an id | pipelines, gateways, retries |
| Message | an envelope | queues, topics, dead letters |
| Lock | a padlock on a resource | locks, deadlocks, SQL locking |
| Row and page | a grid of cells | indexes, scans, B-trees |
| Cache slot | a slot with a TTL ring | caching, stampedes, eviction |
| Service | a box with health and latency | microservices, breakers |
| Token | a coin | rate limiting, auth tokens |
| Pod and node | containers on a machine | Docker, Kubernetes |
| Browser | a window with a render timeline | frontend, Web Vitals |

**Pipeline from runner to sim**
- Each lesson's runner (the .NET program in the scratch folder) prints a JSON trace of events: for example `alloc`, `mark`, `sweep`, `compact`, `promote` with ids and sizes.
- A Python step turns the trace into `sim` keyframes in the lesson JSON. The numbers on screen come straight from the run.

**Tests**
- Schema validation in `ContentValidationTests`: every actor referenced in keyframes exists, positions are inside the canvas, every keyframe has a caption.
- bUnit tests for the player controls: play, step, scrub, reduced motion.
- Playwright screenshots of the first and last frame of every sim, checked into the scratch folder for review.

### 3.2 Playable models (sliders)

- Small C# models compiled into the app, for example `RetryModel(layers, attemptsPerLayer)` or `QueueModel(arrivalRate, workers, serviceTime)`.
- A step can declare sliders. Moving one reruns the model and updates the sim and the metric tiles live.
- Every model is checked in tests against the real runner's numbers at the default settings, so the model can't drift from the measurements.
- Labelled on screen as **model**, so it's never confused with a measured result.

### 3.3 Predict, then reveal

A new step question kind: before the sim plays, you pick or type an estimate. The sim then plays and shows the real number next to your guess. Your guesses are saved in progress, so the progress page can show "your estimates are getting closer".

### 3.4 Code that moves with the picture

A code stepper: the C# sits beside the sim, and each keyframe highlights the lines running at that moment. For example, `await` hands back the thread while the request token parks; the continuation lights up when it resumes on a different thread.

### 3.5 Scenario engine (new content type)

Interview and incident scenarios that unfold in steps. Each scenario is a small branching story:

1. **Setup:** the situation in two sentences, with a role ("you're on call", "you're at the customer's site").
2. **Evidence panel:** what you'd actually look at, drawn from real local runs:
   - metric charts (latency percentiles, error rate, CPU, memory, queue depth)
   - log lines
   - a trace waterfall
   - a SQL execution plan summary
   - a stack from a dump, or dotnet-counters output
3. **Decision:** 3–4 moves (roll back, scale up, read the trace, restart, add an index...). Each choice shows its consequence, and bad calls have realistic consequences: scaling up didn't help, and the database got busier.
4. **Interviewer follow-ups:** "Fixed. Why did it happen? How do you stop it coming back? What goes in the postmortem?" Each answer is hidden until tapped.
5. **Proof:** a .NET run that reproduces the root cause, with its numbers.
6. **Debrief:** the senior answer next to the mid-level answer to avoid, a score for your path, and the lessons to revisit.

**New components:** `ScenarioPage`, `EvidencePanel`, `MetricChart` (SVG, no library), `LogView`, `TraceWaterfall`, `PlanView`, `ChoiceCard`, `Debrief`.
**Routes:** `#/scenarios`, `#/scenario/{id}`, `#/scenario/{id}/{step}`.
**Progress:** the path taken, score, and "again" marks, in the existing progress store.

### 3.6 Practice that adapts

- **Spaced repetition:** drills and scenarios marked "again" come back after 1, 3, 7 and 16 days, and "knew it" pushes them further out. It stays in localStorage.
- **Daily session:** 5 items due today, about 10 minutes, with a streak.
- **Answer out loud:** a 30-second timer before the answer can be revealed.
- **Mock interview:** a 45-minute mixed set for a chosen role (backend, full-stack, FDE, architect): warm-up questions, a scenario, a design question and a behavioural one, with a summary at the end.

### 3.7 Navigation and layout

- **Home page as a skill map:** areas as connected nodes that fill in as you progress, with a "continue" button and today's practice.
- **Role tracks:** Backend, Full-stack, FDE and Architect, each an ordered path through modules and scenarios. The same lessons are reused; a track is a list.
- **New lesson layout:** the sim takes the top of the screen, captions run under it, and the text becomes a short explanation below. On phones the sim is full width with controls under the thumb.
- **One-minute version** at the top of every lesson, and a **cheat sheet** per module (key numbers, traps and one diagram), printable.

### 3.8 Visual design system

- One icon and actor set, one colour meaning everywhere (for example green for healthy or fast, amber for cost or waiting, red for failure, violet for storage, blue for the request path).
- Type scale, spacing and motion rules: durations, easing, and no motion when reduced motion is set.
- Checked in light and dark, and for contrast.

---

## 4. Content plan by area

For each area: what exists, the sims to add, the scenarios to add, and new lessons. Counts are targets.

### 4.1 C# and the runtime
- **Exists:** modules 1, 2, 3, 4, 7, 13, and drills in 27 and 28.
- **Sims:** IL to machine code with tiered JIT (tier 0, then tier 1 after about 30 calls); value vs reference copies; boxing allocating on the heap; Dictionary buckets, collisions and resize; closure capture; LINQ deferred execution re-running a query; virtual dispatch through a method table.
- **Scenarios:** "A hot path is slower after a refactor to LINQ"; "A Dictionary lookup is O(n) in production" (bad GetHashCode).
- **New lessons:** none needed; existing lessons get sims.

### 4.2 Memory and garbage collection
- **Exists:** module 5.
- **Sims:** allocate, mark, sweep, compact, promote across gen 0, 1 and 2; the LOH and fragmentation; a finalizer keeping an object alive for an extra collection; ArrayPool renting and returning; server vs workstation GC with DATAS.
- **Scenarios:** "Memory climbs until the pod is killed" (static cache leak, found by comparing two gcdumps); "Latency spikes every few minutes" (gen 2 pauses from LOH allocations).
- **New lesson:** Production memory debugging: dotnet-counters, dotnet-gcdump, dotnet-dump and reading `gcroot`.

### 4.3 Async, threading and concurrency
- **Exists:** module 6.
- **Sims:** the async state machine parking and resuming on another thread; thread pool starvation from `.Result`, with the pool's slow thread injection; a deadlock with two locks; a lock convoy; channels with backpressure.
- **Sliders:** blocked threads vs requests in flight; producer rate vs consumer rate.
- **Scenarios:** "The API stops responding under load but CPU is low" (sync over async); "A background job sometimes processes items twice" (race on a shared flag).

### 4.4 ASP.NET Core and API design
- **Exists:** modules 9, 17, and drills.
- **Sims:** a request moving through middleware (order matters: authentication before authorization); DI lifetimes with a captive dependency; model binding and validation failing to ProblemDetails; minimal API vs controller pipeline.
- **Scenarios:** "Users randomly see each other's data" (scoped service captured in a singleton); "Every request returns 401 after a deploy" (middleware order or clock skew).
- **New lessons:** API versioning and contracts in practice; background work with `BackgroundService`, Hangfire and Quartz; file uploads and streaming; GraphQL with Hot Chocolate (basics and N+1 with DataLoader).

### 4.5 Data: EF Core and SQL Server
- **Exists:** modules 10, 14, 15, and drills.
- **Sims:** a B-tree seek vs a scan, page by page; a key lookup; parameter sniffing (one plan, two very different inputs); lock escalation and a deadlock between two transactions; N+1 as a burst of round trips; change tracking snapshots.
- **Sliders:** rows returned vs seek-plus-lookup cost; batch size vs round trips.
- **Scenarios:** "A query is fast in testing and slow in production"; "Deadlock 1205 errors appear under load"; "A migration locked a big table for 20 minutes".
- **New lessons:** zero-downtime migrations (expand and contract) with EF Core; temporal tables and auditing.

### 4.6 NoSQL and search (new module)
- **Lessons:** Azure Cosmos DB for .NET (partition keys, request units, consistency levels); document modelling vs relational; Elasticsearch or Azure AI Search basics (inverted index, analyzers, relevance); choosing a store.
- **Sims:** a hot partition; an inverted index lookup.
- **Scenario:** "Cosmos DB bill tripled" (cross-partition queries).
- **Proofs:** the Cosmos DB emulator in a container where the network allows; otherwise in-process models, labelled as such.

### 4.7 Caching and Redis
- **Exists:** module 19.
- **Sims:** cache-aside hit and miss; a stampede, and HybridCache letting one loader through; TTL jitter; eviction under memory pressure.
- **Scenarios:** "The database falls over every hour on the hour" (synchronised expiry); "Users see stale prices after an update" (invalidation).

### 4.8 Messaging and event-driven systems
- **Exists:** modules 20, 21, 25 (Service Bus).
- **Sims:** competing consumers breaking order vs partitioning by key; a poison message reaching the dead-letter queue; the outbox relay; a saga with compensation; consumer lag in Kafka.
- **Scenarios:** "A queue backlog keeps growing"; "An order was shipped twice"; "Events arrive out of order after scaling out".

### 4.9 Architecture and design
- **Exists:** modules 3, 8, 11, 16, 22, and design drills.
- **Sims:** a modular monolith vs microservices request path with latency per hop; a circuit breaker opening, half-opening and closing; CQRS read and write paths.
- **Scenarios:** "Leadership wants to split the monolith into 20 services"; "One slow service takes down the whole system" (no timeouts or bulkheads).
- **System design studio:** worked designs with estimates, sims and measurements: URL shortener (exists), rate limiter (exists), notifications (exists), plus a payment system, a chat system, a file upload service, a job scheduler, a multi-tenant SaaS backend and a search autocomplete.

### 4.10 Security and identity
- **Exists:** modules 17, 18.
- **Sims:** the OAuth authorization code flow with PKCE between browser, app and identity provider; a JWT being validated (signature, issuer, audience, expiry, clock skew); CSRF and XSS attacks and their defences.
- **Scenarios:** "A pen test found IDOR" (missing ownership checks); "A secret was committed to Git"; "SSO with the customer's Entra ID fails for some users" (claims and tenant settings).
- **New lesson:** OWASP Top 10 for .NET, each item with a local proof.

### 4.11 Frontend (new modules, the biggest gap for full-stack)
- **Web fundamentals:** how a browser renders (parse, style, layout, paint, composite); HTML semantics and accessibility; CSS layout (flexbox, grid) and responsive design.
- **JavaScript and TypeScript for .NET developers:** the event loop compared with async/await; closures and `this`; promises; modules; TypeScript types compared with C#.
- **React with an ASP.NET Core API:** components, state and effects; data fetching with caching (TanStack Query); forms and validation shared with the API; auth in a SPA (BFF pattern vs tokens in the browser).
- **Blazor in depth:** render modes (static SSR, Server, WebAssembly, Auto); component lifecycle and re-rendering; state across render modes; JS interop; performance.
- **Frontend performance:** Core Web Vitals (LCP, INP, CLS), bundle size, caching and CDNs.
- **Sims:** the browser event loop with tasks and microtasks; a React re-render cascade; Blazor render tree diffing; layout thrashing.
- **Scenarios:** "The page freezes when the list has 10,000 rows" (virtualisation); "Login works locally but not in production" (cookies, SameSite and CORS); "The Blazor WASM app takes 8 s to load" (trimming, compression, AOT trade-offs).
- **Proofs:** Playwright in the container measures real load times and Web Vitals on small demo pages.

### 4.12 Networking and the web (new module)
- **Lessons:** HTTP/1.1, HTTP/2 and HTTP/3; DNS; TLS handshakes and certificates; CORS; proxies, load balancers and timeouts; WebSockets through proxies.
- **Sims:** a TLS handshake; head-of-line blocking in HTTP/1.1 vs multiplexing in HTTP/2; a CORS preflight.
- **Scenarios:** "Requests fail only through the corporate proxy"; "Certificates expired at midnight"; "HttpClient exhausts sockets" (no IHttpClientFactory).

### 4.13 Testing and quality
- **Exists:** module 12.
- **Sims:** the test pyramid by speed and cost; a flaky test caused by time and ordering; mutation testing.
- **Scenario:** "CI is red 30 % of the time" (shared state, time, ordering).
- **New lessons:** Testcontainers for real databases; contract testing between services; Playwright end-to-end tests.

### 4.14 Performance and production debugging (new module)
- **Lessons:** measure first (BenchmarkDotNet vs production profiling); dotnet-trace and flame graphs; dotnet-counters; dumps and `!dumpheap`; finding thread pool starvation; a performance budget per endpoint.
- **Sims:** a flame graph built up from samples.
- **Scenarios:** "CPU at 100 % after a release" (regex backtracking); "p99 doubled with no code change" (GC mode, container CPU limits).

### 4.15 Observability
- **Exists:** module 23.
- **Sims:** a distributed trace forming across three services; percentiles vs averages on a latency histogram; an SLO burn-down.
- **Scenario:** "Alerts fire all night but nothing is wrong" (alerting on causes instead of symptoms).

### 4.16 DevOps: containers, Kubernetes, CI/CD and infrastructure as code
- **Exists:** module 24.
- **Sims:** image layers and caching; a rolling update with readiness probes; a pod killed for running out of memory; blue-green and canary releases.
- **Scenarios:** "Pods restart in a loop after a deploy" (liveness probe too strict); "The deploy passed but half of users get errors" (mixed versions during rollout).
- **New lessons:** Bicep and Terraform for .NET apps; GitHub Actions in depth (caching, environments, approvals, OIDC to Azure).

### 4.17 Azure
- **Exists:** module 25.
- **Sims:** a managed identity getting a token; Functions scaling out on queue length; Durable Functions replay.
- **Scenarios:** "Function app cold starts break an SLA"; "Service Bus messages processed twice" (lock expiry); "Access denied after moving to managed identity" (role assignment scope).
- **New lessons:** Azure networking for developers (VNets, private endpoints, App Gateway); cost awareness.

### 4.18 AI in .NET
- **Exists:** module 26.
- **Sims:** a RAG request (embed, search, assemble the prompt, generate); a tool-calling loop.
- **Scenarios:** "The assistant gives confident wrong answers" (retrieval quality, evaluation); "A prompt injection leaked data from a tool".
- The no-model choice holds: proofs use deterministic stand-ins and are labelled as such.

### 4.19 Forward deployed engineering (new track)

An FDE ships working software inside a customer's world: their systems, their network, their data, their deadlines. This track covers the technical and customer side.

**Module A: Discovery and scoping**
- Running a discovery session: goals, users, systems, constraints and how success will be measured.
- Turning vague asks into a scoped plan with risks and a first milestone.
- Estimating with ranges, and saying no to scope without losing the customer.
- **Scenario:** "The customer's VP wants it live in two weeks; their API docs are a PDF from 2014."

**Module B: Integrating with customer systems**
- Legacy SOAP and WCF services from modern .NET (CoreWCF and generated clients).
- File-based integration: SFTP drops, CSV and fixed-width parsing, idempotent imports.
- Webhooks in and out: signatures, retries, ordering and replay.
- SSO with the customer's identity provider (Entra ID, Okta, SAML basics).
- Rate-limited third-party APIs with backoff and caching.
- **Sims:** a webhook retry storm; an idempotent file import surviving a rerun.
- **Scenarios:** "Their API times out above 50 requests a second"; "Webhook events arrive twice and out of order"; "The nightly CSV has a new column and the import silently drops rows".

**Module C: Data migration and ETL**
- Profiling messy source data; mapping and cleaning; batch vs streaming loads.
- Reconciliation: counts, checksums and sampled diffs that prove nothing was lost.
- Cutover plans with rollback; running old and new systems side by side.
- **Proofs:** a local migration of a generated messy dataset into SQL Server, with a reconciliation report.
- **Scenario:** "Halfway through cutover, totals are off by 0.3 %."

**Module D: Deploying into customer environments**
- On-premises and private-cloud deploys; private networking, proxies and firewalls; no internet egress.
- Packaging: containers, self-contained single-file apps, Windows services and IIS.
- Configuration and secrets per customer; multi-tenant vs single-tenant deployments.
- **Scenarios:** "It works in our cloud but not behind the customer's proxy"; "The customer's security team blocks the container registry".

**Module E: Debugging on someone else's machine**
- Getting evidence when you can't attach a debugger: structured logs, diagnostic bundles, dotnet-dump on a server you reach over a screen share.
- Reproducing customer-only bugs: data shape, culture and time zone, scale.
- **Scenarios:** "A date bug only for the customer in India" (culture and time zones); "It's slow only at the customer's site" (network latency per call: chattiness).

**Module F: Demos, POCs and handover**
- Building a proof of concept that answers the riskiest question first.
- Demo craft: a script, a fallback, and data that tells the story.
- Security questionnaires and architecture reviews with the customer's IT.
- Handover: runbooks, monitoring, ownership and training.
- **Scenario:** "The demo environment breaks 10 minutes before the board meeting."

**FDE interview prep:** drills on customer communication, prioritising across customers, technical depth on the spot, and a story template for "a time you unblocked a customer".

### 4.20 Interview and career
- **Exists:** modules 27 and 28, with 124 senior drills.
- **Add:** role tracks for mock interviews; system design studio (4.9); a live-coding module (problems framed as real tasks, such as parsing a log file or deduplicating events, with tests); salary and offer conversations; a personal story bank page where you write your own STAR stories and the checker from module 28 scores them in the browser.

---

## 5. Scenario catalogue (first 40)

| # | Scenario | Area | Root cause | Proof |
|---|---|---|---|---|
| 1 | p99 jumps from 300 ms to 4 s after a deploy | Production | sequential calls, no timeout | spans before and after |
| 2 | Memory climbs until pods restart | Memory | unbounded static cache | heap growth per 10,000 requests |
| 3 | API hangs under load, CPU low | Async | sync over async starves the pool | pool threads and queue length |
| 4 | Duplicate payments after a network blip | Design | retry without idempotency key | double charges, before and after |
| 5 | Fast in test, slow in production | SQL | parameter sniffing | logical reads per plan |
| 6 | Deadlock 1205 under load | SQL | inconsistent lock order | deadlock graph |
| 7 | Users see each other's data | ASP.NET Core | captive scoped dependency | wrong user returned |
| 8 | 401 for everyone after deploy | Security | middleware order | status codes |
| 9 | Queue backlog keeps growing | Messaging | slow consumer, no scaling on depth | queue depth over time |
| 10 | Order shipped twice | Messaging | no inbox or dedupe | duplicate count |
| 11 | Events out of order after scale-out | Messaging | competing consumers | out-of-order count |
| 12 | Database falls over every hour | Caching | synchronised expiry stampede | DB calls per second |
| 13 | Stale prices after update | Caching | missing invalidation | stale reads |
| 14 | One slow service takes everything down | Architecture | no timeouts or bulkheads | requests in flight |
| 15 | CPU at 100 % after release | Performance | regex backtracking | time per input length |
| 16 | p99 doubled with no code change | Performance | container CPU limit, GC mode | latency histogram |
| 17 | Pods restart in a loop | Kubernetes | strict liveness probe | restart timeline |
| 18 | Half of users get errors mid-rollout | DevOps | incompatible versions side by side | error rate per version |
| 19 | Migration locks a big table | SQL | blocking schema change | blocked requests |
| 20 | CI red 30 % of the time | Testing | shared state and time | failure rate |
| 21 | Page freezes with 10,000 rows | Frontend | no virtualisation | render time |
| 22 | Login works locally, not in production | Frontend | cookie SameSite and CORS | request trace |
| 23 | Blazor app takes 8 s to load | Frontend | payload size | load time by option |
| 24 | Requests fail through corporate proxy | Networking | proxy and TLS inspection | failing handshake |
| 25 | Socket exhaustion | Networking | new HttpClient per request | sockets in TIME_WAIT |
| 26 | Certificates expired at midnight | Operations | no expiry monitoring | timeline |
| 27 | Cosmos DB bill tripled | NoSQL | cross-partition queries | request units per query |
| 28 | Function cold starts break an SLA | Azure | plan and startup work | start times |
| 29 | Access denied after moving to managed identity | Azure | role scope | token claims |
| 30 | Secret committed to Git | Security | process | rotation steps |
| 31 | IDOR found in pen test | Security | missing ownership check | other user's record returned |
| 32 | Alerts all night, nothing wrong | Observability | alerting on causes | alert count vs user impact |
| 33 | Assistant gives confident wrong answers | AI | poor retrieval | answer accuracy by retrieval setting |
| 34 | Customer API times out above 50 req/s | FDE | their rate limit | throughput with client-side limiting |
| 35 | Webhooks arrive twice, out of order | FDE | at-least-once delivery | duplicates handled |
| 36 | Nightly CSV silently drops rows | FDE | schema drift | reconciliation report |
| 37 | Cutover totals off by 0.3 % | FDE | rounding and missed rows | reconciliation |
| 38 | Works in our cloud, not behind their proxy | FDE | egress and proxy config | connection trace |
| 39 | Date bug only for one customer | FDE | culture and time zone | parsed values |
| 40 | Slow only at the customer's site | FDE | chatty calls over high latency | calls × latency |

Each scenario gets: setup, an evidence panel from a real local run, 3–4 choices with consequences, 3 interviewer follow-ups, a proof, and a debrief with the senior answer and the trap.

---

## 6. Phases

Each phase ends with CI green, a deploy, and a check-in with you before the next.

**Phase 0: Foundations (engine and design system)**
- Sim player, actor library, keyframe schema, reduced-motion captions.
- Predict-then-reveal question kind; code stepper.
- Visual design system: icons, colours and motion rules.
- Tests: schema validation, bUnit player tests, Playwright first and last frames.
- *Done when:* one demo sim plays, scrubs, steps and passes accessibility checks on phone and desktop.

**Phase 1: Pilot (your go or no-go)**
- Full sims for 3 lessons: GC generations, inside async/await, retries across layers (with sliders).
- Scenario engine with 3 scenarios: #1 slow API after a deploy, #2 memory leak, #4 duplicate payments.
- New lesson layout and the one-minute version on those lessons.
- *Done when:* you've tried them and said whether the direction is right.

**Phase 2: Core backend retrofit**
- Sims for the most important lessons in areas 4.1–4.10 (about 40 sims).
- Scenarios 3–20.
- Spaced repetition and the daily session.

**Phase 3: New full-stack modules**
- Frontend (4.11), networking (4.12), performance and production debugging (4.14), NoSQL and search (4.6), and the new lessons listed under each area.
- Scenarios 21–33.

**Phase 4: FDE track**
- Modules A–F (4.19) with sims, proofs and scenarios 34–40, plus FDE interview drills.

**Phase 5: Practice and polish**
- Mock interview mode by role, role tracks, skill-map home page, cheat sheets, story bank.
- A visual pass over every older lesson so the whole site looks like one product.

**Rough size**

| Item | Target |
|---|---|
| New sims | about 80 |
| Scenarios | 40, then more by request |
| New modules | 6 (frontend ×2, networking, performance debugging, NoSQL and search, FDE ×6 lessons) |
| New lessons | about 45 |
| New drills | about 150, mainly frontend, networking and FDE |

---

## 7. Quality bar

- **Accuracy:** every number comes from a local run or a model that's tested against one, and says which. .NET 10 for runs.
- **Originality:** no copied branding, wording, images, animation files or code from any other course.
- **Accessibility:** keyboard controls, captions for every keyframe, reduced motion respected, contrast checked in both themes.
- **Performance:** a sim adds no JavaScript library; lesson JSON stays lazy-loaded; first load stays under the current budget.
- **Tests:** schema validation for sims and scenarios, bUnit for every new component, Playwright screenshots reviewed before each push.
- **No model:** the course keeps running and being built without a language model.

---

## 8. Data formats (sketch)

**Sim scene, inside a lesson step**
```json
{
  "scene": {
    "type": "sim",
    "canvas": { "wide": [1000, 620], "tall": [600, 820] },
    "actors": [
      { "id": "o1", "kind": "object", "label": "Order", "bytes": 48 },
      { "id": "g0", "kind": "region", "label": "Gen 0" }
    ],
    "keyframes": [
      { "t": 0,    "caption": "Allocate an Order in gen 0", "set": { "o1": { "in": "g0", "state": "live" } } },
      { "t": 800,  "caption": "GC marks what is still reachable", "set": { "o1": { "state": "marked" } } },
      { "t": 1600, "caption": "Survivors are promoted to gen 1", "set": { "o1": { "in": "g1" } } }
    ],
    "source": "local run, .NET 10"
  }
}
```

**Scenario**
```json
{
  "id": "slow-api-after-deploy",
  "area": "production",
  "role": "You're on call for the checkout API.",
  "setup": "After today's deploy, p99 latency went from 300 ms to 4 s.",
  "evidence": [ { "kind": "metric", "series": "p99", "points": [] }, { "kind": "trace", "spans": [] } ],
  "steps": [
    { "id": "first-move", "prompt": "What do you do first?",
      "choices": [
        { "text": "Roll back the deploy", "next": "why", "score": 2, "result": "Latency back to 310 ms in 4 minutes." },
        { "text": "Scale out to 10 instances", "next": "first-move", "score": 0, "result": "No change: the time is spent waiting on a dependency." }
      ] }
  ],
  "followUps": [ { "question": "Why did it happen?", "answer": "..." } ],
  "proof": "...",
  "senior": "...",
  "trap": "..."
}
```

---

## 9. Questions for you

1. **Order:** start with Phase 0 and the pilot as planned, or with the frontend and FDE content first?
2. **Frontend stack:** React with TypeScript alongside Blazor (my suggestion, as most full-stack .NET jobs ask for one SPA framework), or Angular instead of React?
3. **FDE focus:** any particular kind of customer to aim at, for example enterprise SaaS, data platforms or AI deployments?
4. **App upgrade:** move the site itself from .NET 9 to .NET 10 during Phase 0?
