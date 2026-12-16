# Диалоги

[Документация](../README.md) · [English](../en/05-conversations.md) · **Русский**

Инструменты для разговоров из нескольких сообщений. Берите самый простой, который подходит:

| Задача | Инструмент |
|---|---|
| Задать один вопрос и принять следующее сообщение как ответ | [`Ask` + `[Answer]`](#задать-вопрос-и-дождаться-ответа) |
| «Вы уверены?» перед действием кнопки | [`[Confirm]` или `.Confirm(...)` на кнопке](#подтверждение-кнопки) |
| Старые кнопки карточки должны перестать работать | [`AsInteraction` + `[RequireInteraction]`](#защита-карточки-от-старых-кнопок) |
| Несколько состояний, которые вы переключаете сами | [Ручные состояния](#ручные-состояния) |
| Форма с шагами, «Назад/Далее» и правкой полей | [Flow](06-flows.md) |
| Запросить геопозицию или выбор пользователей | [Временный ввод](#временный-ввод) |

## Задать вопрос и дождаться ответа

```csharp
public sealed class DeviceController(DeviceView view) : BotController
{
    [Callback("device:rename:{id:int}")]
    public IBotResult Rename(int id) =>
        Ask(view.NamePrompt(), nameof(SetName), new { id });

    [Answer("id")]
    public async Task<IBotResult> SetName(int id, [ValidateWith(typeof(DeviceNameCheck))] string text, CancellationToken ct)
    {
        await devices.RenameAsync(id, text, ct);
        return Reply(view.Renamed());
    }
}
```

Что происходит:

1. `Ask` отправляет вопрос с кнопкой **Отмена** и запоминает `id`.
2. Следующее текстовое сообщение пользователя попадает в `SetName`, `id` восстанавливается.
3. Верный ответ: вопрос и сообщение пользователя удаляются, ответ обрабатывается.
4. Неверный ответ: показывается ошибка, сообщение пользователя удаляется, вопрос остаётся для новой попытки.
5. «Отмена» удаляет вопрос.

- `new { id }` — имена свойств совпадают с `[Answer("id")]` и параметрами метода.
- `Ask(prompt, answer, values, cancel: false)` — без кнопки «Отмена».
- Пока вопрос открыт, команды и кнопки работают как обычно.
- Сообщение пользователя удаляется после ответа; изменить это — `[DeleteInput(...)]` на методе-ответе.
- Текст кнопки: `bot.ConfigureViews(d => d.CancelText = "✖ Отмена")`.

## Подтверждение кнопки

```csharp
[Callback("device:delete:{id:int}"), Confirm("Удалить это устройство?")]
public async Task<IBotResult> Delete(int id, CancellationToken ct)
{
    await devices.DeleteAsync(id, ct);
    return Edit(view.List());
}
```

Нажатие отправляет отдельный вопрос с кнопками **Да** и **Отмена**. **Да** запускает действие так, будто нажата
исходная кнопка (`Edit` меняет исходную карточку), **Отмена** удаляет вопрос.

- Ответить может только тот, кто нажал, один раз и в течение `ConfirmTimeout` (10 минут).
- Вопрос может быть ключом ресурса: `[Confirm("Device.Delete.Question")]` переводится.
- Тексты в конфигурации: `ConfirmYesText`, `ConfirmCancelText`, `ConfirmTimeout`.
- Свой вид — наследник `ConfirmView`:

```csharp
public sealed class MyConfirmView : ConfirmView
{
    public override Message Content() => Message()
        .Paragraph(Text.Bold(Question))
        .Row(Yes("🗑 Удалить"), Cancel("Оставить"));
}
```

### Подтверждение на самой кнопке

Если вопрос нужен только одной кнопке, повесьте его на кнопку, а не на действие:

```csharp
public sealed class DeviceCardView : View
{
    public Message Card(int id) => Message()
        .Paragraph($"Устройство {id}")
        .Row(Buttons.Callback("🗑 Удалить", $"device:delete:{id}").Confirm("Удалить это устройство?"),
             Buttons.Callback("🧹 Очистить", $"device:clear:{id}"));
}
```

Действие остаётся обычным `[Callback]`; другие кнопки с тем же маршрутом запускают его сразу.

- `[Confirm]` на действии важнее вопроса кнопки.
- Кнопка тратит 15 байт на ссылку на вопрос, поэтому её данные — не больше 49 байт.
- Спрашивать умеют только callback-кнопки; на кнопках-ссылках, копирования и навигации потока будет исключение.
- После перезапуска бота старая кнопка спрашивает `ConfirmFallbackQuestion` («Are you sure?») вместо своего вопроса.

## Защита карточки от старых кнопок

```csharp
public enum Cards { Candidate }

[Callback("match:next")]
public IBotResult Next() => Edit(view.Candidate()).AsInteraction(Cards.Candidate);

[Callback("match:like"), RequireInteraction(Cards.Candidate)]
public IBotResult Like() => Answer("Нравится");
```

Работают только кнопки последней карточки этого вида. Нажатие на старую получает отказ:

```csharp
bot.Interactions(o =>
{
    o.Message = "Эта карточка устарела. Откройте её снова.";
    o.ShowAlert = true;
});
```

Переведённый отказ — через `IInteractionRejectionHandler`. Привязка занимает 29 байт из 64 байт данных кнопки.

## Ручные состояния

```csharp
public enum Signup { Name, Age }

public sealed class SignupController : BotController
{
    [Command("signup")]
    public IBotResult Start() => EnterState(Signup.Name, "Как вас зовут?");

    [State(Signup.Name), Text]
    public IBotResult Name(string text)
    {
        State.Set("name", text);
        return EnterState(Signup.Age, "Сколько вам лет?");
    }

    [State(Signup.Age), Text]
    public IBotResult Age([FromInput] int age) => ExitState($"Спасибо, {State.Get<string>("name")}!");
}
```

- `[State(x)]` — действие работает только в этом состоянии.
- `EnterState` переключает состояние и сохраняет данные; `ExitState` очищает состояние **и все данные**.
- `State.Set/Get/Remove/Clear` — значения хранятся как JSON.
- Команды и `[ButtonText]` важнее действий с `[State]`, поэтому `/help` работает посреди формы.

## Где хранится состояние

По умолчанию — в памяти, теряется при перезапуске. Храните его в своей базе:

```csharp
public sealed class DbStateStorage(AppDb db) : IStateStorage
{
    public ValueTask<ChatState?> GetAsync(StateKey key, CancellationToken ct) => ...;
    public ValueTask SaveAsync(StateKey key, ChatState state, TimeSpan timeToLive, CancellationToken ct) => ...;
    public ValueTask RemoveAsync(StateKey key, CancellationToken ct) => ...;
}

bot.UseStateStorage<DbStateStorage>().KeepStateFor(TimeSpan.FromHours(6));
```

Flow, `Ask`, `[Confirm]` и защита карточек пользуются этим же хранилищем.

## Временный ввод

Разовый запрос со своим вопросом, ожидаемым ответом и уборкой, без потери текущего состояния:

```csharp
public sealed class FriendsController(ITemporaryInput input, FriendsView view) : BotController
{
    [Command("invite_friends")]
    public IBotResult Open() => input.Begin("pick-friends", TemporaryInputKind.Users,
        request => view.Pick().RequestUsers("Выбрать друзей",
            new KeyboardButtonRequestUsers(request.RequestId!.Value) { MaxQuantity = 5 }),
        new TemporaryInputOptions(TimeSpan.FromMinutes(5), "Выбор закрыт."));

    [State("pick-friends"), UsersShared]
    public IBotResult Picked(UsersShared shared)
    {
        if (!input.TryMatch(out var request)) return new MultiResult();
        State.Set("friends", shared.Users.Select(u => u.UserId).ToArray());
        return input.Complete(request.Id, "Сохранено.");
    }
}
```

- `TryMatch` проверяет пользователя, чат, id запроса и срок; `Complete` / `Cancel` закрывают запрос и возвращают
  прежнее состояние.
- Работает и `TemporaryInputKind.Location` с `RequestLocation` (геопозиция должна быть ответом на вопрос).
- Команды и кнопки по умолчанию запрос не закрывают; `TemporaryInputCommandPolicy.Cancel` /
  `TemporaryInputCallbackPolicy.Cancel` закрывают. `[PreserveTemporaryInput]` сохраняет его для выбранных кнопок.
