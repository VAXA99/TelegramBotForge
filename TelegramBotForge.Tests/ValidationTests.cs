using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Telegram.Bot.Requests;
using Telegram.Bot.Types;
using TelegramBotForge.Controllers;
using TelegramBotForge.Flows;
using TelegramBotForge.Hosting;
using TelegramBotForge.Interactions;
using TelegramBotForge.Middleware;
using TelegramBotForge.Results;
using TelegramBotForge.Routing;
using TelegramBotForge.Testing;
using TelegramBotForge.Validation;
using TelegramBotForge.Views;
using Message = TelegramBotForge.Views.Message;

namespace TelegramBotForge.Tests;

public sealed class ValidationProbe
{
    public ConcurrentQueue<(string Stage, BotContext Context, ValidationResult Result)> Entries { get; } = new();
    public ConcurrentQueue<CultureInfo> Cultures { get; } = new();
    public void Record(string stage, BotContext context) => Entries.Enqueue((stage, context, context.Validation));
}

public sealed class ValidationProbeMiddleware(ValidationProbe probe) : IBotMiddleware
{
    public Task<IBotResult?> InvokeAsync(BotContext context, BotNext next, CancellationToken ct)
    {
        probe.Record("before", context);
        if (context.CallbackData == "validation_plan:1")
            context.SetValidationResult([("age.minimum", new object?[] { 18 })]);
        else if (context.CallbackData == "validation_plan:2")
            context.SetValidationResult([]);
        probe.Record("after", context);
        return next(context, ct);
    }
}

public sealed class ValidationProbeFormatter(BotContext context, ValidationProbe probe) : IBotValidationMessageFormatter
{
    public string Format(string code, IReadOnlyList<object?> arguments, CultureInfo culture)
    {
        Assert.Same(context.Culture, culture);
        Assert.Equal("age.minimum", code);
        Assert.Equal(18, Assert.Single(arguments));
        probe.Cultures.Enqueue(culture);
        return culture.Name == "ru" ? "Минимальный возраст: 18" : "Minimum age: 18";
    }
}

[View]
public sealed class ValidationProbeView(ValidationProbe probe)
{
    public async Task<IBotResult?> PlanAsync(BotContext context, long planId, CancellationToken ct)
    {
        await Task.Yield();
        ct.ThrowIfCancellationRequested();
        Assert.InRange(planId, 0, 2);
        Assert.Same(context, context.Services.GetRequiredService<BotContext>());
        probe.Record("view", context);
        return new DeliverMessage(BuildAge(context));
    }

    public Message BuildAge(BotContext context) => Message.Create<ValidationProbeView>()
        .Heading("Возраст")
        .Paragraph("Сколько вам лет?")
        .ValidationErrors(context.Validation);
}

public sealed class ValidationProbeController(ValidationProbeView view, ValidationProbe probe) : BotController
{
    [Callback("validation_plan:{planId:long}")]
    public Task<IBotResult?> Plan(BotContext context, CancellationToken ct, long planId)
    {
        Assert.Same(Context, context);
        probe.Record("controller", context);
        return view.PlanAsync(context, planId, ct);
    }
}

public sealed class MinimumAgeCheckAttribute(int minimum) : BotFilterAttribute
{
    public override Task<IBotResult?> OnActionAsync(BotActionContext action, BotActionNext next, CancellationToken ct)
    {
        if (int.TryParse(action.Context.Text, out var age) && age >= minimum)
            return next();

        return Task.FromResult<IBotResult?>(new SendText("Enter a valid age."));
    }
}

public enum AnnotationSignupState { Age }

public sealed class AnnotationValidationController : BotController
{
    [Command("annotation_signup")]
    public IBotResult Start() => EnterState(AnnotationSignupState.Age, "Enter your age.");

    [State(AnnotationSignupState.Age), Text, MinimumAgeCheck(18)]
    public IBotResult Accept(string text) => ExitState("Age accepted.");
}

public sealed class DeclarativeValidationProbe
{
    public List<int> Checked { get; } = [];
    public List<int> SecondChecked { get; } = [];
    public List<long> PlansChecked { get; } = [];
    public List<long> PlansSaved { get; } = [];
    public List<int> Saved { get; } = [];
    public List<string> Stages { get; } = [];
    public ValidationResult? Snapshot { get; set; }
    public ValidationResult? HookSnapshot { get; set; }
    public bool Throw { get; set; }
    public decimal Amount { get; set; }
    public int? NullableAge { get; set; }
    public string? RawInput { get; set; }
    public List<int?> NullableChecked { get; } = [];
    public ConcurrentQueue<BotContext> ValidationContexts { get; } = new();
    public BotContext? ViewContext { get; set; }
    public bool ViewHadActionData { get; set; }
    public bool WaitForCancellation { get; set; }
    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public CountingInputCulture InputCulture { get; } = new();
    public int Disposed;
}

public sealed class CountingInputCulture() : CultureInfo("en-US")
{
    public int NumberFormatRequests { get; private set; }

    public override object? GetFormat(Type? formatType)
    {
        if (formatType == typeof(NumberFormatInfo)) NumberFormatRequests++;
        return base.GetFormat(formatType);
    }
}

public sealed class CountingInputCultureFilter : BotFilterAttribute
{
    public override Task<IBotResult?> OnActionAsync(BotActionContext action, BotActionNext next, CancellationToken ct)
    {
        action.Context.Culture = action.Context.Services.GetRequiredService<DeclarativeValidationProbe>().InputCulture;
        return next();
    }
}

public sealed class DeclarativeAgeValidator(DeclarativeValidationProbe probe) : IInputValidator<int>, IAsyncDisposable
{
    public async ValueTask<ValidationCheck> ValidateAsync(int age, BotContext context, CancellationToken ct)
    {
        await Task.Yield();
        ct.ThrowIfCancellationRequested();
        lock (probe.Checked) probe.Checked.Add(age);
        probe.ValidationContexts.Enqueue(context);
        if (probe.WaitForCancellation)
        {
            probe.Entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
        }
        if (probe.Throw) throw new InvalidOperationException("validator failed");
        return age is >= 18 and <= 120 ? ValidationCheck.Success() : ValidationCheck.Failure("age.range", 18, 120);
    }

    public ValueTask DisposeAsync() { Interlocked.Increment(ref probe.Disposed); return ValueTask.CompletedTask; }
}

public sealed class DeclarativeSecondValidator(DeclarativeValidationProbe probe) : IInputValidator<int>
{
    public ValueTask<ValidationCheck> ValidateAsync(int value, BotContext context, CancellationToken ct)
    {
        probe.Stages.Add("second");
        probe.SecondChecked.Add(value);
        return ValueTask.FromResult(ValidationCheck.Failure("second.error"));
    }
}

