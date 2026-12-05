using System.Globalization;

namespace TelegramBotForge;

internal static class EnumIdentity
{
    internal static Enum RequireDefined(object value, string parameterName)
    {
        if (value is not Enum typed || !Enum.IsDefined(typed.GetType(), typed))
            throw new ArgumentException("A typed identity requires a defined enum value; undefined flag combinations are not supported.", parameterName);
        return typed;
    }

    internal static string Key(object value, string parameterName)
    {
        var typed = RequireDefined(value, parameterName);
        var type = typed.GetType();
        var number = Convert.ChangeType(typed, Enum.GetUnderlyingType(type), CultureInfo.InvariantCulture);
        return type.Assembly.GetName().Name + ":" + type.FullName + ":" + Convert.ToString(number, CultureInfo.InvariantCulture);
    }
}
