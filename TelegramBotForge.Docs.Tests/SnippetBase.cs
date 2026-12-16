using TelegramBotForge.Controllers;
using TelegramBotForge.Results;

namespace TelegramBotForge.Docs.Tests;

// Names that doc snippets use without declaring them. Library objects get their real type, so calls on them are
// checked; the reader's own services stay dynamic.
public abstract class SnippetBase : FlowController<object>
{
    public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) => Task.FromResult<IBotResult?>(null);

    public const string GlobalUsings = """
        global using System;
        global using System.Collections.Generic;
        global using System.Linq;
        global using System.Threading;
        global using System.Threading.Tasks;
        global using Microsoft.AspNetCore.Builder;
        global using Microsoft.Extensions.DependencyInjection;
        global using Microsoft.Extensions.Hosting;
        global using Microsoft.Extensions.Logging;
        global using Telegram.Bot.Requests;
        global using Telegram.Bot.Exceptions;
        global using MyBot;
        global using Telegram.Bot;
        global using Telegram.Bot.Types;
        global using Telegram.Bot.Types.Enums;
        global using Telegram.Bot.Types.ReplyMarkups;
        global using TelegramBotForge;
        global using TelegramBotForge.AspNetCore;
        global using TelegramBotForge.Broadcasting;
        global using TelegramBotForge.Configurations;
        global using TelegramBotForge.Controllers;
        global using TelegramBotForge.DeepLinks;
        global using TelegramBotForge.Flows;
        global using TelegramBotForge.Hosting;
        global using TelegramBotForge.Input;
        global using TelegramBotForge.Interactions;
        global using TelegramBotForge.Localization;
        global using TelegramBotForge.Media;
        global using TelegramBotForge.Middleware;
        global using TelegramBotForge.Notifications;
        global using TelegramBotForge.Payments;
        global using TelegramBotForge.Results;
        global using TelegramBotForge.Routing;
        global using TelegramBotForge.State;
        global using TelegramBotForge.Testing;
        global using TelegramBotForge.Users;
        global using TelegramBotForge.Validation;
        global using TelegramBotForge.Views;
        global using TelegramBotForge.Docs.Tests;
        global using static TelegramBotForge.Docs.Tests.KnownValues;
        global using TelegramBotForge.Docs.Tests.Samples;
        global using Xunit;
        global using Message = TelegramBotForge.Views.Message;
        """;

    /// <summary>
    /// The reader's own types that doc blocks use without declaring them. Each is dynamic, so the library calls
    /// around them are still checked. A name missing here fails the docs tests: a renamed library type is caught,
    /// and a new sample type is added on purpose. A block that derives from or creates one declares it instead,
    /// in a hidden &lt;!-- csharp: ... --&gt; comment.
    /// </summary>
    public static readonly string[] ReaderTypes =
    [
        "Discount", "IAccounts", "IAdmins", "IAppTexts",
        "IDevices", "ILikes", "IOrders", "IPayments", "IPlans", "IProducts", "IProfiles", "INews", "NewsView", "Plan", "Profile", "ProfilePhotos", "ProfileView", "Trial",
    ];

    public static string Usings => GlobalUsings + "\n" + string.Concat(ReaderTypes.Select(name => $"global using {name} = dynamic;\n"));
}
