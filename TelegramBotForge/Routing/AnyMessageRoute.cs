using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using TelegramBotForge.Controllers;
using TelegramBotForge.Flows;
using TelegramBotForge.Logging;
using TelegramBotForge.Results;
using TelegramBotForge.Validation;

namespace TelegramBotForge.Routing;

/// <summary>
/// The route of an action that only has <see cref="StateAttribute"/>: any message.
/// </summary>
internal sealed class AnyMessageRoute : RouteAttribute
{
    public static readonly AnyMessageRoute Instance = new();

    public override int Priority => 0;

    public override string Key => "any message";

    // Payment notices are messages too, but they only go to [Paid] actions, never to a form step.
    public override bool TryMatch(BotContext context, IDictionary<string, string> values) =>
        context.Message is { SuccessfulPayment: null };
}