public sealed class DeclarativeNullableValidator(DeclarativeValidationProbe probe) : IInputValidator<int?>
{
    public ValueTask<ValidationCheck> ValidateAsync(int? value, BotContext context, CancellationToken ct)
    {
        probe.NullableChecked.Add(value);
        return ValueTask.FromResult(value is null or >= 18
            ? ValidationCheck.Success()
            : ValidationCheck.Failure("age.optional"));
    }
}

public sealed class DeclarativePlanValidator(DeclarativeValidationProbe probe) : IInputValidator<long>
{
    public ValueTask<ValidationCheck> ValidateAsync(long value, BotContext context, CancellationToken ct)
    {
        probe.PlansChecked.Add(value);
        return ValueTask.FromResult(value >= 3_000_000_000L
            ? ValidationCheck.Success()
            : ValidationCheck.Failure("plan.unavailable"));
    }
}

public sealed class DeclarativeRecordingFilter : BotFilterAttribute
{
    public override async Task<IBotResult?> OnActionAsync(BotActionContext action, BotActionNext next, CancellationToken ct)
    {
        var probe = action.Context.Services.GetRequiredService<DeclarativeValidationProbe>();
        probe.Stages.Add("before:" + action.Context.Validation.Status);
        var result = await next();
        probe.Stages.Add("after:" + action.Context.Validation.Status);
        return result;
    }
}

public sealed class DeclarativeFormatter : IBotValidationMessageFormatter
{
    public string Format(string code, IReadOnlyList<object?> arguments, CultureInfo culture) =>
        code == "html.error" ? "<b>unsafe & text</b>" : $"{culture.Name}:{code}:{string.Join(',', arguments)}";
}

public sealed class DeclarativeMarkupValidator : IInputValidator<int>
{
    public ValueTask<ValidationCheck> ValidateAsync(int value, BotContext context, CancellationToken ct) =>
        ValueTask.FromResult(ValidationCheck.Failure("html.error"));
}

public sealed class DeclarativeAgeView(DeclarativeValidationProbe probe) : View
{
    public Message Prompt()
    {
        probe.ViewContext = Context;
        probe.ViewHadActionData = ViewData.TryGet<string>("action", out _);
        return Message().Heading("Age").Paragraph(ViewData.Get<string>("middleware"))
            .ValidationErrors(Context.Validation);
    }
    public async Task<Message> AsyncPrompt() { await Task.Yield(); return Message().Heading("Async").ValidationErrors(Context.Validation); }
    public ValueTask<Message> ValuePrompt() => ValueTask.FromResult(Message().Heading("Value").ValidationErrors(Context.Validation));
}

[View]
public sealed class DeclarativeAttributedView(BotContext context, ViewData data, DeclarativeValidationProbe probe)
{
    public Message Prompt()
    {
        probe.ViewContext = context;
        return Message.Create<DeclarativeAttributedView>().Heading("Attributed view")
            .Paragraph(data.Get<string>("middleware")).ValidationErrors(context.Validation);
    }
}

public enum DeclarativeState { Explicit, Automatic, Async, Value, Decimal, Nullable, Alert, Attributed, Raw, Counted }
public enum DeclarativeInteraction { Card }

public sealed class DeclarativeValidationMiddleware(ViewData data) : IBotMiddleware
{
    public Task<IBotResult?> InvokeAsync(BotContext context, BotNext next, CancellationToken ct)
    {
        data.Set("middleware", "prepared by middleware");
        return next(context, ct);
    }
}

public sealed class DeclarativeValidationController(DeclarativeValidationProbe probe) : BotController
{
    [Command("declarative_explicit")]
    public IBotResult Explicit() => EnterState(DeclarativeState.Explicit, "Age?");

    [State(DeclarativeState.Explicit), Text]
    [ValidateWith(typeof(DeclarativeAgeValidator))]
    [OnValidationFailure(typeof(DeclarativeAgeView), nameof(DeclarativeAgeView.Prompt))]
    public IBotResult Save([FromInput] int age)
    {
        ViewData.Set("action", "prepared by action");
        probe.Saved.Add(age);
        probe.Snapshot = Context.Validation;
        return ExitState("Saved");
    }

    [Command("declarative_automatic")]
    public IBotResult Automatic() => EnterState(DeclarativeState.Automatic, "Age?");

    [State(DeclarativeState.Automatic), Text]
    public IBotResult Auto([ValidateWith(typeof(DeclarativeAgeValidator))] int age, BotContext context,
        CancellationToken ct, DeclarativeAgeView view)
    {
        Assert.Same(Context, context);
        Assert.Equal(Context.CancellationToken, ct);
        Assert.NotNull(view);
        probe.Saved.Add(age);
        return ExitState("Saved automatically");
    }

    [Command("declarative_async")]
    public IBotResult Async() => EnterState(DeclarativeState.Async, "Age?");

    [State(DeclarativeState.Async), Text]
    [ValidateWith(typeof(DeclarativeAgeValidator))]
    [OnValidationFailure(typeof(DeclarativeAgeView), nameof(DeclarativeAgeView.AsyncPrompt))]
    public IBotResult AsyncInput(int age) => ExitState("Saved");

    [Command("declarative_value")]
    public IBotResult Value() => EnterState(DeclarativeState.Value, "Age?");

    [State(DeclarativeState.Value), Text]
    [ValidateWith(typeof(DeclarativeAgeValidator))]
    [OnValidationFailure(typeof(DeclarativeAgeView), nameof(DeclarativeAgeView.ValuePrompt))]
    public IBotResult ValueInput(int age) => ExitState("Saved");

    [Command("declarative_attributed")]
    public IBotResult Attributed() => EnterState(DeclarativeState.Attributed, "Age?");

    [State(DeclarativeState.Attributed), Text, ValidateWith(typeof(DeclarativeAgeValidator))]
    [OnValidationFailure(typeof(DeclarativeAttributedView), nameof(DeclarativeAttributedView.Prompt))]
    public IBotResult AttributedInput(int age) => ExitState("Saved");

    [Command("declarative_decimal")]
    public IBotResult Decimal() => EnterState(DeclarativeState.Decimal, "Amount?");

    [State(DeclarativeState.Decimal), Text]
    public IBotResult DecimalInput([FromInput] decimal amount) { probe.Amount = amount; return ExitState("Amount saved"); }

    [Command("declarative_nullable")]
    public IBotResult Nullable() => EnterState(DeclarativeState.Nullable, "Optional age?");

    [State(DeclarativeState.Nullable), Text, ValidateWith(typeof(DeclarativeNullableValidator))]
    public IBotResult NullableInput([FromInput] int? age) { probe.NullableAge = age; return ExitState("Optional saved"); }

    [Command("declarative_raw")]
    public IBotResult Raw() => EnterState(DeclarativeState.Raw, "Text?");

    [State(DeclarativeState.Raw), Text]
    public IBotResult RawInput([FromInput] string args)
    {
        probe.RawInput = args;
        probe.Snapshot = Context.Validation;
        return ExitState("Text saved");
    }

