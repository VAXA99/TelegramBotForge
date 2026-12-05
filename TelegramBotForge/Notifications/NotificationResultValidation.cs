using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;
using TelegramBotForge.Hosting;
using TelegramBotForge.Results;

namespace TelegramBotForge.Notifications;

internal static class NotificationResultValidation
{
    internal static void Validate(IBotResult? result, NotificationController owner)
    {
        var count = 0;
        foreach (var leaf in ResultTree.Leaves(result, node => node is not Interactions.InteractionResult))
        {
            if (leaf is not NotificationResult notification || !ReferenceEquals(notification.Owner, owner))
                throw new InvalidOperationException("Notification results may contain one Notify with existing lifecycle wrappers; direct sends and other results are not supported.");
            count++;
        }
        if (count != owner.NotifyCount || count > 1)
            throw new InvalidOperationException("Return exactly one Notify result for one recipient, or null without calling Notify. Multiple notifications per job are not supported.");
    }
}
