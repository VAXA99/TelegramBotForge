using Microsoft.Extensions.DependencyInjection;
using TelegramBotForge.Views;

namespace TelegramBotForge;

/// <summary>Configures plain system texts using a service resolved only when that particular response is built.</summary>
public sealed class SystemMessageConfiguration<TService> where TService : class
{
    private readonly TelegramBotBuilder _builder;
    internal SystemMessageConfiguration(TelegramBotBuilder builder) => _builder = builder;
    public void Error(Func<TService, string?> text) => Set(typeof(ErrorView), text);
    public void UnknownCommand(Func<TService, string?> text) => Set(typeof(UnknownCommandView), text);
    public void RateLimit(Func<TService, string?> text) => Set(typeof(RateLimitView), text);
    public void PaymentDeclined(Func<TService, string?> text) => Set(typeof(PaymentDeclinedView), text);
    public void PaySupport(Func<TService, string?> text) => Set(typeof(PaySupportView), text);
    public void FlowExpired(Func<TService, string?> text) => Set(typeof(FlowExpiredView), text);

    private void Set(Type view, Func<TService, string?> text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _builder.SystemTexts[view] = provider => text(provider.GetRequiredService<TService>());
    }
}

public static class SystemMessageExtensions
{
    public static TelegramBotBuilder SystemMessages<TService>(this TelegramBotBuilder builder,
        Action<SystemMessageConfiguration<TService>> configure) where TService : class
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        configure(new(builder));
        return builder;
    }
}