    [Command("declarative_counted")]
    public IBotResult Counted() => EnterState(DeclarativeState.Counted, "Age?");

    [State(DeclarativeState.Counted), Text, CountingInputCultureFilter]
    [ValidateWith(typeof(DeclarativeAgeValidator))]
    public IBotResult CountedInput([FromInput] int age)
    {
        probe.Saved.Add(age);
        return ExitState("Counted age saved");
    }

    [Command("declarative_alert_text")]
    public IBotResult AlertText() => EnterState(DeclarativeState.Alert, "Age?");

    [State(DeclarativeState.Alert), Text, ValidateWith(typeof(DeclarativeAgeValidator))]
    [OnValidationFailure(ValidationFeedback.Alert)]
    public IBotResult AlertTextInput(int age) => ExitState("Saved");

    [Callback("declarative:alert:{age:int}")]
    [ValidateWith(typeof(DeclarativeAgeValidator))]
    [OnValidationFailure(ValidationFeedback.Alert)]
    public IBotResult Alert(int age) { probe.Saved.Add(age); return Answer("ok"); }

    [Callback("declarative:ordered:{age:int}")]
    [ValidateWith(typeof(DeclarativeSecondValidator), Order = 2)]
    [ValidateWith(typeof(DeclarativeAgeValidator), Order = 1)]
    public IBotResult Ordered(int age) { probe.Saved.Add(age); return Answer("ok"); }

    [RequireInteraction(DeclarativeInteraction.Card), Callback("declarative:protected:{age:int}")]
    [ValidateWith(typeof(DeclarativeAgeValidator))]
    public IBotResult Protected(int age) { probe.Saved.Add(age); return Answer("ok"); }

    [Callback("declarative:unsafe:{age:int}"), ValidateWith(typeof(DeclarativeMarkupValidator))]
    public IBotResult Unsafe(int age) { probe.Saved.Add(age); return Answer("ok"); }

    [Callback("declarative:plan:{planId:long}"), ValidateWith(typeof(DeclarativePlanValidator))]
    public IBotResult Plan(long planId) { probe.PlansSaved.Add(planId); return Reply("Plan saved"); }

    [Callback("declarative:from-input"), OnValidationFailure(ValidationFeedback.Alert)]
    public IBotResult CallbackInput([FromInput] string value) => Answer(value);

    [Callback("declarative:parameters:{first:int}:{second:int}")]
    public IBotResult Parameters(
        [ValidateWith(typeof(DeclarativeAgeValidator), Order = 1)] int first,
        [ValidateWith(typeof(DeclarativeSecondValidator), Order = 2)] int second) => Answer("unexpected");

    [Callback("declarative:filtered:{age:int}"), DeclarativeRecordingFilter]
    [ValidateWith(typeof(DeclarativeAgeValidator))]
    public IBotResult Filtered(int age) => Answer("ok");
}

[Flow("declarative_validation", typeof(DeclarativeFlowStep), Start = DeclarativeFlowStep.Age)]
public sealed class DeclarativeFlowController(DeclarativeValidationProbe probe) : FlowController
{
    [Command("declarative_flow")]
    public Task<IBotResult?> Open(BotContext context, CancellationToken ct) => Started(context, ct);

    [Command("declarative_edit")]
    public IBotResult EditField([FromServices] DeclarativeFlowView view) => Reply(view.Summary());

    [Text, Step(DeclarativeFlowStep.Age, Next = DeclarativeFlowStep.Done)]
    [ValidateWith(typeof(DeclarativeAgeValidator))]
    [OnValidationFailure(ValidationFeedback.CurrentScreen)]
    public void Age([FromInput] int age) { probe.Saved.Add(age); probe.Snapshot = Context.Validation; }

    [OnNext, Step(DeclarativeFlowStep.Age)]
    public void Next()
    {
        probe.HookSnapshot = Context.Validation;
        probe.Stages.Add("next");
    }

    [OnEdited(DeclarativeFlowStep.Age)]
    public IBotResult Edited()
    {
        probe.HookSnapshot = Context.Validation;
        probe.Stages.Add("edited");
        return Reply("edited");
    }

    [Text, Step(DeclarativeFlowStep.Done, Previous = DeclarativeFlowStep.Age, Complete = true)]
    public void Done(string text) { }

    public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct)
    {
        probe.Stages.Add("completed");
        return Task.FromResult<IBotResult?>(Reply("complete"));
    }
}

public enum DeclarativeFlowStep { Age, Done }

public sealed class DeclarativeFlowView : View
{
    [StepScreen(DeclarativeFlowStep.Age)]
    public Message Age() => Message().Heading("Flow age").ValidationErrors(Context.Validation)
        .Row(FlowButtons.Next("Next"));

    [StepScreen(DeclarativeFlowStep.Done)]
    public Message Done() => Message().Heading("Done");

    public Message Summary() => Message().Paragraph("Summary").Row(FlowButtons.Edit("Edit age", DeclarativeFlowStep.Age));
}

public abstract class AmbiguousInputController : BotController
{
    [Text] public IBotResult Handle(int first, int second) => Reply("unused");
}

public abstract class ConflictingInputController : BotController
{
    [Text] public IBotResult Handle([FromInput, FromServices] int age) => Reply("unused");
}

public abstract class UnsupportedInputController : BotController
{
    [Text] public IBotResult Handle([FromInput] DateTime value) => Reply("unused");
}

public abstract class ConflictingCallbackInputController : BotController
{
    [Callback("invalid:{age:int}")] public IBotResult Handle([FromInput] int age) => Reply("unused");
}

public abstract class IncompatibleValidatorController : BotController
{
    [Callback("invalid:{value}")]
    public IBotResult Handle([ValidateWith(typeof(DeclarativeAgeValidator))] string value) => Reply("unused");
}

public abstract class IncompatibleMethodValidatorController : BotController
{
    [Callback("invalid:{value}"), ValidateWith(typeof(DeclarativeAgeValidator))]
    public IBotResult Handle(string value) => Reply("unused");
}

public abstract class AmbiguousValidatorController : BotController
{
    [Callback("invalid:{first:int}:{second:int}"), ValidateWith(typeof(DeclarativeAgeValidator))]
    public IBotResult Handle(int first, int second) => Reply("unused");
}

public abstract class DuplicateOrderController : BotController
{
    [Callback("invalid:{age:int}"), ValidateWith(typeof(DeclarativeAgeValidator)), ValidateWith(typeof(DeclarativeSecondValidator))]
    public IBotResult Handle(int age) => Reply("unused");
}

public abstract class InvalidScreenController : BotController
{
    [Callback("invalid:{age:int}"), ValidateWith(typeof(DeclarativeAgeValidator))]
    [OnValidationFailure(typeof(DeclarativeAgeView), "Missing")]
    public IBotResult Handle(int age) => Reply("unused");
}

