using Microsoft.Extensions.Logging.Abstractions;
using TelegramBotForge.Results;

namespace TelegramBotForge.Tests;

public sealed class OperationFinalizationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cleanup_disposes_its_timers_before_returning_to_the_caller(bool fail)
    {
        var clock = new DisposalTrackingClock();
        var release = new TaskCompletionSource();
        var failure = new IOException("cleanup failed");
        var previousContext = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(null);
            clock.Operation = OperationFinalization.RunCleanupAsync(TimeSpan.FromSeconds(3), clock,
                NullLogger.Instance, "test cleanup", _ => release.Task);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previousContext); }

        await Task.Run(() =>
        {
            if (fail) release.SetException(failure);
            else release.SetResult();
        });
        if (fail)
            Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => clock.Operation));
        else
            await clock.Operation.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, clock.TimersDisposedAfterCompletion);
        Assert.Equal(0, clock.TimerCount);
    }

    private sealed class DisposalTrackingClock : TimeProvider
    {
        private readonly ManualNotificationClock _clock = new();
        private int _timersDisposedAfterCompletion;
        public Task Operation { get; set; } = Task.CompletedTask;
        public int TimersDisposedAfterCompletion => Volatile.Read(ref _timersDisposedAfterCompletion);
        public int TimerCount => _clock.TimerCount;
        public override DateTimeOffset GetUtcNow() => _clock.GetUtcNow();
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            new TrackingTimer(this, _clock.CreateTimer(callback, state, dueTime, period));

        private sealed class TrackingTimer(DisposalTrackingClock clock, ITimer timer) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => timer.Change(dueTime, period);
            public void Dispose()
            {
                if (clock.Operation.IsCompleted) Interlocked.Increment(ref clock._timersDisposedAfterCompletion);
                timer.Dispose();
            }
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }
}
