using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Telegram.Bot.Types;
using TelegramBotForge.Controllers;
using TelegramBotForge.Hosting;
using TelegramBotForge.Payments;
using TelegramBotForge.Testing;
using Xunit.Abstractions;

namespace TelegramBotForge.Tests;

public sealed class QueueLoadProbe
{
    private readonly ConcurrentDictionary<long, int> _last = new();
    private int _active;
    private int _peak;
    private int _completed;
    public int Peak => Volatile.Read(ref _peak);
    public int Completed => Volatile.Read(ref _completed);
    public ConcurrentQueue<string> Errors { get; } = new();

    public async Task RecordAsync(long chatId, int sequence, CancellationToken ct)
    {
        var active = Interlocked.Increment(ref _active);
        int observed;
        do { observed = Volatile.Read(ref _peak); }
        while (active > observed && Interlocked.CompareExchange(ref _peak, active, observed) != observed);
        try
        {
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            var previous = _last.GetOrAdd(chatId, 0);
            if (sequence != previous + 1) Errors.Enqueue($"Chat {chatId}: expected {previous + 1}, received {sequence}");
            _last[chatId] = sequence;
            Interlocked.Increment(ref _completed);
        }
        finally { Interlocked.Decrement(ref _active); }
    }
}

public sealed class QueueLoadController<TMarker>(QueueLoadProbe probe) : BotController
{
    [Command("load")]
    public Task Handle(string args, CancellationToken ct) => probe.RecordAsync(Context.ChatId!.Value, int.Parse(args), ct);
}

public sealed class QueueStressTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Stress")]
    public async Task Concurrent_conversations_preserve_order_respect_global_concurrency_and_drain_on_shutdown()
    {
        var probe = new QueueLoadProbe();
        await using var bot = BotTestHost.Create<StarsMiddleware>(services => services.AddSingleton(probe),
            builder => builder.BuiltInControllers.Add(typeof(QueueLoadController<object>)),
            new Dictionary<string, string?> { ["PerChatQueueCapacity"] = "32", ["MaxGlobalConcurrency"] = "8" });
        var queues = bot.Services.GetRequiredService<UpdateQueues>();
        await queues.StartAsync(CancellationToken.None);
        var watch = Stopwatch.StartNew();
        await Task.WhenAll(Enumerable.Range(1, 16).Select(async chatId =>
        {
            for (var sequence = 1; sequence <= 512; sequence++)
            {
                await queues.EnqueueAsync(new Update
                {
                    Id = chatId * 1000 + sequence,
                    Message = new Message { Id = sequence, Chat = new Chat { Id = chatId },
                        From = new User { Id = chatId, FirstName = "Load" }, Text = $"/load {sequence}" }
                }, CancellationToken.None);
            }
        }));
        await queues.StopAsync(CancellationToken.None);
        Assert.Equal(8192, probe.Completed);
        Assert.InRange(probe.Peak, 1, 8);
        Assert.Empty(probe.Errors);
        Assert.Empty(bot.Telegram.Requests);
        output.WriteLine($"updates={probe.Completed}; conversations=16; peakConcurrency={probe.Peak}; elapsed={watch.Elapsed.TotalSeconds:F2}s");
    }
}
