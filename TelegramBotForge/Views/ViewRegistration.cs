using System.Reflection;
using Microsoft.Extensions.DependencyInjection;

namespace TelegramBotForge.Views;

/// <summary>
/// Marks an ordinary class for discovery and configures a view's defaults. View subclasses are discovered without it;
/// their default lifetime is scoped and their default mode is standard.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class ViewAttribute : Attribute
{
    /// <summary>
    /// Gets or sets the lifetime in the DI container. The default is <see cref="ServiceLifetime.Scoped"/>, one instance per update,
    /// which is always safe. View subclasses cannot be singletons; only independent annotated factories may use that lifetime.
    /// </summary>
    public ServiceLifetime Lifetime { get; set; } = ServiceLifetime.Scoped;

    /// <summary>
    /// Gets or sets a value indicating whether the view sends a Telegram rich message:
    /// its buttons and structured photo/video media are embedded in the content. Rich messages cannot have
    /// buttons under the input field. Method annotations override this default.
    /// </summary>
    public bool Rich { get; set; }
}

/// <summary>
/// Finds views in an assembly and registers them.
/// </summary>
internal static class ViewRegistration
{
    public static void AddViews(IServiceCollection services, Assembly assembly)
    {
        foreach (var type in assembly.GetTypes())
        {
            var attribute = type.GetCustomAttribute<ViewAttribute>();
            var isView = typeof(View).IsAssignableFrom(type);

            if ((!isView && attribute is null) || !type.IsClass || type.IsAbstract || type.IsGenericTypeDefinition)
                continue;

            ViewMetadata.Validate(type);
            var lifetime = attribute?.Lifetime ?? ServiceLifetime.Scoped;
            if (isView && lifetime == ServiceLifetime.Singleton)
                throw new InvalidOperationException($"View {type.Name} uses operation-scoped Context and ViewData and cannot be a singleton.");
            services.Add(new ServiceDescriptor(type, provider => Create(provider, type), lifetime));
        }
    }

    internal static object Create(IServiceProvider provider, Type type)
    {
        var instance = ActivatorUtilities.CreateInstance(provider, type);
        if (instance is View view)
            view.Initialize(provider.GetRequiredService<Hosting.BotContextScope>(), provider.GetRequiredService<ViewData>(), provider.GetRequiredService<ViewDefaults>());
        return instance;
    }

    internal static void ValidateLifetimes(IServiceCollection services)
    {
        if (services.Any(service => service.ServiceType == typeof(ViewData) && service.Lifetime != ServiceLifetime.Scoped))
            throw new InvalidOperationException("ViewData must be scoped: one container per bot operation.");
        var singleton = services.FirstOrDefault(service => service.Lifetime == ServiceLifetime.Singleton &&
            (typeof(View).IsAssignableFrom(service.ServiceType) || !service.IsKeyedService &&
                (service.ImplementationType is { } implementation && typeof(View).IsAssignableFrom(implementation) || service.ImplementationInstance is View)));
        if (singleton is not null)
            throw new InvalidOperationException($"View registration {singleton.ServiceType.Name} cannot be singleton: Context and ViewData belong to one bot operation.");
    }
}
