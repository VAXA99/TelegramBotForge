# Pipeline: users, errors, filters, timeouts

[Docs](../README.md) · **English** · [Русский](../ru/08-pipeline.md)

Everything that runs around actions: finding the user, error texts, access checks, time limits, built-in messages.

- [The current user](#the-current-user) · [Greet a new user](#greet-a-new-user) · [Change the language now](#change-the-language-now)
- [Error texts](#error-texts) · [Time limit for an action](#time-limit-for-an-action) · [Optional work with a budget](#optional-work-with-a-budget)
- [Filters](#filters) · [Middleware](#middleware) · [Built-in messages](#built-in-messages) · [Rate limit](#rate-limit)
- [Resources that live until the answer is sent](#resources-that-live-until-the-answer-is-sent)

## The current user

Load your user once per update, before routing:

```csharp
public sealed class UserResolver(IUsers users) : IBotUserResolver<AppUser>
{
    public async Task<ResolvedUser<AppUser>?> ResolveAsync(BotContext context, CancellationToken ct)
    {
        if (context.UserId is not { } id) return null;                 // channel posts, etc.
        var (user, created) = await users.GetOrCreateAsync(id, ct);
        return new ResolvedUser<AppUser>(user, IsNew: created);
    }
}
```

```csharp
bot.UseLocalization(o => o.SupportedCultures = ["en", "ru"])
   .UseUsers<AppUser, UserResolver>(o =>
   {
       o.Language = user => user.Language;            // the update runs in the user's chosen language
       o.Timeout = TimeSpan.FromSeconds(5);          // default 8 s
   });
```

Use it anywhere:

```csharp
var user = Context.User<AppUser>();                   // throws if there is none
if (Context.TryGetUser<AppUser>(out var u)) { ... }

public sealed class ProfileController(AppUser user) : BotController { ... }   // also injectable
```

- If finding the user fails or takes too long, the standard error is shown; before a payment the order is declined.
- `Language` returning `null` falls back to the Telegram app language.

## Greet a new user

```csharp
bot.UseUsers<AppUser, UserResolver>(o =>
{
    o.OnNewUser = (user, context, ct) =>
        Task.FromResult<IBotResult?>(new SendText("Choose your language"));   // shown instead of the action
});
```

Return `null` to let the update continue to its action.

## Change the language now

```csharp
[Callback("language:{code}")]
public async Task<IBotResult> SetLanguage(string code, CancellationToken ct)
{
    await users.SetLanguageAsync(Context.UserId!.Value, code, ct);
    Context.SetCulture(code);                          // the answer is already in the new language
    return Edit(view.Menu());
}
```

## Error texts

Map your exceptions to codes and keep the texts in resources:

```csharp
bot.UseErrors(e =>
{
    e.Map<ServiceException>(x => x.Code);              // "device_not_found" → key "Error.device_not_found"
    e.Map<TimeoutException>(_ => "timeout");
    e.KeyTemplate = "Error.{code}";                    // default
    e.FallbackCode = "unexpected_error";               // default, for everything not mapped
    e.PaymentCode = "payment_failed";                  // when the action of a successful payment fails
});
```

| Where it failed | What the user gets |
|---|---|
| Button press | An alert with the text (cut to 200 characters) |
| Message or command | `ErrorView` with the text |
| Check before payment | The order is declined with the text |

Texts are read through `UseLocalization(o => o.Translate = ...)`. Mapped errors are logged as warnings, others as
errors. A custom error screen:

```csharp
public sealed class MyErrorView : ErrorView
{
    public override Message Content() => Message()
        .Paragraph(Strings.Get($"Error.{ErrorCode}"))
        .Row(Buttons.Callback("Menu", "menu"));
}
```

## Time limit for an action

```csharp
[Callback("devices"), Timeout(6)]
public async Task<IBotResult> Devices(CancellationToken ct) => ...   // ct is cancelled after 6 s
```

On a controller it applies to every action. Running out throws `TimeoutException`, which `UseErrors` can map to a
friendly text. `Context.Deadline` tells when the time ends (it is also set for the 10-second check before a payment).

## Optional work with a budget

When a slow part is optional, give it a budget instead of failing the whole update:

<!-- csharp: public interface ICatalog { Task<IReadOnlyList<Plan>> GetPlansAsync(CancellationToken ct); } ICatalog catalog; -->
```csharp
var plans = await ct.WithBudget(TimeSpan.FromSeconds(2), token => catalog.GetPlansAsync(token));
if (plans.TimedOut)
    return Reply(view.MenuWithoutPlans());
ViewData.Set(plans.Value!);
```

Without a value it returns `true` when the work finished in time:

```csharp
var notified = await ct.WithBudget(TimeSpan.FromSeconds(1), token => audit.WriteAsync(token));
```

Cancellation of the update itself is still thrown.

## Filters

A filter wraps chosen actions after routing. Use it for access checks and auditing:

```csharp
public sealed class AdminOnly(IAdmins admins) : IBotActionFilter
{
    public async Task<IBotResult?> OnActionAsync(BotActionContext action, BotActionNext next, CancellationToken ct) =>
        action.Context.UserId is { } id && await admins.ContainsAsync(id, ct)
            ? await next()
            : new SendText("Admins only.");
}

[UseFilter<AdminOnly>]
public sealed class AdminController : BotController { ... }

services.AddScoped<AdminOnly>();
```

- `[UseFilter<T>]` on a controller or action; `bot.AddFilter<T>()` for every action (payments are skipped).
- A filter without services: derive from `BotFilterAttribute` and put it on the action.
- Order: global, controller, action; `Order` sorts within one level.

## Middleware

Middleware runs for every update, before routing:

```csharp
public sealed class TypingMiddleware : IBotMiddleware
{
    public async Task<IBotResult?> InvokeAsync(BotContext context, BotNext next, CancellationToken ct)
    {
        if (context.ChatId is { } chat)
            await context.Bot.SendChatAction(chat, ChatAction.Typing, cancellationToken: ct);
        return await next(context, ct);
    }
}

bot.UseMiddleware<TypingMiddleware>();
```

Return a result without calling `next` to stop processing. Built-ins: logging, errors, users, localization, rate limit,
Stars, state. Change them with `RemoveMiddleware<T>()` / `ReplaceMiddleware<TOld, TNew>()`.

## Built-in messages

Texts for errors, unknown commands, rate limit, payments and outdated flows, from your localization service:

```csharp
bot.SystemMessages<IAppTexts>(m =>
{
    m.Error(t => t.Get("Bot.Error"));
    m.UnknownCommand(t => t.Get("Bot.UnknownCommand"));
    m.RateLimit(t => t.Get("Bot.RateLimit"));
    m.PaymentDeclined(t => t.Get("Bot.PaymentDeclined"));
    m.PaySupport(t => t.Get("Bot.PaySupport"));
    m.FlowExpired(t => t.Get("Bot.FlowExpired"));
});
```

Or replace the whole screen by deriving from `UnknownCommandView`, `ErrorView`, `RateLimitView`, `PaymentDeclinedView`,
`PaySupportView`, `FlowExpiredView`, `ConfirmView`:

```csharp
public sealed class MyUnknownCommandView : UnknownCommandView
{
    public override Message Content() => Message().Paragraph("I don't know that one. Try /help.");
}
```

An empty `Error` or `UnknownCommand` text sends nothing.

## Rate limit

```json
{ "TelegramBotConfiguration": { "RateLimit": { "Enabled": true, "MaxUpdates": 30, "PerSeconds": 60, "ExemptUserIds": [42] } } }
```

A user who sends more is answered with `RateLimitView` once and ignored until the window passes.

## Resources that live until the answer is sent

A lease or a session that must stay open until the answer is delivered:

```csharp
var lease = await sessions.AcquireAsync(userId, ct);
Context.RegisterForDispose(lease);         // disposed after delivery, also on errors
return Reply(view.Session());
```

In a service inject `IBotOperationLifetime` and call `RegisterForDispose` the same way.
