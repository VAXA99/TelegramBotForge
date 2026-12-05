using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TelegramBotForge.Results;

namespace TelegramBotForge.Notifications;

public static class NotificationBuilderExtensions
{
    /// <summary>Enables notification workers. Controllers are discovered once in the builder's controller assemblies.</summary>
    public static TelegramBotBuilder Notifications(this TelegramBotBuilder builder, Action<NotificationOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        var options = builder.Services.FirstOrDefault(service => service.ServiceType == typeof(NotificationOptions))?.ImplementationInstance as NotificationOptions;
        if (options is null)
        {
            options = new();
            builder.Services.AddSingleton(options);
            builder.Services.TryAddScoped<NotificationQueueContext>();
            builder.Services.AddSingleton(provider =>
            {
                Views.ViewRegistration.ValidateLifetimes(builder.Services);
                if (builder.Services.Any(service => service.ServiceType == typeof(NotificationQueueContext) && service.Lifetime != ServiceLifetime.Scoped))
                    throw new InvalidOperationException("NotificationQueueContext must be scoped to one notification claim.");
                var queuePayloads = builder.Services.Select(service => service.ServiceType)
                    .Where(type => type.IsConstructedGenericType && type.GetGenericTypeDefinition() == typeof(INotificationQueue<>))
                    .Select(type => type.GenericTypeArguments[0]);
                return NotificationRegistry.Build(builder.Assemblies, options,
                    provider.GetRequiredService<IServiceProviderIsService>(), queuePayloads);
            });
            builder.Services.AddHostedService<NotificationWorker>();
            builder.StartupChecks.Add((provider, actions) => { _ = provider.GetRequiredService<NotificationRegistry>(); });
        }
        configure(options);
        return builder;
    }
}

internal sealed record NotificationDescriptor(Type Controller, Type Payload, string PolicyName, NotificationPolicy Policy,
    MethodInfo Handle, ObjectFactory Factory);

internal sealed class NotificationRegistry(IReadOnlyList<INotificationProcessor> handlers)
{
    internal IReadOnlyList<INotificationProcessor> Handlers { get; } = handlers;

    internal static NotificationRegistry Build(IEnumerable<Assembly> assemblies, NotificationOptions options, IServiceProviderIsService services,
        IEnumerable<Type>? queuePayloads = null)
    {
        var policies = options.Snapshot();
        var errors = new List<string>();
        var handlers = new List<INotificationProcessor>();
        var payloads = new HashSet<Type>();
        foreach (var type in assemblies.Distinct().SelectMany(assembly => assembly.GetTypes()))
        {
            var notification = type.GetCustomAttribute<NotificationAttribute>();
            var deliveryPolicy = type.GetCustomAttribute<DeliveryPolicyAttribute>();
            if (type.IsAbstract || type == typeof(NotificationController)) continue;
            if (!typeof(NotificationController).IsAssignableFrom(type) && notification is null && deliveryPolicy is null) continue;
            if (!typeof(NotificationController).IsAssignableFrom(type) || notification is null || deliveryPolicy is null ||
                type.ContainsGenericParameters || !type.IsClass)
            {
                errors.Add($"{type.Name}: a concrete NotificationController requires [Notification] and [DeliveryPolicy].");
                continue;
            }
            var payload = notification.PayloadType;
            if (payload is null || payload == typeof(void) || payload.IsByRef || payload.IsPointer || payload.ContainsGenericParameters || payload.IsByRefLike)
            {
                errors.Add($"{type.Name}: invalid notification payload type.");
                continue;
            }
            if (!payloads.Add(payload)) errors.Add($"{payload.Name}: more than one notification handler is registered.");
            var methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
                .Where(method => method.Name == "Handle").ToArray();
            if (methods.Length != 1 || !methods[0].IsPublic || methods[0].IsStatic || methods[0].IsGenericMethodDefinition ||
                methods[0].ReturnType != typeof(Task<IBotResult>) ||
                !methods[0].GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(new[] { payload, typeof(CancellationToken) }))
            {
                errors.Add($"{type.Name}: define exactly one public Task<IBotResult?> Handle({payload.Name} notification, CancellationToken ct).");
                continue;
            }
            if (string.IsNullOrWhiteSpace(deliveryPolicy.Name) || !policies.TryGetValue(deliveryPolicy.Name, out var policy))
            {
                errors.Add($"{type.Name}: delivery policy '{deliveryPolicy.Name}' is not registered.");
                continue;
            }
            if (!services.IsService(typeof(INotificationQueue<>).MakeGenericType(payload)))
                errors.Add($"{type.Name}: register INotificationQueue<{payload.Name}> in DI.");
            var descriptor = new NotificationDescriptor(type, payload, deliveryPolicy.Name, policy, methods[0],
                ActivatorUtilities.CreateFactory(type, Type.EmptyTypes));
            handlers.Add((INotificationProcessor)Activator.CreateInstance(typeof(NotificationProcessor<>).MakeGenericType(payload), descriptor)!);
        }
        foreach (var payload in queuePayloads?.Distinct() ?? [])
            if (!payloads.Contains(payload)) errors.Add($"{payload.Name}: a registered notification queue requires exactly one notification handler.");
        if (errors.Count != 0) throw new InvalidOperationException("Notification configuration is invalid:" + Environment.NewLine + string.Join(Environment.NewLine, errors));
        return new(handlers);
    }
}
