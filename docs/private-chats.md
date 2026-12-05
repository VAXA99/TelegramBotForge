# Require a private chat

Import `TelegramBotForge.Controllers` and annotate an action or controller with `[RequirePrivateChat]`. This is a targeted access restriction, not an input validator or a general authorization framework.

## An action

```csharp
[RequirePrivateChat]
[Callback("matches:open")]
public Task<IBotResult?> Open() =>
    view.OpenAsync(Context, Context.CancellationToken);
```

An action may override the notification:

```csharp
[RequirePrivateChat(Message = "Откройте личную переписку с ботом.", ShowAlert = true)]
[Callback("matches:open")]
public Task<IBotResult?> Open() =>
    view.OpenAsync(Context, Context.CancellationToken);
```

Both properties are optional. An omitted `Message` or `ShowAlert` uses the corresponding global setting, including an explicitly configured `ShowAlert = false`.

## A controller

```csharp
[RequirePrivateChat]
[UpdateMapping("matches:")]
public sealed class MatchesController : BotController
{
    [Command("matches"), Callback("open")]
    public IBotResult Open() => Reply("Your matches");

    [RequirePrivateChat(Message = "This action is available in private chat only.", ShowAlert = false)]
    [Callback("refresh")]
    public IBotResult Refresh() => Reply("Refreshed");
}
```

The controller annotation applies to all actions, including inherited actions and built-in navigation on a `FlowController`. An annotation on a method replaces the controller annotation rather than combining two checks. Unspecified properties of that method annotation use global defaults, not values from the controller annotation. Requirements are inherited by derived controllers and overridden methods.

## When the check runs

The router first selects the handler using its normal routes, state, step and constraints. Before its action filters, validators or controller construction, the library checks the chat **of this update**:

- A message or command uses its Telegram chat type.
- A callback uses its attached message's chat type.
- Only the known value `ChatType.Private` is allowed. Groups, supergroups, channels and unknown/missing chat information are denied. Inline callbacks without a message are not private chats.

The library never compares `ChatId` with `UserId` and never requests chat information from Telegram. Failure stops the selected action; it does not continue to another matching route. No protected action, View or action validator runs, no Flow step/mode is changed, and no validation failure is written to `BotContext.Validation`.

This differs from `[ChatType(ChatType.Private)]`, which is a routing constraint: a mismatch can select another route. Use it for alternative group/private handlers; use `[RequirePrivateChat]` when the selected action must explicitly refuse access.

## Default notification and global settings

```json
{
  "TelegramBotConfiguration": {
    "RequirePrivateChat": {
      "Message": "Откройте личную переписку с ботом.",
      "ShowAlert": true
    }
  }
}
```

The options type is `TelegramBotForge.Configurations.RequirePrivateChatOptions`. Without configuration, the message is `Please open a private chat with the bot.` and `ShowAlert` is `true`.

- **Callback:** an `AnswerCallback` with the configured text and alert mode. No additional chat message is sent.
- **Message/command:** a separate `SendText` using `ParseMode.None`; notification text is not interpreted as HTML.
- **No reply chat:** finish without executing the action or attempting to send a chat message. A callback can still be answered by its callback ID.

The refusal is executed through the existing result executor, using the current cancellation token and normal lifecycle/error behavior. No Telegram calls are made by the access check or result factory.

With `CallbackAnswerMode.Immediate`, arrival-time empty acknowledgment is deferred for a nonprivate callback that could target a protected action. This preserves the refusal notification; normal callback acknowledgment then supplies a fallback only if no result answered it. Candidate detection uses the existing prefixed callback templates, not another router or state-storage read. Opaque custom route attributes are conservatively treated as possible callback handlers. Private callbacks and unrelated built-in callback routes retain their existing acknowledgment behavior. `Manual` mode also answers a refusal exactly once.

## Localize or replace the refusal result

Replace `IPrivateChatRejectionHandler` in DI. The access check remains in the library; your handler only builds a result. It receives the same update context and a fresh options snapshot with effective method/controller/global settings.

An application-owned translation service can provide the localized text without any dependency on Aura:

```csharp
using System.Globalization;
using Telegram.Bot.Types.Enums;
using TelegramBotForge;
using TelegramBotForge.Configurations;
using TelegramBotForge.Controllers;
using TelegramBotForge.Results;

public interface IPrivateChatTexts
{
    string Refusal(CultureInfo culture, string fallback);
}

public sealed class LocalizedPrivateChatRejection(IPrivateChatTexts texts)
    : IPrivateChatRejectionHandler
{
    public Task<IBotResult?> CreateResultAsync(
        BotContext context, RequirePrivateChatOptions options, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var culture = context.Culture ?? CultureInfo.CurrentUICulture;
        var text = texts.Refusal(culture, options.Message);
        IBotResult? result = context.CallbackQuery is not null
            ? new AnswerCallback(text, options.ShowAlert)
            : context.ChatId is not null
                ? new SendText(text, ParseMode: ParseMode.None)
                : null;
        return Task.FromResult(result);
    }
}
```

Register your translation service and handler after adding the bot:

```csharp
builder.Services.AddTelegramBot(builder.Configuration).UseLocalization();
builder.Services.AddScoped<IPrivateChatTexts, ApplicationPrivateChatTexts>();
builder.Services.AddScoped<IPrivateChatRejectionHandler, LocalizedPrivateChatRejection>();
```

`ApplicationPrivateChatTexts` is your implementation, backed by resources, a database or another localization service. The library's default registration uses `TryAddScoped`, so pre-registering your handler also works. Scoped handlers can inject `BotContext` or other per-update services. Returning `null` suppresses the refusal notification; callbacks still receive the normal empty fallback acknowledgment. Existing `IBotResult` composition, such as `Finally`, is supported.

This annotation does not alter callback strings, generated Routes, subscriptions, roles or profile-completeness rules. It does not add a button or redirect to private chat. Controllers without the annotation continue to use the existing pipeline.
