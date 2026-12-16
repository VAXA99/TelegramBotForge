using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TelegramBotForge.Payments;
using TelegramBotForge.Testing;

namespace TelegramBotForge.Tests;

public sealed class CreateFromTests
{
    private static void ConfigureProductionBot(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IAdminList>(new AdminList(long.Parse(configuration["Admins:First"] ?? "0")));
        services.AddSingleton<PaymentLog>();
        services.AddSingleton<Counter>();
        services.AddTelegramBot(configuration)
            .AddStars(stars => stars.Product("premium", "Premium", "30 days of Premium", price: 50).Product("pro", "Pro", "90 days of Pro", price: 100));
    }

    [Fact]
    public async Task Runs_the_production_registration_with_full_configuration_keys()
    {
        await using var bot = BotTestHost.CreateFrom(ConfigureProductionBot,
            configuration: new Dictionary<string, string?> { ["Admins:First"] = "7" });

        Assert.Equal("Hello!", (await bot.PrivateChat().SendText("/start")).Text);
        Assert.Equal("ALL GOOD", (await bot.PrivateChat(userId: 7).SendText("/stats")).Text);
        Assert.Equal("Admins only.", (await bot.PrivateChat(userId: 8).SendText("/stats")).Text);
    }

    [Fact]
    public async Task Replaces_external_dependencies_after_the_registration()
    {
        await using var bot = BotTestHost.CreateFrom(ConfigureProductionBot,
            services => services.Replace<IAdminList>(new AdminList(9)));

        Assert.Equal("ALL GOOD", (await bot.PrivateChat(userId: 9).SendText("/stats")).Text);
        Assert.Single(bot.Services.GetServices<IAdminList>());
    }

    [Fact]
    public void Registration_without_AddTelegramBot_is_reported()
    {
        var error = Assert.Throws<InvalidOperationException>(() => BotTestHost.CreateFrom((services, _) => services.AddSingleton<Counter>()));
        Assert.Contains("AddTelegramBot", error.Message);
    }

    [Fact]
    public void Replace_removes_every_registration_of_the_service()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAdminList>(new AdminList(1));
        services.AddScoped<IAdminList>(_ => new AdminList(2));
        var fake = new AdminList(3);

        services.Replace<IAdminList>(fake);

        Assert.Same(fake, Assert.Single(services).ImplementationInstance);
        Assert.Throws<ArgumentException>(() => services.Replace<ServiceDescriptor>(ServiceDescriptor.Singleton(fake)));
    }
}
