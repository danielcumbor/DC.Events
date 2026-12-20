using System.Runtime.CompilerServices;
using DC.Events;
using Xunit;

namespace DC.Events.Tests;

public sealed class SubscriptionDisposalTests : IDisposable
{
    private struct Evt { }

    private readonly List<string> _invocations = [];
    private readonly List<IDisposable> _subscriptions = [];

    [Fact]
    public void Dispose_StopsDelivery()
    {
        var calls = 0;

        var subscription = EventHub.Subscribe<Evt>(_ => calls++);
        EventHub.Publish(new Evt());
        Assert.Equal(1, calls);

        subscription.Dispose();
        EventHub.Publish(new Evt());
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Dispose_CalledTwice_IsSafe()
    {
        var subscription = EventHub.Subscribe<Evt>(_ => _invocations.Add("handler"));
        _subscriptions.Add(subscription);

        subscription.Dispose();
        subscription.Dispose();

        EventHub.Publish(new Evt());
        Assert.Empty(_invocations);
    }

    [Fact]
    public void HandlerDisposingItself_ReceivesCurrentEvent_ExactlyOnce()
    {
        var calls = 0;
        IDisposable? self = null;

        self = EventHub.Subscribe<Evt>(_ =>
        {
            calls++;
            self!.Dispose();
        });
        _subscriptions.Add(self!);

        EventHub.Publish(new Evt());
        Assert.Equal(1, calls);

        EventHub.Publish(new Evt());
        Assert.Equal(1, calls);
    }

    [Fact]
    public void HandlerDisposingAnother_AllHandlersStillReceiveCurrentEvent()
    {
        IDisposable? cSubscription = null;

        _subscriptions.Add(EventHub.Subscribe<Evt>(_ =>
        {
            _invocations.Add("a");
            cSubscription!.Dispose();
        }));
        _subscriptions.Add(EventHub.Subscribe<Evt>(_ => _invocations.Add("b")));
        cSubscription = EventHub.Subscribe<Evt>(_ => _invocations.Add("c"));
        _subscriptions.Add(cSubscription);

        EventHub.Publish(new Evt());

        Assert.Equal(["a", "b", "c"], _invocations);

        _invocations.Clear();
        EventHub.Publish(new Evt());
        Assert.Equal(["a", "b"], _invocations);
    }

    [Fact]
    public void MultipleMiddleDisposalsDuringPublish_KeepRemainingSubscriptionsValidAndDisposable()
    {
        IDisposable? bSubscription = null;
        IDisposable? cSubscription = null;

        var aSubscription = EventHub.Subscribe<Evt>(_ => _invocations.Add("a"));
        bSubscription = EventHub.Subscribe<Evt>(_ =>
        {
            _invocations.Add("b");
            bSubscription!.Dispose();
            cSubscription!.Dispose();
        });
        cSubscription = EventHub.Subscribe<Evt>(_ => _invocations.Add("c"));
        var dSubscription = EventHub.Subscribe<Evt>(_ => _invocations.Add("d"));
        var eSubscription = EventHub.Subscribe<Evt>(_ => _invocations.Add("e"));

        _subscriptions.AddRange([aSubscription, bSubscription, cSubscription, dSubscription, eSubscription]);

        EventHub.Publish(new Evt());

        // Removal is deferred, so every handler still receives the current event.
        Assert.Equal(["a", "b", "c", "d", "e"], _invocations);

        _invocations.Clear();
        EventHub.Publish(new Evt());

        // Swap-remove does not guarantee registration order, but all surviving handlers must run.
        Assert.Equal(3, _invocations.Count);
        Assert.Contains("a", _invocations);
        Assert.Contains("d", _invocations);
        Assert.Contains("e", _invocations);

        // Surviving tokens must still have accurate indices and dispose cleanly.
        eSubscription.Dispose();
        dSubscription.Dispose();
        aSubscription.Dispose();

        _invocations.Clear();
        EventHub.Publish(new Evt());
        Assert.Empty(_invocations);
        Assert.False(EventHub.HasSubscribers<Evt>());
    }

    [Fact]
    public void DisposedToken_DoesNotRetainHandlerTarget()
    {
        var (token, targetRef) = SubscribeAndDisposeTarget();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(targetRef.IsAlive);
        GC.KeepAlive(token);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (IDisposable Token, WeakReference TargetRef) SubscribeAndDisposeTarget()
    {
        var target = new HandlerTarget();
        var token = EventHub.Subscribe<Evt>(target.Handle);
        token.Dispose();
        return (token, new WeakReference(target));
    }

    private sealed class HandlerTarget
    {
        public void Handle(Evt _) { }
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions)
        {
            subscription.Dispose();
        }
    }
}
