# Начало работы

[Документация](../README.md) · [English](../en/01-getting-started.md) · **Русский**

TelegramBotForge — библиотека для Telegram-ботов на .NET 8/10 в стиле ASP.NET Core: **контроллеры** обрабатывают
обновления, **экраны (View)** описывают сообщения, а библиотека отправляет то, что вернуло действие.

- [Установка](#установка)
- [Самый маленький бот](#самый-маленький-бот)
- [Контроллер + экран](#контроллер--экран)
- [Как обрабатывается обновление](#как-обрабатывается-обновление)
- [Настройка при регистрации](#настройка-при-регистрации)
- [Файл конфигурации](#файл-конфигурации)
- [Вебхуки вместо опроса](#вебхуки-вместо-опроса)
- [Что читать дальше](#что-читать-дальше)

## Установка

| Пакет | Зачем |
|---|---|
| `TelegramBotForge` | Сама библиотека |
| `TelegramBotForge.Generators` | По желанию: типизированные ссылки для кнопок, ключи `Str`, проверки при сборке |
| `TelegramBotForge.AspNetCore` | По желанию: вебхуки и проверка здоровья |
| `TelegramBotForge.Testing` | По желанию: запуск бота в тестах без Telegram |

```bash
dotnet new worker -n MyBot
cd MyBot
dotnet add package TelegramBotForge
```

## Самый маленький бот

`Program.cs`:

```csharp
var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddTelegramBot(builder.Configuration);
builder.Build().Run();
```

Контроллер в любом месте проекта:

```csharp
public sealed class HelloController : BotController
{
    [Command("start")]
    public IBotResult Start() => Reply("Привет!");
}
```

Токен от [@BotFather](https://t.me/BotFather), не в git:

```bash
dotnet user-secrets init
dotnet user-secrets set "TelegramBotConfiguration:Token" "123456:ABC..."
DOTNET_ENVIRONMENT=Development dotnet run
```

Отправьте боту `/start`. Работает long polling, публичный адрес не нужен. На сервере передайте токен переменной
окружения `TelegramBotConfiguration__Token`.

## Контроллер + экран

Настоящие экраны строят View. Контроллер готовит данные, View рисует, контроллер выбирает, как доставить.

```csharp
public sealed record Profile(string Name, int Devices);

public sealed class ProfileController(IProfiles profiles, ProfileView view) : BotController
{
    [Command("profile"), Callback("profile")]
    public async Task<IBotResult> Open(CancellationToken ct)
    {
        ViewData.Set(await profiles.GetAsync(Context.UserId!.Value, ct));
        return Edit(view.Card());          // на команду — новое сообщение, на кнопку — правка её карточки
    }
}

public sealed class ProfileView : View
{
    public Message Card()
    {
        var profile = ViewData.Get<Profile>();
        return Message()
            .Heading(profile.Name)
            .Paragraph($"Устройств: {profile.Devices}")
            .Row(Buttons.Callback("Обновить", "profile"));
    }
}
```

`IProfiles` — ваш сервис, его регистрируют в DI как обычно. Контроллеры и View находятся автоматически.

## Как обрабатывается обновление

```
обновление → очередь (по чату) → middleware → маршрутизатор → фильтры → проверка ввода → действие → результат → Telegram
```

| Понятие | Что это |
|---|---|
| Обновление (update) | Одно событие от Telegram: сообщение, нажатие кнопки, оплата |
| Действие (action) | Публичный метод контроллера с атрибутом маршрута (`[Command]`, `[Callback]`, `[Text]`…) |
| View | Класс, методы которого возвращают `Message` — описание экрана |
| Результат | Что сделать: `Reply`, `Edit`, `Answer`, `Delete`, `Invoice`… Библиотека выполняет его после действия |
| `Context` | `BotContext` текущего обновления: пользователь, чат, текст, состояние, язык, сервисы |
| `ViewData` | Значения для экранов этого обновления |
| `State` | `ChatState`: значения, которые доживут до следующих обновлений |

У каждого обновления свой DI-scope. Обновления одного чата обрабатываются по очереди.

## Настройка при регистрации

```csharp
builder.Services.AddTelegramBot(builder.Configuration)
    .AnswerModeCallbacks(CallbackAnswerMode.Manual)   // действия могут отвечать на кнопки Answer("текст")
    .QueueBy(QueueKeyStrategy.ChatAndUser)            // участники группы не ждут друг друга
    .KeepStateFor(TimeSpan.FromHours(6))              // незаконченные диалоги истекают
    .RegisterCommands()                               // меню «/» из [Command(Description = ...)]
    .UseLocalization(o => o.SupportedCultures = ["en", "ru"])
    .UseMiddleware<AuditMiddleware>()
    .AddControllersFromAssembly(typeof(SomeController).Assembly);   // контроллеры в другом проекте
```

| Метод | Что делает |
|---|---|
| `AnswerModeCallbacks` | `Immediate` (по умолчанию) отвечает на кнопку сразу; `Manual` позволяет показать `Answer(text)` |
| `QueueBy` / `ParallelPerQueue` | Как строятся очереди и сколько обновлений одной очереди идут одновременно |
| `KeepStateFor` | Время жизни `ChatState` |
| `UseStateStorage<T>` | Хранить состояние в вашей базе, а не в памяти |
| `UseConversationLock<T>` | Распределённая блокировка для нескольких экземпляров на вебхуках |
| `ConfigureViews` | Тексты кнопок по умолчанию и вид пагинации |
| `UseMiddleware<T>` / `RemoveMiddleware<T>` / `ReplaceMiddleware<TOld, TNew>` | Конвейер middleware |
| `AddFilter<T>` | Фильтр для всех действий |
| `UseUsers` / `UseErrors` | [Текущий пользователь и тексты ошибок](08-pipeline.md) |
| `AddStars` | [Оплата Telegram Stars](10-payments-and-media.md) |
| `Notifications` | [Надёжные уведомления](11-background.md#надёжные-уведомления) |

## Файл конфигурации

То, что отличается между окружениями, лежит в секции `TelegramBotConfiguration`:

```json
{
  "TelegramBotConfiguration": {
    "Token": "из секретов или переменных окружения",
    "RateLimit": { "Enabled": true, "MaxUpdates": 30, "PerSeconds": 60 },
    "FloodControl": { "GlobalPerSecond": 30, "PrivateChatPerSecond": 1 },
    "Logging": { "MinimumLevel": "Information" }
  }
}
```

Полный список — в разделе [Эксплуатация](14-production.md#все-настройки).

## Вебхуки вместо опроса

```bash
dotnet add package TelegramBotForge.AspNetCore
```

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddTelegramBot(builder.Configuration).UseWebhook();

var app = builder.Build();
app.MapTelegramBotWebhook();
app.Run();
```

```json
{
  "TelegramBotConfiguration": {
    "Webhook": { "Url": "https://bot.example.com/telegram/webhook", "SecretToken": "длинная-случайная-строка" }
  }
}
```

Вебхук регистрируется при старте приложения. Запросы без правильного секрета получают 401.

## Что читать дальше

| Хочу… | Раздел |
|---|---|
| Обрабатывать команды, кнопки, текст, файлы, deep links | [Маршруты](02-routing.md) |
| Строить экраны с кнопками, эмодзи, таблицами, медиа, страницами | [Экраны](03-views.md) |
| Отправлять, править, удалять, отвечать на кнопки | [Результаты](04-results.md) |
| Задать вопрос, подтвердить действие, хранить состояние | [Диалоги](05-conversations.md) |
| Сделать пошаговую форму | [Flow](06-flows.md) |
| Проверять ввод пользователя | [Проверка ввода](07-validation.md) |
| Знать текущего пользователя, переводить ошибки, ставить таймауты | [Конвейер](08-pipeline.md) |
| Перевести бота | [Локализация](09-localization.md) |
| Продавать за Stars, работать с файлами | [Оплата и файлы](10-payments-and-media.md) |
| Отправлять из фоновых задач | [Отправка в фоне](11-background.md) |
| Тестировать бота | [Тестирование](12-testing.md) |
| Типизированные ссылки и проверки при сборке | [Генераторы](13-generators.md) |
| Развернуть и наблюдать | [Эксплуатация](14-production.md) |
