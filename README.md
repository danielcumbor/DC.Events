# DC.Events

A minimal, allocation-conscious, engine-agnostic event hub for .NET, distributed as the **DC.Events** NuGet package.

Events are `struct`s delivered via `Action<T>` delegates — zero external dependencies, no boxing, no reflection on the hot path, and no per-publish allocations.

## Requirements

- .NET 10

## Quick start

```csharp
using DC.Events;

public readonly struct DamageEvent
{
    public int Amount { get; init; }
}

// Subscribe and dispose when done
using var subscription = EventHub.Subscribe<DamageEvent>(evt =>
{
    Console.WriteLine($"Took {evt.Amount} damage");
});

// Publish from anywhere (pass by value or in-reference)
EventHub.Publish(new DamageEvent { Amount = 10 });

// Optionally skip constructing expensive payloads when nobody is listening
if (EventHub.HasSubscribers<DamageEvent>())
{
    EventHub.Publish(new DamageEvent { Amount = 25 });
}

// Optional: route handler exceptions to your own logger
EventHub.OnHandlerException = (eventType, ex) =>
{
    Console.Error.WriteLine($"Error in {eventType.Name} handler: {ex}");
};
```

## API

| Member | Description |
|--------|-------------|
| `EventHub.Subscribe<T>(Action<T>)` | Subscribes a handler; returns an `IDisposable` token. Unsubscribe by disposing it. |
| `EventHub.Publish<T>(in T)` | Delivers the event to all current subscribers of type `T`. |
| `EventHub.HasSubscribers<T>()` | O(1) check for whether any active subscribers exist for `T`. |
| `EventHub.SubscriberCount<T>()` | Returns the active subscriber count for `T`. |
| `EventHub.Clear<T>()` | Removes all subscribers for type `T` (deferred if called mid-publish). |
| `EventHub.ClearAll()` | Removes all subscribers across every event type. |
| `EventHub.OnHandlerException` | Optional `Action<Type, Exception>` callback for exceptions thrown by handlers. Falls back to `Trace.TraceError`. |

## Guarantees

**Reentrancy-safe publish.** Handlers may subscribe, dispose subscriptions, clear, or publish (including publishing the same event type) during delivery. Removals requested mid-publish are deferred until the outermost publish completes, and a snapshot ensures handlers added mid-publish do not receive the in-flight event.

**O(1) swap-remove with unspecified order.** Subscriptions are stored in parallel contiguous arrays with intrusive index tracking on each subscription token — no auxiliary `Dictionary`, no hash lookups, and single-indirection `Span` iteration on publish. Because removals use swap-remove, handler invocation order is unspecified after unsubscribes.

**Fault isolation.** Each handler invocation is wrapped in a `try`/`catch`. An exception in one handler is forwarded to `EventHub.OnHandlerException` (or `Trace.TraceError` if unset) and does not prevent remaining handlers from running. Exceptions thrown by `OnHandlerException` itself are also isolated.

**No boxing, zero per-publish allocations.** `where T : struct` and `in T` keep events on the stack. Each event type gets its own `EventCache<T>.Instance` static singleton for JIT-optimized, dictionary-free access per type, with a zero-overhead fast path when no subscribers are registered.

**Main-thread only.** All operations are designed for single-threaded (main-thread) execution; there is no locking.

## Layout

```text
src/DC.Events/
├── EventHub.cs     - Public API: Subscribe, Publish, HasSubscribers, SubscriberCount, Clear, ClearAll, OnHandlerException
├── EventCache.cs   - Per-event-type contiguous array storage, deferred removal, and registry
└── Subscription.cs - Minimal IDisposable token with intrusive index tracking

tests/DC.Events.Tests/
└── ...             - xUnit v3 test suite
```

## Tests

`DC.Events.Tests` covers subscribe/publish, fast paths, subscriber queries, `Clear`/`ClearAll`, disposal, weak-reference retention, exception isolation, and publish reentrancy (including array growth mid-publish).

```bash
dotnet test
```

## Publishing & consuming

GitHub Actions (`.github/workflows/ci.yml`) builds, tests, and packs on every push and pull request. Pushing a tag like `v1.2.3` publishes that version to GitHub Packages.

To consume the package in your projects, register GitHub Packages as a NuGet source (token: personal access token with `read:packages`):

```bash
dotnet nuget add source "https://nuget.pkg.github.com/danielcumbor/index.json" --name github --username <GITHUB_USERNAME> --password <GITHUB_TOKEN>
```

Then install:

```bash
dotnet add package DC.Events
```

## License

[MIT](LICENSE)
