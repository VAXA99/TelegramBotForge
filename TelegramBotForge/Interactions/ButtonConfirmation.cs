using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TelegramBotForge.Configurations;

namespace TelegramBotForge.Interactions;

internal static class ButtonConfirmation
{
    internal const string Prefix = "tbf:k:";
    private const int HashLength = 8;
    private const int MaxCallbackDataBytes = 64;
    private static readonly ConcurrentDictionary<string, string> Questions = new(StringComparer.Ordinal);

    internal static string Wrap(string text, string question, string data)
    {
        var hash = Hash(question);
        Questions.TryAdd(hash, question);
        var wrapped = Prefix + hash + ":" + data;
        var bytes = Encoding.UTF8.GetByteCount(wrapped);
        if (bytes > MaxCallbackDataBytes)
            throw new ArgumentException(
                $"The data of button \"{text}\" is {Encoding.UTF8.GetByteCount(data)} bytes; with Confirm it can have at most " +
                $"{MaxCallbackDataBytes - (Prefix.Length + HashLength + 1)}: \"{data}\".", nameof(data));
        return wrapped;
    }

    // Removes the wrapper from the callback data; the question comes from this process, or the configured fallback after a restart.
    internal static void Extract(BotContext context)
    {
        if (context.CallbackData is not { } data || !data.StartsWith(Prefix, StringComparison.Ordinal) ||
            data.Length <= Prefix.Length + HashLength || data[Prefix.Length + HashLength] != ':')
            return;
        var hash = data.Substring(Prefix.Length, HashLength);
        context.CallbackRoute = data[(Prefix.Length + HashLength + 1)..];
        context.ButtonQuestion = Questions.TryGetValue(hash, out var question)
            ? question
            : context.Services.GetRequiredService<IOptions<TelegramBotConfiguration>>().Value.ConfirmFallbackQuestion;
    }

    private static string Hash(string question)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(question), hash);
        return Convert.ToBase64String(hash[..6]).Replace('+', '-').Replace('/', '_');
    }
}
