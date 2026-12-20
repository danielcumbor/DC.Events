using DC.Events;
using Xunit;

namespace DC.Events.Tests;

public sealed class EventHubTests : IDisposable
{
    private struct Evt { public int Value; }
    private struct OtherEvt { }

    private readonly List<string> _invocations = [];
    private readonly List<IDisposable> _subscriptions = [];

    [Fact]
    public void Publish_WithNoSubscribers_IsSafeNoop()
    {
        Assert.False(EventHub.HasSubscribers<Evt>());
        Assert.Equal(0, EventHub.SubscriberCount<Evt>());

        EventHub.Publish(new Evt { Value = 123 });

        Assert.False(EventHub.HasSubscribers<Evt>());
    }

    [Fact]
    public void Publish_DeliversPayload_ToAllHandlers()
    {
        var received = new List<(string Handler, int Value)>();

        _subscriptions.Add(EventHub.Subscribe<Evt>(e => received.Add(("first", e.Value))));
        _subscriptions.Add(EventHub.Subscribe<Evt>(e => received.Add(("second", e.Value))));
        _subscriptions.Add(EventHub.Subscribe<Evt>(e => received.Add(("third", e.Value))));

        var evt = new Evt { Value = 42 };
        EventHub.Publish(in evt);

        Assert.Equal(
        [
            ("first", 42), ("second", 42), ("third", 42)
        ], received);
    }

    [Fact]
    public void PublishOfOneType_DoesNotInvokeHandlersOfAnotherType()
    {
        var otherInvoked = false;

        _subscriptions.Add(EventHub.Subscribe<Evt>(_ => _invocations.Add("evt")));
        _subscriptions.Add(EventHub.Subscribe<OtherEvt>(_ => otherInvoked = true));

        EventHub.Publish(new Evt { Value = 1 });

        Assert.Equal(["evt"], _invocations);
        Assert.False(otherInvoked);
    }

    [Fact]
    public void Subscribe_NullHandler_ThrowsArgumentNull()
    {
        Assert.Throws<ArgumentNullException>(() => EventHub.Subscribe<Evt>(null!));
    }

    [Fact]
    public void HubLevel_SameDelegateSubscribedTwice_IsInvokedTwice()
    {
        var calls = 0;
        Action<Evt> handler = _ => calls++;

        _subscriptions.Add(EventHub.Subscribe(handler));
        _subscriptions.Add(EventHub.Subscribe(handler));

        EventHub.Publish(new Evt());

        Assert.Equal(2, calls);
    }

    [Fact]
    public void EventCache_ExposesOneInstancePerEventType()
    {
        Assert.Same(EventCache<Evt>.Instance, EventCache<Evt>.Instance);
        Assert.NotSame((object)EventCache<Evt>.Instance, EventCache<OtherEvt>.Instance);
    }

    [Fact]
    public void HasSubscribers_AndSubscriberCount_TrackActiveSubscriptions()
    {
        Assert.False(EventHub.HasSubscribers<Evt>());
        Assert.Equal(0, EventHub.SubscriberCount<Evt>());

        var first = EventHub.Subscribe<Evt>(_ => { });
        _subscriptions.Add(first);
        Assert.True(EventHub.HasSubscribers<Evt>());
        Assert.Equal(1, EventHub.SubscriberCount<Evt>());

        var second = EventHub.Subscribe<Evt>(_ => { });
        _subscriptions.Add(second);
        Assert.Equal(2, EventHub.SubscriberCount<Evt>());

        first.Dispose();
        Assert.True(EventHub.HasSubscribers<Evt>());
        Assert.Equal(1, EventHub.SubscriberCount<Evt>());

        second.Dispose();
        Assert.False(EventHub.HasSubscribers<Evt>());
        Assert.Equal(0, EventHub.SubscriberCount<Evt>());
    }

    [Fact]
    public void ManySubscribers_BeyondInitialCapacity_AllReceiveAndDisposeCleanly()
    {
        var received = 0;
        for (var i = 0; i < 20; i++)
        {
            _subscriptions.Add(EventHub.Subscribe<Evt>(e => received += e.Value));
        }

        Assert.Equal(20, EventHub.SubscriberCount<Evt>());
        EventHub.Publish(new Evt { Value = 2 });
        Assert.Equal(40, received);

        foreach (var sub in _subscriptions)
        {
            sub.Dispose();
        }
        _subscriptions.Clear();

        Assert.False(EventHub.HasSubscribers<Evt>());
        Assert.Equal(0, EventHub.SubscriberCount<Evt>());
    }

    [Fact]
    public void Clear_RemovesOnlySpecifiedEventType_AndDetachesOldTokens()
    {
        var evtCalls = 0;
        var otherCalls = 0;

        var oldToken = EventHub.Subscribe<Evt>(_ => evtCalls++);
        _subscriptions.Add(EventHub.Subscribe<OtherEvt>(_ => otherCalls++));

        EventHub.Clear<Evt>();

        Assert.False(EventHub.HasSubscribers<Evt>());
        Assert.True(EventHub.HasSubscribers<OtherEvt>());

        var newToken = EventHub.Subscribe<Evt>(_ => evtCalls += 10);
        _subscriptions.Add(newToken);

        // Disposing the detached pre-clear token must be a safe no-op and not affect the new token.
        oldToken.Dispose();

        EventHub.Publish(new Evt());
        EventHub.Publish(new OtherEvt());

        Assert.Equal(10, evtCalls);
        Assert.Equal(1, otherCalls);
    }

    [Fact]
    public void Clear_DuringPublish_DefersRemovalAndPreservesNewSubscribers()
    {
        _subscriptions.Add(EventHub.Subscribe<Evt>(_ =>
        {
            _invocations.Add("a");
            EventHub.Clear<Evt>();
            Assert.False(EventHub.HasSubscribers<Evt>());
            _subscriptions.Add(EventHub.Subscribe<Evt>(_ => _invocations.Add("after-clear")));
            Assert.Equal(1, EventHub.SubscriberCount<Evt>());
        }));
        _subscriptions.Add(EventHub.Subscribe<Evt>(_ => _invocations.Add("b")));

        EventHub.Publish(new Evt());
        Assert.Equal(["a", "b"], _invocations);

        _invocations.Clear();
        EventHub.Publish(new Evt());
        Assert.Equal(["after-clear"], _invocations);
    }

    [Fact]
    public void ClearAll_RemovesSubscribersAcrossAllEventTypes()
    {
        _subscriptions.Add(EventHub.Subscribe<Evt>(_ => _invocations.Add("evt")));
        _subscriptions.Add(EventHub.Subscribe<OtherEvt>(_ => _invocations.Add("other")));

        EventHub.ClearAll();

        Assert.False(EventHub.HasSubscribers<Evt>());
        Assert.False(EventHub.HasSubscribers<OtherEvt>());

        EventHub.Publish(new Evt());
        EventHub.Publish(new OtherEvt());
        Assert.Empty(_invocations);
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions)
        {
            subscription.Dispose();
        }
        EventHub.Clear<Evt>();
        EventHub.Clear<OtherEvt>();
    }
}
