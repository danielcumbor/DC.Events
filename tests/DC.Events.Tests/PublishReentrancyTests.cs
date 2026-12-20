using DC.Events;
using Xunit;

namespace DC.Events.Tests;

/// <summary>
/// Regression tests for publish re-entrancy: nested publishes of the same event type,
/// subscriptions added or removed mid-publish, backing-array growth mid-publish, and
/// the publish-depth counter that keeps removals deferred until the outermost publish completes.
/// </summary>
public sealed class PublishReentrancyTests : IDisposable
{
    private struct Evt { }

    private readonly List<string> _invocations = [];
    private readonly List<IDisposable> _subscriptions = [];

    [Fact]
    public void NestedPublishOfSameType_DeliversToAllHandlersAtEveryLevel_AndKeepsOuterIterationIntact()
    {
        var nestedPublished = false;
        IDisposable? bSubscription = null;

        _subscriptions.Add(EventHub.Subscribe<Evt>(_ =>
        {
            _invocations.Add("a");
            if (!nestedPublished)
            {
                nestedPublished = true;
                EventHub.Publish(new Evt());
                // Disposal right after a nested publish must still be deferred:
                // the outer loop is only half-way through its iteration.
                bSubscription!.Dispose();
            }
        }));
        bSubscription = EventHub.Subscribe<Evt>(_ => _invocations.Add("b"));
        _subscriptions.Add(bSubscription);
        _subscriptions.Add(EventHub.Subscribe<Evt>(_ => _invocations.Add("c")));

        EventHub.Publish(new Evt());

        // Outer "a" runs the nested publish (a, b, c), then disposes "b"
        // (deferred), and the outer loop still delivers "b" and "c".
        // No handler is skipped or double-invoked by the outer pass.
        Assert.Equal(["a", "a", "b", "c", "b", "c"], _invocations);

        _invocations.Clear();
        EventHub.Publish(new Evt());
        Assert.Equal(["a", "c"], _invocations);
    }

    [Fact]
    public void DisposalAtInnerNestingLevel_TakesEffectOnlyAfterOutermostPublish()
    {
        var calls = 0;
        var nesting = 0;
        IDisposable? self = null;

        self = EventHub.Subscribe<Evt>(_ =>
        {
            calls++;
            if (nesting < 2)
            {
                nesting++;
                EventHub.Publish(new Evt());
            }
            else
            {
                self!.Dispose();
            }
        });
        _subscriptions.Add(self!);

        EventHub.Publish(new Evt());

        // One invocation per nesting level; the disposal at the deepest level
        // must not corrupt any of the three unwinding loops.
        Assert.Equal(3, calls);

        EventHub.Publish(new Evt());
        Assert.Equal(3, calls);
    }

    [Fact]
    public void SubscriptionAddedDuringPublish_DoesNotReceiveInFlightEvent()
    {
        _subscriptions.Add(EventHub.Subscribe<Evt>(_ =>
        {
            _invocations.Add("early");
            _subscriptions.Add(EventHub.Subscribe<Evt>(_ => _invocations.Add("late")));
        }));

        EventHub.Publish(new Evt());

        Assert.Equal(["early"], _invocations);

        _invocations.Clear();
        EventHub.Publish(new Evt());

        Assert.Equal(["early", "late"], _invocations);
    }

    [Fact]
    public void ManySubscriptionsAddedDuringPublish_GrowingBackingArray_KeepsOuterIterationIntact()
    {
        var added = false;

        _subscriptions.Add(EventHub.Subscribe<Evt>(_ =>
        {
            _invocations.Add("a");
            if (!added)
            {
                added = true;
                for (var i = 0; i < 10; i++)
                {
                    var label = $"late-{i}";
                    _subscriptions.Add(EventHub.Subscribe<Evt>(_ => _invocations.Add(label)));
                }
            }
        }));
        _subscriptions.Add(EventHub.Subscribe<Evt>(_ => _invocations.Add("b")));

        EventHub.Publish(new Evt());
        Assert.Equal(["a", "b"], _invocations);

        _invocations.Clear();
        EventHub.Publish(new Evt());
        Assert.Equal(12, _invocations.Count);
        Assert.Contains("a", _invocations);
        Assert.Contains("b", _invocations);
        Assert.Contains("late-9", _invocations);
    }

    [Fact]
    public void RemovalAndAdditionDuringPublish_KeepSubscriptionBookkeepingConsistent()
    {
        IDisposable? bSubscription = null;

        _subscriptions.Add(EventHub.Subscribe<Evt>(_ =>
        {
            _invocations.Add("a");
            bSubscription!.Dispose();
            Assert.Equal(1, EventHub.SubscriberCount<Evt>());
            _subscriptions.Add(EventHub.Subscribe<Evt>(_ => _invocations.Add("late")));
            Assert.Equal(2, EventHub.SubscriberCount<Evt>());
        }));
        bSubscription = EventHub.Subscribe<Evt>(_ => _invocations.Add("b"));
        _subscriptions.Add(bSubscription);

        EventHub.Publish(new Evt());

        // "b" is disposed mid-publish (deferred) so it still receives the event;
        // "late" is appended after the count snapshot so it skips the in-flight event.
        Assert.Equal(["a", "b"], _invocations);

        _invocations.Clear();
        EventHub.Publish(new Evt());

        // "late" must be swapped into "b"'s slot with its index updated.
        Assert.Equal(["a", "late"], _invocations);
    }

    [Fact]
    public void SubscriptionAddedAndDisposedDuringSamePublish_IsRemovedCleanly()
    {
        var ran = false;

        _subscriptions.Add(EventHub.Subscribe<Evt>(_ =>
        {
            if (ran) return;
            ran = true;

            var transient = EventHub.Subscribe<Evt>(_ => _invocations.Add("transient"));
            Assert.Equal(2, EventHub.SubscriberCount<Evt>());
            transient.Dispose();
            Assert.Equal(1, EventHub.SubscriberCount<Evt>());
        }));

        EventHub.Publish(new Evt());
        EventHub.Publish(new Evt());

        Assert.Empty(_invocations);
        Assert.Equal(1, EventHub.SubscriberCount<Evt>());
    }

    [Fact]
    public void NestedPublish_WithThrowingHandler_CompletesBothLevels()
    {
        var nestedPublished = false;

        _subscriptions.Add(EventHub.Subscribe<Evt>(_ =>
        {
            _invocations.Add("outer");
            if (!nestedPublished)
            {
                nestedPublished = true;
                EventHub.Publish(new Evt());
            }
        }));
        _subscriptions.Add(EventHub.Subscribe<Evt>(_ =>
        {
            _invocations.Add("throwing");
            throw new InvalidOperationException("handler fault");
        }));

        EventHub.Publish(new Evt());

        Assert.Equal(["outer", "outer", "throwing", "throwing"], _invocations);
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions)
        {
            subscription.Dispose();
        }
    }
}
