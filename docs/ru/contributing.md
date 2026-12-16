# Разработка библиотеки

[Документация](../README.md) · [English](../en/contributing.md) · **Русский**

## Проекты

| Проект | Что внутри | Платформы |
|---|---|---|
| `TelegramBotForge` | Маршрутизация, контроллеры, View, результаты, состояние, Flow, оплата, уведомления, хостинг | net8.0, net10.0 |
| `TelegramBotForge.AspNetCore` | Эндпоинт вебхука, проверка здоровья | net8.0, net10.0 |
| `TelegramBotForge.Testing` | Поддельный клиент Telegram, `BotTestHost` | net8.0, net10.0 |
| `TelegramBotForge.Generators` | Генераторы Routes и `Str`, анализаторы (Roslyn 4.8) | netstandard2.0 |
| `TelegramBotForge.Tests`, `TelegramBotForge.Generators.Tests` | Тесты | net8.0, net10.0 |
| `TelegramBotForge.Docs.Tests` | Компилирует каждый C#-блок README и `docs/` | net10.0 |
| `examples/GamarjobaVPN` | Полный сценарий из настоящего бота, собирается вместе с решением | net10.0 |

Ядро не зависит от ASP.NET, тестового пакета и генераторов. Хранение остаётся в приложениях: библиотека задаёт
`IStateStorage`, `IProcessedPayments`, `INotificationQueue<T>`.

## Где что лежит

| Папка | Отвечает за |
|---|---|
| `Hosting` | Получение обновлений, очереди, одна операция на обновление |
| `Routing`, `Controllers` | Поиск действий, сопоставление, параметры, проверка ввода, фильтры |
| `Views` | `View`, `Message`, `ViewData`, кнопки, эмодзи, системные экраны |
| `Results` | Результаты, доставка, квитанции, фоновая отправка, отложенное удаление |
| `State`, `Flows`, `Interactions`, `Input` | Состояние диалога и инструменты поверх него |
| `Users`, `Middleware` | `UseUsers`, `UseErrors`, конвейер |
| `Payments`, `Media`, `DeepLinks`, `Localization`, `Telemetry`, `Notifications`, `Broadcasting` | Как называются |

## Сборка и тесты

```bash
dotnet build TelegramBotForge.sln -warnaserror
dotnet test TelegramBotForge.sln
```

Тесты используют поддельный Telegram, токен не нужен. Все контроллеры `TelegramBotForge.Tests` загружаются каждым
тестовым хостом, поэтому вспомогательный контроллер, которому нужна особая регистрация, делайте обобщённым (такие
пропускаются при поиске), а у загрузчика или binder должна быть ровно одна необобщённая реализация в сборке.

## Публичный API

Каждый пакет перечисляет свой API в `PublicAPI.Shipped.txt`. Новый публичный член ломает сборку (RS0016), пока его нет
в `PublicAPI.Unshipped.txt`; IDE предлагает исправление, или выполните `dotnet format analyzers --diagnostics RS0016`.
Новые правила анализаторов записываются в `AnalyzerReleases.Unshipped.md`. При выпуске строки переносятся в Shipped.

Публичные члены снабжаются XML-документацией `///`.

## Changelog

Каждое изменение — строка в [CHANGELOG.md](../../CHANGELOG.md) с коротким примером «было → стало».

## Документация

В `docs/en` и `docs/ru` одинаковые файлы и разделы. Каждая возможность: заголовок, одно-два предложения, пример.
Меняйте оба языка в одном изменении.

Каждый блок ` ```csharp ` компилируется тестами `TelegramBotForge.Docs.Tests`, поэтому пример, который разошёлся с
API, ломает сборку. Блок может быть фрагментом:

- методы без класса попадают в контроллер, а методы с `Message()` попадают во View;
- строки вроде `result.Text   // текст` проверяются как отдельные выражения;
- `=> ...` и `{ ... }` означают код читателя;
- `view`, `bot`, `services`, `ct`, `chatId` уже объявлены, остальные имена со строчной буквы считаются `dynamic`.

Свои типы читателя (`IDevices`, `Device`, `AppUser`…) описаны в `TelegramBotForge.Docs.Tests/Samples.cs`. Новое имя
нужно явно добавить в `SnippetBase.ReaderTypes`: так переименованный тип библиотеки не пройдёт незамеченным.

Если блоку нужен код, который читателю показывать не нужно, напишите его в HTML-комментарии прямо над блоком. Комментарий
`<!-- csharp-page: ... -->` действует на все блоки страницы:

```markdown
<!-- csharp: IReadOnlyList<Device> devices; public record PlanRow(string Code); -->
```

Блок с API сторонней библиотеки или с намеренно пропущенными членами (`class X : IBinder { ... }`) пометьте
` ```csharp no-compile `.
