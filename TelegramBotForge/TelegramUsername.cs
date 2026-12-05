namespace TelegramBotForge;

/// <summary>Normalizes and displays Telegram usernames without validating them or contacting Telegram.</summary>
public static class TelegramUsername
{
    /// <summary>Trims surrounding whitespace and removes all leading @ characters, preserving case and other characters.</summary>
    /// <returns>The normalized username, or null when no characters remain.</returns>
    public static string? NormalizeUsername(string? username)
    {
        if (string.IsNullOrWhiteSpace(username))
            return null;

        var normalized = username.Trim().TrimStart('@');
        return normalized.Length == 0 ? null : normalized;
    }

    /// <summary>Returns the normalized username with exactly one leading @, or null when it is absent.</summary>
    public static string? GetGreetingName(string? username)
    {
        var normalized = NormalizeUsername(username);
        return normalized is null ? null : "@" + normalized;
    }
}
