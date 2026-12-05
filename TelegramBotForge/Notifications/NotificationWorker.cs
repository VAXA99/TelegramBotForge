using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;
using TelegramBotForge.Hosting;
using TelegramBotForge.Results;

namespace TelegramBotForge.Notifications;

internal sealed class NotificationWorker(IServiceProvider root, NotificationRegistry registry, TimeProvider clock,
    ILogger<NotificationWorker> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(registry.Handlers.Select(handler => RunAsync(handler, stoppingToken)));

    private async Task RunAsync(INotificationProcessor handler, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                for (var index = 0; index < handler.Policy.BatchSize && !ct.IsCancellationRequested; index++)
                {
                    var taken = false;
                    try { taken = await handler.RunOnceAsync(root, ct); }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch (Exception exception) { logger.LogError(exception, "Notification worker for {PayloadType} failed; continuing", handler.PayloadType); }
                    if (taken) continue;
                    await Task.Delay(handler.Policy.PollInterval, clock, ct);
                    break;
                }
                await Task.Yield();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }
}
