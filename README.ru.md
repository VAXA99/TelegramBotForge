# TelegramBotForge

[English](README.md) · **Русский**

Библиотека для Telegram-ботов на .NET в стиле ASP.NET Core. **Контроллеры** обрабатывают команды и кнопки, **View**
описывают экраны, а библиотека берёт на себя маршрутизацию, доставку, состояние, проверку ввода, оплату и тесты.

```csharp
public sealed class DevicesController(IDevices devices, DevicesView view) : BotController
{
    [Command("devices", Description = "Мои устройства"), Callback("devices")]
    public async Task<IBotResult> List(CancellationToken ct)
    {
        ViewData.Set(await devices.ListAsync(Context.UserId!.Value, ct));
        return Edit(view.List());                       // на команду — новое сообщение, на кнопку — правка
    }

    [Callback("device:delete:{id:int}"), Confirm("Удалить это устройство?")]
    public async Task<IBotResult> Delete(int id, OwnedDevice device, CancellationToken ct)
    {
        await devices.DeleteAsync(device.Id, ct);
        return await List(ct);
    }
}

public sealed class DevicesView : View
{
    public Message List() => Message()
        .Heading(Emojis.Phone, "Ваши устройства")
        .Buttons(ViewData.Get<DeviceList>().Items, d => Buttons.Action(d.Name, DevicesRoutes.Delete(d.Id)));
}
```

> **Статус: preview.** До 1.0 API может меняться; см. [CHANGELOG](CHANGELOG.md).

## Установка

```bash
dotnet add package TelegramBotForge
dotnet add package TelegramBotForge.Generators     # по желанию: типизированные ссылки, проверки при сборке
dotnet add package TelegramBotForge.AspNetCore     # по желанию: вебхуки, проверка здоровья
dotnet add package TelegramBotForge.Testing        # по желанию: тесты без Telegram
```

.NET 8 и .NET 10, на основе [Telegram.Bot](https://github.com/TelegramBots/Telegram.Bot).

## Быстрый старт

```csharp
// Program.cs
var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddTelegramBot(builder.Configuration);
builder.Build().Run();

// HelloController.cs
public sealed class HelloController : BotController
{
    [Command("start")]
    public IBotResult Start() => Reply("Привет!");
}
```

```bash
dotnet user-secrets set "TelegramBotConfiguration:Token" "123456:ABC..."
DOTNET_ENVIRONMENT=Development dotnet run
```

Подробнее — в разделе [Начало работы](docs/ru/01-getting-started.md).

## Возможности

| Возможность | Пример | Раздел |
|---|---|---|
| Команды, кнопки, текст, файлы | `[Command("help")]`, `[Callback("product:{id:int}")]`, `[Text]`, `[Media]` | [Маршруты](docs/ru/02-routing.md) |
| Типизированные ссылки для кнопок | `Buttons.Action("Открыть", ShopRoutes.Product(42))` | [Генераторы](docs/ru/13-generators.md) |
| Deep links | `[DeepLink("ref{inviter:long}")]` | [Маршруты](docs/ru/02-routing.md#deep-links) |
| Экраны | `Message().Heading("Меню").Row(Buttons.Callback("Помощь", "help"))` | [Экраны](docs/ru/03-views.md) |
| Кастомные эмодзи | `.Icon(Emojis.Back)`, `.Heading(Emojis.Star, "Премиум")` | [Экраны](docs/ru/03-views.md#кастомные-эмодзи-botemoji) |
| Типизированная ViewData | `ViewData.Set(new PaidUntil(date))` → `ViewData.Get<PaidUntil>()` | [Экраны](docs/ru/03-views.md#типизированная-viewdata) |
| Данные экрана один раз | `[Needs<Account>]` + `IViewDataLoader<Account>` | [Экраны](docs/ru/03-views.md#автозагрузка-данных-needs) |
| Страницы | `.Page(items, page, 5, ..., n => $"catalog:{n}")` | [Экраны](docs/ru/03-views.md#страницы) |
| Отправить, изменить, ответить, удалить | `Reply`, `Edit`, `Answer("Сохранено")`, `Delete()` | [Результаты](docs/ru/04-results.md) |
| Вопрос и ожидание ответа | `Ask(view.Prompt(), nameof(SetName), new { id })` + `[Answer("id")]` | [Диалоги](docs/ru/05-conversations.md#задать-вопрос-и-дождаться-ответа) |
| «Вы уверены?» | `[Confirm("Удалить это устройство?")]`, `Buttons.Callback(...).Confirm("...")` | [Диалоги](docs/ru/05-conversations.md#подтверждение-кнопки) |
| Старые кнопки перестают работать | `.AsInteraction(Cards.Candidate)` + `[RequireInteraction]` | [Диалоги](docs/ru/05-conversations.md#защита-карточки-от-старых-кнопок) |
| Пошаговые формы | `FlowController<TData, TResult>`, `[Step]`, `FlowButtons.Choice` | [Flow](docs/ru/06-flows.md) |
| Проверка ввода | `[FromInput] int age`, `[ValidateWith(typeof(AgeCheck))]` | [Проверка ввода](docs/ru/07-validation.md) |
| Загрузка объекта по id | `Open(int id, OwnedDevice device)` + `IParameterBinder<OwnedDevice>` | [Проверка ввода](docs/ru/07-validation.md#загрузить-объект-по-id-из-маршрута) |
| Текущий пользователь | `UseUsers<AppUser, UserResolver>()`, `Context.User<AppUser>()` | [Конвейер](docs/ru/08-pipeline.md#текущий-пользователь) |
| Тексты ошибок | `UseErrors(e => e.Map<ServiceException>(x => x.Code))` | [Конвейер](docs/ru/08-pipeline.md#тексты-ошибок) |
| Ограничения времени | `[Timeout(6)]`, `ct.WithBudget(TimeSpan.FromSeconds(2), ...)` | [Конвейер](docs/ru/08-pipeline.md#ограничение-времени-действия) |
| Проверки доступа | `[UseFilter<AdminOnly>]` | [Конвейер](docs/ru/08-pipeline.md#фильтры) |
| Переводы | `Strings.Plural("Devices", n)`, `Strings.Ago(lastSeen)`, `Strings.FileSize(bytes)` | [Локализация](docs/ru/09-localization.md) |
| Telegram Stars | `Invoice("premium")`, `[Paid("premium")]`, `Revision`, `[PriceChanged]` | [Оплата](docs/ru/10-payments-and-media.md) |
| Файлы | `[Media(MediaType.Document)]`, `IBotFiles.DownloadToFileAsync` | [Оплата и файлы](docs/ru/10-payments-and-media.md#входящие-файлы) |
| Отправка в фоне | `IBotMessageSender`, `IBotBroadcaster`, уведомления | [Отправка в фоне](docs/ru/11-background.md) |
| Тесты | `await user.Press("Купить")`, `result.Alert`, `user.PayInvoice()` | [Тестирование](docs/ru/12-testing.md) |
| Вебхуки, метрики, здоровье | `UseWebhook()`, `AddHealthChecks().AddTelegramBot()` | [Эксплуатация](docs/ru/14-production.md) |

## Документация

Все разделы: [docs/README.md](docs/README.md). Разработка библиотеки: [docs/ru/contributing.md](docs/ru/contributing.md).

## Лицензия

[MIT](https://github.com/VAXA99/TelegramBotForge/blob/main/LICENSE)
