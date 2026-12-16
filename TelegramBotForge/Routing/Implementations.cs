using System.Collections.Concurrent;
using System.Reflection;

namespace TelegramBotForge.Routing;

// Finds the class that implements a closed contract such as IParameterBinder<Device>, so it works without registration.
internal static class Implementations
{
    private static readonly ConcurrentDictionary<Assembly, Type[]> Classes = new();

    internal static Type? Find(Type contract, params Assembly[] assemblies)
    {
        var found = assemblies.Distinct().SelectMany(assembly => Classes.GetOrAdd(assembly, Load))
            .Where(contract.IsAssignableFrom).ToArray();
        return found.Length == 1 ? found[0] : null;
    }

    private static Type[] Load(Assembly assembly)
    {
        Type[] types;
        try { types = assembly.GetTypes(); }
        catch (ReflectionTypeLoadException exception) { types = exception.Types.OfType<Type>().ToArray(); }
        return types.Where(type => type is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false }).ToArray();
    }
}