public abstract class InvalidCurrentScreenController : BotController
{
    [Callback("invalid:{age:int}"), ValidateWith(typeof(DeclarativeAgeValidator))]
    [OnValidationFailure(ValidationFeedback.CurrentScreen)]
    public IBotResult Handle(int age) => Reply("unused");
}

public abstract class InvalidValidatorController : BotController
{
    [Callback("invalid:{age:int}"), ValidateWith(typeof(string))]
    public IBotResult Handle(int age) => Reply("unused");
}

public sealed class ValidationTests
{
    private static BotTestHost CreateDeclarative(DeclarativeValidationProbe probe) => TestBot.Create(
        services: services =>
        {
            services.AddSingleton(probe);
            services.AddScoped<DeclarativeAgeValidator>();
            services.AddScoped<DeclarativeSecondValidator>();
            services.AddScoped<DeclarativeNullableValidator>();
            services.AddScoped<DeclarativePlanValidator>();
            services.AddScoped<DeclarativeMarkupValidator>();
            services.AddScoped<IBotValidationMessageFormatter, DeclarativeFormatter>();
        },
        bot: builder => builder.UseLocalization().UseMiddleware<DeclarativeValidationMiddleware>());

    [Fact]
    public async Task Explicit_input_is_converted_once_validated_and_delivered_to_action()
    {
        var probe = new DeclarativeValidationProbe();
        await using var bot = CreateDeclarative(probe);
        var user = bot.PrivateChat();
        await user.SendText("/declarative_explicit");
        var required = await user.SendText(" ");
        Assert.Contains("en:Validation.Required:", required.Text);
        var invalidFormat = await user.SendText("not a number");
        Assert.Contains("en:Validation.InvalidFormat:", invalidFormat.Text);
        Assert.DoesNotContain("not a number", invalidFormat.Text);
        Assert.Empty(probe.Checked);
        Assert.Empty(probe.Saved);
        Assert.NotNull(await user.GetState());
        var rejected = await user.SendText("17");
        Assert.Contains("en:age.range:18,120", rejected.Text);
        Assert.Contains("prepared by middleware", rejected.Text);
        Assert.Same(probe.ValidationContexts.Last(), probe.ViewContext);
        Assert.Equal([17], probe.Checked);
        Assert.Empty(probe.Saved);
        Assert.NotNull(await user.GetState());
        Assert.Equal("Saved", (await user.SendText("18")).Text);
        Assert.Equal([17, 18], probe.Checked);
        Assert.Equal([18], probe.Saved);
        Assert.Equal(ValidationStatus.Valid, probe.Snapshot!.Status);
        Assert.Null(await user.GetState());
    }

    [Fact]
    public async Task Automatic_text_input_and_parameter_annotation_validate_before_action()
    {
        var probe = new DeclarativeValidationProbe();
        await using var bot = CreateDeclarative(probe);
        var user = bot.PrivateChat();
        await user.SendText("/declarative_automatic");
        Assert.Contains("en:age.range", (await user.SendText("12")).Text);
        Assert.Empty(probe.Saved);
        Assert.Equal("Saved automatically", (await user.SendText("35")).Text);
        Assert.Equal([12, 35], probe.Checked);
        Assert.Equal([35], probe.Saved);
    }

    [Theory]
    [InlineData("/declarative_async", "Async")]
    [InlineData("/declarative_value", "Value")]
    public async Task Async_error_views_render_current_validation(string command, string heading)
    {
        await using var bot = CreateDeclarative(new DeclarativeValidationProbe());
        var user = bot.PrivateChat();
        await user.SendText(command);
        var result = await user.SendText("15");
        Assert.Contains(heading, result.Text);
        Assert.Contains("en:age.range", result.Text);
    }

    [Fact]
    public async Task Attributed_view_uses_the_current_operation_context_and_view_data()
    {
        var probe = new DeclarativeValidationProbe();
        await using var bot = CreateDeclarative(probe);
        var user = bot.PrivateChat();
        await user.SendText("/declarative_attributed");
        var result = await user.SendText("15");
        Assert.Contains("Attributed view", result.Text);
        Assert.Contains("prepared by middleware", result.Text);
        Assert.Contains("age.range", result.Text);
        Assert.Same(probe.ValidationContexts.Last(), probe.ViewContext);
        Assert.Empty(probe.Saved);
    }

    [Fact]
    public async Task Long_callback_parameters_are_bound_and_validated_without_from_input()
    {
        var probe = new DeclarativeValidationProbe();
        await using var bot = CreateDeclarative(probe);
        var user = bot.PrivateChat();
        var failure = await user.SendCallback("declarative:plan:42");
        Assert.Contains("plan.unavailable", failure.Text);
        Assert.Empty(probe.PlansSaved);
        var success = await user.SendCallback("declarative:plan:3000000000");
        Assert.Equal("Plan saved", success.Text);
        Assert.Equal([42L, 3_000_000_000L], probe.PlansChecked);
        Assert.Equal([3_000_000_000L], probe.PlansSaved);
    }

    [Fact]
    public async Task Callback_alert_is_not_lost_to_automatic_acknowledgment()
    {
        var probe = new DeclarativeValidationProbe();
        await using var bot = CreateDeclarative(probe);
        var result = await bot.PrivateChat().SendCallback("declarative:alert:10");
        var answer = Assert.Single(result.Of<AnswerCallbackQueryRequest>());
        Assert.True(answer.ShowAlert);
        Assert.Contains("en:age.range", answer.Text);
        Assert.Empty(result.Texts);
        Assert.Empty(probe.Saved);
    }

    [Fact]
    public async Task Production_queue_sends_exactly_one_answer_for_valid_and_invalid_callbacks()
    {
        var probe = new DeclarativeValidationProbe();
        await using var bot = CreateDeclarative(probe);
        var user = bot.PrivateChat();
        var queues = bot.Services.GetRequiredService<UpdateQueues>();
        await queues.StartAsync(CancellationToken.None);
        foreach (var (id, value) in new[] { ("invalid", 12), ("valid", 30) })
        {
            await queues.EnqueueAsync(new Update
            {
                CallbackQuery = new CallbackQuery
                {
                    Id = id, From = user.User,
                    Message = new Telegram.Bot.Types.Message { Chat = user.Chat },
                    Data = $"declarative:alert:{value}"
                }
            }, CancellationToken.None);
        }
        await queues.StopAsync(CancellationToken.None);

        var answers = bot.Telegram.RequestsOf<AnswerCallbackQueryRequest>();
        Assert.Equal(2, answers.Count);
        var invalid = Assert.Single(answers, answer => answer.CallbackQueryId == "invalid");
        Assert.True(invalid.ShowAlert);
        Assert.Contains("age.range", invalid.Text);
        var valid = Assert.Single(answers, answer => answer.CallbackQueryId == "valid");
        Assert.Equal("ok", valid.Text);
        Assert.Empty(bot.Telegram.RequestsOf<SendMessageRequest>());
        Assert.Equal([12, 30], probe.Checked);
        Assert.Equal([30], probe.Saved);
    }

