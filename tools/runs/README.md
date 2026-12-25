# Local runs

The numbers in the course's simulations and scenarios come from these small programs, most of them for .NET 10. Each one prints
what it measured; the simulation or scenario that uses it names the run in its note. They are not part of the
solution, so CI does not build them.

| Folder | Run with | Used by |
|---|---|---|
| `runtime` | `dotnet run -c Release -- jit` (also `dict`, `deferred`, `closures`, `boxing`) | IL and the JIT, Dictionary internals, deferred execution, closures, boxing |
| `memasync` | `dotnet run -c Release -- loh` (also `frag`, `finalizer`, `lostupdate`, `deadlock`, `valuetask`, `channel`, `starve 100 500` and `starve 100 500 await`) | Large object heap, finalizers, locks, sync-context deadlocks, thread-pool starvation, ValueTask, channels |
| `webdata` | `dotnet run -c Release -- middleware` (also `captive`, `calls`; with SQL Server on localhost,14330 or `UTH_SQL` set: `nplus1`, `tracking`, `lookups`, `deadlock`) | Middleware, DI lifetimes, chatty service calls, N+1, change tracking, isolation and deadlocks, key lookups |
| `brokers` | `dotnet run -c Release -- saga`; with Redis on localhost:6390 or `UTH_REDIS` set: `race`, `stampede`; with RabbitMQ on localhost: `poison`, `ordering`, `outbox`; with Kafka on localhost:9092: `kafka` | Sagas, cache-aside races, stampedes, poison messages, ordering, the outbox, consumer groups |
| `identity` | `dotnet run -c Release -- pkce` (also `jwt`; `csrf` drives a headless Chromium, set `UTH_CHROMIUM` to its path) | OAuth codes and PKCE, JWT validation, CSRF |
| `gc` | `dotnet run -c Release` | GC generations |
| `async` | `dotnet run -c Release` | Inside async/await |
| `backplane` | `dotnet run -c Release` (needs `redis-server` and `redis-cli` on the PATH) | Scenario: live updates froze |
| `claim` | `dotnet run -c Release -- 200` | Scenario: two agents took the same ticket |
| `p99` | `dotnet run -c Release -- serve`, then in a second terminal `dotnet run -c Release -- load 1000 45` | Scenario: p99 after a deploy |
| `incidents` | `dotnet run -c Release -- slow-deploy` (also `leak`, `double-charge`, `wrong-user`, `everyone-401`, `regex`; with SQL Server: `sniffing`, `deadlocks`, `migration`, `pool`, `rollout`; with SQL Server and Redis: `expiry`; with Redis: `stale-price`; with RabbitMQ: `backlog`, `shipped-twice`, `out-of-order`; with Docker and the image from `cluster`: `cpu-limit`) | Most of the scenarios. Each one names its file at the end |
| `cluster` | `dotnet publish -c Release -o bin/publish && docker build -t uth-shop:1 .`, then `./probes.sh` (needs `kind`, `kubectl` and Docker) | Scenario: pods restart in a loop |
| `browser` | `npm install`, then `node rendering.js` (jobs `thrash`, `pipeline`, `animate`, `blocked`, `scripts`, `styles`, `skip`, `timeline`), `node accessibility.js` (`button`, `axe`, `form`, `dialog`, `skip`), `node css.js` (`cascade`, `box`, `flex`, `minwidth`, `grid`, `stack`, `container`), `node eventloop.js` (`order`, `await`, `click`, `together`, `fail`, `starve`, `between`, `timers`, `clone`, `csv`) `node language.js` (`longid`, `numbers`, `equality`, `closures`, `this`, `sort`, `dates`, `copy`, `fetch`, `modules`) or `node vitals.js` (`visit`, `picture`, `jump`, `click`, `field`); name a job to run only that one. Each drives a headless Chromium | The frontend lessons, and Core Web Vitals |
| `delivery` | `npm install`, then `node run.js` (jobs `sizes`, `zip`, `headers`, `first`, `again`, `far`, `stale`, `deploy`), which builds a small React app twice with Vite and serves it with ASP.NET Core; `node run.js blazor` publishes a small Blazor WebAssembly app in five ways and opens each as a phone (needs `dotnet workload install wasm-tools`, takes about 8 minutes) | Bundles, compression and caching |
| `webtests` | `dotnet publish server -c Release -o publish`, then in `tests`: `dotnet run -c Release` (jobs `levels`, `faults`, `selectors`, `waiting`, `data`, `signin`, `kestrel`; name some to run only those). A small shop with seven faults that can be switched on, tested with bUnit, `WebApplicationFactory` and Playwright; `CHROMIUM` names the browser. In `react`: `npm install`, then `npm test` | Testing a web app |
| `crosssite` | `node run.js` (jobs `places`, `cors`, `blocked`, `attack`); starts an API under several host names, which exist only in the test browser and all lead to this computer: which cookies the browser keeps, the CORS rules with their messages, blocked cookies of other sites, an attacking page | The scenario "Signing in works, but only on your computer" |
| `frontend` | `dotnet run -c Release` (jobs `await`, `whenall`, `longid`, `closures`, `delegate`, `dates`; `-- openapi [strict] [renamed]` prints an OpenAPI document) | The C# side of the frontend lessons |
| `typescript` | `npm install`, then `node run.js` (jobs `erase`, `crash`, `shapes`, `narrow`, `any`, `edge`, `index`, `bundler`, `enum`, `openapi`); the last one starts `frontend` and calls `npx openapi-typescript@7` | What the TypeScript compiler says, and what it leaves behind |
| `react` | `npm install`, then `node run.js` (jobs `cascade`, `big`, `keys`, `batching`, `identity`, `pushed`) or `node effects.js` (`race`, `strict`, `leak`, `stale`, `derived`, `waterfall`, `visits`, `same`, `invalidate`, `failing`) | Which React components run after a change, what reaches the page, and how data is loaded |
| `blazor` | `node run.js` (jobs `wait`, `rows`, `keys`, `search`); starts the Blazor WebAssembly app in the folder and drives it with Playwright | How long a click waits while C# is working, which components render, and lists without `@key` |
| `fullstack` | `npm install`, then `node run.js` (jobs `guard`, `errors`, `complain`, `twice`, `jump`) or `node signin.js` (`steal`, `cookies`, `nosession`, `csrf`, `expiry`); starts the API in the folder and drives its pages with Playwright | The lessons on full-stack web apps |
| `blazorweb` | `node run.js` (jobs `first`, `twice`, `stream`, `database`, `auto`, `again`, `clicks`, `memory`, `tunnel`) `node depth.js` (`life`, `steps`, `route`, `callback`, `errors`, `stays`, `clock`) or `node state.js` (`basket`, `reload`, `calls`, `early`, `listens`, `paste`); publishes the Blazor Web App in the folder and visits it, partly over a slow line | One component in every render mode: when the text is there, when a click counts, what is loaded twice, and what a broken connection does. Then the life of a component and five accidents, whose state it is, and what calls to JavaScript cost |
| `flaky` | `dotnet build -c Release`, then `./run.sh 60 4 before` (also `after`) | Scenario: two builds in five are red |

`leak` and `regex` also call `dotnet-gcdump` and `dotnet-stack`. Set `UTH_GCDUMP` and `UTH_STACK` to their paths.

Timings vary by machine; counts (allocations, resize points, calls) should match exactly.
