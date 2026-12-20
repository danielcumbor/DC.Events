using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace DC.Events
{
    /// <summary>
    /// A minimal, allocation-conscious, main-thread event hub for value-type events.
    /// </summary>
    /// <remarks>
    /// <para>
    /// All operations are designed for single-threaded (main-thread) use and are not thread-safe.
    /// </para>
    /// <para>
    /// Subscriptions are stored in contiguous arrays with O(1) swap-remove on disposal, so handler
    /// invocation order is unspecified after unsubscribes.
    /// </para>
    /// </remarks>
    public static class EventHub
    {
        /// <summary>
        /// Gets or sets an optional callback invoked when a subscriber handler throws an exception
        /// during <see cref="Publish{T}(in T)"/>.
        /// </summary>
        /// <remarks>
        /// Receives the event <see cref="Type"/> and the thrown <see cref="Exception"/>. When
        /// <see langword="null"/>, exceptions are written via <see cref="Trace.TraceError(string)"/>.
        /// Exceptions thrown by this callback itself are caught and traced so fault isolation is preserved.
        /// </remarks>
        public static Action<Type, Exception>? OnHandlerException { get; set; }

        /// <summary>
        /// Subscribes a handler to events of type <typeparamref name="T"/>.
        /// </summary>
        /// <typeparam name="T">The value-type event payload.</typeparam>
        /// <param name="handler">The callback to invoke when an event of type <typeparamref name="T"/> is published.</param>
        /// <returns>An <see cref="IDisposable"/> token; disposing it unsubscribes the handler.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="handler"/> is <see langword="null"/>.</exception>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static IDisposable Subscribe<T>(Action<T> handler) where T : struct
        {
            ArgumentNullException.ThrowIfNull(handler);
            return EventCache<T>.Instance.AddSubscription(handler);
        }

        /// <summary>
        /// Publishes an event to all current subscribers of type <typeparamref name="T"/>.
        /// </summary>
        /// <typeparam name="T">The value-type event payload.</typeparam>
        /// <param name="evt">The event payload to deliver.</param>
        /// <remarks>
        /// Reentrancy-safe: handlers may subscribe, dispose subscriptions, clear, or publish nested
        /// events during delivery. Subscriptions added mid-publish do not receive the in-flight event,
        /// and removals requested mid-publish are applied once the outermost publish completes.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Publish<T>(in T evt) where T : struct
        {
            EventCache<T>.Instance.Publish(in evt);
        }

        /// <summary>
        /// Returns whether at least one active subscriber is registered for events of type <typeparamref name="T"/>.
        /// </summary>
        /// <typeparam name="T">The value-type event payload.</typeparam>
        /// <returns><see langword="true"/> if there is at least one active subscriber; otherwise <see langword="false"/>.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool HasSubscribers<T>() where T : struct
        {
            return EventCache<T>.Instance.HasSubscribers;
        }

        /// <summary>
        /// Returns the number of active subscribers currently registered for events of type <typeparamref name="T"/>.
        /// </summary>
        /// <typeparam name="T">The value-type event payload.</typeparam>
        /// <returns>The active subscriber count for <typeparamref name="T"/>.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int SubscriberCount<T>() where T : struct
        {
            return EventCache<T>.Instance.SubscriberCount;
        }

        /// <summary>
        /// Removes all subscribers registered for events of type <typeparamref name="T"/>.
        /// </summary>
        /// <typeparam name="T">The value-type event payload.</typeparam>
        /// <remarks>
        /// Existing <see cref="IDisposable"/> tokens for <typeparamref name="T"/> become no-ops when
        /// subsequently disposed. Safe to call during <see cref="Publish{T}(in T)"/>; removals are
        /// deferred until the outermost publish completes.
        /// </remarks>
        public static void Clear<T>() where T : struct
        {
            EventCache<T>.Instance.Clear();
        }

        /// <summary>
        /// Removes all subscribers across every event type.
        /// </summary>
        /// <remarks>
        /// Safe to call during <see cref="Publish{T}(in T)"/>; removals for any event type currently
        /// mid-publish are deferred until its outermost publish completes.
        /// </remarks>
        public static void ClearAll()
        {
            EventCacheRegistry.ClearAll();
        }

        internal static void ReportException(Type eventType, Exception exception)
        {
            var callback = OnHandlerException;
            if (callback is not null)
            {
                try
                {
                    callback(eventType, exception);
                }
                catch (Exception callbackEx)
                {
                    Trace.TraceError($"[DC.Events] Exception in OnHandlerException callback for {eventType.Name}: {callbackEx}");
                }
            }
            else
            {
                Trace.TraceError($"[DC.Events] Exception in handler for {eventType.Name}: {exception}");
            }
        }
    }
}
