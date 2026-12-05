# TelegramBotForge

[English](README.md) · **Русский**

TelegramBotForge — библиотека для создания Telegram-ботов на .NET с внедрением зависимостей и Generic Host.
**Контроллеры** обрабатывают команды и нажатия кнопок, **представления (View)** описывают экраны, а сервисы приложения
выполняют бизнес-операции. Библиотека выбирает обработчик входящего обновления и исполняет возвращённый им **результат**.
Middleware, валидация, состояние диалога, пошаговые формы, платежи и фоновая доставка используют общую инфраструктуру.

Модель разработки знакома пользователям ASP.NET Core, но HTTP-сервер необязателен: Worker-приложение может получать
обновления через long polling. Для webhook-эндпоинтов предусмотрен отдельный пакет интеграции с ASP.NET Core.

```csharp
public sealed class StartController(MainMenuView menu) : BotController
{
    [Command("start")]
    public IBotResult Start() => Reply(menu.Start());

    [Callback("menu")]
    public IBotResult Menu() => Edit(menu.Start());
}
```

В этом примере команда `/start` отправляет экран из `MainMenuView.Start()`. Кнопка с callback-данными `menu`
вызывает второй метод и редактирует существующее сообщение. Контроллеру не нужно самостоятельно создавать запросы
Telegram. Построение экранов описано в разделе [представлений](#views), а способы доставки — в [результатах контроллера](#controller-results).

> **Статус: предварительная версия.** До 1.0 API может меняться. Перед обновлением прочитайте [заметки о миграции](#migration).

<a id="choosing-the-right-feature"></a>

## Как выбрать подходящий механизм

Начните с контроллера и View. Подключайте остальные механизмы по мере усложнения взаимодействия:

| Что нужно сделать | Что использовать | Для чего |
|---|---|---|
| Команда, меню или callback-кнопка | `BotController`, атрибуты маршрутов и `View` | Метод готовит данные и возвращает `Reply`, `Edit` или другой результат. |
| Небольшая форма с явными состояниями | `ChatState`, `[State]`, `EnterState`, `ExitState` | Вы управляете переходами и храните промежуточные ответы между обновлениями. |
| Пошаговая форма с навигацией и редактированием | `FlowController` | Flow отслеживает пройденные и завершённые шаги; приложение задаёт переходы и экраны. |
| Кнопки, которые должны устаревать после замены карточки | `Interaction` и `[RequireInteraction]` | Callback проверяется на принадлежность текущему открытию карточки. |
| Запрос геопозиции или выбора пользователей с проверкой ответа | `ITemporaryInput` | Запрос управляет своим приглашением, ожидаемым ответом и очисткой. |
| Проверка доступа к выбранным действиям | Фильтр действия | Фильтр видит выбранный метод и может остановить обработку до валидации и бизнес-изменений. |
| Типизированная проверка ввода с понятной обратной связью | `[ValidateWith]` и `[OnValidationFailure]` | Проверка и показ ошибок отделены от бизнес-логики метода. |
| Немедленная отправка из фоновой задачи или эндпоинта | `IBotMessageSender` | Создаёт область доставки и возвращает реальные ID сообщений Telegram. |
| Объявление для многих получателей | `IBotBroadcaster` | Ограничивает скорость и формирует отчёт по каждому получателю. |
| Сохранённые задания с повторами и восстановлением после перезапуска | Notifications и адаптер очереди приложения | Worker согласует аренды заданий, подтверждения доставки и политику неопределённых исходов. |

Состояние диалога, Flow и TemporaryInput управляют разговором. Данные приложения, права доступа, транзакции и
идемпотентность остаются в ваших сервисах и хранилищах. Библиотека предоставляет интерфейсы для состояния, защиты
платежей от повторов и очередей уведомлений; она не выбирает базу данных и не объединяет бизнес-изменения с Telegram
в одну транзакцию.

<a id="packages"></a>

## Пакеты

| Пакет | Назначение |
|---|---|
| `TelegramBotForge` | Основная библиотека: long polling, маршрутизация, представления, состояние и платежи Stars. |
| `TelegramBotForge.Generators` | Необязательный инкрементальный генератор callback-ссылок с проверками при компиляции. |
| `TelegramBotForge.AspNetCore` | Webhook-режим и проверка работоспособности для приложений ASP.NET Core. |
| `TelegramBotForge.Testing` | Запуск бота в тестах без подключения к Telegram. |

```
dotnet new worker -n MyBot        # or any app with Microsoft.Extensions.Hosting
cd MyBot
dotnet add package TelegramBotForge
```

Поддерживаются .NET 8 и .NET 10. Для работы с Telegram используется [Telegram.Bot](https://github.com/TelegramBots/Telegram.Bot).

<a id="quick-start"></a>

## Быстрый старт

**1. Зарегистрируйте бота** в `Program.cs`:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TelegramBotForge;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddTelegramBot(builder.Configuration);
builder.Build().Run();
```

**2. Укажите токен**, полученный у [@BotFather](https://t.me/BotFather). Не добавляйте его в систему контроля версий:

```
dotnet user-secrets init
dotnet user-secrets set "TelegramBotConfiguration:Token" "123456:ABC..."
```

**3. Создайте контроллер.** Контроллеры и представления в сборке приложения обнаруживаются автоматически.

```csharp
using TelegramBotForge.Controllers;
using TelegramBotForge.Results;

public sealed class HelloController : BotController
{
    [Command("start")]
    public IBotResult Start() => Reply("Hello from TelegramBotForge!");
}
```

**4. Запустите бота** и отправьте ему `/start` в личном чате. По умолчанию используется long polling, поэтому
для этого примера не нужны публичный URL и webhook-сервер. Стандартный Host загружает пользовательские секреты
в окружении `Development`. Например, в PowerShell:

```powershell
$env:DOTNET_ENVIRONMENT = "Development"
dotnet run
```

В другом окружении передайте токен через выбранный источник конфигурации, например переменную окружения
`TelegramBotConfiguration__Token`. Сервисы своего приложения зарегистрируйте в DI. Если контроллеры находятся
в отдельной сборке, подключите её через `AddControllersFromAssembly(...)`.

Быстрый старт — законченный минимальный бот. Дальнейшие примеры показывают отдельные возможности:
`IProducts`, `IPremiumService`, `SubscriptionPlan` и подобные типы принадлежат демонстрационному приложению.
Для них нужны ваши реализации и регистрации в DI; это не дополнительные пакеты библиотеки.
Названия API и код примеров сохранены такими же, как в английской версии. Подробные руководства по ссылкам пока
на английском языке.

<a id="contents"></a>

## Содержание

| Тема | С чего начать |
|---|---|
| Первые шаги | [Выбор механизма](#choosing-the-right-feature), [установка](#packages), [быстрый старт](#quick-start), [модель выполнения](#how-it-works) |
| Обработка обновлений | [Контекст и область операции](#context-and-operation-scope), [маршруты](#routes), [middleware](#middleware), [фильтры](#filters), [валидация](#validation) |
| Сообщения | [View и ViewData](#views), [оформление и медиа](#message-content-and-media), [результаты контроллера](#controller-results), [жизненный цикл результата](#results-and-delivery) |
| Диалоги | [Flow](#step-based-flows), [Interaction](#interactive-card-protection), [состояние](#forms-and-conversation-state), [временный ввод](#temporary-input), [удаление входящих сообщений](#deleting-processed-input) |
| Фоновые операции | [Владение ресурсами](#operation-owned-resources), [отправки и рассылки](#broadcasts), [надёжные уведомления](#durable-notifications) |
| Интеграция с приложением | [Stars](#telegram-stars), [локализация](#localization), [системные сообщения](#built-in-messages), [имена пользователей](#telegram-usernames), [конфигурация](#configuration-vs-code), [webhook](#webhooks) |
| Эксплуатация | [Гарантии доставки](#processing-and-delivery-guarantees), [мониторинг](#monitoring), [несколько экземпляров](#running-several-instances), [тестирование](#testing), [решение проблем](#troubleshooting), [миграция](#migration) |

<a id="how-it-works"></a>

## Как это работает

[Карта документации](docs/README.md) помогает найти руководства и заметки о миграции.
Начните с [ViewData и scoped-представлений](docs/view-data.md), затем изучите [сообщения](docs/views.md).
Разработчикам библиотеки пригодится [описание структуры проекта](docs/architecture.md).

```
Update → queue (per chat) → middleware → router → action (in a controller) → services + views → result → Telegram
```

- **Контроллер (Controller)** — класс, наследующий `BotController`. Зависимости поступают через конструктор.
- **Действие (Action)** — публичный метод контроллера с атрибутом маршрута. Возвращает `IBotResult`.
- **Представление (View)** — класс, который строит сообщение: текст, кнопки и медиа. Представления регистрируются в DI.
- **Результат (Result)** — описание операции: `Reply`, `Edit`, `Answer`, `Delete`, `Invoice` и других. Библиотека исполняет его после возврата из метода. При необходимости можно использовать `ITelegramBotClient` напрямую.

У каждого входящего обновления одна область DI, один `BotContext`, один `ViewData` и собственный жизненный цикл операции.
Они доступны во время ожидаемых обработчиков доставки и завершения. Следующее обновление получает новую область.
Фоновые отправки и попытки уведомлений имеют отдельные области и не проходят через middleware входящих обновлений.

**Update** — одно входящее событие Telegram. **Action** — выбранный для него метод. **Message** — неизменяемое описание
экрана, а **IBotResult** описывает действие с ним, например отправку или редактирование. Вызов `Reply(view.Menu())`
создаёт результат; доставка в Telegram происходит позже, при его исполнении.

Для обычного обновления с состоянием runtime загружает состояние диалога, выбирает метод, проверяет ввод и вызывает
ваши сервисы. После успешного возврата из метода изменённое состояние сохраняется до доставки результата. Затем
выполняются обработчики доставки и завершения; их изменения состояния при необходимости сохраняются ещё раз.
Сохранение состояния и отправка в Telegram — разные эффекты, поэтому сбой между этапами требует отдельного
восстановления. См. [гарантии доставки](#processing-and-delivery-guarantees).

Используйте `ViewData` для данных текущего экрана, а `ChatState` — для значений, которые понадобятся при следующих
обновлениях. Scoped-сервис и значения ViewData автоматически не переносятся в следующую операцию. Фоновая операция
тоже получает отдельную область и самостоятельно готовит данные экрана.

<a id="context-and-operation-scope"></a>

## Контекст и область операции

`BotContext` описывает текущую операцию. В контроллере он доступен как `Context`; middleware, scoped-сервисы
и параметры методов могут получать тот же экземпляр через DI. В scoped-представлении также есть защищённое
свойство `Context`.

| Свойство | Назначение |
|---|---|
| `Update`, `Message`, `EditedMessage`, `CallbackQuery` | Исходное обновление Telegram и соответствующее сообщение или callback, если они есть. |
| `From`, `UserId`, `Chat`, `ChatId` | Отправитель и чат, когда они присутствуют в обновлении. |
| `Text`, `Command`, `CommandArgs`, `CallbackData` | Разобранный текст, команда, её аргументы и callback-данные. |
| `Media`, `Album`, `Location`, `Contact`, `UsersShared` | Структурированные входящие данные, если они есть. |
| `State`, `Items`, `Culture`, `Validation` | Состояние диалога, данные middleware текущего обновления, выбранная культура и результат валидации. |
| `CancellationToken`, `Services`, `Bot`, `Deliveries` | Отмена операции, её область DI, клиент Telegram и подтверждения доставки. |

Многие свойства допускают `null`: у inline-запроса нет чата, а у фоновой операции — входящего отправителя и сообщения.
Состояние загружает middleware, поэтому в конструкторе более раннего middleware оно может быть ещё недоступно.
`Items`, `ViewData` и сохраняемый `State` — разные хранилища; данные между ними автоматически не копируются.
Для доставки предпочитайте результаты контроллера, а обращения к бизнес-сервисам и изменения состояния оставляйте
вне View. Не сохраняйте контекст и его scoped-зависимости для работы после окончания операции.

<a id="routes"></a>

## Маршруты

| Атрибут | Какие события принимает |
|---|---|
| `[Command("help")]` | `/help` и `/help@YourBot`, но не `/help@OtherBot`; остаток команды передаётся в `string args`. |
| `[DeepLink("ref{id:long}")]` | Параметр `/start`, соответствующий шаблону, с привязкой к типизированному аргументу. |
| `[Callback("product:{id:int}")]` | Callback-данные кнопки; `{id}` передаётся в параметр `int id`. |
| `[UpdateMapping("profile:")]` | Общий префикс callback-маршрутов контроллера; команды не изменяются. |
| `[RequirePrivateChat]` | Запрещает выбранное действие вне известного личного чата с настраиваемым уведомлением; применим ко всему контроллеру. |
| `[ButtonText("🛒 Catalog")]` | Текст, совпадающий с одной из подписей кнопки reply-клавиатуры. |
| `[Regex(@"^(?<amount>\d+) usd$")]` | Текст по регулярному выражению; именованные группы становятся аргументами, например `decimal amount`. |
| `[Text]` | Любой текст, который не является командой; привязывается к `string text`. |
| `[Media]`, `[Media(MediaType.Photo)]` | Фото, видео, документы и другие медиа в виде `BotMedia`. |
| `[Album]` | Несколько фото или видео одним альбомом; один вызов с `IReadOnlyList<BotMedia>`. |
| `[Location]` | Геопозиция, переданная в `Location` и при наличии `Venue`. |
| `[Contact]`, `[Contact(OwnOnly = true)]` | Контакт в виде `Contact`; `OwnOnly` требует номер самого пользователя. |
| `[UsersShared]` | Ответ выбора пользователей в исходном `UsersShared`, включая `RequestId`. |
| `[EditedText]`, `[Edited]` | Отредактированное пользователем сообщение в виде `string text` и `Message`. |
| `[InlineQuery]` | Запрос `@YourBot something` в любом чате; текст доступен как `string query`, ответ — через `AnswerInline(...)`. |
| `[BotBlocked]`, `[BotUnblocked]` | Пользователь остановил или снова запустил бота; доступен `ChatMemberUpdated`. |
| `[AddedToChat]`, `[RemovedFromChat]` | Бота добавили в группу/канал или удалили оттуда. |
| `[State(MyForm.Name)]` | Действие доступно только на указанном шаге ручной формы. |
| `[Step(ProfileStep.Age)]` | Действие текущего шага `FlowController`; сочетается с маршрутом события, например `[Text]`. |
| `[ChatType(ChatType.Private)]` | Только указанные типы чатов; иначе проверяется следующий подходящий метод. |
| `[PreCheckout]`, `[Paid("code")]` | Платежи Telegram Stars. |

У метода может быть несколько маршрутов. Если параметр присутствует только в части шаблонов, задайте ему
значение по умолчанию:

```csharp
[Command("catalog")]
[Callback("catalog:{page:int}")]
public IBotResult Catalog(int page = 1) => ...
```

<a id="private-chat-actions"></a>

### Действия только в личном чате

`[RequirePrivateChat]` защищает метод без повторения проверок типа чата в контроллере и представлении:

```csharp
[RequirePrivateChat(Message = "Open a private chat with the bot.", ShowAlert = true)]
[Callback("matches:open")]
public IBotResult Open() => Reply("Your matches");
```

Можно защитить все методы контроллера:

```csharp
[RequirePrivateChat]
public sealed class MatchesController : BotController
{
    [Command("matches")]
    public IBotResult Open() => Reply("Your matches");
}
```

Проверяется Telegram-тип `ChatType.Private`, а не равенство ID чата и пользователя. Группы, каналы, inline-callback
и неизвестный тип чата отклоняются **до фильтров, валидации, вызова контроллера и переходов Flow**.
В отличие от `[ChatType]`, отказ не передаёт обновление другому обработчику. `BotContext.Validation` не изменяется.

Необязательные `Message` и `ShowAlert` берутся из `TelegramBotConfiguration:RequirePrivateChat`;
по умолчанию `ShowAlert: true`. Атрибут метода заменяет атрибут контроллера, а пропущенные настройки метода
берутся из глобальных значений. Callback получает один ответ, сообщение — отдельный обычный текст;
обновление без чата для ответа безопасно завершает обработку. Уведомление об отказе работает и при стандартном
немедленном подтверждении callback.

Для локализации зарегистрируйте в DI `IPrivateChatRejectionHandler` из `TelegramBotForge.Controllers`.
Он создаёт обычный `IBotResult` с доступом к `BotContext.Culture`.
Подробности и полный пример — в [руководстве по личным чатам](docs/private-chats.md).

<a id="callback-prefixes"></a>

### Префиксы callback-маршрутов

Добавьте `[UpdateMapping]` к обычному `BotController` или `FlowController`, чтобы задать общий callback-префикс:

```csharp
[UpdateMapping("profile:")]
public sealed class ProfileMenuController : BotController
{
    [Command("privacy"), Callback("privacy")]
    public IBotResult Privacy() => Reply("Privacy settings");

    [Callback("gender:{gender}")]
    public IBotResult Gender(string gender) => Reply($"Selected: {System.Net.WebUtility.HtmlEncode(gender)}");
}
```

Получатся маршруты `profile:privacy` и `profile:gender:{gender}`. Команда останется `/privacy`.
Обычным кнопкам передавайте полные значения, например `Buttons.Callback("Privacy", "profile:privacy")`.
Встроенные `FlowButtons` формируют свои callback-данные самостоятельно.

<a id="generated-callback-links"></a>

### Генерируемые callback-ссылки

Добавьте `TelegramBotForge.Generators` в проект с контроллерами:

```xml
<PackageReference Include="TelegramBotForge.Generators" Version="0.2.0" PrivateAssets="all" />
```

Определите маршруты только в контроллере:

```csharp
[UpdateMapping("premium:")]
public sealed class PremiumController(PremiumView view) : BotController
{
    [Callback("plan:{planId:long}")]
    [Callback("plan:{planId:long}:{source}")]
    public IBotResult Plan(long planId, string source = "")
    {
        ViewData.Set("planId", planId);
        ViewData.Set("source", source);
        return Edit(view.Plan());
    }
}

public sealed class PremiumView : View
{
    public Message Plan() => Message()
        .Paragraph($"Selected plan {ViewData.Get<long>("planId")}");
}
```

Генератор создаст `PremiumRoutes` в пространстве имён контроллера. В представлении вызывайте сгенерированный метод:

```csharp
Buttons.Action("Choose plan", PremiumRoutes.Plan(planId: plan.Id, source: source))
    .Style(ButtonStyle.Primary);
```

При `source == ""` получится `premium:plan:42`, а при `source == "profile"` — `premium:plan:42:profile`.
В сигнатуру входят только параметры шаблона; контекст, токены отмены и сервисы исключаются.
Неверный тип, отсутствующий аргумент и неизвестное имя аргумента обнаруживаются при компиляции.
Создание ссылки проверяет значения и ограничение Telegram в **64 байта UTF-8**, не вызывая контроллер и DI.

Для ручных строк остаётся `Buttons.Callback`, а для встроенной навигации — `FlowButtons`.
Если уже существует ваш `PremiumRoutes`, удалите или переименуйте его перед подключением генерации;
callback-данные остаются совместимыми. Настройка, допустимые типы, необязательные варианты и диагностика описаны
в [руководстве по маршрутам](docs/routes.md).

<a id="command-arguments-and-deep-links"></a>

### Аргументы команд и deep links

Текст после команды привязывается к параметру `args`: целиком как `string` либо с разделением по пробелам как
`string[]`. Ссылка `https://t.me/YourBot?start=ref_42` приходит как `/start ref_42`:

```csharp
[Command("start")]
public IBotResult Start(string? args) =>
    args is { } referrer
        ? Reply($"You were invited by {System.Net.WebUtility.HtmlEncode(referrer)}")
        : Reply("Welcome!");

[Command("ban")]
public IBotResult Ban(string[] args) => ...   // /ban 42 spam → ["42", "spam"]
```

<a id="typed-deep-links"></a>

### Типизированные deep links

Внедрите `IBotDeepLinks` из `TelegramBotForge.DeepLinks`, чтобы автоматически подставлять имя бота в ссылку:

```csharp
var link = await links.CreateAsync($"ref{userId}", ct: ct); // https://t.me/YourBot?start=ref42
var groupLink = await links.CreateAsync("welcome", group: true, ct: ct); // ?startgroup=welcome

[DeepLink("ref{userId:long}")]
public IBotResult Referral(long userId) => Reply($"Invited by {userId}");
```

Параметр ссылки проверяется синхронно до сетевых запросов: от 1 до 64 символов, только `A-Z`, `a-z`, `0-9`,
`_` и `-`, согласно [правилам Telegram](https://core.telegram.org/bots/features#deep-linking).
Имя берётся из подключённой идентичности бота либо через `GetMe` до подключения.
Личные и групповые ссылки приходят как `/start`; deep-link-маршруты проверяются раньше обычных команд.
Неизвестное значение или ошибка преобразования передают обработку обычному `[Command("start")]`.
Команды, адресованные другому боту, игнорируются. Шаблоны, привязки аргументов и дубликаты проверяются при старте.

`ShortId.Encode(guid)` / `ShortId.Decode(text)` представляют GUID в 22 символах base64url с порядком байтов .NET.
`TryDecode` отклоняет неверные и неканонические значения. Параметр действия типа `Guid` принимает обычный и короткий
GUID в callback- и deep-link-шаблонах, например `[DeepLink("ref{id}")]` с `Guid id`.
Строка с двумя короткими GUID вида `cart:{cartId}:item:{itemId}` занимает 55 байт callback-данных.

<a id="the--menu"></a>

### Меню команд «/»

Добавьте описание к командам и вызовите `.RegisterCommands()`. При запуске меню строится из кода.
Команды без описания не отображаются. Ограничение `[ChatType]` помещает команду только в меню соответствующего
типа чата: личного или группового.

```csharp
[Command("help", Description = "Show what the bot can do")]
```

Это заменяет меню, настроенное через @BotFather, поэтому возможность включается явно.

<a id="reply-keyboard-buttons-and-patterns"></a>

### Кнопки reply-клавиатуры и текстовые шаблоны

Кнопка reply-клавиатуры отправляет свою подпись как текст. `[ButtonText]` сопоставляет её с обработчиком;
для переведённой клавиатуры можно указать подписи на нескольких языках. Как и команды, такие маршруты имеют
приоритет над `[State]`, поэтому кнопка меню работает и посреди формы.

`[Regex]` сопоставляет текст с шаблоном. Именованные группы превращаются в параметры с теми же правилами
преобразования, что и у `{placeholders}`; если группа не участвовала в совпадении, используется значение
параметра по умолчанию. Проверка выполняется после команд и кнопок, но до `[Text]`.

```csharp
[ButtonText("🛒 Catalog", "🛒 Каталог")]
public IBotResult Catalog() => Reply(catalog.Menu());

[Regex(@"^(?<amount>\d+(\.\d+)?)\s*(?<currency>usd|eur)$", IgnoreCase = true)]
public IBotResult Convert(decimal amount, string currency) => ...   // "12.5 usd"
```

<a id="edits-contacts-and-membership"></a>

### Редактирование, контакты и участие в чатах

Отредактированные сообщения поступают только в `[EditedText]` и `[Edited]`: редактирование `/start`
не запускает команду снова. Без такого обработчика редактирование игнорируется.
`[Contact(OwnOnly = true)]` принимает собственный номер из кнопки «поделиться номером»
(`KeyboardButton.WithRequestContact`), а не контакт, пересланный из адресной книги.

В `[BotBlocked]` удобно пометить пользователя неактивным для будущих рассылок. Отправить ему сообщение уже нельзя,
поэтому такие методы обычно ничего не возвращают. `[AddedToChat]` может приветствовать группу: результат
отправляется в этот чат.

```csharp
[BotBlocked]
public Task Blocked() => users.SetActiveAsync(Context.UserId!.Value, false);

[AddedToChat]
public IBotResult Added() => Reply("Hi! Send /help to see what I can do.");
```

<a id="inline-mode"></a>

### Inline-режим

Включите inline-режим командой `/setinline` в @BotFather. Затем возвращайте варианты, которые пользователь
может выбрать. `InlineResults.Article` покрывает обычное сообщение с заголовком; поддерживается любой
`InlineQueryResult` Telegram. У inline-запроса нет чата, поэтому `[State]` не применяется, и такой запрос
не учитывается ограничителем входящих сообщений.

```csharp
[InlineQuery]
public async Task<IBotResult> Search(string query, InlineQuery inline)
{
    var page = await products.SearchAsync(query, offset: inline.Offset);
    return AnswerInline(
        page.Items.Select(p => InlineResults.Article(p.Id.ToString(), p.Name,
            $"<b>{System.Net.WebUtility.HtmlEncode(p.Name)}</b>: {p.Price}⭐", description: p.Summary)),
        isPersonal: false,
        nextOffset: page.NextOffset);   // Telegram asks for the next page with it when the user scrolls
}
```

<a id="albums"></a>

### Альбомы

Telegram присылает каждый элемент альбома отдельным сообщением. Если у бота есть `[Album]`, очередь собирает элементы
и вызывает обработчик один раз; подпись находится у одного из элементов. Элементы относятся к одному альбому,
если приходят с интервалом менее `AlbumWaitMilliseconds` — по умолчанию 500 мс.
Сообщения, пришедшие после альбома, обрабатываются после него.

```csharp
[Album]
public IBotResult Album(IReadOnlyList<BotMedia> items) =>
    Reply($"Got {items.Count} files. Caption: {System.Net.WebUtility.HtmlEncode(items.FirstOrDefault(i => i.Caption is not null)?.Caption ?? "none")}");
```

У каждого элемента есть `SourceMessageId` исходного сообщения Telegram; он сохраняется после фильтрации
и изменения порядка коллекции. Используйте его вместе с исходным чатом для удаления принятых элементов:
[пример удаления альбома](docs/stars-and-media.md#media-source-ids).
При ручном создании `BotMedia` это свойство равно `null`. Оно участвует в сравнении record и сохраняется при `with`.

Без `[Album]` обработчики `[Media]` получают каждый элемент отдельно. Если `[Album]` существует, но конкретный
альбом ему не подходит, например из-за `[State]`, в `[Media]` поступает только первый элемент.
Для сборки альбома все его сообщения должны попадать на один экземпляр приложения; это выполняется при long polling
и при одном webhook-экземпляре.

<a id="your-own-routes"></a>

### Собственные маршруты

Наследуйте `RouteAttribute`. Метод `TryMatch` определяет подходящее событие и заполняет значения,
которые привязываются к аргументам из `ParameterNames`. `Priority` задаёт порядок:
команды и кнопки — 100, `[Regex]` — 30, медиа — 20–30, текст — 10; `[State]` добавляет 50.
`Key` помогает обнаружить одинаковые маршруты при старте.

```csharp
public sealed class HashtagAttribute(string tag) : RouteAttribute
{
    public override int Priority => 25;
    public override string Key => "hashtag #" + tag;
    public override IReadOnlyList<string> ParameterNames => ["rest"];

    public override bool TryMatch(BotContext context, IDictionary<string, string> values)
    {
        if (context.Text?.Contains("#" + tag) != true)
            return false;
        values["rest"] = context.Text.Replace("#" + tag, "").Trim();
        return true;
    }
}

[Hashtag("news")]
public IBotResult News(string rest) => ...
```

Для дополнительного ограничения существующего маршрута используйте `BotConstraintAttribute`,
как у `[ChatType]`, или фильтр.

<a id="action-parameters"></a>

### Параметры методов

Кроме значений маршрута, метод может принимать данные обновления:
`BotContext`, `Message`, `CallbackQuery`, `User`, `Chat`, `CancellationToken` и зарегистрированные сервисы.
Общие зависимости удобнее передавать в конструктор, а сервис для одного метода — в его параметр;
при желании используйте `[FromServices]`.

```csharp
[Callback("order:{id:int}")]
public async Task<IBotResult> Order(int id, IOrders orders) => ...
```

Параметр без источника, неизвестный placeholder и дублирующийся маршрут останавливают запуск;
диагностика перечисляет все найденные проблемы.

<a id="answers-to-button-presses"></a>

### Ответы на нажатия callback-кнопок

`Answer` — защищённый метод `BotController` для **нажатий callback-кнопок**.
Он возвращает `IBotResult`, описывающий ответ Telegram на callback: останавливает индикатор загрузки,
при необходимости показывает короткое уведомление или модальное предупреждение.
Он не отправляет и не редактирует сообщение чата и не выполняет бизнес-операцию:

```csharp
return Answer();                       // acknowledge without text
return Answer("Saved!");               // show a short notification
return Answer("Please try again", alert: true); // show an alert
```

Для сообщения или экрана используйте `Reply(...)` либо `Edit(...)`. `Answer(...)` требует callback-запроса;
его нельзя возвращать для обычного текста или команды. Telegram принимает только один ответ на одно нажатие.

По умолчанию `CallbackAnswerMode.Immediate` подтверждает обычные callback сразу после поступления.
Индикатор быстро исчезает, но последующий `Answer("Saved!")` уже не покажет текст.
Если текст подтверждения выбирает действие, настройте builder:

```csharp
using TelegramBotForge.Configurations;

bot.AnswerModeCallbacks(CallbackAnswerMode.Manual);
```

В режиме Manual метод может вернуть `Answer(...)`. Если он этого не сделал, библиотека отправит пустое
подтверждение после обработки. Для `RequireInteraction` ответ откладывается даже в Immediate, чтобы сообщить
об устаревшей карточке; поэтому `Answer("Liked")` из [примера Interaction](#interactive-card-protection)
может показывать текст при стандартной настройке.
Аналогично откладываются callback, которым может понадобиться отказ `RequirePrivateChat` вне личного чата,
и callback с `[OnValidationFailure(ValidationFeedback.Alert)]`.

## Middleware

Middleware оборачивает обработку входящего обновления до выбора метода. Оно может подготовить данные операции,
вызвать остальной конвейер через `next` либо сразу вернуть результат:

```csharp
using TelegramBotForge;
using TelegramBotForge.Middleware;
using TelegramBotForge.Results;
using TelegramBotForge.Views;

public sealed class DisplayNameMiddleware(ViewData data) : IBotMiddleware
{
    public Task<IBotResult?> InvokeAsync(BotContext context, BotNext next, CancellationToken ct)
    {
        data.Set("displayName", context.From?.FirstName ?? "Guest");
        return next(context, ct);
    }
}
```

Подключите middleware через builder:

```csharp
bot.UseMiddleware<DisplayNameMiddleware>();
```

`bot` — это `TelegramBotBuilder`, возвращаемый `AddTelegramBot`. По умолчанию middleware имеет scoped-время жизни
и создаётся в области обновления. `Context.Items` — отдельное хранилище: его значения не копируются в ViewData.
Встроенные компоненты можно менять через `RemoveMiddleware<T>()` и `ReplaceMiddleware<TOld, TNew>()`.
Состояние диалога загружается StateMiddleware перед маршрутизацией; не рассчитывайте на `context.State`
в конструкторе middleware, которое выполняется раньше.

Middleware подходит для логики всего обновления; фильтр — для логики, которой нужен уже выбранный метод.
Фоновые отправки и уведомления создают свои области и не проходят через этот входящий конвейер.

<a id="filters"></a>

## Фильтры

Фильтр оборачивает выбранные действия после маршрутизации. Он подходит для проверки доступа, подписки или аудита.
Например, доступ к административным командам можно проверять по списку администраторов приложения:

```csharp
using TelegramBotForge.Controllers;
using TelegramBotForge.Results;

public interface IAdminList
{
    Task<bool> ContainsAsync(long userId, CancellationToken ct);
}

public sealed class AdminOnlyFilter(IAdminList admins) : IBotActionFilter
{
    public async Task<IBotResult?> OnActionAsync(BotActionContext action, BotActionNext next, CancellationToken ct)
    {
        if (action.Context.UserId is not { } userId || !await admins.ContainsAsync(userId, ct))
            return new SendText("Admins only.");

        return await next();
    }
}

[UseFilter<AdminOnlyFilter>]
public sealed class AdminController : BotController
{
    [Command("admin_status")]
    public IBotResult Status() => Reply("Administration is available.");
}
```

Зарегистрируйте фильтр и реализацию `IAdminList` в DI:

```csharp
services.AddScoped<AdminOnlyFilter>();
services.AddScoped<IAdminList, AdminList>();
```

`AdminList` — ваш сервис, реализующий интерфейс из примера. Фильтр действует на все методы `AdminController`.
При отказе он возвращает результат без `next()`, поэтому валидация и действие не выполняются.
Разрешённый запрос продолжает обычную обработку. Для аудита фильтр может дождаться `next()` и изучить результат;
этот результат может оказаться сообщением об ошибке валидации, если сам метод не был вызван.

`[UseFilter<T>]` на методе ограничивает фильтр одним действием. Для фильтра без сервисов наследуйте
`BotFilterAttribute`, а для глобального — вызовите `.AddFilter<T>()` при старте.
Порядок: глобальные фильтры, фильтры контроллера, фильтры метода. Внутри контроллера/метода задавайте `Order`;
меньшие значения выполняются раньше. Глобальные фильтры пропускают `[PreCheckout]` и `[Paid]`,
чтобы платёж не потерялся из-за глобальной проверки.

Для диапазона возраста и других типизированных проверок используйте [валидацию](#validation):
валидатор сообщает ошибки, а `[OnValidationFailure]` выбирает способ их показа.

`[ChatType]` — условие маршрута, а не фильтр: неподходящий тип чата передаёт обработку следующему методу.
Поэтому у `/where` могут быть разные обработчики для личных и групповых чатов.
Для своего ограничения наследуйте `BotConstraintAttribute`.

<a id="validation"></a>

## Валидация

Укажите источник ввода, подключите типизированный валидатор и выберите способ показа ошибок.
Библиотека один раз преобразует значение, передаёт его валидатору и записывает локализованный результат
в `Context.Validation`. При успехе метод получает то же типизированное значение.
При ошибке метод пропускается, а обратная связь доставляется обычным механизмом результатов.

| Часть | Ответственность |
|---|---|
| `[FromInput]` | Читает текст входящего сообщения. Placeholder callback-маршрута уже задаёт собственный источник. |
| Преобразование | Получает тип параметра; числовой текст разбирается с учётом культуры обновления. |
| `[ValidateWith]` | Вызывает `IInputValidator<T>` из текущей области DI с типизированным значением. |
| `[OnValidationFailure]` | Выбирает сообщение, callback-alert, текущий экран Flow либо собственную View. |
| `Context.Validation` | Содержит `NotRun`, `Valid` или `Invalid` с упорядоченными локализованными ошибками текущего обновления. |

<a id="age-from-a-text-message"></a>

### Возраст из текстового сообщения

`[FromInput]` привязывает текст сообщения, `[ValidateWith]` выбирает валидатор, а `[OnValidationFailure]`
задаёт обратную связь:

```csharp
using TelegramBotForge;
using TelegramBotForge.Controllers;
using TelegramBotForge.Results;
using TelegramBotForge.Validation;
using TelegramBotForge.Views;

public sealed class AdultAgeValidator : IInputValidator<int>
{
    public ValueTask<ValidationCheck> ValidateAsync(int age, BotContext context, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(age is >= 18 and <= 120
            ? ValidationCheck.Success()
            : ValidationCheck.Failure("Validation.Age.Range", 18, 120));
    }
}

public sealed class AgeView : View
{
    public Message Prompt() => Message().Heading("How old are you?")
        .ValidationErrors(Context.Validation);
}

public enum Signup { Age }

public interface IAgeStore
{
    Task SaveAsync(long userId, int age, CancellationToken ct);
}

public sealed class SignupController(IAgeStore ages) : BotController
{
    [State(Signup.Age), Text]
    [ValidateWith(typeof(AdultAgeValidator))]
    [OnValidationFailure(typeof(AgeView), nameof(AgeView.Prompt))]
    public async Task<IBotResult> SaveAge([FromInput] int age, CancellationToken ct)
    {
        await ages.SaveAsync(Context.UserId!.Value, age, ct);
        return ExitState("Age saved.");
    }
}
```

Зарегистрируйте `AdultAgeValidator` через `services.AddScoped<AdultAgeValidator>()`, реализуйте и зарегистрируйте
`IAgeStore`, а перед вводом переведите диалог в `Signup.Age`. Преобразование и проверка выполняются один раз,
до метода. При ошибке метод не вызывается, состояние не меняется, а View видит текущие ошибки.
`IAgeStore` сохраняет возраст до того, как `ExitState` очистит данные диалога.
Единственный однозначный параметр текстовых данных может обходиться без `[FromInput]`.

Отсутствующий обязательный текст даёт `Validation.Required`; неверный формат и переполнение —
`Validation.InvalidFormat`. При ошибке преобразования валидатор значения не запускается, но применяется
та же политика обратной связи. Поддерживаются `string`, `int`, `long`, `decimal`, `double`, `bool`,
`Guid`, enum и nullable-типы значений.
Культура, пустые значения и форматы описаны в [правилах преобразования](docs/validation.md#input-and-conversion).

<a id="callback-values-and-validator-binding"></a>

### Callback-значения и привязка валидаторов

Параметры callback по-прежнему поступают из маршрута. Например, валидатор может проверить доступность тарифа
до вызова метода:

```csharp
[Callback("premium:plan:{planId:long}")]
[ValidateWith(typeof(AvailablePlanValidator))]
[OnValidationFailure(ValidationFeedback.Alert)]
public IBotResult Plan(long planId) => Reply("Plan available.");
```

`AvailablePlanValidator` реализует `IInputValidator<long>`; зарегистрируйте его в DI.
[Асинхронный валидатор](docs/validation.md#validators) может читать доступность из внедрённого сервиса.
Для `planId` не нужен `[FromInput]`: источник — маршрут, а числовой формат маршрута остаётся инвариантным.

Атрибут `[ValidateWith]` на методе должен однозначно соответствовать одному совместимому параметру данных.
Для явного выбора поставьте атрибут на параметр: `[FromInput, ValidateWith(typeof(AdultAgeValidator))] int age`.
Несколько валидаторов должны иметь разные `Order`; ошибки собираются в этом порядке в один результат.
Неоднозначность обнаруживается при регистрации.

<a id="choosing-feedback"></a>

### Выбор обратной связи

| Атрибут | Что происходит при ошибке |
|---|---|
| `[OnValidationFailure(ValidationFeedback.Message)]` | Отдельное сообщение с безопасно экранированными локализованными ошибками. Используется по умолчанию. |
| `[OnValidationFailure(ValidationFeedback.Alert)]` | Один callback-alert; при обычном текстовом вводе — сообщение. |
| `[OnValidationFailure(ValidationFeedback.CurrentScreen)]` | Повторный показ текущего StepScreen без перехода и завершения редактора. Требует действия шага Flow. |
| `[OnValidationFailure(typeof(AgeView), nameof(AgeView.Prompt))]` | Создание View через DI и отдельная отправка её экрана типа `Message`, `Task<Message>` или `ValueTask<Message>`. |

View читает ошибки из `Context.Validation`. В её ViewData доступны данные middleware и уже выполненных этапов:
пропущенный метод не подготовил свои значения, а данные предыдущего обновления не восстанавливаются.
Валидаторы возвращают коды ошибок и аргументы, могут асинхронно читать сервисы; исключения идут в обычную обработку ошибок.
Бизнес-изменения оставляйте в методе и сервисах приложения. Для доступа используйте [фильтры](#filters).

<a id="validation-snapshots-and-localization"></a>

### Результат проверки и локализация

Каждое обновление начинает с `Context.Validation == NotRun`. У ошибки есть `Code`, неизменяемые `Arguments`
и подготовленный обычный текст `Message`. `Message.ValidationErrors(Context.Validation)` не меняет сообщение
при `NotRun`/`Valid`, а при `Invalid` добавляет безопасно экранированные абзацы.
Для своего оформления передайте, например, `error => Text.Bold(error.Message)`.
Читайте текущий результат из Context, а не из ViewData.

Конвейер записывает результат после преобразования и проверок `[ValidateWith]`; setter остаётся внутренним.
`ValidationErrors` только отображает уже подготовленные ошибки: не запускает проверку и не перемещает Flow.

Зарегистрируйте `IBotValidationMessageFormatter` из `TelegramBotForge.Validation`, чтобы превращать коды и аргументы
в обычный локализованный текст с учётом культуры обновления. По умолчанию возвращается код без изменений.
Одна регистрация форматтера не запускает валидацию и не заполняет результат.
См. [валидацию](docs/validation.md) и [ошибки на экране](docs/views.md#validation-results-in-a-screen).

<a id="views"></a>

## Представления

Контроллер загружает данные и выбирает способ доставки. View читает подготовленные данные и строит `Message`;
она не получает бизнес-данные и не отправляет сообщения. Несколько связанных экранов могут быть методами одной
scoped-View.

```csharp
using TelegramBotForge.Views;

public sealed class PremiumController(IPremiumService premium, PremiumView view) : BotController
{
    [Callback("premium:open")]
    public async Task<IBotResult> Menu(CancellationToken ct)
    {
        var plans = await premium.GetActivePlansAsync(ct);
        ViewData.Set("plans", plans);
        return Edit(view.Menu());
    }

    [Callback("premium:plan:{planId:long}")]
    public IBotResult Plan(long planId) => Reply($"Selected plan {planId}");
}

public sealed class PremiumView : View
{
    public Message Menu()
    {
        var plans = ViewData.Get<IReadOnlyList<SubscriptionPlan>>("plans");
        return Message().Heading("Choose a plan")
            .Buttons(plans, plan => Buttons.Action(plan.Name, PremiumRoutes.Plan(plan.Id)))
            .ValidationErrors(Context.Validation);
    }
}
```

`PremiumRoutes` создаёт необязательный [генератор callback-маршрутов](docs/routes.md).
`IPremiumService` и `SubscriptionPlan` — типы приложения.
`Reply(view.Menu())` отправляет новое сообщение; можно построить экран один раз и затем выбрать
`Reply(message)` или `Edit(message)`.

Библиотека инициализирует защищённые `Context` и `ViewData` до использования View из DI, в том числе для
`StepScreen`. Middleware может внедрить `ViewData` и явно подготовить общие значения.
Middleware, контроллеры и View одного обновления используют один контейнер данных; следующее обновление начинает
с пустого ViewData.

Ключи — непустые строки с ordinal-сравнением. `Get<T>` выбрасывает исключение, если ключ отсутствует или тип
несовместим; `TryGet<T>` возвращает `false`. Наличие обязательных ключей **не проверяется компилятором**.
Значения остаются ссылками: нет сериализации, преобразования, глубокого копирования и автоматического освобождения.

Данные можно загружать параллельно, но заполняйте ViewData последовательно. Не удерживайте Context/ViewData
в работе, которая переживает операцию. Представления на этой базе нельзя регистрировать как singleton;
их область живёт до завершения ожидаемых обработчиков результата. Не используйте Context представления
для прямых запросов Telegram, получения бизнес-сервисов и навигации Flow.

Строки экранируются как текст. `RawHtml(trustedHtml)` явно вставляет разметку.
Атрибут метода переопределяет унаследованную настройку View; стандартный режим используется по умолчанию.
Сообщения неизменяемы, а компоненты наследуют режим родителя.

Таблицы, раскрываемые блоки, форматирование, ряды кнопок и слайд-шоу из фото/видео используют общий API.
В стандартном режиме медиа отправляются рядом с основным текстовым сообщением; в rich-режиме — как встроенное
содержимое с управляемыми библиотекой вложениями. Подтверждение доставки содержит основные и связанные ID
для последующего редактирования и очистки.

Подробнее: [ViewData и области операций](docs/view-data.md), [сообщения и представления](docs/views.md).
`ConfigureViews` относится к одному builder/контейнеру и фиксируется при запуске.
Scoped-View наследуют настройки; независимая фабрика может вызвать `Message.Create<TView>(injectedDefaults)`.
См. [настройки View](docs/views.md#view-defaults).

`View<T>`, `Build`/`Render`, `ViewBase`, `IView` и `IBotView` удалены без адаптеров совместимости.
Переопределения системных View теперь возвращают `Message` из `Content()`.

<a id="message-content-and-media"></a>

## Содержимое сообщений и медиа

`Message` и его fluent-методы неизменяемы: каждый вызов возвращает новое описание.
Экран строится через `Heading`, `Paragraph`, `Space`, `Table`, `Details`, `Component`, `Link`, `Row`
и `Buttons`. Для форматированного текста доступны `Text.Bold`, `Italic`, `Underline`, `Strike`,
`Code`, `Preformatted`, `Link`, `Emoji`, `Concat` и `Join`.

```csharp
public sealed class ProductView : View
{
    public Message Card()
    {
        var product = ViewData.Get<Product>("product");
        return Message()
            .Heading(product.Name)
            .Paragraph(Text.Bold(product.Description))
            .Table(table => table.Field("Price", product.PriceLabel))
            .Row(Buttons.Callback("Buy", $"product:buy:{product.Id}"),
                 Buttons.Url("Website", product.Url))
            .Photo(MediaFile.FromFileId(MediaType.Photo, product.PhotoFileId));
    }
}
```

`Product` — тип приложения; `MediaFile` и `MediaType` находятся в `TelegramBotForge.Media`.
Строки внутри структурированного Message экранируются, включая пользовательские данные.
`RawHtml` предназначен только для доверенной разметки.
Низкоуровневые `Reply(string)` / `Edit(string)`, напротив, по умолчанию используют HTML:
экранируйте недоверенный текст или стройте Message.

- Кнопки поддерживают callback-данные, сгенерированный `CallbackLink` через `Buttons.Action`, URL,
  копирование в буфер, стили и пользовательские emoji. Callback-данные вместе с привязкой Interaction
  должны укладываться в **64 байта UTF-8**.
- `ReplyButtons`, `RequestContact`, `RequestLocation`, `RequestUsers` и `RemoveKeyboard` создают
  reply-клавиатуру. Её нельзя совмещать с inline-клавиатурой или rich-сообщением; при редактировании нужна inline-клавиатура.
- Стандартный режим используется по умолчанию. `[View(Rich = true)]`, `[Rich]` и `[Standard]` выбирают
  режим View/метода. Rich поддерживает встроенные фото/видео и отключённые кнопки;
  стандартные структурированные медиа отправляются связанными сообщениями.
- `Pagination` строит навигационные ряды; `Page` выбирает элементы страницы и предоставляет `PageInfo`.
  Настройки задаются от общих к частным: `ConfigureViews`, переопределение View, параметры отдельного вызова.
- `Photo`, `Video` и `Slideshow` принимают `MediaFile.FromFileId`, `FromPath` и `FromUrl`.
  Для документов, аудио, голосовых, стикеров и других одиночных медиа используйте `ReplyMedia` / `SendMedia`.

Для входящих медиа `[Media]` передаёт `BotMedia`: `FileId`, `FileUniqueId`, размеры, подпись
и `SourceMessageId`. `IBotFiles.DownloadAsync` загружает файл по `FileId` в поток;
`DownloadToFileAsync` записывает его на диск и удаляет частичный файл при сбое.
Для официального Bot API указан лимит скачивания 20 МБ.
`[Album]` собирает связанные сообщения; см. [альбомы](#albums).

Форматирование, раскладка кнопок, пагинация, ограничения и подтверждения доставки подробно описаны
в [руководстве по сообщениям](docs/views.md).

<a id="controller-results"></a>

## Результаты контроллера

`BotController` предоставляет действиям следующие **защищённые методы**.
Большинство создаёт `IBotResult`, описывающий работу. Запрос Telegram выполняется при исполнении результата,
а не при вызове вспомогательного метода. `IBotResult` и расширения результатов находятся в `TelegramBotForge.Results`.

<a id="messages-and-interactions"></a>

### Сообщения и взаимодействия

| Метод | Назначение |
|---|---|
| `Reply(message)` | Новое сообщение в текущий чат. Принимает структурированный `Message`, строку с необязательной клавиатурой или `BotMessage`. |
| `Edit(message, previous)` | Редактирование `Message`; предыдущий `MessageDelivery` помогает отслеживать медиа. Есть перегрузки для строки и `BotMessage`. Обычно редактируется сообщение callback; при отсутствии доступной цели возможно новое сообщение в текущий чат. |
| `ReplyMedia(media, caption, keyboard)` | Отправка одного `MediaFile`: фото, видео, документа, аудио, голосового или стикера. Подпись и клавиатура необязательны. |
| `Answer(text, alert)` | Подтверждение callback с необязательным уведомлением или alert. Не отправляет сообщение чата. |
| `AnswerInline(results, cacheSeconds, isPersonal, nextOffset)` | Ответ на `[InlineQuery]`: до 50 вариантов и необязательная пагинация. |
| `Delete()` | Удаление сообщения callback либо входящего сообщения, если callback-сообщения нет. |

Для структурированного `Message` методы `Reply` и `Edit` используют API представлений.
Строковые перегрузки и подпись `ReplyMedia` по умолчанию используют HTML: экранируйте недоверенный текст.
`Answer` требует callback-запроса; см. [режимы подтверждения](#answers-to-button-presses).
`AnswerInline` требует inline-запроса и не является ответом в чат.
Для `Delete` нужны и чат, и сообщение. Telegram не разрешает подписи к стикерам и круглым видеосообщениям.
Примеры: [inline-режим](#inline-mode) и [медиа](#message-content-and-media).

<a id="stars-payment-helpers"></a>

### Платежи Telegram Stars

| Метод | Назначение |
|---|---|
| `Invoice(productCode)` | Счёт для настроенного Stars-продукта. |
| `AcceptCheckout()` | Одобрение `[PreCheckout]` после дополнительных проверок приложения. |
| `DeclineCheckout(reason)` | Отказ с непустой причиной в обычном тексте. |
| `Refund(chargeId, userId)` | Запрос возврата Stars; ID пользователя необязателен и по умолчанию берётся из текущего обновления. |

Перед использованием настройте продукты. Библиотека выполняет собственные проверки заказа и автоматически
одобряет корректный checkout, если действие приложения не вернуло свой ответ.
См. [Telegram Stars](#telegram-stars).

<a id="manual-conversation-state"></a>

### Ручное состояние диалога

| Метод | Назначение |
|---|---|
| `EnterState(state, text)` / `EnterState(state, result)` | Устанавливает состояние из enum и возвращает ответ, сохраняя существующие данные диалога. Есть перегрузка для `BotMessage`. |
| `ExitState(text)` / `ExitState(result)` | Очищает текущее состояние и **все** данные `ChatState`, затем возвращает ответ. |
| `ExitState()` | Очищает состояние и данные без результата. |

Эти методы изменяют состояние операции сразу при вызове, в отличие от отложенной доставки.
Они предназначены для ручных форм; Flow самостоятельно управляет прогрессом.
Не используйте `ExitState` для сброса одного поля или одного Flow: он очищает весь `ChatState`.
См. [ручное состояние](#forms-and-conversation-state) и [Flow](#step-based-flows).

<a id="composing-and-customizing-results"></a>

### Составные и собственные результаты

`Then` и `MultiResult` выполняют несколько результатов последовательно. Например, для callback:

```csharp
return Answer("Saved!").Then(Edit(view.Menu()));
```

Обычным callback по-прежнему нужен Manual-режим, чтобы показать этот текст подтверждения.
Композиция не является транзакцией: сбой позднего результата не отменяет уже выполненные эффекты.
`OnDelivered`, `Finally`, `DeleteAfter` и `DeleteInput` — расширения результатов, а не новые методы контроллера.
Их порядок и ошибки описаны в [доставке](#results-and-delivery) и [удалении входящих сообщений](#deleting-processed-input).

Для параметров, которых нет у helper-метода, возвращайте конкретный результат.
Например, `new DeleteMessage(messageId)` удаляет определённое сообщение текущего чата, а не цель `Delete()`.
Встроенные типы также включают `DeliverMessage`, `SendText`, `EditText`, `SendMedia`, `EditMedia`,
`AnswerCallback`, `AnswerInline`, `StarsInvoice`, `AnswerPreCheckout` и `RefundStars`.

`FlowController` дополнительно предоставляет `Started`, `Completed`, `ShowStep` и другие операции Flow.
`NotificationController` — отдельный базовый класс с `Notify`; это не ещё один helper `BotController`.
См. [Flow](#step-based-flows) и [надёжные уведомления](#durable-notifications).

<a id="results-and-delivery"></a>

## Результаты и доставка

Методы могут возвращать `IBotResult?`, `Task<IBotResult?>`, `Task` или `void`.
Доступные helper-методы и требования к контексту перечислены в [справочнике результатов](#controller-results).

```csharp
return Reply(view.Card())
    .OnDelivered((receipt, token) => deliveries.RecordAsync(receipt, token))
    .Finally(token => audit.ResultFinishedAsync(token));
```

`OnDelivered` запускается для подтверждённой доставки.
`MessageDelivery` хранит чат, основной ID сообщения, связанные ID медиа и режим.
Передавайте предыдущий receipt в `Edit(message, previous)`, чтобы отслеживать очистку при изменении медиа.
Если последующая очистка или callback завершились ошибкой, `MessageDeliveryException.Delivery` сохраняет
подтверждённый результат: не отправляйте сообщение повторно только из-за ошибки последующей обработки.

`Finally` относится к конкретному результату и выполняется при сбое/отмене, если выполнение дошло до его обёртки.
`DeleteAfter` планирует удаление доставленного сообщения; расписание в памяти теряется при перезапуске.
`DeleteInput` управляет удалением входящего сообщения или выбранных элементов альбома:
[подробности](#deleting-processed-input).

`MaxPendingDeletions` ограничивает число ожидающих удалений, `MaxPendingDeletionMessageIds` — число сохраняемых ID.
При переполнении подтверждение доставки сохраняется, а ошибка относится к обработке после отправки.
См. [лимиты и метрики](docs/load-testing.md) и [матрицу отказов](docs/delivery-guarantees.md).
Завершающие обработчики и финальное сохранение состояния получают отдельный ограниченный токен независимо от основной
отмены. См. [жизненный цикл доставки](docs/views.md#delivery-lifecycle) и
[бюджеты завершения](docs/runtime-consistency.md#bounded-finalization).

<a id="processing-and-delivery-guarantees"></a>

## Гарантии обработки и доставки

Обработка обновления, сохранение состояния и отправка сообщения — отдельные шаги.
Успешный возврат из метода ещё не доказывает доставку результата, а позднее исключение не доказывает,
что Telegram ничего не получил.

| Ситуация | Что сохраняет runtime | Как восстанавливаться |
|---|---|---|
| Повтор обычного обновления | Метод может выполниться снова: порядок очереди не обеспечивает дедупликацию ID обновлений. | Реализуйте идемпотентность бизнес-эффектов, которые должны произойти один раз. |
| Повтор successful-payment | Сохранённая отметка charge подавляет повторный вызов платёжного метода. | Для нескольких экземпляров и перезапусков нужен атомарный общий `IProcessedPayments`. |
| Сбой первого сохранения состояния | Метод уже выполнился, но его результат не исполняется. Хранилище могло записать данные до сообщения об ошибке. | Перед повтором перечитайте и согласуйте состояние и бизнес-эффекты. |
| Отмена во время отправки | Начатый запрос Telegram может иметь неопределённый исход. Достигнутые finalizer получают свой бюджет. | Отличайте подтверждённый receipt от неизвестного исхода; отмена не откатывает отправку. |
| Доставка подтверждена, затем сбой очистки или обработчика | `MessageDeliveryException.Delivery` хранит реальные ID. Рассылка считает чат отправленным и записывает `PostDeliveryErrors`. | Исправьте последующую операцию, не отправляя подтверждённое сообщение снова. |
| Часть уведомления отправлена | ID подтверждённых частей сохранены, но полного receipt нет. | Стандартный `Hold` избегает автоматического дубля; `Retry` явно принимает этот риск. |
| Перезапуск процесса | Восстанавливается только сохранённое адаптерами приложения. Стандартное состояние, платёжные отметки и расписания удаления находятся в памяти. | Подключите постоянные/общие адаптеры и внешний планировщик удаления, если требуются эти гарантии. |

`FinalizationTimeout` по умолчанию равен 30 секундам и не зависит от основного токена отмены.
Ожидание отката платёжной отметки и `OnUnreachable` рассылки ограничено, даже если реализация игнорирует отмену.
Исходная ошибка обработки/отправки сохраняется; поздние ошибки очистки отслеживаются и журналируются.
Операция очистки может завершиться уже после таймаута, поэтому должна владеть зависимостями до фактического окончания.
Finalizer результатов и сохранение состояния используют кооперативные бюджеты; освобождение произвольных
ресурсов и области DI по-прежнему ожидается.

Отложенное удаление ограничивается `MaxPendingDeletions` и `MaxPendingDeletionMessageIds`.
Если постановка отклонена, сообщение уже доставлено, но его удаление не запланировано.
Ошибка сохраняет receipt; принятые задания не вытесняются. Повторяйте или восстанавливайте именно удаление.
Расписание в памяти не переживает перезапуск.

Полные условия и ограничения: [матрица отказов с тестовым покрытием](docs/delivery-guarantees.md),
[измерения ёмкости и нагрузочные команды](docs/load-testing.md).

<a id="operation-owned-resources"></a>

## Ресурсы, принадлежащие операции

Сразу зарегистрируйте полученный ресурс, если он должен жить до окончания доставки и всех ожидаемых завершающих
обработчиков:

```csharp
public sealed class DiscoveryService(IProfilesSessionStore sessions, IBotOperationLifetime lifetime)
{
    public async Task<BrowsingResult> ExecuteAsync(long userId, CancellationToken ct)
    {
        var lease = await sessions.AcquireAsync(userId, ct);
        lifetime.RegisterForDispose(lease);
        return await BuildResultAsync(lease.Session, ct);
    }
}
```

В контроллере или middleware можно вызвать `Context.RegisterForDispose(lease)`.
Оба способа используют один scoped-реестр операции.
`IProfilesSessionStore`, `BrowsingResult` и `BuildResultAsync` — примеры типов и методов приложения.

Регистрация передаёт владение операции. Не освобождайте ресурс вручную и не добавляйте `using`/`await using`.
Библиотека освобождает ресурсы в обратном порядке регистрации при успехе, ошибке, отмене и отсутствии результата.
Один экземпляр регистрируется один раз по ссылке; при реализации двух интерфейсов предпочитается `DisposeAsync`.
Ошибки журналируются и не заменяют существующую ошибку обработки.
Не регистрируйте здесь ресурс, которым уже владеет DI: иначе его можно освободить дважды.
У `IAsyncDisposable` нет токена отмены, поэтому не завершающийся disposer может задержать остановку.

Механизм не фиксирует бизнес-транзакции и не заменяет `OnDelivered`.
Подробнее: [жизненный цикл операции](docs/operation-lifetime.md).

<a id="step-based-flows"></a>

## Пошаговые формы Flow

`FlowController` подходит для сценария с явными enum-шагами, автоматическими экранами, кнопками «Назад»/«Далее»
и отдельным редактированием поля. Он наследует `BotController` и использует те же `BotContext`, DI,
`View` и `IBotResult`.

Атрибуты Flow находятся в `TelegramBotForge.Controllers`; `StepScreen` и `FlowButtons` — в `TelegramBotForge.Views`.

| Атрибут | Где используется | Поведение |
|---|---|---|
| `[Flow("profile", typeof(ProfileStep), Start = ProfileStep.Age)]` | Контроллер Flow | Уникальный ID, enum шагов и первый шаг при отсутствии сохранённого прогресса. |
| `[UpdateMapping("profile:")]` | Любой контроллер | Префикс обычных callback-маршрутов; команды не меняются. |
| `[Step(ProfileStep.Age, Next = ProfileStep.City)]` | Ввод или навигационный hook | Ограничение шагом Age и переход вперёд. `Previous` задаёт «Назад», `Complete = true` завершает Flow. |
| `[StepScreen(ProfileStep.Age)]` | Метод View | Автопоказ экрана Age при открытии. Возвращает `Message`, `Task<Message>` или `ValueTask<Message>`; допускает `BotContext` и `CancellationToken`. |
| `[OnStarted]` | Переопределение `Started` | Один запуск на открытие, включая Edit. Базовое поведение возобновляет прогресс или использует Start; `ShowStep(context, step, ct)` позволяет выбрать шаг. |
| `[OnCompleted]` | Обязательное переопределение `Completed` | Результат приложения после завершения полного сценария. |
| `[OnNext]`, `[OnBack]` | Метод контроллера с `[Step(...)]` | Дополнительная работа до перехода. Это не маршруты ввода, и сами они не задают направление. |
| `[OnEdited]`, `[OnEdited(ProfileStep.City)]` | Метод контроллера любого имени | Ответ после закрытия отдельного редактора: общий либо для конкретного шага. |

<a id="a-complete-flow-and-its-screens"></a>

### Полный сценарий и его экраны

```csharp
using TelegramBotForge;
using TelegramBotForge.Controllers;
using TelegramBotForge.Results;
using TelegramBotForge.Validation;
using TelegramBotForge.Views;

public enum ProfileStep { Age, City }

[Flow("profile", typeof(ProfileStep), Start = ProfileStep.Age)]
[UpdateMapping("profile:")]
public sealed class ProfileController(IProfiles profiles, ProfileView view) : FlowController
{
    [Command("profile"), Callback("open")]
    public Task<IBotResult?> Open(BotContext context, CancellationToken ct) => Started(context, ct);

    [Step(ProfileStep.Age, Next = ProfileStep.City), Text]
    [ValidateWith(typeof(AdultAgeValidator))]
    [OnValidationFailure(ValidationFeedback.CurrentScreen)]
    public Task SaveAge([FromInput] int age, CancellationToken ct) => profiles.SaveAgeAsync(age, ct);

    [Step(ProfileStep.City, Previous = ProfileStep.Age, Complete = true), Text]
    public Task SaveCity(string text, CancellationToken ct) => profiles.SaveCityAsync(text, ct);

    [OnCompleted]
    public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) =>
        Task.FromResult<IBotResult?>(Reply(view.Profile()));

    [OnEdited]
    public Task<IBotResult?> Edited(BotContext context, CancellationToken ct) =>
        Task.FromResult<IBotResult?>(Reply(view.Profile()));

    [OnEdited(ProfileStep.City)]
    public Task<IBotResult?> CityEdited(BotContext context, CancellationToken ct) =>
        Task.FromResult<IBotResult?>(Reply("City updated."));
}

public sealed class ProfileView : View
{
    [StepScreen(ProfileStep.Age)]
    public Message Age() => Message()
        .Heading("Age").Paragraph("How old are you?")
        .ValidationErrors(Context.Validation)
        .Row(FlowButtons.Next("Next"));

    [StepScreen(ProfileStep.City)]
    public Message City() => Message()
        .Heading("City").Paragraph("Where do you live?")
        .ValidationErrors(Context.Validation)
        .Row(FlowButtons.Back("Back"), FlowButtons.Next("Done"));

    public Message Profile() => Message()
        .Paragraph("Profile saved.")
        .Row(FlowButtons.Edit("Edit age", ProfileStep.Age),
            FlowButtons.Edit("Edit city", ProfileStep.City));
}

public interface IProfiles
{
    Task SaveAgeAsync(int age, CancellationToken ct);
    Task SaveCityAsync(string text, CancellationToken ct);
}
```

`/profile` и `profile:open` один раз вызывают `Started` и открывают сохранённый шаг либо Age при первом запуске.
Корректный возраст сохраняется и открывает City; корректный город завершает полный Flow и вызывает `Completed`.
`IProfiles` — ваш сервис: реализуйте его и зарегистрируйте в DI вместе с бизнес-проверками и хранилищем.

Зарегистрируйте `AdultAgeValidator` из [примера валидации](#age-from-a-text-message) через
`services.AddScoped<AdultAgeValidator>()`. Некорректный возраст повторно показывает Age с ошибками,
не меняя текущий шаг. Метод сохранения и hooks перехода выполняются только после успешного преобразования и проверки.
Атрибут `[OnStarted]` уже есть на базовом `Started` и наследуется переопределением.
Сигнатура, как у `Completed`: `public override Task<IBotResult?> Started(BotContext context, CancellationToken ct)`.

`Step` сочетается с маршрутами `Text`, `Callback`, `Media`, `Album` и другими, без `[State]`.
Переход после успешного ввода определяется только собственными `Next` или `Complete` этого метода.
Без них метод остаётся на шаге, даже если другой обработчик объявляет навигацию.
Порядок значений enum не задаёт переходы.
Навигационные объявления разных обработчиков одного шага используются встроенными кнопками совместно;
повторные объявления должны совпадать, а `Next` нельзя совмещать с `Complete`.

<a id="automatic-progress-and-customization"></a>

### Автоматический прогресс и настройка

Flow хранит текущий шаг и навигационную привязку во внутренних записях `ChatState` через настроенный `IStateStorage`.
После успешного перехода прогресс нового экрана записывается при подтверждении доставки.
Для перехода не нужен `State.Set`; прогресс Flow не является ручным `State.Current`.
Ввод и бизнес-данные сохраняет приложение: в примере это делает `IProfiles`.

Обычная схема задаётся через `Start`, `Next`, `Previous`, `Complete`.
Для другого начального шага переопределите `Started`. Например, чтобы обычное открытие начиналось с City:

```csharp
public override Task<IBotResult?> Started(BotContext context, CancellationToken ct) =>
    ShowStep(context, ProfileStep.City, ct);
```

Переопределение может принять решение через сервис приложения либо вызвать `base.Started(context, ct)`
для стандартного возобновления. `Started` выполняется при открытии, а не на каждом переходе;
явная цель `FlowButtons.Edit` имеет приоритет.
`Completed` выбирает итоговый ответ. `UseStateStorage<T>()` меняет место хранения прогресса, но не правила навигации.

<a id="navigation-hooks-and-separate-editing"></a>

### Навигационные hooks и отдельное редактирование

`FlowButtons.Back("Back")` следует `Previous`; `FlowButtons.Next("Next")` следует `Next` либо завершает шаг
с `Complete`. Они показывают экран назначения, не вызывая его обработчик ввода.
Без направления кнопка ничего не делает. «Назад» сохраняет данные приложения.
Дополнительные callback-методы и служебные строки маршрутов не нужны.

Необязательные `[OnNext]` и `[OnBack]`, связанные с `[Step(...)]`, выполняются **до** соответствующего перехода
обычным исполнителем методов с DI, фильтрами и отменой.
Используйте их для проверок и подготовки, а не для изменения текущего шага Flow.
Исключение или отказ фильтра останавливает переход. Переход после ввода также использует OnNext.
Hooks не заменяют объявленное назначение; для полностью произвольной модели переходов используйте ручное состояние
и маршруты.

В итоговом экране примера `FlowButtons.Edit` работает без активного Flow.
Тип enum определяет сценарий; Edit выбирает цель, один раз вызывает Started и показывает нужный шаг.
Явная цель приоритетнее сохранённого прогресса и `ShowStep` в переопределённом Started.

При отдельном редактировании успешный ввод с Next/Complete или кнопка Next закрывает редактор, а не продолжает
полный сценарий. Обработчик без Next/Complete остаётся на шаге, что позволяет добавить несколько фото.
Back также закрывает редактор без отката сохранённых данных.
Метод закрытия выбирается в таком порядке:

1. `[OnEdited(targetStep)]` — в примере CityEdited для City.
2. `[OnEdited]` — Edited для Age.
3. `[OnCompleted]` — если подходящего OnEdited нет.

Выполняется ровно один выбранный метод: редактирование не продолжает весь Flow и не вызывает второй обработчик
завершения. Сохранённый прогресс полного сценария остаётся доступен для последующего обычного открытия.

Flow использует собственное пространство ключей в `ChatState` и `IStateStorage`, не очищая данные приложения
и ручное состояние. Прогресс экрана и полный receipt сохраняются после подтверждения доставки, включая заменённые
ID сообщений и связанные медиа. Кнопки ограничены сценарием, пользователем, чатом и текущим открытием:
старое нажатие не управляет новым открытием. Контроллер и экраны получают один BotContext.
См. [валидацию Flow](docs/validation.md#flow).

При старте проверяются ID, принадлежность enum, значения шагов и экраны, согласованность навигации,
сигнатуры и неоднозначные обработчики.
Подробности открытия, доставки и валидации — в [руководстве Flow](docs/flows.md).

<a id="interactive-card-protection"></a>

## Защита интерактивных карточек

Interaction подходит для обычной callback-карточки, кнопки которой должны принадлежать последнему подтверждённому
открытию, пользователю, чату и сообщению. Группа обозначает вид карточки, а каждая доставка
`AsInteraction` создаёт новое открытие в этой группе:

```csharp
using TelegramBotForge.Interactions;

public enum CardGroup { Discovery, ProfileEditor }

public sealed class DiscoveryView : View
{
    public Message Candidate() => Message()
        .Heading(ViewData.Get<string>("candidateName"))
        .Row(Buttons.Callback("Like", "profiles:like"));
}

public sealed class DiscoveryController(DiscoveryView view) : BotController
{
    [Callback("profiles:open")]
    public IBotResult Open()
    {
        ViewData.Set("candidateName", "Prepared candidate");
        return Edit(view.Candidate()).AsInteraction(CardGroup.Discovery);
    }

    [RequireInteraction(CardGroup.Discovery), Callback("profiles:like")]
    public IBotResult Like() => Answer("Liked");
}
```

При регистрации настройте ответ на устаревшую карточку:

```csharp
bot.Interactions(options =>
{
    options.Message = "This card is out of date. Open it again.";
    options.ShowAlert = true;
});
```

`Reply(...).AsInteraction(...)` тоже поддерживается. Callback-кнопки, включая сгенерированные Routes,
привязываются автоматически без изменения исходного Message.
Новое **подтверждённое** открытие заменяет предыдущее для той же группы/пользователя/чата;
разные значения и типы enum независимы.
Устаревший, непривязанный, чужой или непроверяемый callback отклоняется до вызова метода.
Для локализованного отказа зарегистрируйте `IInteractionRejectionHandler`.

`Answer("Liked")` только подтверждает кнопку и показывает уведомление; лайк он не сохраняет.
Вызовите сервис приложения и проверьте бизнес-права в методе, если это требуется.
Режимы подтверждения описаны в [ответах на кнопки](#answers-to-button-presses).

Interaction использует настроенные хранилище состояния и блокировку диалога; распределённые гарантии
зависят от этих реализаций. Он не авторизует бизнес-операцию и не заменяет корреляцию Flow/TemporaryInput.
Привязка занимает 29 ASCII-байт callback-данных, оставляя не более 35 байт UTF-8 для исходного маршрута.
См. [руководство Interaction](docs/interactions-and-system-messages.md#typed-card-groups-and-individual-openings).

<a id="forms-and-conversation-state"></a>

## Формы и состояние диалога

При ручном управлении ограничивайте методы через `[State]`, а переходы задавайте `EnterState`/`ExitState`:

```csharp
using TelegramBotForge.Controllers;
using TelegramBotForge.Results;
using TelegramBotForge.Validation;

public enum Signup { Name, Age }

public sealed class SignupController : BotController
{
    [Command("signup")]
    public IBotResult Start() => EnterState(Signup.Name, "What's your name?");

    [State(Signup.Name), Text]
    public IBotResult OnName(string text)
    {
        State.Set("name", text);
        return EnterState(Signup.Age, "How old are you?");
    }

    [State(Signup.Age), Text]
    [ValidateWith(typeof(AdultAgeValidator))]
    [OnValidationFailure(ValidationFeedback.Message)]
    public IBotResult OnAge([FromInput] int age) =>
        ExitState($"Thanks, {System.Net.WebUtility.HtmlEncode(State.Get<string>("name"))}! Age {age} accepted.");
}
```

Используется `AdultAgeValidator` из [раздела валидации](#age-from-a-text-message).
Зарегистрируйте его через `services.AddScoped<AdultAgeValidator>()`.
Неверный формат или возраст отправляет настроенную обратную связь и оставляет `Signup.Age`;
только корректный ввод вызывает `OnAge` и завершает состояние.

По умолчанию состояния находятся в памяти: теряются при перезапуске и не разделяются между экземплярами.
Для Redis, базы данных или другого хранилища реализуйте `IStateStorage` с тремя операциями:
чтение, сохранение с временем жизни, удаление. Зарегистрируйте его через `.UseStateStorage<MyStateStorage>()`.
Библиотека не поставляет готовые пакеты хранилищ; базу и клиент выбираете вы.

Идентификатор enum-состояния включает полное имя типа и сборку, а не только короткое имя вроде `Signup.Name`.
**Уже сохранённым enum-состояниям нужна явная миграция или сброс**; строковые состояния не изменились.
Перед развёртыванием прочитайте [правила миграции](docs/runtime-consistency.md#typed-state-identity-breaking-storage-change).

<a id="temporary-input"></a>

## Временный ввод

`ITemporaryInput` временно открывает связанный запрос ввода, сохраняя существующие данные диалога.
Например, запросите выбор пользователей Telegram и примите только ответ на текущее открытие:

```csharp
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;
using TelegramBotForge.Controllers;
using TelegramBotForge.Input;
using TelegramBotForge.Results;
using TelegramBotForge.Views;

public sealed class SelectionView : View
{
    public Message Prompt() => Message().Paragraph("Select users.");
}

public sealed class SelectionController(ITemporaryInput input, SelectionView view) : BotController
{
    [Command("select")]
    public IBotResult Open() => input.Begin("select-users", TemporaryInputKind.Users,
        request => view.Prompt().RequestUsers("Select users",
            new KeyboardButtonRequestUsers(request.RequestId!.Value) { MaxQuantity = 5 }),
        new TemporaryInputOptions(TimeSpan.FromMinutes(5), "Selection expired."));

    [State("select-users"), UsersShared]
    public IBotResult Selected(UsersShared selection)
    {
        if (!input.TryMatch(out var request))
            return new MultiResult();

        State.Set("selectedUsers", selection.Users.Select(user => user.UserId).ToArray());
        return input.Complete(request.Id, "Selection saved.");
    }
}
```

До сохранения проверьте права приложения и выбранных пользователей.
`Begin` возвращает результат, который нужно исполнить: подтверждение доставки фиксирует приглашение
и запускает его время жизни. `TryMatch` проверяет пользователя, чат, состояние, срок и ID запроса Telegram.
`Complete` повторно проверяет ответ и закрывает запрос; `Cancel` закрывает по ID открытия.
Закрытие восстанавливает предыдущее состояние и очищает старое приглашение и клавиатуру.

Поддерживаются `TemporaryInputKind.Location` и `RequestLocation`.
Геопозиция должна быть явным ответом на текущее приглашение: для неё Telegram не передаёт ID запроса.

По умолчанию команды и callback сохраняют запрос. При открытии можно независимо изменить обе политики:

```csharp
var options = new TemporaryInputOptions(
    lifetime: TimeSpan.FromMinutes(15),
    cleanupText: "Input closed.",
    commands: TemporaryInputCommandPolicy.Cancel,
    callbacks: TemporaryInputCallbackPolicy.Cancel);
```

Передайте `options` в `Begin`. Если callback должны отменять ввод, пометьте сохраняющий запрос контроллер
или метод атрибутом вместо ведения списка строк маршрутов:

```csharp
[PreserveTemporaryInput]
[Callback("selection-page:{page:int}")]
public IBotResult Page(int page) => Edit($"Page {page}");
```

Атрибут не продлевает срок, не ослабляет проверки привязки и не запрещает явные `Complete`/`Cancel`.
Неизвестный или отклонённый callback не закрывает запрос.
Очистка истёкшего ввода выполняется при следующем обновлении.
Если запрос должен переживать перезапуск, используйте постоянное хранилище состояния.
Отмена, замена запросов, привязка геопозиции и хранение описаны в [руководстве временного ввода](docs/temporary-input.md).

<a id="deleting-processed-input"></a>

## Удаление обработанных входящих сообщений

Подключите `TelegramBotForge.Results` и оберните обычный либо nullable-`IBotResult` через `DeleteInput`:

```csharp
return result.DeleteInput();
return menu.DeleteInput(when: InputDeletionTiming.BeforeResponse);
return result.DeleteInput(messageIds: processedIds);
return result.DeleteInput(messageIds: processedIds, when: InputDeletionTiming.BeforeResponse);
```

Без `messageIds` удаляется исходное входящее сообщение — текст, геопозиция, контакт, медиа —
либо **все исходные сообщения текущего альбома**.
Для частично принятого альбома явно передайте только ID принятых элементов из `BotMedia.SourceMessageId`.
Библиотека не определяет, какие элементы приняло приложение. Пустая выборка ничего не удаляет, дубликаты убираются.
Все ID должны относиться к входящему сообщению или альбому текущей операции;
посторонний ID отклоняет обёрнутую операцию до ответа и удалений.

По умолчанию `InputDeletionTiming.AfterResponse` удаляет ввод только после успеха всего обёрнутого результата,
включая части `MultiResult`, обработчики доставки и внутренние finalizer.
Ошибка или отмена ответа сохраняет ввод.
`BeforeResponse` сначала удаляет ввод, затем исполняет ответ; ошибка удаления не даёт отправить ответ.

```csharp
[Text]
public IBotResult Accept(string text) =>
    Reply($"Saved: {System.Net.WebUtility.HtmlEncode(text)}").DeleteInput();
```

Для `null` вызов `result.DeleteInput()` выполняет только удаление.
У callback и других обновлений без подходящего входящего сообщения выборка по умолчанию пуста:
она никогда не выбирает `CallbackQuery.Message`, редактор или другое сообщение бота.
Поведение существующего `DeleteMessage` не меняется.

Удаление использует токен выполнения. Специальная ошибка Telegram «message to delete not found» считается успехом;
остальные ошибки распространяются выше.
Если ответ уже доставлен, ошибка удаления сохраняет его receipt в `MessageDeliveryException`:
повторять ответ не нужно. Само удаление не добавляет receipt и не вызывает OnDelivered.

Полученный освобождаемый ресурс зарегистрируйте сразу, чтобы он жил всю операцию, включая ошибки удаления:

```csharp
Context.RegisterForDispose(lease);
return result.DeleteInput();
```

Подробнее: [удаление и жизненный цикл](docs/views.md#deleting-processed-input),
[частичный альбом](docs/stars-and-media.md#media-source-ids).
Ресурсами владеет [жизненный цикл операции](docs/operation-lifetime.md);
`Finally` остаётся для другой завершающей логики конкретного результата.

## Telegram Stars

```csharp
builder.Services.AddTelegramBot(builder.Configuration)
    .AddStars(stars => stars
        .Product("premium_month", "Premium", "30 days of Premium", price: 100));
```

```csharp
[Callback("buy:{code}")]
public IBotResult Buy(string code) => Invoice(code);

[Paid("premium_month")]
public IBotResult OnPremium(StarsPayment payment) => Reply("⭐ Premium is active!");
```

Пример `OnPremium` только отправляет ответ. Активацию купленной возможности выполните в сервисе приложения
до возврата результата. При необходимости используйте `StarsPayment.ChargeId` как ключ идемпотентности:
платёжная отметка и бизнес-транзакция являются отдельными эффектами.
См. [восстановление платежей](docs/delivery-guarantees.md).

Библиотека проверяет заказы до установленного Telegram 10-секундного срока, пропускает повторные уведомления
о платеже, отвечает на `/paysupport` и поддерживает возврат через `Refund(chargeId)`.
Для загрузки продуктов из базы данных используйте `UseStarsProducts<T>()`.

Если поставщику продуктов нужны scoped-зависимости, зарегистрируйте его через
`.UseStarsProducts<DatabaseStarsProducts>(ServiceLifetime.Scoped)`.
Перегрузка без времени жизни остаётся singleton; transient также поддерживается и создаёт экземпляр на каждое разрешение.
Создание счёта, проверка checkout и обработка платежа используют область своей операции без кеширования цен.
См. [поставщиков Stars и исходные ID медиа](docs/stars-and-media.md).

Повторный платёж определяется по charge ID; стандартная реализация хранит отметки в памяти 30 дней.
Для production и всегда при нескольких экземплярах сохраняйте их в базе:
реализуйте `IProcessedPayments` и подключите через `UseProcessedPayments<T>()`.

<a id="localization"></a>

## Локализация

```csharp
builder.Services.AddTelegramBot(builder.Configuration)
    .UseLocalization(options =>
    {
        options.DefaultCulture = "en";
        options.SupportedCultures = ["en", "ru", "ka"];
    });
```

Каждое обновление обрабатывается на языке пользователя: устанавливаются `CultureInfo.CurrentUICulture`
и `CurrentCulture`, поэтому `IStringLocalizer`, `.resx` и форматирование работают как в ASP.NET Core.
Систему переводов выбирает приложение.
По умолчанию используется язык приложения Telegram пользователя.
Для неподдерживаемого языка сначала проверяется родительская культура (`pt-br` → `pt`),
затем культура по умолчанию. Метод может принимать `CultureInfo`, middleware — читать `context.Culture`.

Выбранная культура сохраняется при исполнении результатов: описания продуктов Stars, `OnDelivered`,
`Finally`, финальное сохранение состояния и освобождение области обновления используют этот язык,
в том числе при ошибке доставки и отмене.
После завершения восстанавливается предыдущая культура.
`SetCurrentCulture = false` меняет только `CurrentUICulture`, сохраняя исходную культуру чисел и дат.

Если язык выбирается внутри бота, возвращайте его из своего resolver. Значение `null` передаёт выбор языку Telegram:

```csharp
public sealed class UserLanguageResolver(IUserRepository users) : IBotCultureResolver
{
    public async ValueTask<string?> GetLanguageAsync(BotContext context, CancellationToken ct) =>
        context.UserId is { } id ? (await users.FindAsync(id, ct))?.Language : null;
}

.UseCultureResolver<UserLanguageResolver>()
```

Вместе с `RegisterCommands()` задайте `options.TranslateCommand = (description, culture) => ...`,
чтобы зарегистрировать меню команд на всех поддерживаемых языках.
Описание команды в таком случае — текст или ключ ресурса.

<a id="telegram-usernames"></a>

## Имена пользователей Telegram

`TelegramUsername` нормализует username либо готовит его к показу с одним ведущим `@`:

```csharp
var username = TelegramUsername.NormalizeUsername(context.From?.Username);
var displayName = TelegramUsername.GetGreetingName(context.From?.Username);
```

Оба метода возвращают `null` для отсутствующего значения, пробелов или строки только из `@`.
Нормализация убирает внешние пробелы и все ведущие `@`, сохраняя регистр и остальные символы.
Результат — обычная строка; при построении сообщения пропускайте её через `Text` или другой безопасный formatter.

Методы не проверяют допустимость или существование username, не разбирают `t.me`-ссылки
и не подставляют имя либо ID пользователя.
Другие примеры: [руководство по username](docs/telegram-username.md).

<a id="built-in-messages"></a>

## Встроенные сообщения

Библиотека может отвечать на ошибки, неизвестные команды, превышение rate limit, отклонённую оплату
и `/paysupport`. Чтобы настроить обычный локализованный текст без отдельной View для каждого ответа,
зарегистрируйте функции приложения и сервис:

```csharp
bot.SystemMessages<ILocalizationService>(messages =>
{
    messages.Error(localization => localization.Get("Bot.Error"));
    messages.UnknownCommand(localization => localization.Get("Bot.UnknownCommand"));
    messages.RateLimit(localization => localization.Get("Bot.RateLimit"));
    messages.PaymentDeclined(localization => localization.Get("Bot.PaymentError"));
    messages.PaySupport(localization => localization.Get("Payment.Stars.Support"));
});

builder.Services.AddScoped<ILocalizationService, ApplicationLocalizationService>();
```

Интерфейс, реализация и ключи принадлежат приложению.
Вызывается только нужная функция; её сервис разрешается в области текущей операции с уже выбранной культурой.
Возвращаемые строки — обычный текст, а не ключи ресурсов и не разметка.
При регистрации функции не исполняются.

Пустые Error и UnknownCommand подавляют необязательное сообщение.
Пустой RateLimit убирает текст в чате, но callback всё равно подтверждается.
PaymentDeclined и PaySupport используют непустой резервный текст, соответствующий протоколу.
Если функция выбросила исключение, ошибка журналируется и применяется стандартный текст
без рекурсивного вызова пользовательской функции Error.

Для сложного оформления наследуйте соответствующую системную View.
Приоритет: явная View приложения, затем настроенная функция, затем стандартный ответ:

```csharp
public sealed class MyUnknownCommandView : UnknownCommandView
{
    public override Message Content() => Message()
        .Paragraph("I don't know that one. Try /help.");
}
```

Некоторые ответы протокола Telegram, включая причины отказа в оплате, принимают только обычный текст.
Правила приоритета, пустых результатов и резервных ответов:
[настройка системных сообщений](docs/interactions-and-system-messages.md#runtime-system-texts-through-di).

<a id="configuration-vs-code"></a>

## Конфигурация и настройки в коде

Параметры, меняющиеся между окружениями, находятся в разделе конфигурации `TelegramBotConfiguration`:

```json
{
  "TelegramBotConfiguration": {
    "Token": "from user secrets or an environment variable",
    "MaxGlobalConcurrency": 32,
    "MaxPendingDeletions": 100000,
    "MaxPendingDeletionMessageIds": 1000000,
    "FinalizationTimeout": "00:00:30",
    "RateLimit": { "Enabled": true, "MaxUpdates": 30, "PerSeconds": 60 },
    "FloodControl": { "GlobalPerSecond": 30, "PrivateChatPerSecond": 1, "PrivateChatBurst": 3, "GroupPerMinute": 20 },
    "Stars": { "PaySupportMessage": "Problems with a purchase? Write to @MyShopSupport." },
    "Logging": { "MinimumLevel": "Information" }
  }
}
```

`RateLimit` ограничивает входящие сообщения пользователей.
`FloodControl`, включённый по умолчанию, ограничивает исходящие сообщения:
они ожидают своей очереди для конкретного чата и всего бота.
Это помогает избегать `429 Too Many Requests` при нагрузке и рассылках.
Если 429 всё же получен, запрос повторяется после указанного Telegram ожидания;
поведение задают `RetryCount` и `MaxRetryAfterSeconds`.
Редактирование и подтверждение callback не задерживаются этим ограничением.

`FinalizationTimeout` задаёт кооперативный бюджет обработчиков результата, финального сохранения
и очистки ввода/вывода независимо от основной отмены.
Он также ограничивает ожидание отката платёжной отметки и `OnUnreachable`,
даже когда реализация игнорирует отмену: поздние ошибки отслеживаются и журналируются.
Эти операции должны владеть зависимостями до фактического завершения.
Настройка не прерывает принудительно прикладную работу и освобождение ресурсов/DI.
Попытки уведомлений используют `CompletionTimeout` своей политики.
См. [ограниченное завершение](docs/runtime-consistency.md#bounded-finalization).

Решения, от которых зависит логика приложения, задаются в коде:

```csharp
builder.Services.AddTelegramBot(builder.Configuration)
    .AnswerModeCallbacks(CallbackAnswerMode.Manual) // actions answer buttons with Answer(...)
    .QueueBy(QueueKeyStrategy.ChatAndUser)       // users in a group don't wait for each other
    .KeepStateFor(TimeSpan.FromHours(6))         // unfinished forms expire
    .UseMiddleware<EnsureUserMiddleware>();
```

<a id="webhooks"></a>

## Webhook

Используйте webhook, если Telegram должен отправлять обновления POST-запросами в ASP.NET Core-приложение.
Создайте проект, например `dotnet new web -n MyWebhookBot`, и добавьте `TelegramBotForge.AspNetCore` через
`dotnet add package`. В `Program.cs`:

```csharp
using TelegramBotForge;
using TelegramBotForge.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddTelegramBot(builder.Configuration).UseWebhook();

var app = builder.Build();
app.MapTelegramBotWebhook();
app.Run();
```

`UseWebhook()` отключает long polling и регистрирует настроенный webhook при запуске Host.
`MapTelegramBotWebhook()` добавляет принимающий POST-эндпоинт. По умолчанию используется путь из `Webhook:Url`
либо `/telegram/webhook`. Если передаёте собственный шаблон пути, согласуйте с ним публичный URL.
Настройте публичный HTTPS-адрес и значение секретного заголовка:

```json
{
  "TelegramBotConfiguration": {
    "Webhook": {
      "Url": "https://bot.example.com/telegram/webhook",
      "SecretToken": "a-long-random-string"
    }
  }
}
```

Передайте токен бота как в [быстром старте](#quick-start) и обеспечьте доступность этого URL для Telegram.
Заданный `SecretToken` сверяется с заголовком `X-Telegram-Bot-Api-Secret-Token`.
При неверном/отсутствующем секрете возвращается 401, при некорректном теле обновления — 400.
HTTP 200 подтверждает webhook-запрос, но не доказывает успешную бизнес-обработку и надёжное сохранение задания.
Перед расчётом на восстановление после перезапуска изучите [гарантии доставки](#processing-and-delivery-guarantees).

<a id="broadcasts"></a>

## Фоновые отправки и рассылки

`IBotMessageSender` из `TelegramBotForge.Results` отправляет структурированные `Views.Message`
из фоновых задач и эндпоинтов тем же механизмом доставки, что и контроллеры:

```csharp
var receipt = await sender.SendAsync(chatId, newsMessage, ct);
receipt = await sender.EditAsync(receipt, updatedMessage, ct);
// Or edit by chat/message ID when there are no earlier associated media to track:
receipt = await sender.EditAsync(chatId, messageId, updatedMessage, ct);
```

Каждый вызов владеет своей областью DI и возвращает реальные ID в `MessageDelivery`.
Предыдущий receipt помогает отслеживать связанные медиа при редактировании.
Для подготовки данных и создания View внутри этой области используйте отложенную фабрику:

```csharp
var receipt = await sender.SendAsync(chatId, async (context, token) =>
{
    var data = await context.Services.GetRequiredService<INewsService>().GetAsync(postId, token);
    context.Services.GetRequiredService<ViewData>().Set("news", data);
    return context.Services.GetRequiredService<NewsView>().News();
}, ct);
```

Фабрика согласует получение данных и сервисов; View только строит Message.
Не захватывайте View из уже завершённого обновления.
`INewsService` и `NewsView` — типы приложения; `newsMessage` и `updatedMessage` выше —
уже построенные описания.

У фонового Context нет входящего Message, отправителя и загруженного состояния диалога;
входящие middleware не запускаются.
Перегрузки Edit и правила области описаны в [фоновых экранах](docs/runtime-consistency.md#deferred-background-screens).

`IBotBroadcaster.SendAsync` принимает `Message` и фабрику для каждого чата типа `ValueTask<Message?>`;
`null` пропускает чат. Эти перегрузки используют зарегистрированный `IBotMessageSender`.
`OnSent` получает основной ID, а `Message.OnDelivered` — полный receipt.
Прежние перегрузки `BotMessage` доступны.

Фабрика рассылки выполняется до создания области отдельной отправки, а `OnSent` — после её закрытия.
Они не должны использовать Context, контекстную View и ресурсы этой области.
Для работы, которой нужна область доставки, используйте `Message.OnDelivered`.

При ошибке callback, finalizer или очистки после подтверждения sender выбрасывает `MessageDeliveryException`.
Его `Delivery` содержит подтверждённый receipt, а `InnerExceptions` / `Flatten()` — исходные ошибки.
Повторно отправлять это сообщение не нужно.
В рассылке такой чат учитывается в `Sent`, а ошибки, включая `OnSent`, попадают отдельно в
`PostDeliveryErrors`. Чат не входит в `Failed`, `Unreachable` и `Remaining`.
`OnSent` всё равно вызывается, если более ранний обработчик после доставки завершился ошибкой.
Отмена после подтверждения также сохраняет статус отправленного; настоящие сбои отправки
сохраняют прежнее поведение повторов.

Завершение, автоматическое удаление и callbacks состояния:
[жизненный цикл доставки](docs/views.md#delivery-lifecycle).

Внедрите `IBotBroadcaster` в фоновую задачу, административное действие или эндпоинт для рассылки по многим чатам:

```csharp
var report = await broadcaster.SendAsync(
    await users.ActiveIdsAsync(ct),
    newsMessage,
    new BroadcastOptions
    {
        OnUnreachable = (chatId, ct) => users.MarkInactiveAsync(chatId, ct), // blocked the bot, deleted account, removed from group
        OnSent = (chatId, messageId, ct) => deliveries.RecordAsync(post.Id, chatId, ct),
        Progress = new Progress<BroadcastProgress>(p => logger.LogInformation("{Done}/{Total}", p.Done, p.Total))
    },
    ct);
```

Стандартная скорость — 25 сообщений в секунду при ориентире Telegram около 30,
чтобы оставалось место обычным ответам пользователям.
Ошибка одного чата не прерывает рассылку исключением: отчёт содержит `Sent`, `Unreachable`,
`Failed` с причиной и `Skipped`. При отмене отчёт тоже возвращается.
Для продолжения передайте `report.Remaining`.
Для возобновления после перезапуска записывайте доставки в `OnSent` и исключайте их из следующей отправки.
Для разных языков получателей передайте функцию:
`SendAsync(ids, (chatId, ct) => RenderFor(chatId, ct))`. Возвращайте `null`, чтобы пропустить чат.

<a id="durable-notifications"></a>

## Надёжные фоновые уведомления

Notifications добавляют worker, попытки, аренды заданий и восстановление для задач, созданных приложением.
Приложение создаёт задания, хранит очередь, выполняет бизнес-проверки и готовит данные экрана;
библиотека управляет worker и жизненным циклом доставки.

```csharp
using TelegramBotForge.Notifications;
using TelegramBotForge.Results;
using TelegramBotForge.Views;

public sealed record LikeNotification(Guid Id);
public sealed record PreparedLike(long RecipientTelegramId, string SenderName);

public interface ILikeNotificationPreparation
{
    Task<PreparedLike?> PrepareAsync(Guid notificationId, CancellationToken ct);
}

[Notification(typeof(LikeNotification))]
[DeliveryPolicy("likes")]
public sealed class LikeNotificationController(
    ILikeNotificationPreparation preparation,
    LikeNotificationView view) : NotificationController
{
    public async Task<IBotResult?> Handle(LikeNotification notification, CancellationToken ct)
    {
        var data = await preparation.PrepareAsync(notification.Id, ct);
        if (data is null)
            return null;

        ViewData.Set("like", data);
        return Notify(data.RecipientTelegramId, view.Like);
    }
}

public sealed class LikeNotificationView : View
{
    public Message Like()
    {
        var data = ViewData.Get<PreparedLike>("like");
        return Message().Heading("You have a new like").Paragraph(Text.Bold(data.SenderName));
    }
}
```

`PrepareAsync` — сервис приложения, а не встроенная функция.
Возврат `null` пропускает уведомление и завершает задание.
`Notify` описывает одного получателя и один отложенный экран: отправка начинается при исполнении результата.
Поддерживаются методы экрана с `Task<Message>` и `ValueTask<Message>`.
У каждой попытки свои область DI, `Context`, `ViewData` и время жизни ресурсов.
Она не проходит входящие middleware и не создаёт фиктивного отправителя.
При построении экрана `Context.ChatId` равен явно выбранному получателю.

Зарегистрируйте сервис приложения и scoped-адаптер очереди, затем выберите политику:

```csharp
builder.Services.AddScoped<ILikeNotificationPreparation, LikeNotificationPreparation>();
builder.Services.AddScoped<INotificationQueue<LikeNotification>, LikeNotificationQueue>();

bot.Notifications(options =>
{
    options.Policy("likes", policy =>
    {
        policy.PollInterval = TimeSpan.FromSeconds(2);
        policy.BatchSize = 10;
        policy.LeaseDuration = TimeSpan.FromMinutes(5);
        policy.MaxAttempts = 5;
        policy.InitialRetryDelay = TimeSpan.FromSeconds(5);
        policy.MaxRetryDelay = TimeSpan.FromHours(1);
        policy.UnknownDelivery = UnknownDeliveryPolicy.Hold;
    });
});
```

`LikeNotificationPreparation` и `LikeNotificationQueue` — реализации приложения.
Очередь реализует `INotificationQueue<T>.TakeAsync` и выдаёт принадлежащую попытке
`INotificationLease<T>` с данными, номером попытки, прогрессом и подтверждённым `MessageDelivery`, если он есть.
При каждом изменении адаптер надёжно проверяет владение арендой, поддерживает продление
и восстанавливает просроченные захваты.
Конкретные база, брокер и механизм постановки не навязываются.
Уникальность обработчиков, сигнатуры, политики и регистрации очередей проверяются при запуске.

| Ситуация | Восстановление |
|---|---|
| Подготовка ещё не начала отправку | Новая попытка может повторить подготовку в пределах политики и лимита. |
| Доставка подтверждена, receipt сохранён | Завершить задание без повторной отправки, в том числе после перезапуска. |
| Отправка началась, полного receipt нет | `Hold` останавливает автоматическую доставку; `Retry` принимает риск дубля. |
| Доставлена только часть составного экрана | Исход неопределён; повтор может продублировать отдельные части. |
| Сбой callback или finalizer после доставки | Подтверждённый receipt сохраняется; сообщение не отправляется повторно. |

Worker продлевает аренду, классифицирует ошибки, соблюдает `RetryAfter` Telegram
и фиксирует диагностируемый отказ после исчерпания попыток.
Подтверждение сохраняется до необязательных обработчиков доставки.
При ошибке хранилища повторяется сохранение, а не известная успешная отправка.

Доставка ровно один раз не гарантируется: процесс может завершиться после принятия запроса Telegram,
но до сохранения подтверждения.
`Hold` может оставить недоставленное сообщение без автоматического повтора;
`Retry` может создать дубль.
Восстановление зависит от постоянного хранилища адаптера и корректной проверки владельца аренды.
Адаптер в памяти не переживает перезапуск.
Полный контракт, сценарии восстановления, настройки и пример Aura-адаптера:
[руководство Notifications](docs/notifications.md).

<a id="monitoring"></a>

## Мониторинг

**Метрики и трассировка.** Библиотека публикует совместимые с OpenTelemetry данные через встроенные .NET
`Meter` и `ActivitySource`; оба называются `TelegramBotForge`. Данные не записываются без слушателя:

```csharp
using TelegramBotForge.Telemetry;

builder.Services.AddOpenTelemetry()
    .WithMetrics(m => m.AddMeter(BotTelemetry.MeterName).AddPrometheusExporter())
    .WithTracing(t => t.AddSource(BotTelemetry.ActivitySourceName).AddOtlpExporter());
```

| Метрика | Что показывает |
|---|---|
| `telegrambot.updates` | Обработанные обновления по `update.type` и `outcome`: handled, ignored, failed. |
| `telegrambot.update.duration` | Время обработки и отправки ответа в секундах, с разбивкой по действию. |
| `telegrambot.api.requests` / `.api.duration` | Вызовы Bot API по методу и исходу: ok или код ошибки. |
| `telegrambot.floodcontrol.wait` | Ожидание ограничений Telegram перед отправкой. |
| `telegrambot.broadcast.messages` | Результаты сообщений рассылки. |
| `telegrambot.queue.length` | Обновления, ожидающие обработки. |
| `telegrambot.deletions.pending` / `.deletions.oldest.age` | Ожидающие удаления, включая активную попытку, и возраст самого старого задания в секундах. |
| `telegrambot.deletions.delay` / `.deletions` | Опоздание относительно срока удаления и число заданий по исходу, включая отклонённые и оставленные при остановке. |
| `telegrambot.deletions.message_ids.pending` / `.deletions.payload.bytes` | Сохраняемые ID и байты их полезных данных; накладные расходы объектов и очереди считаются отдельно. |
| `telegrambot.memory.managed` / `.memory.working_set` | Управляемая куча и резидентная память всего процесса в байтах, включая другие компоненты приложения. |

Пример использует выбранные приложением пакеты настройки и экспорта OpenTelemetry.
TelegramBotForge публикует инструменты через диагностику .NET и не устанавливает exporter самостоятельно.

Каждое обновление — трасса `telegram.update` с дочерним span на каждый Bot API-вызов:
по медленному ответу видно, на каком этапе потрачено время.

Для отложенного удаления настройте оповещения об отклонённых постановках, росте очереди и опоздании.
Лимиты receipt/ID ограничивают удерживаемую работу планировщика, а не всю память процесса.
Выбирайте ёмкость по характерным размерам сообщений, срокам удаления и измеренной производительности.
См. [нагрузочные тесты и ёмкость](docs/load-testing.md).

**Проверка работоспособности** из `TelegramBotForge.AspNetCore`:

```csharp
builder.Services.AddHealthChecks().AddTelegramBot();
app.MapHealthChecks("/health");
```

Статус unhealthy устанавливается, когда Telegram отвергает токен, webhook не зарегистрирован
или Telegram недоступен.
Статус degraded — если другой процесс получает обновления с тем же токеном либо Telegram сообщает ошибки webhook-доставки.
Запрос к Telegram выполняется не чаще одного раза в 30 секунд.

<a id="running-several-instances"></a>

## Несколько экземпляров приложения

В одном процессе обновления диалога по умолчанию обрабатываются последовательно и по порядку.
За балансировщиком webhook два экземпляра могут одновременно получить события одного чата:
ответы придут в другом порядке, а одно сохранение состояния перезапишет другое.
Long polling используется одним экземпляром: Telegram передаёт обновления одному poller.

Подключите распределённую блокировку, например Redis, чтобы обновления диалога выполнялись внутри неё:

```csharp
.UseConversationLock<RedisConversationLock>()   // implements IConversationLock; an example is in its XML docs
```

Состоянию также нужно общее хранилище через `UseStateStorage<T>()`, а дедупликации платежей —
через `UseProcessedPayments<T>()`.
Pre-checkout не берёт эту блокировку: Telegram даёт на проверку оплаты только 10 секунд.

<a id="testing"></a>

## Тестирование

```
dotnet add package TelegramBotForge.Testing
```

`BotTestHost` запускает настоящие контроллеры, View, middleware, фильтры, состояние и платежи
с поддельным клиентом Telegram. Он не зависит от тестового фреймворка.
Следующий пример использует xUnit и предполагает, что контроллеры приложения реализуют приветственный экран,
каталог и платёжные маршруты, проверяемые тестом:

```csharp
[Fact]
public async Task Catalog_opens_from_the_menu()
{
    await using var bot = BotTestHost.Create<StartController>(
        services => services.AddSingleton<IProducts, FakeProducts>(),
        bot => bot.AddStars(stars => stars.Product("premium", "Premium", "30 days", price: 100)));
    var user = bot.PrivateChat(languageCode: "en");

    Assert.Equal("Welcome!", (await user.SendText("/start")).Text);

    await user.PressButton("🛒 Catalog");            // by its label, on the newest message that has it
    Assert.Contains("Page 1", user.LastMessage!.Text);

    await user.SendCallback("buy:premium");
    var payment = await user.PayInvoice();           // the check before payment, then the payment
    Assert.True(payment.Accepted);
}
```

Вызов завершается после обработки ответа и предоставляет выполненные запросы:
`Text`, `Texts`, `Of<SendInvoiceRequest>()`, `CallbackAnswer`, `InlineAnswer` и другие.
Кроме текста и кнопок `TestChat` поддерживает `SendContact`, `SendAlbum`, `EditText`,
`SendInlineQuery`, `BlockBot`/`UnblockBot`, а в группе — `AddBot`/`RemoveBot`.
`user.Messages` отражает чат после редактирований и удалений.
Для эмуляции ошибки Telegram используйте
`bot.Telegram.Handle<SendMessageRequest>(_ => throw new ApiRequestException("Forbidden: bot was blocked by the user", 403))`.

<a id="troubleshooting"></a>

## Решение типичных проблем

| Симптом | Что проверить |
|---|---|
| При старте несколько ошибок маршрутов или привязки | Прочитайте всю диагностику. Устраните дубликаты, неизвестные placeholders и параметры без однозначного источника данных/сервиса. |
| Не найден контроллер или сервис | Поместите контроллер в сборку приложения либо явно подключите сборку; зарегистрируйте сервисы в DI. Демонстрационные интерфейсы не являются готовыми реализациями библиотеки. |
| `Answer("Saved!")` не показывает текст | По умолчанию обычные callback подтверждаются сразу. Включите `CallbackAnswerMode.Manual`, если текст должен выбирать метод. |
| Работает кнопка старого экрана | Привяжите карточку через Interaction и потребуйте нужную привязку на методах. Обычный callback-маршрут не делает старые кнопки недействительными. |
| View не находит ключ ViewData | Подготовьте значение в текущей операции до построения экрана. ViewData предыдущего обновления не восстанавливается. |
| После перезапуска потерялось состояние или защита платежей от дублей | Замените стандартные адаптеры в памяти постоянными хранилищами приложения. Одна общая блокировка данные не сохраняет. |
| Исключение возникло после видимой успешной отправки | Изучите `MessageDeliveryException.Delivery` или `BroadcastReport.PostDeliveryErrors`; восстановите последующую работу без слепого повтора отправки. |
| Сообщение осталось после `DeleteAfter` | Проверьте ошибки ёмкости, метрики и журналы удаления. Расписание неустойчиво к перезапуску, а ошибка удаления журналируется без автоматического повтора. |

Поведение при каждом отказе описано в [матрице доставки](docs/delivery-guarantees.md).
Для навигации Flow, связи ответов с запросами ввода и аренд уведомлений найдите нужное руководство
в [карте документации](docs/README.md).

<a id="migration"></a>

## Миграция

- Замените `AckCallbacks(CallbackAckMode.Manual)` на `AnswerModeCallbacks(CallbackAnswerMode.Manual)`;
  поведение подтверждения не меняется.
- Вместо `View<T>`, `Build`/`Render` и старых интерфейсов используйте scoped-классы `View`,
  возвращающие `Message`. Данные готовьте в `ViewData` контроллера, затем выбирайте `Reply` или `Edit`.
  См. [миграцию View](docs/views.md#migration).
- Для последнего шага Flow используйте `Complete = true`. Переходы и экраны по-прежнему задаются явно.
- Сохранённым enum-состояниям нужна [миграция или сброс](docs/runtime-consistency.md#typed-state-identity-breaking-storage-change):
  идентификатор включает полное имя типа и сборку.
- Полученный ресурс регистрируйте через `Context.RegisterForDispose` или `IBotOperationLifetime`,
  не передавайте callback освобождения через DTO, View и Finally.
  Бизнес-обработчики `OnDelivered` сохраняются отдельно:
  [пример миграции ресурсов](docs/operation-lifetime.md#aura-migration-example).
- Для гарантий восстановления уведомлений адаптер очереди должен сохранять состояние отправки и receipt,
  проверять/продлевать аренду и поддерживать исходы hold/failure.
  Очереди приложения автоматически не мигрируются:
  [пример адаптера](docs/notifications.md#aura-adapter-example).

<a id="roadmap"></a>

## Планы развития

Пока не поддерживаются; планируемый порядок реализации:

- **Mini Apps**: проверка `initData`, присланных backend приложением, включая HMAC-подпись и срок,
  в TelegramBotForge.AspNetCore; передача проверенного пользователя эндпоинту.
  Маршрут для `web_app_data` из `sendData`.
- **Администрирование групп**: `[JoinRequest]` с одобрением/отклонением,
  `[UserJoined]`, `[UserLeft]`, результаты для бана, mute/ограничения и unban,
  закрепление сообщений и кешируемое условие `[ChatAdmin]`.
- **Таймауты форм**: напоминание или сброс незавершённой формы вместо незаметного истечения состояния.
- **Более быстрый вызов методов**: скомпилированные делегаты вместо reflection.
- **Сайт документации** с отдельными страницами по темам.

Не планируются: готовые пакеты хранилищ — реализуйте `IStateStorage` и `IProcessedPayments` для своей базы;
система переводов — используйте `.resx` либо `IStringLocalizer` с `UseLocalization`;
универсальный календарь/cron — используйте Quartz.NET или Hangfire.
[Notifications](docs/notifications.md) уже обрабатывают постоянные задания, созданные приложением.
Для явно запланированных отправок доступны `IBotMessageSender` и `IBotBroadcaster`.

<a id="contributing"></a>

## Участие в разработке

Границы пакетов, команды проверки и приоритетные улучшения описаны в [архитектуре проекта](docs/architecture.md).
При изменении примеров и заметок о миграции пользуйтесь [картой документации](docs/README.md).

Публичный API каждого пакета перечислен в `PublicAPI.Shipped.txt`.
Изменение API должно быть отражено в `PublicAPI.Unshipped.txt`, иначе сборка завершается ошибкой.
IDE предлагает исправление; также можно выполнить `dotnet format analyzers --diagnostics RS0016`.
При выпуске перенесите записи из Unshipped в Shipped и опишите изменения в [CHANGELOG.md](CHANGELOG.md).

<a id="license"></a>

## Лицензия

[MIT](https://github.com/VAXA99/TelegramBotForge/blob/main/LICENSE)

