using TelegramBotForge.Controllers;
using TelegramBotForge.Results;
using TelegramBotForge.Testing;
using TelegramBotForge.Views;

namespace TelegramBotForge.Tests;

public sealed record LoadedAccount(string Name);

public sealed class LoadedAccountLoader(Counter counter) : IViewDataLoader<LoadedAccount>
{
    public async Task<LoadedAccount> LoadAsync(BotContext context, CancellationToken ct)
    {
        await Task.Yield();
        counter.Actions.Add("load account");
        return new LoadedAccount($"user {context.UserId}");
    }
}

public sealed class LoadedHeaderView : View
{
    public Message Header() => Message().Heading(ViewData.Get<LoadedAccount>().Name);
}

public sealed class LoadedBodyView : View
{
    public Message Body() => Message().Paragraph("Hello, " + ViewData.Get<LoadedAccount>().Name);
}

[Needs<LoadedAccount>]
public sealed class LoadedAccountController(LoadedHeaderView header, LoadedBodyView body) : BotController
{
    [Command("loaded_two")]
    public IBotResult Two()
    {
        _ = header.Header();
        return Reply(body.Body());
    }

    [Command("loaded_own")]
    public IBotResult Own()
    {
        ViewData.Set(new LoadedAccount("set by the action"));
        return Reply(body.Body());
    }
}

public sealed class ViewDataLoaderTests
{
    [Fact]
    public async Task Two_views_of_one_update_share_one_load()
    {
        var counter = new Counter();
        await using var bot = TestBot.Create(services: s => s.Replace(counter));
        var user = bot.PrivateChat(userId: 42);

        var result = await user.SendText("/loaded_two");

        Assert.Equal("Hello, user 42", result.LastScreen!.Text);
        Assert.Equal(["load account"], counter.Actions);
    }

    [Fact]
    public async Task Data_set_by_the_action_wins()
    {
        var counter = new Counter();
        await using var bot = TestBot.Create(services: s => s.Replace(counter));

        var result = await bot.PrivateChat().SendText("/loaded_own");

        Assert.Equal("Hello, set by the action", result.LastScreen!.Text);
    }

    [Fact]
    public async Task A_registered_loader_replaces_the_found_one()
    {
        var counter = new Counter();
        await using var bot = TestBot.Create(services: s =>
        {
            s.Replace(counter);
            s.Replace<IViewDataLoader<LoadedAccount>>(new FixedAccountLoader<int>());
        });

        var result = await bot.PrivateChat().SendText("/loaded_two");

        Assert.Equal("Hello, fixed", result.LastScreen!.Text);
        Assert.Empty(counter.Actions);
    }

    // Generic, so the assembly scan does not find a second loader.
    private sealed class FixedAccountLoader<T> : IViewDataLoader<LoadedAccount>
    {
        public Task<LoadedAccount> LoadAsync(BotContext context, CancellationToken ct) => Task.FromResult(new LoadedAccount("fixed"));
    }
}
