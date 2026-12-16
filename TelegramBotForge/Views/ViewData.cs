using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace TelegramBotForge.Views;

/// <summary>A per-update, ordinal-keyed container of prepared screen data. Values are retained by reference, not serialized or disposed.</summary>
/// <remarks>Not a concurrent collection. Populate sequentially after any parallel data retrieval. Required keys are checked at runtime, not by the compiler.</remarks>
public sealed class ViewData
{
    private readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);
    private readonly Dictionary<Type, object?> _typed = [];

    /// <summary>Stores a value under its static type T, replacing any previous value of that type. Use a record such as <c>PaidUntil(DateTimeOffset? Value)</c> for several values of one type.</summary>
    public void Set<T>(T value) => _typed[typeof(T)] = value;

    /// <summary>Returns the value stored by <see cref="Set{T}(T)"/> with exactly the same T.</summary>
    /// <exception cref="KeyNotFoundException">No value of T was prepared; the message names T and the reading View method.</exception>
    public T Get<T>()
    {
        if (_typed.TryGetValue(typeof(T), out var value)) return (T)value!;
        var reader = ReadingScreen();
        throw new KeyNotFoundException(reader is null
            ? $"ViewData of type {typeof(T)} was not prepared."
            : $"ViewData of type {typeof(T)} was not prepared for {reader}.");
    }

    /// <summary>Returns false when no value of exactly T was prepared.</summary>
    public bool TryGet<T>([MaybeNullWhen(false)] out T value)
    {
        if (_typed.TryGetValue(typeof(T), out var stored))
        {
            value = (T)stored!;
            return true;
        }
        value = default;
        return false;
    }

    /// <summary>Returns true when a value of exactly T was prepared.</summary>
    public bool Has<T>() => _typed.ContainsKey(typeof(T));

    internal bool Has(Type type) => _typed.ContainsKey(type);

    // Only on the failure path: names the View screen that asked for missing data.
    private static string? ReadingScreen()
    {
        foreach (var frame in new StackTrace(2, false).GetFrames())
        {
            var method = frame.GetMethod();
            if (method?.DeclaringType is { } type && typeof(View).IsAssignableFrom(type) && type != typeof(View))
                return $"{type.Name}.{method.Name}";
        }
        return null;
    }

    /// <summary>Stores a value, replacing any previous value under the same nonempty key.</summary>
    public void Set<T>(string key, T value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _values[key] = value;
    }

    /// <summary>Returns a compatible value without conversion. Null is compatible only with reference or nullable value types.</summary>
    /// <exception cref="KeyNotFoundException">The key is absent.</exception>
    /// <exception cref="InvalidCastException">The value is incompatible with T.</exception>
    public T Get<T>(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (!_values.TryGetValue(key, out var value))
            throw new KeyNotFoundException($"ViewData key '{key}' was not prepared; expected {typeof(T)}.");
        if (TryValue<T>(value, out var result)) return result;
        throw new InvalidCastException($"ViewData key '{key}': expected {typeof(T)}, actual {value?.GetType().ToString() ?? "null"}. No automatic conversions are performed.");
    }

    /// <summary>Returns false for a missing key or incompatible value; does not convert values.</summary>
    public bool TryGet<T>(string key, [MaybeNullWhen(false)] out T value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (_values.TryGetValue(key, out var stored)) return TryValue(stored, out value);
        value = default;
        return false;
    }

    private static bool TryValue<T>(object? stored, [MaybeNullWhen(false)] out T value)
    {
        if (stored is T compatible)
        {
            value = compatible;
            return true;
        }
        value = default;
        return stored is null && default(T) is null;
    }
}
