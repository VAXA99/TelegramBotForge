using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TelegramBotForge.Configurations;
using TelegramBotForge.Controllers;
using TelegramBotForge.Results;

namespace TelegramBotForge.Routing;

internal static class PrivateChatRequirement
{
    internal static bool IsPrivate(Update update) => (update.CallbackQuery is { } callback
        ? callback.Message?.Chat
        : Logging.UpdateDescriber.GetChat(update))?.Type == ChatType.Private;

    internal static Task<IBotResult?> RejectAsync(BotContext context, RequirePrivateChatAttribute requirement)
    {
        var defaults = context.Services.GetRequiredService<IOptions<TelegramBotConfiguration>>().Value.RequirePrivateChat ?? new();
        var options = new RequirePrivateChatOptions
        {
            Message = requirement.Message ?? defaults.Message,
            ShowAlert = requirement.ShowAlertOverride ?? defaults.ShowAlert
        };
        return context.Services.GetRequiredService<IPrivateChatRejectionHandler>()
            .CreateResultAsync(context, options, context.CancellationToken);
    }
}
