using System;

namespace TelegramBotForge.Routing;

internal static class RouteValueRules
{
    internal static bool IsSupported(string type, bool isEnum = false) => isEnum || type is
        "System.String" or "System.Boolean" or "System.Guid" or "System.Byte" or "System.Int16" or
        "System.Int32" or "System.Int64" or "System.Single" or "System.Double" or "System.Decimal";

    internal static bool IsSupported(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        return IsSupported(underlying.FullName ?? "", underlying.IsEnum);
    }

    internal static bool AcceptsConstraint(string type, bool isEnum, string? constraint) => constraint is null ||
        isEnum || type is "System.Boolean" or "System.Byte" or "System.Int16" or "System.Int32" or "System.Int64";
}