    [Fact]
    public async Task FromInput_never_reads_callback_data_or_the_bots_message()
    {
        var probe = new DeclarativeValidationProbe();
        await using var bot = CreateDeclarative(probe);
        var user = bot.PrivateChat();
        await user.SendText("/declarative_explicit");
        var result = await user.SendCallback("declarative:from-input");
        var answer = Assert.Single(result.Of<AnswerCallbackQueryRequest>());
        Assert.True(answer.ShowAlert);
        Assert.Contains("Validation.Required", answer.Text);
        Assert.Empty(result.Of<SendMessageRequest>());
        Assert.Empty(probe.Saved);
    }

    [Fact]
    public async Task Rejected_interaction_never_runs_the_validator()
    {
        var probe = new DeclarativeValidationProbe();
        await using var bot = CreateDeclarative(probe);
        await bot.PrivateChat().SendCallback("declarative:protected:15");
        Assert.Empty(probe.Checked);
        Assert.Empty(probe.Saved);
    }

    [Fact]
    public async Task Message_feedback_escapes_localized_text()
    {
        var probe = new DeclarativeValidationProbe();
        await using var bot = CreateDeclarative(probe);
        var result = await bot.PrivateChat().SendCallback("declarative:unsafe:10");
        Assert.Equal("&lt;b&gt;unsafe &amp; text&lt;/b&gt;", Assert.Single(result.Of<SendMessageRequest>()).Text);
        Assert.Empty(probe.Saved);
    }

    [Fact]
    public async Task Alert_feedback_for_text_sends_one_normal_message()
    {
        await using var bot = CreateDeclarative(new DeclarativeValidationProbe());
        var user = bot.PrivateChat();
        await user.SendText("/declarative_alert_text");
        var result = await user.SendText("15");
        Assert.Single(result.Texts);
        Assert.Contains("en:age.range", result.Text);
        Assert.Empty(result.Of<AnswerCallbackQueryRequest>());
    }

    [Fact]
    public async Task Input_uses_update_culture_and_nullable_input_accepts_blank()
    {
        var probe = new DeclarativeValidationProbe { NullableAge = 42 };
        await using var bot = CreateDeclarative(probe);
        var user = bot.PrivateChat(languageCode: "ru-RU");
        await user.SendText("/declarative_decimal");
        Assert.Equal("Amount saved", (await user.SendText("1,5")).Text);
        Assert.Equal(1.5m, probe.Amount);
        await user.SendText("/declarative_nullable");
        Assert.Equal("Optional saved", (await user.SendText("  ")).Text);
        Assert.Null(probe.NullableAge);
    }

    [Fact]
    public async Task Nullable_input_is_passed_to_its_typed_validator_after_conversion()
    {
        var probe = new DeclarativeValidationProbe();
        await using var bot = CreateDeclarative(probe);
        var user = bot.PrivateChat();
        await user.SendText("/declarative_nullable");
        Assert.Contains("Validation.InvalidFormat", (await user.SendText("wrong")).Text);
        Assert.Empty(probe.NullableChecked);
        Assert.Contains("age.optional", (await user.SendText("12")).Text);
        Assert.Equal("Optional saved", (await user.SendText("25")).Text);
        Assert.Equal([12, 25], probe.NullableChecked);
        Assert.Equal(25, probe.NullableAge);
        await user.SendText("/declarative_nullable");
        Assert.Equal("Optional saved", (await user.SendText(" ")).Text);
        Assert.Null(probe.NullableChecked[^1]);
    }

    [Fact]
    public async Task Explicit_text_input_takes_precedence_over_the_conventional_args_name()
    {
        var probe = new DeclarativeValidationProbe();
        await using var bot = CreateDeclarative(probe);
        var user = bot.PrivateChat();
        await user.SendText("/declarative_raw");
        Assert.Contains("Validation.Required", (await user.SendText(" ")).Text);
        Assert.Equal("Text saved", (await user.SendText(" text with spaces ")).Text);
        Assert.Equal(" text with spaces ", probe.RawInput);
        Assert.Equal(ValidationStatus.Valid, probe.Snapshot!.Status);
    }

    [Fact]
    public async Task Input_is_parsed_once_and_the_same_typed_value_reaches_validator_and_action()
    {
        var probe = new DeclarativeValidationProbe();
        await using var bot = CreateDeclarative(probe);
        var user = bot.PrivateChat();
        await user.SendText("/declarative_counted");
        Assert.Equal("Counted age saved", (await user.SendText("42")).Text);
        Assert.Equal(1, probe.InputCulture.NumberFormatRequests);
        Assert.Equal([42], probe.Checked);
        Assert.Equal([42], probe.Saved);
    }

    [Fact]
    public async Task Failure_view_never_reuses_action_data_from_the_previous_update()
    {
        var probe = new DeclarativeValidationProbe();
        await using var bot = CreateDeclarative(probe);
        var user = bot.PrivateChat();
        await user.SendText("/declarative_explicit");
        await user.SendText("20");
        await user.SendText("/declarative_explicit");
        var failure = await user.SendText("15");
        Assert.Contains("prepared by middleware", failure.Text);
        Assert.False(probe.ViewHadActionData);
        Assert.Equal([20], probe.Saved);
    }

