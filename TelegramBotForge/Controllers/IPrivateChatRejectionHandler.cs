using Telegram.Bot.Types.Enums;
using TelegramBotForge.Configurations;
using TelegramBotForge.Results;

namespace TelegramBotForge.Controllers;

/// <summary>Creates the refusal result without replacing the private-chat check. Register an implementation in DI for localization.</summary>
public interface IPrivateChatRejectionHandler
{
    /// <summary>
    /// Creates a result for the current update using resolved annotation/configuration settings.
    /// Return null to remain silent. Results are executed by the normal result pipeline, not by this factory.
    /// </summary>
    Task<IBotResult?> CreateResultAsync(BotContext context, RequirePrivateChatOptions options, CancellationToken ct);
}

internal sealed class PrivateChatRejectionHandler : IPrivateChatRejectionHandler
{
    public Task<IBotResult?> CreateResultAsync(BotContext context, RequirePrivateChatOptions options, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        IBotResult? result = context.CallbackQuery is not null
            ? new AnswerCallback(options.Message, options.ShowAlert)
            : context.ChatId is not null && !string.IsNullOrEmpty(options.Message)
                ? new SendText(options.Message, ParseMode: ParseMode.None)
                : null;
        return Task.FromResult(result);
    }
}
