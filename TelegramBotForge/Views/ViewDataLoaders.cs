using System.Reflection;
using Microsoft.Extensions.DependencyInjection;

namespace TelegramBotForge.Views;

public interface IViewDataLoader<T>
{
    /// <summary>Loads the value once per update, before an action marked with [Needs&lt;T&gt;] runs.</summary>
    Task<T> LoadAsync(BotContext context, CancellationToken ct);
}

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public abstract class NeedsAttribute : Attribute
{
    private protected NeedsAttribute(Type dataType) => DataType = dataType;

    /// <summary>Gets the type of ViewData the action needs.</summary>
    public Type DataType { get; }
}

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class NeedsAttribute<T> : NeedsAttribute
{
    /// <summary>Loads T into ViewData with its IViewDataLoader&lt;T&gt; before the action runs, unless the update already has it.</summary>
    public NeedsAttribute() : base(typeof(T))
    {
    }
}

internal sealed record NeededData(Type Type, Type? Implementation);

internal static class ViewDataLoading
{
    private static readonly MethodInfo LoadMethod = typeof(ViewDataLoading).GetMethod(nameof(LoadOne), BindingFlags.NonPublic | BindingFlags.Static)!;

    internal static NeededData[] For(Type controller, MethodInfo method) =>
        method.GetCustomAttributes<NeedsAttribute>(true)
            .Concat(controller.GetCustomAttributes<NeedsAttribute>(true))
            .Select(attribute => attribute.DataType).Distinct()
            .Select(type => new NeededData(type, Routing.Implementations.Find(LoaderOf(type), controller.Assembly, type.Assembly)))
            .ToArray();

    internal static Type LoaderOf(Type data) => typeof(IViewDataLoader<>).MakeGenericType(data);

    internal static async Task LoadAsync(BotContext context, NeededData[] needs)
    {
        if (needs.Length == 0) return;
        var data = context.Services.GetRequiredService<ViewData>();
        var pending = needs.Where(need => !data.Has(need.Type))
            .Select(need => (Task<Action>)LoadMethod.MakeGenericMethod(need.Type).Invoke(null, [context, data, need.Implementation])!)
            .ToArray();
        // Loaders run in parallel; ViewData is filled afterwards, one value at a time.
        foreach (var set in await Task.WhenAll(pending))
            set();
    }

    private static async Task<Action> LoadOne<T>(BotContext context, ViewData data, Type? implementation)
    {
        var loader = context.Services.GetService<IViewDataLoader<T>>()
            ?? (implementation is null ? null : (IViewDataLoader<T>)ActivatorUtilities.CreateInstance(context.Services, implementation))
            ?? throw new InvalidOperationException($"[Needs<{typeof(T).Name}>] needs a registered IViewDataLoader<{typeof(T).Name}>.");
        var value = await loader.LoadAsync(context, context.CancellationToken);
        return () =>
        {
            if (!data.Has<T>()) data.Set(value);
        };
    }
}