    [Fact]
    public async Task Concurrent_updates_receive_distinct_validation_snapshots()
    {
        var probe = new DeclarativeValidationProbe();
        await using var bot = CreateDeclarative(probe);
        var dispatcher = bot.Services.GetRequiredService<UpdateDispatcher>();
        Update Callback(long userId, string value) => new()
        {
            CallbackQuery = new CallbackQuery
            {
                Id = $"validation-{userId}-{value}", From = new User { Id = userId, FirstName = "Test" },
                Message = new Telegram.Bot.Types.Message { Chat = new Chat { Id = userId } },
                Data = $"declarative:alert:{value}"
            }
        };
        await Task.WhenAll(dispatcher.DispatchAsync(Callback(101, "10"), false, CancellationToken.None),
            dispatcher.DispatchAsync(Callback(101, "11"), false, CancellationToken.None));
        var contexts = probe.ValidationContexts.ToArray();
        Assert.Equal(2, contexts.Length);
        Assert.NotSame(contexts[0], contexts[1]);
        Assert.NotSame(contexts[0].Validation, contexts[1].Validation);
        Assert.All(contexts, context => Assert.Equal(ValidationStatus.Invalid, context.Validation.Status));
        Assert.All(contexts, context => Assert.DoesNotContain(context.State!.Data.Keys, key => key.Contains("Validation", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task Multiple_validators_run_in_declared_order_and_produce_one_feedback()
    {
        var probe = new DeclarativeValidationProbe();
        await using var bot = CreateDeclarative(probe);
        var result = await bot.PrivateChat().SendCallback("declarative:ordered:10");
        Assert.Single(result.Texts);
        Assert.True(result.Text!.IndexOf("age.range", StringComparison.Ordinal) < result.Text.IndexOf("second.error", StringComparison.Ordinal));
        Assert.Equal([10], probe.Checked);
        Assert.Equal(["second"], probe.Stages);
        Assert.Equal([10], probe.SecondChecked);
        Assert.Empty(probe.Saved);
    }

    [Fact]
    public async Task Parameter_validators_check_their_own_callback_values_in_order()
    {
        var probe = new DeclarativeValidationProbe();
        await using var bot = CreateDeclarative(probe);
        var result = await bot.PrivateChat().SendCallback("declarative:parameters:12:25");
        Assert.Single(result.Of<SendMessageRequest>());
        Assert.True(result.Text!.IndexOf("age.range", StringComparison.Ordinal) < result.Text.IndexOf("second.error", StringComparison.Ordinal));
        Assert.Equal([12], probe.Checked);
        Assert.Equal(["second"], probe.Stages);
        Assert.Equal([25], probe.SecondChecked);
        Assert.Empty(probe.Saved);
    }

    [Fact]
    public async Task Action_filters_wrap_validation_and_observe_its_result()
    {
        var probe = new DeclarativeValidationProbe();
        await using var bot = CreateDeclarative(probe);
        await bot.PrivateChat().SendCallback("declarative:filtered:12");
        Assert.Equal(["before:NotRun", "after:Invalid"], probe.Stages);
        Assert.Equal([12], probe.Checked);
        Assert.Empty(probe.Saved);
    }

    [Fact]
    public async Task Invalid_flow_input_keeps_step_and_does_not_call_navigation_hooks()
    {
        var probe = new DeclarativeValidationProbe();
        await using var bot = CreateDeclarative(probe);
        var user = bot.PrivateChat();
        await user.SendText("/declarative_flow");
        Assert.Contains("Validation.InvalidFormat", (await user.SendText("invalid")).Text);
        Assert.Empty(probe.Checked);
        Assert.Empty(probe.Stages);
        var invalid = await user.SendText("17");
        Assert.Contains("Flow age", invalid.Text);
        Assert.Contains("en:age.range", invalid.Text);
        Assert.Empty(probe.Saved);
        Assert.Empty(probe.Stages);
        Assert.Contains("Done", (await user.SendText("21")).Text);
        Assert.Equal([21], probe.Saved);
        Assert.Equal(["next"], probe.Stages);
        Assert.Equal(ValidationStatus.Valid, probe.Snapshot!.Status);
        Assert.Same(probe.Snapshot, probe.HookSnapshot);
    }

    [Fact]
    public async Task Invalid_input_does_not_close_a_separate_flow_editor()
    {
        var probe = new DeclarativeValidationProbe();
        await using var bot = CreateDeclarative(probe);
        var user = bot.PrivateChat();
        await user.SendText("/declarative_edit");
        await user.PressButton("Edit age");
        var flow = bot.Services.GetRequiredService<ActionRegistry>().Flows.Controllers[typeof(DeclarativeFlowController)];
        var before = (await user.GetState())!.Get<FlowSession>(flow.StateKey);
        Assert.True(before!.Editing);
        Assert.Equal(nameof(DeclarativeFlowStep.Age), before.Step);
        Assert.Contains("age.range", (await user.SendText("14")).Text);
        var after = (await user.GetState())!.Get<FlowSession>(flow.StateKey);
        Assert.True(after!.Editing);
        Assert.Equal(before.Step, after.Step);
        Assert.Empty(probe.Saved);
        Assert.Empty(probe.Stages);
        Assert.Equal("edited", (await user.SendText("25")).Text);
        Assert.Equal([25], probe.Saved);
        Assert.Contains("edited", probe.Stages);
        Assert.DoesNotContain("completed", probe.Stages);
        Assert.Same(probe.Snapshot, probe.HookSnapshot);
    }

    [Fact]
    public async Task Validator_exceptions_use_the_error_pipeline_instead_of_validation_feedback()
    {
        var probe = new DeclarativeValidationProbe { Throw = true };
        await using var bot = CreateDeclarative(probe);
        var user = bot.PrivateChat();
        await user.SendText("/declarative_explicit");
        var result = await user.SendText("20");
        Assert.Equal("An error occurred", result.Text);
        Assert.DoesNotContain("age.range", result.Text ?? "");
        Assert.Empty(probe.Saved);
        Assert.NotNull(await user.GetState());
    }

    [Fact]
    public async Task Cancellation_during_validation_skips_action_and_disposes_scoped_validator()
    {
        var probe = new DeclarativeValidationProbe { WaitForCancellation = true };
        await using var bot = CreateDeclarative(probe);
        var user = bot.PrivateChat();
        await user.SendText("/declarative_explicit");
        using var cancellation = new CancellationTokenSource();
        var pending = user.SendText("20", cancellation.Token);
        await probe.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await pending;
        Assert.Empty(probe.Saved);
        Assert.Equal(1, probe.Disposed);
        Assert.NotNull(await user.GetState());
    }

    [Theory]
    [InlineData(typeof(AmbiguousInputController), "ambiguous text")]
    [InlineData(typeof(ConflictingInputController), "conflicting [FromInput]")]
    [InlineData(typeof(UnsupportedInputController), "unsupported [FromInput]")]
    [InlineData(typeof(ConflictingCallbackInputController), "conflicting [FromInput]")]
    [InlineData(typeof(IncompatibleValidatorController), "parameter 'value'")]
    [InlineData(typeof(IncompatibleMethodValidatorController), "'value' (String)")]
    [InlineData(typeof(AmbiguousValidatorController), "match exactly one")]
    [InlineData(typeof(DuplicateOrderController), "distinct Order")]
    [InlineData(typeof(InvalidScreenController), "[OnValidationFailure]")]
    [InlineData(typeof(InvalidCurrentScreenController), "requires a Flow")]
    [InlineData(typeof(InvalidValidatorController), "IInputValidator")]
    public void Invalid_declarative_configuration_is_reported_at_startup(Type controller, string expected)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => TelegramBotForge.Routing.ActionRegistry.Build([], [controller]));
        Assert.Contains(controller.Name, exception.Message);
        Assert.Contains("Handle", exception.Message);
        Assert.Contains(expected, exception.Message);
    }

    [Fact]
    public void Ambiguity_diagnostics_name_parameters_and_annotations()
    {
        var input = Assert.Throws<InvalidOperationException>(() => ActionRegistry.Build([], [typeof(AmbiguousInputController)]));
        Assert.Contains("'first'", input.Message);
        Assert.Contains("'second'", input.Message);
        Assert.Contains("[FromInput]", input.Message);
        var validator = Assert.Throws<InvalidOperationException>(() => ActionRegistry.Build([], [typeof(AmbiguousValidatorController)]));
        Assert.Contains("'first'", validator.Message);
        Assert.Contains("'second'", validator.Message);
        Assert.Contains("[ValidateWith(DeclarativeAgeValidator)]", validator.Message);
        var order = Assert.Throws<InvalidOperationException>(() => ActionRegistry.Build([], [typeof(DuplicateOrderController)]));
        Assert.Contains("parameter 'age'", order.Message);
        Assert.Contains("[ValidateWith(DeclarativeSecondValidator)]", order.Message);
        var invalid = Assert.Throws<InvalidOperationException>(() => ActionRegistry.Build([], [typeof(InvalidValidatorController)]));
        Assert.Contains("'age' (Int32)", invalid.Message);
        Assert.Contains("[ValidateWith(String)]", invalid.Message);
    }

    [Fact]
    public void Input_conversion_respects_culture_nullable_and_rejects_invalid_values()
    {
        var russian = CultureInfo.GetCultureInfo("ru-RU");
        Assert.True(InputConversion.TryConvert("1,5", typeof(decimal), false, russian, out var amount, out _));
        Assert.Equal(1.5m, amount);
        Assert.True(InputConversion.TryConvert("", typeof(int?), true, russian, out var empty, out _));
        Assert.Null(empty);
        Assert.False(InputConversion.TryConvert(" ", typeof(int), false, russian, out _, out var required));
        Assert.Equal(InputValidationCodes.Required, required);
        Assert.False(InputConversion.TryConvert("999999999999999999", typeof(int), false, russian, out _, out var invalid));
        Assert.Equal(InputValidationCodes.InvalidFormat, invalid);
        Assert.False(InputConversion.TryConvert("NaN", typeof(double), false, russian, out _, out _));
        Assert.False(InputConversion.TryConvert("Infinity", typeof(double), false, CultureInfo.InvariantCulture, out _, out _));
        Assert.False(TelegramBotForge.Routing.ValueConverter.TryConvert("NaN", typeof(double), out _));
        Assert.False(TelegramBotForge.Routing.ValueConverter.TryConvert("Infinity", typeof(float), out _));
        Assert.True(TelegramBotForge.Routing.ValueConverter.TryConvert("1.5", typeof(double), out var routeNumber));
        Assert.Equal(1.5d, routeNumber);
        Assert.True(InputConversion.TryConvert("true", typeof(bool), false, russian, out var boolean, out _));
        Assert.Equal(true, boolean);
        Assert.False(InputConversion.TryConvert("99", typeof(DeclarativeState), false, russian, out _, out _));
        Assert.True(InputConversion.TryConvert("Explicit", typeof(DeclarativeState), false, russian, out var choice, out _));
        Assert.Equal(DeclarativeState.Explicit, choice);
        var guid = Guid.NewGuid();
        Assert.True(InputConversion.TryConvert(guid.ToString(), typeof(Guid), false, russian, out var parsed, out _));
        Assert.Equal(guid, parsed);
    }

    [Fact]
    public void Validation_check_snapshots_error_collections_and_arguments()
    {
        object?[] arguments = [18, 120];
        var failure = new ValidationFailure("age.range", arguments);
        var failures = new List<ValidationFailure> { failure };
        var check = ValidationCheck.Failure(failures);
        arguments[0] = 99;
        failures.Clear();
        Assert.False(check.IsSuccess);
        Assert.Equal(18, Assert.Single(check.Errors).Arguments[0]);
        Assert.Throws<NotSupportedException>(() => ((IList<object?>)failure.Arguments)[0] = 1);
        Assert.True(ValidationCheck.Success().IsSuccess);
        Assert.Equal(["age.range", "other"], ValidationCheck.Failure([failure, new ValidationFailure("other")]).Errors.Select(error => error.Code));
    }

    [Fact]
    public async Task Application_validation_attribute_blocks_the_action_until_input_is_valid()
    {
        await using var bot = TestBot.Create();
        var user = bot.PrivateChat();

        Assert.Equal("Enter your age.", (await user.SendText("/annotation_signup")).Text);
        Assert.Equal("Enter a valid age.", (await user.SendText("17")).Text);
        Assert.NotNull(await user.GetState());
        Assert.Equal("Enter a valid age.", (await user.SendText("invalid")).Text);
        Assert.Equal("Age accepted.", (await user.SendText("18")).Text);
        Assert.Null(await user.GetState());
    }

    [Theory]
    [InlineData("ru", "Минимальный возраст: 18")]
    [InlineData("en", "Minimum age: 18")]
    public async Task Prepared_result_reaches_the_view_through_the_same_context(string language, string expected)
    {
        var probe = new ValidationProbe();
        await using var bot = Create(probe, localized: true);
        var response = await bot.PrivateChat(languageCode: language).SendCallback("validation_plan:1");

        var entries = probe.Entries.ToArray();
        Assert.Equal(new[] { "before", "after", "controller", "view" }, entries.Select(entry => entry.Stage));
        Assert.All(entries, entry => Assert.Same(entries[0].Context, entry.Context));
        Assert.Equal(ValidationStatus.NotRun, entries[0].Result.Status);
        Assert.Empty(entries[0].Result.Errors);
        Assert.All(entries.Skip(1), entry => Assert.Same(entries[1].Result, entry.Result));
        Assert.Equal(ValidationStatus.Invalid, entries[1].Result.Status);
        var error = Assert.Single(entries[1].Result.Errors);
        Assert.Equal("age.minimum", error.Code);
        Assert.Equal(18, Assert.Single(error.Arguments));
        Assert.Equal(expected, error.Message);
        Assert.Contains(expected, WebUtility.HtmlDecode(response.Text));
        Assert.Equal(language, Assert.Single(probe.Cultures).Name);
    }

    [Fact]
    public async Task Success_and_unchecked_updates_of_the_same_chat_do_not_inherit_errors()
    {
        var probe = new ValidationProbe();
        await using var bot = Create(probe);
        var user = bot.PrivateChat();
        await user.SendCallback("validation_plan:1");
        var valid = await user.SendCallback("validation_plan:2");
        var uncheckedResult = await user.SendCallback("validation_plan:0");

        var views = probe.Entries.Where(entry => entry.Stage == "view").ToArray();
        Assert.Equal(new[] { ValidationStatus.Invalid, ValidationStatus.Valid, ValidationStatus.NotRun },
            views.Select(entry => entry.Result.Status));
        Assert.Equal(3, views.Select(entry => entry.Context).Distinct().Count());
        Assert.Equal(3, views.Select(entry => entry.Result).Distinct().Count());
        Assert.All(views.Skip(1), entry => Assert.Empty(entry.Result.Errors));
        Assert.Equal("age.minimum", Assert.Single(views[0].Result.Errors).Message);
        Assert.DoesNotContain("age.minimum", valid.Text);
        Assert.DoesNotContain("age.minimum", uncheckedResult.Text);
        Assert.Contains("age.minimum", MessageEvaluation.Evaluate(new ValidationProbeView(probe)
            .BuildAge(views[0].Context)).Message.Text);
        Assert.All(views, entry => Assert.False(entry.Context.State!.IsModified));
        Assert.Null(await user.GetState());
    }

    [Fact]
    public async Task Concurrent_updates_keep_their_errors_and_cultures_separate()
    {
        var probe = new ValidationProbe();
        await using var bot = Create(probe, localized: true);
        var dispatcher = bot.Services.GetRequiredService<UpdateDispatcher>();
        Update Incoming(long userId, string language) => new()
        {
            CallbackQuery = new CallbackQuery
            {
                Id = userId.ToString(CultureInfo.InvariantCulture),
                From = new User { Id = userId, FirstName = "Validation", LanguageCode = language },
                Message = new Telegram.Bot.Types.Message { Chat = new Chat { Id = userId } },
                Data = "validation_plan:1"
            }
        };
        await Task.WhenAll(
            dispatcher.DispatchAsync(Incoming(101, "ru"), false, CancellationToken.None),
            dispatcher.DispatchAsync(Incoming(102, "en"), false, CancellationToken.None));

        var views = probe.Entries.Where(entry => entry.Stage == "view").OrderBy(entry => entry.Context.UserId).ToArray();
        Assert.Equal(2, views.Length);
        Assert.NotSame(views[0].Context, views[1].Context);
        Assert.NotSame(views[0].Result, views[1].Result);
        Assert.Equal("Минимальный возраст: 18", Assert.Single(views[0].Result.Errors).Message);
        Assert.Equal("Minimum age: 18", Assert.Single(views[1].Result.Errors).Message);
        Assert.Equal(2, probe.Cultures.Count);
    }

    [Fact]
    public void Formatter_uses_current_ui_culture_when_update_localization_is_disabled()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            using var services = new ServiceCollection()
                .AddSingleton<IBotValidationMessageFormatter, CultureMessageFormatter>().BuildServiceProvider();
            var context = new BotContext(new Update(), new FakeTelegramBotClient(), services, CancellationToken.None);
            context.SetValidationResult([("age.minimum", new object?[] { 18 })]);
            Assert.Null(context.Culture);
            Assert.Equal("de-DE|age.minimum|18", Assert.Single(context.Validation.Errors).Message);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Theory]
    [InlineData(ValidationStatus.NotRun)]
    [InlineData(ValidationStatus.Valid)]
    public void Unchecked_and_valid_results_return_the_original_message_without_rendering(ValidationStatus status)
    {
        var original = Screen();
        var result = original.ValidationErrors(new ValidationResult(status, []),
            _ => throw new InvalidOperationException("Should not render"));
        Assert.Same(original, result);
        Assert.Equal("Question", Evaluate(result));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Invalid_results_append_every_error_as_a_paragraph_and_preserve_the_original(bool rich)
    {
        var original = Screen(rich);
        var validation = Invalid("First", "Second");
        var result = original.ValidationErrors(validation);

        Assert.NotSame(original, result);
        Assert.Equal(rich ? "<p>Question</p>\n<p>First</p>\n<p>Second</p>" : "Question\n\nFirst\n\nSecond", Evaluate(result));
        Assert.Equal(rich ? "<p>Question</p>" : "Question", Evaluate(original));
        Assert.Equal(2, validation.Errors.Count);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Error_text_is_escaped_with_default_and_custom_rendering(bool rich, bool custom)
    {
        const string unsafeText = "<b>bad & \"quoted\"</b>";
        var validation = Invalid(unsafeText, "Other");
        var rendered = new List<ValidationError>();
        var result = Screen(rich).ValidationErrors(validation, custom ? error =>
        {
            rendered.Add(error);
            return Text.Bold(error.Message);
        } : null);

        var escaped = "&lt;b&gt;bad &amp; &quot;quoted&quot;&lt;/b&gt;";
        var first = custom ? $"<b>{escaped}</b>" : escaped;
        var second = custom ? "<b>Other</b>" : "Other";
        Assert.Equal(rich ? $"<p>Question</p>\n<p>{first}</p>\n<p>{second}</p>" : $"Question\n\n{first}\n\n{second}", Evaluate(result));
        if (custom)
            Assert.Equal(validation.Errors, rendered);
    }

    [Fact]
    public void Result_and_argument_collections_are_read_only_snapshots()
    {
        using var services = new ServiceCollection()
            .AddSingleton<IBotValidationMessageFormatter, CodeValidationMessageFormatter>().BuildServiceProvider();
        var context = new BotContext(new Update(), new FakeTelegramBotClient(), services, CancellationToken.None);
        var arguments = new object?[] { 18 };
        var failures = new List<(string Code, IReadOnlyList<object?> Arguments)> { ("age.minimum", arguments) };
        context.SetValidationResult(failures);
        var snapshot = context.Validation;
        arguments[0] = 99;
        failures.Clear();

        var error = Assert.Single(snapshot.Errors);
        Assert.Equal(18, Assert.Single(error.Arguments));
        Assert.Throws<NotSupportedException>(() => ((IList<ValidationError>)snapshot.Errors).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList<object?>)error.Arguments)[0] = 99);
        context.SetValidationResult([]);
        Assert.Equal(ValidationStatus.Valid, context.Validation.Status);
        Assert.Equal(ValidationStatus.Invalid, snapshot.Status);
        Assert.Single(snapshot.Errors);
        Assert.False(typeof(BotContext).GetProperty(nameof(BotContext.Validation))!.SetMethod!.IsPublic);
        Assert.All(typeof(ValidationResult).GetProperties(), property => Assert.Null(property.SetMethod));
        Assert.All(typeof(ValidationError).GetProperties(), property => Assert.Null(property.SetMethod));
    }

    private static BotTestHost Create(ValidationProbe probe, bool localized = false) => TestBot.Create(
        services: services =>
        {
            services.AddSingleton(probe);
            if (localized)
                services.AddScoped<IBotValidationMessageFormatter, ValidationProbeFormatter>();
        },
        bot: builder =>
        {
            builder.UseMiddleware<ValidationProbeMiddleware>();
            if (localized)
                builder.UseLocalization();
        });

    private static Message Screen(bool rich = false) => new Message("validation", rich, _ => { }).Paragraph("Question");
    private static string Evaluate(Message message) => MessageEvaluation.Evaluate(message).Message.Text;
    private static ValidationResult Invalid(params string[] messages) => new(ValidationStatus.Invalid,
        messages.Select(message => new ValidationError("test", [], message)).ToArray());

    private sealed class CultureMessageFormatter : IBotValidationMessageFormatter
    {
        public string Format(string code, IReadOnlyList<object?> arguments, CultureInfo culture) =>
            $"{culture.Name}|{code}|{Assert.Single(arguments)}";
    }
}
