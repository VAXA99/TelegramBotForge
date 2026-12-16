# Конвейер: пользователи, ошибки, фильтры, таймауты

[Документация](../README.md) · [English](../en/08-pipeline.md) · **Русский**

Всё, что работает вокруг действий: поиск пользователя, тексты ошибок, проверки доступа, ограничения по времени,
встроенные сообщения.

- [Текущий пользователь](#текущий-пользователь) · [Встретить нового пользователя](#встретить-нового-пользователя) · [Сменить язык сразу](#сменить-язык-сразу)
- [Тексты ошибок](#тексты-ошибок) · [Ограничение времени действия](#ограничение-времени-действия) · [Необязательная работа с бюджетом](#необязательная-работа-с-бюджетом)
- [Фильтры](#фильтры) · [Middleware](#middleware) · [Встроенные сообщения](#встроенные-сообщения) · [Ограничение частоты](#ограничение-частоты)
- [Ресурсы, которые живут до отправки ответа](#ресурсы-которые-живут-до-отправки-ответа)

## Текущий пользователь

Пользователь загружается один раз за обновление, до маршрутизации:

```csharp
public sealed class UserResolver(IUsers users) : IBotUserResolver<AppUser>
{
    public async Task<ResolvedUser<AppUser>?> ResolveAsync(BotContext context, CancellationToken ct)
    {
        if (context.UserId is not { } id) return null;                 // посты каналов и т. п.
        var (user, created) = await users.GetOrCreateAsync(id, ct);
        return new ResolvedUser<AppUser>(user, IsNew: created);
    }
}
```

```csharp
bot.UseLocalization(o => o.SupportedCultures = ["en", "ru"])
   .UseUsers<AppUser, UserResolver>(o =>
   {
       o.Language = user => user.Language;            // обновление идёт на выбранном пользователем языке
       o.Timeout = TimeSpan.FromSeconds(5);          // по умолчанию 8 с
   });
```

Пользователь доступен везде:

```csharp
var user = Context.User<AppUser>();                   // исключение, если его нет
if (Context.TryGetUser<AppUser>(out var u)) { ... }

public sealed class ProfileController(AppUser user) : BotController { ... }   // можно и внедрить
```

- Если поиск упал или занял слишком долго, показывается стандартная ошибка; перед оплатой заказ отклоняется.
- `Language`, вернувший `null`, означает язык приложения Telegram.

## Встретить нового пользователя

```csharp
bot.UseUsers<AppUser, UserResolver>(o =>
{
    o.OnNewUser = (user, context, ct) =>
        Task.FromResult<IBotResult?>(new SendText("Выберите язык"));   // показывается вместо действия
});
```

Верните `null`, чтобы обновление пошло дальше к своему действию.

## Сменить язык сразу

```csharp
[Callback("language:{code}")]
public async Task<IBotResult> SetLanguage(string code, CancellationToken ct)
{
    await users.SetLanguageAsync(Context.UserId!.Value, code, ct);
    Context.SetCulture(code);                          // ответ уже на новом языке
    return Edit(view.Menu());
}
```

## Тексты ошибок

Сопоставьте исключения с кодами, а тексты держите в ресурсах:

```csharp
bot.UseErrors(e =>
{
    e.Map<ServiceException>(x => x.Code);              // "device_not_found" → ключ "Error.device_not_found"
    e.Map<TimeoutException>(_ => "timeout");
    e.KeyTemplate = "Error.{code}";                    // по умолчанию
    e.FallbackCode = "unexpected_error";               // по умолчанию, для всего несопоставленного
    e.PaymentCode = "payment_failed";                  // если упало действие успешной оплаты
});
```

| Где упало | Что видит пользователь |
|---|---|
| Нажатие кнопки | Всплывающее окно с текстом (обрезается до 200 символов) |
| Сообщение или команда | `ErrorView` с текстом |
| Проверка перед оплатой | Заказ отклоняется с этим текстом |

Тексты берутся через `UseLocalization(o => o.Translate = ...)`. Сопоставленные ошибки пишутся в лог как
предупреждения, остальные — как ошибки. Свой экран ошибки:

```csharp
public sealed class MyErrorView : ErrorView
{
    public override Message Content() => Message()
        .Paragraph(Strings.Get($"Error.{ErrorCode}"))
        .Row(Buttons.Callback("Меню", "menu"));
}
```

## Ограничение времени действия

```csharp
[Callback("devices"), Timeout(6)]
public async Task<IBotResult> Devices(CancellationToken ct) => ...   // ct отменится через 6 с
```

На контроллере действует на все его действия. Когда время вышло, бросается `TimeoutException` — `UseErrors` может
превратить его в понятный текст. `Context.Deadline` показывает, когда время закончится (он же задан для 10-секундной
проверки перед оплатой).

## Необязательная работа с бюджетом

Если медленная часть не обязательна, дайте ей бюджет, а не роняйте всё обновление:

<!-- csharp: public interface ICatalog { Task<IReadOnlyList<Plan>> GetPlansAsync(CancellationToken ct); } ICatalog catalog; -->
```csharp
var plans = await ct.WithBudget(TimeSpan.FromSeconds(2), token => catalog.GetPlansAsync(token));
if (plans.TimedOut)
    return Reply(view.MenuWithoutPlans());
ViewData.Set(plans.Value!);
```

Без значения возвращается `true`, если работа успела:

```csharp
var notified = await ct.WithBudget(TimeSpan.FromSeconds(1), token => audit.WriteAsync(token));
```

Отмена самого обновления по-прежнему бросается.

## Фильтры

Фильтр оборачивает выбранные действия после маршрутизации. Подходит для проверок доступа и аудита:

```csharp
public sealed class AdminOnly(IAdmins admins) : IBotActionFilter
{
    public async Task<IBotResult?> OnActionAsync(BotActionContext action, BotActionNext next, CancellationToken ct) =>
        action.Context.UserId is { } id && await admins.ContainsAsync(id, ct)
            ? await next()
            : new SendText("Только для админов.");
}

[UseFilter<AdminOnly>]
public sealed class AdminController : BotController { ... }

services.AddScoped<AdminOnly>();
```

- `[UseFilter<T>]` на контроллере или действии; `bot.AddFilter<T>()` — для всех действий (оплаты пропускаются).
- Фильтр без сервисов — наследник `BotFilterAttribute` прямо на действии.
- Порядок: глобальные, контроллер, действие; `Order` сортирует внутри уровня.

## Middleware

Middleware выполняется для каждого обновления, до маршрутизации:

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

Верните результат без вызова `next`, чтобы остановить обработку. Встроенные: логирование, ошибки, пользователи,
локализация, ограничение частоты, Stars, состояние. Меняются через `RemoveMiddleware<T>()` /
`ReplaceMiddleware<TOld, TNew>()`.

## Встроенные сообщения

Тексты ошибок, неизвестной команды, ограничения частоты, оплаты и устаревших форм — из вашего сервиса переводов:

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

Или замените экран целиком, унаследовавшись от `UnknownCommandView`, `ErrorView`, `RateLimitView`,
`PaymentDeclinedView`, `PaySupportView`, `FlowExpiredView`, `ConfirmView`:

```csharp
public sealed class MyUnknownCommandView : UnknownCommandView
{
    public override Message Content() => Message().Paragraph("Такой команды нет. Попробуйте /help.");
}
```

Пустой текст `Error` или `UnknownCommand` — ничего не отправлять.

## Ограничение частоты

```json
{ "TelegramBotConfiguration": { "RateLimit": { "Enabled": true, "MaxUpdates": 30, "PerSeconds": 60, "ExemptUserIds": [42] } } }
```

Пользователь, который пишет чаще, один раз получает `RateLimitView`, а дальше игнорируется до конца окна.

## Ресурсы, которые живут до отправки ответа

Аренда или сессия, которая должна оставаться открытой, пока ответ не доставлен:

```csharp
var lease = await sessions.AcquireAsync(userId, ct);
Context.RegisterForDispose(lease);         // освободится после доставки, и при ошибке тоже
return Reply(view.Session());
```

В сервисе внедрите `IBotOperationLifetime` и вызовите `RegisterForDispose` так же.
