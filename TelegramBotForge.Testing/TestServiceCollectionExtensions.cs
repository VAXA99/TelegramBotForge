using Microsoft.Extensions.DependencyInjection;

namespace TelegramBotForge.Testing;

public static class TestServiceCollectionExtensions
{
    /// <summary>
    /// Removes every registration of <typeparamref name="TService"/> and registers <paramref name="instance"/> as a singleton.
    /// </summary>
    public static IServiceCollection Replace<TService>(this IServiceCollection services, TService instance) where TService : class
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(instance);
        if (instance is ServiceDescriptor)
            throw new ArgumentException("Pass the service instance; for a descriptor use ServiceCollectionDescriptorExtensions.Replace.", nameof(instance));
        for (var index = services.Count - 1; index >= 0; index--)
            if (services[index].ServiceType == typeof(TService) && !services[index].IsKeyedService)
                services.RemoveAt(index);
        services.AddSingleton(instance);
        return services;
    }
}
