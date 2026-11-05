using System;
using System.Linq;
using System.Reactive.Disposables;
using System.Windows;
using System.Windows.Controls;
using Axiom.State;
using TestFramework.DebugUI.Controls;
using TestFramework.DebugUI.Controls.Home;
using TestFramework.DebugUI.State;
using TestFramework.DebugUI.State.Runs;
using TestFramework.DebugUI.State.Transport;

namespace TestFramework.DebugUI.App.Tests;

/// <summary>
/// Covers how long a control listens to what it shows.
/// </summary>
/// <remarks>
/// Every subscription a control holds costs a dispatcher post per state change, so a control that listens
/// after it is gone - or before it was ever shown - is paid for on every event of every live run. A suite
/// streamed into the window once left thousands of such controls behind and the window stopped taking runs.
/// </remarks>
public sealed class ControlLifetimeTests
{
    [Fact]
    public void AControlThatIsNeverShownListensToNothing()
    {
        int subscribed = Wpf.Run(() =>
        {
            int made = 0;
            new Border().SubscribeWhileLoaded(_ => made++);

            return made;
        });

        Assert.Equal(0, subscribed);
    }

    [Fact]
    public void AControlListensWhileShownAndStopsWhenTakenAway()
    {
        (int made, int released) = Wpf.Run(() =>
        {
            Counter counter = new();
            Border control = new();
            control.SubscribeWhileLoaded(counter.Subscribe);

            control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            control.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));

            return (counter.Made, counter.Released);
        });

        Assert.Equal(1, made);
        Assert.Equal(1, released);
    }

    [Fact]
    public void AControlMovedToAnotherPlaceListensAgain()
    {
        // A panel dragged to another dock is unloaded and loaded again. It used to let go for good on the
        // first and silently stop updating.
        (int made, int released) = Wpf.Run(() =>
        {
            Counter counter = new();
            Border control = new();
            control.SubscribeWhileLoaded(counter.Subscribe);

            control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            control.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
            control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));

            return (counter.Made, counter.Released);
        });

        Assert.Equal(2, made);
        Assert.Equal(1, released);
    }

    [Fact]
    public void AControlLoadedTwiceInARowListensOnce()
    {
        (int made, int released) = Wpf.Run(() =>
        {
            Counter counter = new();
            Border control = new();
            control.SubscribeWhileLoaded(counter.Subscribe);

            control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));

            return (counter.Made, counter.Released);
        });

        Assert.Equal(1, made - released);
    }

    [Fact]
    public void ARunRowShowsTheRunItIsHandedAndFollowsItAsTheListUpdatesIt()
    {
        string[] names = Wpf.Run(() =>
        {
            using StateStore<MainState> store = MainStore.Create().Build();
            IShellCommands commands = Shells.For(store).Commands;

            RunSummary run = new() { SessionId = "s-1", Name = "Orders_are_shipped" };
            UC_RunRow row = new(run, commands);

            string before = row.tbName.Text;

            row.Show(run with { Name = "Orders_are_shipped_twice" });

            return new[] { before, row.tbName.Text };
        });

        Assert.Equal(["Orders_are_shipped", "Orders_are_shipped_twice"], names);
    }

    [Fact]
    public void ARunRowIsDrawnByItsListAndWatchesNoStoreOfItsOwn()
    {
        // A list holds every recorded run, thousands of rows. A row that watched the store itself made each
        // state change one dispatcher post per row; the list watches once and hands each row its run.
        Type[] parameters =
        [
            .. typeof(UC_RunRow).GetConstructors()
                .SelectMany(constructor => constructor.GetParameters())
                .Select(parameter => parameter.ParameterType)
        ];

        Assert.DoesNotContain(typeof(ShellContext), parameters);
        Assert.DoesNotContain(typeof(StateStore<MainState>), parameters);
    }

    private sealed class Counter
    {
        public int Made { get; private set; }

        public int Released { get; private set; }

        public void Subscribe(CompositeDisposable subscriptions)
        {
            Made++;
            subscriptions.Add(Disposable.Create(() => Released++));
        }
    }
}
