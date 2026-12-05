using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;
using TelegramBotForge.Hosting;
using TelegramBotForge.Results;

namespace TelegramBotForge.Notifications;

internal interface INotificationProcessor
{
    Type PayloadType { get; }
    NotificationPolicy Policy { get; }
    Task<bool> RunOnceAsync(IServiceProvider root, CancellationToken ct);
}

internal sealed class NotificationProcessor<T>(NotificationDescriptor descriptor) : INotificationProcessor
{
    public Type PayloadType => typeof(T);
    public NotificationPolicy Policy => descriptor.Policy;

    public async Task<bool> RunOnceAsync(IServiceProvider root, CancellationToken ct)
    {
        await using var operation = await BotOperation.OpenAsync(root.GetRequiredService<IServiceScopeFactory>(),
            BotOperationMode.BackgroundDelivery, ct, botFactory: services => new NotificationBotClient(services.GetRequiredService<ITelegramBotClient>()),
            finalizationTimeout: Policy.CompletionTimeout);
        return await operation.RunAsync(context => RunAttemptAsync(context, context.Services.GetRequiredService<TimeProvider>(),
            context.Services.GetRequiredService<ILogger<NotificationWorker>>(), (NotificationBotClient)context.Bot, ct));
    }

    private async Task<bool> RunAttemptAsync(BotContext context, TimeProvider clock, ILogger logger, NotificationBotClient client, CancellationToken ct)
    {
        var services = context.Services;
        services.GetRequiredService<NotificationQueueContext>().Initialize(descriptor.PolicyName, Policy.Copy());
        var queue = services.GetRequiredService<INotificationQueue<T>>();
        await using var lease = await queue.TakeAsync(ct);
        if (lease is null) return false;
        await using var session = new NotificationLeaseSession<T>(lease, Policy, clock, logger, ct);
        context.CancellationToken = session.WorkToken;
        client.BeginSending = token => session.MutateAsync(lease.MarkSendingAsync, token);
        MessageDelivery? receipt = lease.Delivery;
        NotificationController? controller = null;
        var finalizing = false;
        try
        {
            if (receipt is not null)
            {
                finalizing = true;
                await session.PersistAsync(lease.CompleteAsync, terminal: true);
                return true;
            }
            if (lease.State == NotificationAttemptState.Sending)
            {
                finalizing = true;
                await ResolveAsync(new(DeliveryFailureKind.UnknownDelivery, "Recovered Sending attempt without a confirmed receipt; the message or some of its parts may already exist."));
                return true;
            }
            if (lease.State != NotificationAttemptState.Preparing || lease.AttemptCount < 1)
                throw new InvalidOperationException("The lease has invalid durable progress or AttemptCount; Delivered requires a receipt and attempts start at one.");
            if (lease.AttemptCount > Policy.MaxAttempts)
            {
                finalizing = true;
                await session.PersistAsync(token => lease.FailAsync(new(DeliveryFailureKind.Transient, "MaxAttempts exhausted before preparation."), token), terminal: true);
                return true;
            }
            session.WorkToken.ThrowIfCancellationRequested();
            controller = (NotificationController)descriptor.Factory(services, []);
            controller.Context = context;
            var result = await (Task<IBotResult?>)descriptor.Handle.Invoke(controller,
                System.Reflection.BindingFlags.DoNotWrapExceptions, null, new object?[] { lease.Payload, session.WorkToken }, null)!;
            NotificationResultValidation.Validate(result, controller);
            context.ConfirmDelivery = async delivery =>
            {
                receipt = delivery;
                client.Enabled = false;
                await session.PersistAsync(token => lease.SaveDeliveryAsync(delivery, token));
            };
            if (result is not null)
                await ResultLifecycleExtensions.ExecuteAsync(context, result, async (_, nested, token) =>
                {
                    var notification = (NotificationResult)nested;
                    session.WorkToken.ThrowIfCancellationRequested();
                    context.BackgroundChatId = notification.ChatId;
                    var message = await notification.Screen() ?? throw new InvalidOperationException("Notification screen returned null.");
                    session.WorkToken.ThrowIfCancellationRequested();
                    client.Enabled = true;
                    try
                    {
                        await services.GetRequiredService<IBotResultExecutor>().ExecuteAsync(context, new DeliverMessage(message), token);
                    }
                    finally { client.Enabled = false; }
                    if (receipt is null) throw new InvalidOperationException("The notification result executor returned without a confirmed MessageDelivery.");
                }, session.WorkToken);
            finalizing = true;
            await session.PersistAsync(lease.CompleteAsync, terminal: true);
        }
        catch (Exception exception)
        {
            if (session.IsLost || exception is NotificationLeaseLostException)
                logger.LogWarning(exception, "Notification {NotificationId}: lease lost; adapter must recover unfinished progress", lease.NotificationId);
            else if (receipt is not null)
            {
                logger.LogWarning(exception, "Notification {NotificationId}: confirmed delivery; retrying persistence, never sending again", lease.NotificationId);
                await session.PersistAsync(async token =>
                {
                    await lease.SaveDeliveryAsync(receipt, token);
                    await lease.CompleteAsync(token);
                }, terminal: true);
            }
            else if (finalizing)
                logger.LogError(exception, "Notification {NotificationId}: outcome persistence failed; leaving durable progress for recovery", lease.NotificationId);
            else if (ct.IsCancellationRequested && !client.Started)
                logger.LogInformation("Notification {NotificationId}: cancelled before sending; leaving preparation for recovery", lease.NotificationId);
            else
                await ResolveAsync(client.Failure(exception));
        }
        finally
        {
            if (controller is IAsyncDisposable asyncDisposable) await asyncDisposable.DisposeAsync();
            else if (controller is IDisposable disposable) disposable.Dispose();
        }
        return true;

        async Task ResolveAsync(DeliveryFailure failure)
        {
            logger.LogWarning("Notification {NotificationId} attempt {AttemptCount}: {FailureKind}, partial={Partial}, {Reason}",
                lease.NotificationId, lease.AttemptCount, failure.Kind, failure.PartialDelivery, failure.Message);
            if (failure.Kind == DeliveryFailureKind.UnknownDelivery && Policy.UnknownDelivery == UnknownDeliveryPolicy.Hold)
                await session.PersistAsync(token => lease.HoldAsync(failure, token), terminal: true);
            else if (lease.AttemptCount >= Policy.MaxAttempts || failure.Kind is DeliveryFailureKind.InvalidRequest or DeliveryFailureKind.UnreachableRecipient)
                await session.PersistAsync(token => lease.FailAsync(failure with { Message = $"Terminal outcome (attempt {lease.AttemptCount}/{Policy.MaxAttempts}): " + failure.Message }, token), terminal: true);
            else
            {
                var now = clock.GetUtcNow();
                var delay = Policy.RetryDelay(lease.AttemptCount, failure.RetryAfter);
                var at = now.AddTicks(Math.Min(delay.Ticks, (DateTimeOffset.MaxValue - now).Ticks));
                await session.PersistAsync(token => lease.RetryAsync(at, failure, token), terminal: true);
            }
        }
    }

}
