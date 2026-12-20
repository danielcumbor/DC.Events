using DC.Events;
using Xunit;

namespace DC.Events.Tests;

public sealed class ExceptionIsolationTests : IDisposable
{
    private struct Evt { }

    private readonly List<string> _invocations = [];
    private readonly List<IDisposable> _subscriptions = [];

    [Fact]
    public void ThrowingHandler_DoesNotAffectOtherHandlers_AndReportsToCallback()
    {
        var reported = new List<(Type EventType, Exception Exception)>();
        EventHub.OnHandlerException = (type, ex) => reported.Add((type, ex));

        var fault = new InvalidOperationException("handler fault");
        _subscriptions.Add(EventHub.Subscribe<Evt>(_ => _invocations.Add("first")));
        _subscriptions.Add(EventHub.Subscribe<Evt>(_ => throw fault));
        _subscriptions.Add(EventHub.Subscribe<Evt>(_ => _invocations.Add("last")));

        EventHub.Publish(new Evt());

        Assert.Equal(["first", "last"], _invocations);
        var entry = Assert.Single(reported);
        Assert.Equal(typeof(Evt), entry.EventType);
        Assert.Same(fault, entry.Exception);
    }

    [Fact]
    public void ThrowingHandler_ThatDisposesItself_IsStillRemovedAfterPublish()
    {
        var calls = 0;
        IDisposable? self = null;

        self = EventHub.Subscribe<Evt>(_ =>
        {
            calls++;
            self!.Dispose();
            throw new InvalidOperationException("handler fault");
        });
        _subscriptions.Add(self!);

        EventHub.Publish(new Evt());
        Assert.Equal(1, calls);

        // If the publish-depth flag were left stuck by the exception path,
        // the deferred removal would never be applied and this would re-invoke.
        EventHub.Publish(new Evt());
        Assert.Equal(1, calls);
    }

    [Fact]
    public void ThrowingExceptionCallback_DoesNotBreakIsolationOrDeferredRemoval()
    {
        EventHub.OnHandlerException = (_, _) => throw new InvalidOperationException("callback fault");

        var selfCalls = 0;
        IDisposable? self = null;

        self = EventHub.Subscribe<Evt>(_ =>
        {
            selfCalls++;
            self!.Dispose();
            throw new InvalidOperationException("handler fault");
        });
        _subscriptions.Add(self!);
        _subscriptions.Add(EventHub.Subscribe<Evt>(_ => _invocations.Add("after")));

        EventHub.Publish(new Evt());

        Assert.Equal(1, selfCalls);
        Assert.Equal(["after"], _invocations);

        _invocations.Clear();
        EventHub.Publish(new Evt());

        Assert.Equal(1, selfCalls);
        Assert.Equal(["after"], _invocations);
    }

    public void Dispose()
    {
        EventHub.OnHandlerException = null;
        foreach (var subscription in _subscriptions)
        {
            subscription.Dispose();
        }
    }
}
