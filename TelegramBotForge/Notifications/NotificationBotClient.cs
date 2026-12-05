using Telegram.Bot;
using Telegram.Bot.Requests.Abstractions;
using TelegramBotForge.Hosting;
using TelegramBotForge.Results;

namespace TelegramBotForge.Notifications;

internal sealed class NotificationBotClient(ITelegramBotClient inner) : DelegatingBotClient(inner)
{
    internal Func<CancellationToken, Task>? BeginSending { get; set; }
    internal bool Enabled { get; set; }
    internal bool Started { get; private set; }
    private readonly List<int> _accepted = [];

    public override async Task<TResponse> SendRequest<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        if (!FloodControlledBotClient.IsLimited(request, out _))
            return await Inner.SendRequest(request, cancellationToken);
        if (!Enabled) throw new InvalidOperationException("Notification sends must be described by the single Notify result, not issued during preparation or screen construction.");
        cancellationToken.ThrowIfCancellationRequested();
        if (!Started)
        {
            await (BeginSending ?? throw new InvalidOperationException("Notification lease is not initialized."))(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            Started = true;
        }
        var response = await Inner.SendRequest(request, cancellationToken);
        if (response is Telegram.Bot.Types.Message message) _accepted.Add(message.Id);
        if (response is Telegram.Bot.Types.Message[] messages) _accepted.AddRange(messages.Select(message => message.Id));
        return response;
    }

    internal DeliveryFailure Failure(Exception exception)
    {
        var failure = DeliveryErrors.Classify(exception, Started);
        return _accepted.Count == 0 ? failure : failure with
        {
            Kind = DeliveryFailureKind.UnknownDelivery,
            PartialDelivery = true,
            ConfirmedMessageIds = _accepted.ToArray(),
            Message = "Partial notification delivery; retry can duplicate individual message parts. " + failure.Message
        };
    }
}
