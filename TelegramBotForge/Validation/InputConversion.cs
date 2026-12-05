using System.Globalization;
using System.Reflection;

namespace TelegramBotForge.Validation;

internal static class InputConversion
{
    internal static bool Supported(Type type)
    {
        var value = Nullable.GetUnderlyingType(type) ?? type;
        return value == typeof(string) || value == typeof(int) || value == typeof(long) ||
               value == typeof(decimal) || value == typeof(double) || value == typeof(bool) ||
               value == typeof(Guid) || value.IsEnum;
    }

    internal static bool AllowsNull(ParameterInfo parameter) => Nullable.GetUnderlyingType(parameter.ParameterType) is not null ||
        parameter.ParameterType == typeof(string) && new NullabilityInfoContext().Create(parameter).ReadState == NullabilityState.Nullable;

    internal static bool TryConvert(string? raw, Type type, bool allowsNull, CultureInfo culture, out object? value, out string? error)
    {
        value = null;
        error = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            if (allowsNull) return true;
            error = InputValidationCodes.Required;
            return false;
        }

        var target = Nullable.GetUnderlyingType(type) ?? type;
        if (target == typeof(string)) { value = raw; return true; }
        if (target.IsEnum && Enum.TryParse(target, raw, true, out value) && Enum.IsDefined(target, value!)) return true;
        if (target == typeof(int) && int.TryParse(raw, NumberStyles.Integer, culture, out var integer)) { value = integer; return true; }
        if (target == typeof(long) && long.TryParse(raw, NumberStyles.Integer, culture, out var longInteger)) { value = longInteger; return true; }
        if (target == typeof(decimal) && decimal.TryParse(raw, NumberStyles.Number, culture, out var decimalNumber)) { value = decimalNumber; return true; }
        if (target == typeof(double) && double.TryParse(raw, NumberStyles.Float | NumberStyles.AllowThousands, culture, out var doubleNumber) && double.IsFinite(doubleNumber)) { value = doubleNumber; return true; }
        if (target == typeof(bool))
        {
            if (bool.TryParse(raw, out var boolean)) { value = boolean; return true; }
            if (raw is "1" or "0") { value = raw == "1"; return true; }
        }
        if (target == typeof(Guid) && Guid.TryParse(raw, out var guid)) { value = guid; return true; }
        value = null;
        error = InputValidationCodes.InvalidFormat;
        return false;
    }
}
