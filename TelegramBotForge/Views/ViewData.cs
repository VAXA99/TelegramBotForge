using System.Diagnostics.CodeAnalysis;

namespace TelegramBotForge.Views;

/// <summary>A per-update, ordinal-keyed container of prepared screen data. Values are retained by reference, not serialized or disposed.</summary>
/// <remarks>Not a concurrent collection. Populate sequentially after any parallel data retrieval. Required keys are checked at runtime, not by the compiler.</remarks>
public sealed class ViewData
{
    private readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);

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
