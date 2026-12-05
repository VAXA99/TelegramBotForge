using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using TelegramBotForge.Controllers;
using TelegramBotForge.Flows;
using TelegramBotForge.Logging;
using TelegramBotForge.Results;
using TelegramBotForge.Validation;

namespace TelegramBotForge.Routing;

/// <summary>
/// One filter of an action: an attribute instance, or a type created from DI for every update.
/// </summary>
internal sealed class FilterSource
{
    private readonly IBotActionFilter? _instance;
    private readonly ObjectFactory? _factory;
    private readonly Type? _type;

    private FilterSource(IBotActionFilter? instance, Type? type, string name)
    {
        _instance = instance;
        _type = type;
        _factory = type is null ? null : ActivatorUtilities.CreateFactory(type, Type.EmptyTypes);
        Name = name;
    }

    public string Name { get; }

    public static FilterSource FromType(Type type) => new(null, type, type.Name);

    /// <summary>
    /// The filters declared on a controller or an action, in their order.
    /// </summary>
    public static IEnumerable<FilterSource> From(MemberInfo member)
    {
        var attributes = member.GetCustomAttributes(inherit: true).OfType<Attribute>().ToList();
        return attributes
            .Select((attribute, index) => (attribute, index))
            .Select(entry => entry.attribute switch
            {
                BotFilterAttribute filter => (Order: filter.Order, entry.index, Source: new FilterSource(filter, null, filter.GetType().Name)),
                UseFilterAttribute use => (Order: use.Order, entry.index, Source: FromType(use.FilterType)),
                _ => (Order: 0, entry.index, Source: (FilterSource?)null)
            })
            .Where(entry => entry.Source is not null)
            .OrderBy(entry => entry.Order)
            .ThenBy(entry => entry.index)
            .Select(entry => entry.Source!);
    }

    /// <summary>
    /// A registered filter comes from DI with its lifetime; otherwise it is created for the update with its services.
    /// </summary>
    public IBotActionFilter Resolve(IServiceProvider services) =>
        _instance ?? (IBotActionFilter)(services.GetService(_type!) ?? _factory!(services, null));
}
