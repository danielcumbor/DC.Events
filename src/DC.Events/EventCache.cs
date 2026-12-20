using System.Runtime.CompilerServices;

namespace DC.Events
{
    internal interface IEventCache
    {
        void Clear();
    }

    internal static class EventCacheRegistry
    {
        private static readonly List<IEventCache> Caches = [];

        public static void Register(IEventCache cache) => Caches.Add(cache);

        public static void ClearAll()
        {
            for (var i = 0; i < Caches.Count; i++)
            {
                Caches[i].Clear();
            }
        }
    }

    internal sealed class EventCache<T> : IEventCache where T : struct
    {
        public static readonly EventCache<T> Instance = CreateInstance();

        private Action<T>[] _handlers = [];
        private Subscription<T>[] _subscriptions = [];
        private int _count;
        private List<Subscription<T>>? _pendingRemovals;
        private int _publishDepth;

        private EventCache() { }

        private static EventCache<T> CreateInstance()
        {
            var cache = new EventCache<T>();
            EventCacheRegistry.Register(cache);
            return cache;
        }

        public bool HasSubscribers => _count > (_pendingRemovals?.Count ?? 0);

        public int SubscriberCount => _count - (_pendingRemovals?.Count ?? 0);

        public Subscription<T> AddSubscription(Action<T> handler)
        {
            var index = _count;
            if (index == _handlers.Length)
            {
                Grow();
            }

            var subscription = new Subscription<T>(this, index);
            _handlers[index] = handler;
            _subscriptions[index] = subscription;
            _count = index + 1;

            return subscription;
        }

        public void Publish(in T evt)
        {
            var count = _count;
            if (count == 0) return;

            var handlers = _handlers.AsSpan(0, count);
            _publishDepth++;

            try
            {
                for (var i = 0; i < handlers.Length; i++)
                {
                    try
                    {
                        handlers[i](evt);
                    }
                    catch (Exception ex)
                    {
                        ReportHandlerException(ex);
                    }
                }
            }
            finally
            {
                _publishDepth--;

                if (_publishDepth == 0 && _pendingRemovals is { Count: > 0 })
                {
                    FlushPendingRemovals();
                }
            }
        }

        public void Clear()
        {
            if (_publishDepth > 0)
            {
                for (var i = 0; i < _count; i++)
                {
                    _subscriptions[i].Dispose();
                }
                return;
            }

            if (_count == 0) return;

            for (var i = 0; i < _count; i++)
            {
                _subscriptions[i].Detach();
            }

            Array.Clear(_handlers, 0, _count);
            Array.Clear(_subscriptions, 0, _count);
            _count = 0;
        }

        internal void RemoveSubscription(Subscription<T> subscription)
        {
            if (_publishDepth > 0)
            {
                (_pendingRemovals ??= []).Add(subscription);
            }
            else
            {
                RemoveImmediate(subscription);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Grow()
        {
            var newCapacity = _handlers.Length == 0 ? 4 : _handlers.Length * 2;
            var newHandlers = new Action<T>[newCapacity];
            var newSubscriptions = new Subscription<T>[newCapacity];

            if (_count > 0)
            {
                Array.Copy(_handlers, newHandlers, _count);
                Array.Copy(_subscriptions, newSubscriptions, _count);
            }

            _handlers = newHandlers;
            _subscriptions = newSubscriptions;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void FlushPendingRemovals()
        {
            var pending = _pendingRemovals!;
            for (var i = 0; i < pending.Count; i++)
            {
                RemoveImmediate(pending[i]);
            }
            pending.Clear();
        }

        private void RemoveImmediate(Subscription<T> subscription)
        {
            var index = subscription.Index;
            if (index < 0) return;

            var lastIndex = _count - 1;

            if (index != lastIndex)
            {
                var lastSubscription = _subscriptions[lastIndex];
                _handlers[index] = _handlers[lastIndex];
                _subscriptions[index] = lastSubscription;
                lastSubscription.Index = index;
            }

            _handlers[lastIndex] = null!;
            _subscriptions[lastIndex] = null!;
            _count = lastIndex;
            subscription.Index = -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReportHandlerException(Exception ex)
        {
            EventHub.ReportException(typeof(T), ex);
        }
    }
}
