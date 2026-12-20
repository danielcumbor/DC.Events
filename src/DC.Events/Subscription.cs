namespace DC.Events
{
    internal sealed class Subscription<T> : IDisposable where T : struct
    {
        internal int Index;

        private EventCache<T>? _cache;

        internal Subscription(EventCache<T> cache, int index)
        {
            _cache = cache;
            Index = index;
        }

        public void Dispose()
        {
            var cache = _cache;
            if (cache is null) return;

            _cache = null;
            cache.RemoveSubscription(this);
        }

        internal void Detach()
        {
            _cache = null;
            Index = -1;
        }
    }
}
