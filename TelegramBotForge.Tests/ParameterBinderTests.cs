using Microsoft.Extensions.DependencyInjection;
using TelegramBotForge.Controllers;
using TelegramBotForge.Results;
using TelegramBotForge.Routing;
using TelegramBotForge.Testing;
using TelegramBotForge.Validation;

namespace TelegramBotForge.Tests;

public sealed record OwnedThing(int Id, long Owner);

public sealed class OwnedThingBinder(Counter counter) : IParameterBinder<OwnedThing>
{
    public ValueTask<ValidationCheck> BindAsync(BotContext context, IReadOnlyDictionary<string, object?> route, CancellationToken ct)
    {
        counter.Actions.Add("bind");
        var id = (int)route["id"]!;
        return ValueTask.FromResult(id == 13
            ? ValidationCheck.Failure("thing_not_yours")
            : ValidationCheck.Success(new OwnedThing(id, context.UserId ?? 0)));
    }
}

public sealed record TestPlan(string Name, int Price);

public sealed class TestPlanCheck(Counter counter) : IInputValidator<string>
{
    public ValueTask<ValidationCheck> ValidateAsync(string value, BotContext context, CancellationToken ct)
    {
        counter.Actions.Add("read plans");
        return ValueTask.FromResult(value == "gold" ? ValidationCheck.Success(new TestPlan("Gold", 50)) : ValidationCheck.Failure("plan_unknown"));
    }
}

public sealed class OwnedThingController(Counter counter) : BotController
{
    [Callback("thing:{id:int}")]
    public IBotResult Open(int id, OwnedThing thing)
    {
        counter.Actions.Add("open");
        return Reply($"Thing {thing.Id} of {thing.Owner}");
    }

    [Callback("plan:{code}")]
    public IBotResult Buy([ValidateWith(typeof(TestPlanCheck))] string code, [FromValidated] TestPlan plan) =>
        Reply($"{plan.Name} for {plan.Price}");
}

public sealed class ParameterBinderTests
{
    [Fact]
    public async Task A_binder_fills_the_parameter_from_the_route()
    {
        var counter = new Counter();
        await using var bot = TestBot.Create(services: s => s.Replace(counter));

        var result = await bot.PrivateChat(userId: 77).SendCallback("thing:5");

        Assert.Equal("Thing 5 of 77", result.LastScreen!.Text);
        Assert.Equal(["bind", "open"], counter.Actions);
    }

    [Fact]
    public async Task A_refusal_stops_the_action_and_reports_the_code()
    {
        var counter = new Counter();
        await using var bot = TestBot.Create(services: s => s.Replace(counter));

        var result = await bot.PrivateChat().SendCallback("thing:13");

        Assert.Equal("thing_not_yours", result.LastScreen!.Text);
        Assert.Equal(["bind"], counter.Actions);
    }

    [Fact]
    public async Task A_validator_hands_its_value_to_the_action()
    {
        var counter = new Counter();
        await using var bot = TestBot.Create(services: s =>
        {
            s.Replace(counter);
            s.AddScoped<TestPlanCheck>();
        });
        var user = bot.PrivateChat();

        Assert.Equal("Gold for 50", (await user.SendCallback("plan:gold")).LastScreen!.Text);
        Assert.Equal(["read plans"], counter.Actions);
        Assert.Equal("plan_unknown", (await user.SendCallback("plan:iron")).LastScreen!.Text);
    }

    [Fact]
    public void FromValidated_without_a_validator_fails_at_startup()
    {
        var errors = new List<string>();
        ActionFactory.Create(typeof(BrokenValidatedController<int>), typeof(BrokenValidatedController<int>).GetMethod("Buy")!,
            [], null, errors);
        Assert.Contains(errors, error => error.Contains("[FromValidated]"));
    }

    private sealed class BrokenValidatedController<T> : BotController
    {
        [Callback("broken:{code}")]
        public IBotResult Buy(string code, [FromValidated] TestPlan plan) => Reply(plan.Name);
    }
}
