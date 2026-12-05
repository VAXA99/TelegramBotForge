# Telegram usernames

`TelegramBotForge.TelegramUsername` is included in the main library and requires no DI, configuration or additional package:

```csharp
using TelegramBotForge;

var username =
    TelegramUsername.NormalizeUsername(context.From?.Username);

var displayName =
    TelegramUsername.GetGreetingName(context.From?.Username);
```

`NormalizeUsername` trims surrounding whitespace, removes all leading `@` characters and returns null if nothing remains. It preserves case and all other characters without culture-dependent conversions. For example, `" @@AuraUser "` becomes `"AuraUser"`; null, empty or whitespace input and `"@@@"` become null.

`GetGreetingName` uses normalization and returns either null or the username with exactly one leading `@`. It returns only the displayed username: it does not build a greeting, localize text or substitute FirstName or UserId. Both operations are idempotent for normalized usernames.

Normalization does not guarantee that a username is valid or exists. These methods do not contact Telegram, check availability, parse `t.me` links or create contact links.

The returned values are ordinary strings without HTML or Markdown formatting. When inserting them into a message, use the existing safe `Text` formatting:

```csharp
var displayName = TelegramUsername.GetGreetingName(Context.From?.Username);
var message = Message().Heading("Profile");
if (displayName is not null)
    message = message.Paragraph(Text.Plain(displayName));
return message;
```

After updating TelegramBotForge, applications such as Aura can remove their local TelegramUsername helper and use this class. Aura is not migrated automatically. Unlike the former Aura implementation, `NormalizeUsername("@")` returns null instead of an empty string.
