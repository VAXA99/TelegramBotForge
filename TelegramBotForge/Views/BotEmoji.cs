using System.Reflection;

namespace TelegramBotForge.Views;

public sealed class BotEmoji
{
    /// <summary>A custom emoji with the regular emoji shown where custom emoji are not available. Declare each one once, as a static readonly field.</summary>
    /// <param name="id">The custom emoji id.</param>
    /// <param name="fallback">A regular emoji, such as "✏️".</param>
    public BotEmoji(string id, string fallback)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(fallback);
        Id = id;
        Fallback = fallback;
    }

    /// <summary>Gets the custom emoji id.</summary>
    public string Id { get; }

    /// <summary>Gets the regular emoji shown instead of the custom one.</summary>
    public string Fallback { get; }

    /// <summary>Uses the emoji as message text.</summary>
    public static implicit operator Text(BotEmoji emoji) => Text.Emoji(emoji);
}

[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class DuplicateEmojiAttribute : Attribute;

internal static class EmojiRegistry
{
    internal static IEnumerable<string> Duplicates(IEnumerable<Assembly> assemblies)
    {
        var members = new List<(MemberInfo Member, BotEmoji Emoji)>();
        foreach (var type in assemblies.Distinct().SelectMany(Types))
        {
            if (type.ContainsGenericParameters) continue;
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (var field in type.GetFields(flags).Where(field => field.FieldType == typeof(BotEmoji) && field.IsInitOnly))
                if (Read(() => field.GetValue(null)) is BotEmoji emoji) members.Add((field, emoji));
            foreach (var property in type.GetProperties(flags).Where(property => property.PropertyType == typeof(BotEmoji) && property.GetMethod is not null && property.GetIndexParameters().Length == 0))
                if (Read(() => property.GetValue(null)) is BotEmoji emoji) members.Add((property, emoji));
        }
        return members.GroupBy(member => member.Emoji.Id)
            .Where(group => group.Count(member => !member.Member.IsDefined(typeof(DuplicateEmojiAttribute))) > 1)
            .Select(group => $"Custom emoji {group.Key} is declared more than once: " +
                             string.Join(", ", group.Select(member => $"{member.Member.DeclaringType?.Name}.{member.Member.Name}")) +
                             ". If this is intended, mark the extra ones with [DuplicateEmoji].");
    }

    private static IEnumerable<Type> Types(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException exception) { return exception.Types.OfType<Type>(); }
    }

    private static object? Read(Func<object?> read)
    {
        try { return read(); }
        catch (Exception) { return null; }
    }
}
