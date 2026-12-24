# Local runs

The numbers in the course's simulations and scenarios come from these small .NET 10 programs. Each one prints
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

Timings vary by machine; counts (allocations, resize points, calls) should match exactly.
