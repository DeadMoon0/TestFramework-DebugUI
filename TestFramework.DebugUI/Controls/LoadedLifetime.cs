using System;
using System.Reactive.Disposables;
using System.Windows;

namespace TestFramework.DebugUI.Controls;

/// <summary>
/// Ties what a control listens to to the control being on screen.
/// </summary>
/// <remarks>
/// <para>
/// A control that subscribes in its constructor and lets go in <c>Unloaded</c> gets both ends wrong. One
/// that is built and never shown is never unloaded, so it never lets go: the home page rebuilds every run
/// row each time a run changes state, hidden or not, and a test suite streaming into the window left
/// thousands of dead rows subscribed to the store. Every subscription costs a dispatcher post per state
/// change, so the queue grew by millions of posts and the window stopped taking new runs. And one that is
/// unloaded and loaded again - a panel dragged to another dock - lets go for good and silently stops
/// updating.
/// </para>
/// <para>
/// Here the subscriptions exist exactly while the control is loaded: made on every <c>Loaded</c>, released on
/// every <c>Unloaded</c>. The store replays its current state to a new subscriber, so a control that comes
/// back shows what it missed.
/// </para>
/// </remarks>
internal static class LoadedLifetime
{
    /// <summary>
    /// Subscribes each time the element is loaded and releases those subscriptions each time it is unloaded.
    /// </summary>
    /// <param name="element">The control whose time on screen bounds the subscriptions.</param>
    /// <param name="subscribe">Makes the subscriptions, adding each to the set it is handed.</param>
    public static void SubscribeWhileLoaded(this FrameworkElement element, Action<CompositeDisposable> subscribe)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(subscribe);

        CompositeDisposable? live = null;

        void Release()
        {
            live?.Dispose();
            live = null;
        }

        void Attach()
        {
            // WPF can raise Loaded twice without an Unloaded between, so the previous set goes first.
            Release();

            CompositeDisposable made = [];
            subscribe(made);
            live = made;
        }

        element.Loaded += (_, _) => Attach();
        element.Unloaded += (_, _) => Release();

        if (element.IsLoaded)
            Attach();
    }
}
