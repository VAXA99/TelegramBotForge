using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TelegramBotForge.Localization;
using TelegramBotForge.Middleware;
using TelegramBotForge.Payments;
using TelegramBotForge.Results;

namespace TelegramBotForge.Users;

public interface IBotUserResolver<TUser> where TUser : class
{
    /// <summary>Finds the sender of the update, or creates them on the first visit. Called once per update, before routing.</summary>
    /// <returns>The user, or <c>null</c> when the update has no user (for example, it has no sender).</returns>
    Task<ResolvedUser<TUser>?> ResolveAsync(BotContext context, CancellationToken ct);
}

public sealed record ResolvedUser<TUser>(TUser User, bool IsNew = false) where TUser : class;

public sealed class BotUserOptions<TUser> where TUser : class
{
    /// <summary>Gets or sets how long finding the user may take. 8 seconds by default; a check before payment also has its own deadline.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(8);

    /// <summary>Gets or sets the user's language code, used as the update's culture. Without it the Telegram app language is used.</summary>
    public Func<TUser, string?>? Language { get; set; }

    /// <summary>Gets or sets what to show a new user before routing, such as a language choice. Return <c>null</c> to route the update as usual.</summary>
    public Func<TUser, BotContext, CancellationToken, Task<IBotResult?>>? OnNewUser { get; set; }
}

internal sealed class BotUserMiddleware<TUser>(IBotUserResolver<TUser> resolver, IOptions<BotUserOptions<TUser>> options, ILoggerFactory loggers)
    : IBotMiddleware where TUser : class
{
    private readonly ILogger _logger = loggers.CreateLogger("TelegramBotForge.Users");

    public async Task<IBotResult?> InvokeAsync(BotContext context, BotNext next, CancellationToken ct)
    {
        var settings = options.Value;
        ResolvedUser<TUser>? resolved;
        using (var budget = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            budget.CancelAfter(settings.Timeout);
            try
            {
                resolved = await resolver.ResolveAsync(context, budget.Token);
            }
            catch (Exception exception) when (!ct.IsCancellationRequested)
            {
                var failure = exception is OperationCanceledException && budget.IsCancellationRequested
                    ? new TimeoutException($"Finding the user took longer than {settings.Timeout.TotalSeconds:0.#} s.", exception)
                    : exception;
                if (context.Update.PreCheckoutQuery is null)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
                // A check before payment must be answered: the order is declined instead of an error message.
                _logger.LogError(failure, "Could not find the user before payment, so the order was declined");
                return new AnswerPreCheckout(false, BotErrors.Text(context, failure) ?? StarsMiddleware.DeclineText(context.Services));
            }
        }

        if (resolved is null)
            return await next(context, ct);
        context.CurrentUser = resolved.User;
        if (resolved.IsNew && settings.OnNewUser is { } onNewUser)
            context.NewUser = token => onNewUser(resolved.User, context, token);
        return await next(context, ct);
    }
}

// Runs after the language is known, so the screen for a new user is in their language.
internal sealed class NewUserMiddleware : IBotMiddleware
{
    public async Task<IBotResult?> InvokeAsync(BotContext context, BotNext next, CancellationToken ct)
    {
        if (context.NewUser is { } show && context.Update.PreCheckoutQuery is null)
        {
            context.NewUser = null;
            if (await show(ct) is { } result)
                return result;
        }
        return await next(context, ct);
    }
}

internal sealed class UserCultureResolver<TUser>(IOptions<BotUserOptions<TUser>> options) : IBotCultureResolver where TUser : class
{
    public ValueTask<string?> GetLanguageAsync(BotContext context, CancellationToken ct) =>
        ValueTask.FromResult(context.TryGetUser<TUser>(out var user) && options.Value.Language is { } language
            ? language(user) ?? context.From?.LanguageCode
            : context.From?.LanguageCode);
}

public static class BotUserExtensions
{
    /// <summary>
    /// Finds the sender of every update with <typeparamref name="TResolver"/> once, before routing:
    /// then <c>Context.User&lt;TUser&gt;()</c> and a <typeparamref name="TUser"/> constructor parameter give the user.
    /// </summary>
    public static TelegramBotBuilder UseUsers<TUser, TResolver>(this TelegramBotBuilder builder, Action<BotUserOptions<TUser>>? configure = null)
        where TUser : class where TResolver : class, IBotUserResolver<TUser>
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = new BotUserOptions<TUser>();
        configure?.Invoke(options);
        if (options.Timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(configure), options.Timeout, "The timeout of finding the user must be positive.");
        builder.Services.AddOptions<BotUserOptions<TUser>>().Configure(target =>
        {
            target.Timeout = options.Timeout;
            target.Language = options.Language;
            target.OnNewUser = options.OnNewUser;
        });
        builder.Services.AddScoped<IBotUserResolver<TUser>, TResolver>();
        builder.Services.AddScoped<BotUserMiddleware<TUser>>();
        builder.Services.AddSingleton<NewUserMiddleware>();
        builder.Services.AddScoped(provider => provider.GetRequiredService<BotContext>().User<TUser>());
        builder.UserMiddleware = typeof(BotUserMiddleware<TUser>);
        if (options.Language is not null)
        {
            if (builder.Localization is null) builder.UseLocalization();
            builder.Services.Replace(ServiceDescriptor.Scoped<IBotCultureResolver, UserCultureResolver<TUser>>());
        }
        return builder;
    }
}
