using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using TelegramBotForge.Controllers;

namespace TelegramBotForge.Generators.Tests;

public sealed class RuntimeCheckAnalyzerTests
{
    private static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        .Append(typeof(BotController).Assembly.Location).Distinct().Select(path => MetadataReference.CreateFromFile(path)).ToArray();

    private const string Usings = """
        using System;
        using System.Collections.Generic;
        using System.Threading;
        using System.Threading.Tasks;
        using TelegramBotForge;
        using TelegramBotForge.Controllers;
        using TelegramBotForge.Results;
        using TelegramBotForge.Routing;
        using TelegramBotForge.Validation;
        using TelegramBotForge.Views;
        namespace Example;

        """;

    [Fact]
    public void Ask_must_name_an_answer_method_and_pass_its_values()
    {
        var diagnostics = Analyze("""
            public sealed class DeviceController : BotController
            {
                private static Message Prompt => null!;

                [Callback("rename:{id:int}")]
                public IBotResult Rename(int id) => Ask(Prompt, nameof(SetName), new { id });

                [Callback("typo")]
                public IBotResult Typo() => Ask(Prompt, "SetNmae");

                [Callback("plain")]
                public IBotResult Plain() => Ask(Prompt, nameof(Helper));

                [Callback("missing")]
                public IBotResult Missing() => Ask(Prompt, nameof(SetName));

                [Callback("other")]
                public IBotResult Other(int id) => Ask(Prompt, nameof(SetName), new { device = id });

                [Callback("unknown")]
                public IBotResult Unknown(object values) => Ask(Prompt, nameof(SetName), values);

                [Answer("id")]
                public IBotResult SetName(int id, string text) => Reply("ok");

                public IBotResult Helper(string text) => Reply("ok");
            }
            """);

        Assert.Equal(["BOTF004 \"SetNmae\"", "BOTF004 nameof(Helper)", "BOTF005 Ask(Prompt, nameof(SetName))", "BOTF005 new { device = id }"],
            diagnostics.Select(diagnostic => diagnostic.Id + " " + diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan)).ToArray());
        Assert.Contains("needs the values id", diagnostics[2].GetMessage());
    }

    [Fact]
    public void EditOrigin_needs_managed_messages()
    {
        var diagnostics = Analyze(Flow("ManageMessages = false", """
                public IBotResult Done() => EditOrigin(null!);
            """));

        Assert.Equal("BOTF006", Assert.Single(diagnostics).Id);
        Assert.Empty(Analyze(Flow("ManageMessages = true", """
                public IBotResult Done() => EditOrigin(null!);
            """)));
    }

    [Fact]
    public void Flow_controller_and_flow_attribute_go_together()
    {
        var diagnostics = Analyze("""
            public sealed class NoAttribute : FlowController
            {
                public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) => Task.FromResult<IBotResult?>(null);
            }

            public enum Steps { One }

            [Flow("plain", typeof(Steps))]
            public sealed class NoFlow : BotController;

            public abstract class FlowBase : FlowController;
            """);

        Assert.Equal(["NoAttribute", "NoFlow"], diagnostics.Where(diagnostic => diagnostic.Id == "BOTF007")
            .Select(diagnostic => diagnostic.GetMessage().Split('\'')[1]).Order().ToArray());
    }

    [Fact]
    public void Steps_must_belong_to_the_flow_enum()
    {
        var diagnostics = Analyze("""
            public enum Signup { Name, Age }
            public enum Other { Name }

            [Flow("signup", typeof(Signup), Start = Other.Name)]
            public sealed class SignupController : FlowController
            {
                [Step(Signup.Name, Next = Other.Name), Text]
                public void SetName(string text) { }

                [Step(Other.Name, Previous = Signup.Name, Complete = true), Text]
                public void SetAge(string text) { }

                [OnEdited(Other.Name)]
                public Task<IBotResult?> Edited(BotContext context, CancellationToken ct) => Task.FromResult<IBotResult?>(null);

                public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) => Task.FromResult<IBotResult?>(null);
            }

            public sealed class SignupView : View
            {
                [StepScreen(Signup.Name)] public Message NameScreen() => Message();
                [StepScreen(Signup.Age)] public Message AgeScreen() => Message();
            }
            """);

        Assert.Equal(["Next of SetName", "Start", "[OnEdited] of Edited", "[Step] of SetAge"], diagnostics
            .Where(diagnostic => diagnostic.Id == "BOTF008")
            .Select(diagnostic => diagnostic.GetMessage().Split(": ")[1].Replace(" must be a Signup value", ""))
            .Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Every_step_needs_exactly_one_screen()
    {
        var diagnostics = Analyze("""
            public enum Signup { Name, Age, City }

            [Flow("signup", typeof(Signup))]
            public sealed class SignupController : FlowController
            {
                public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) => Task.FromResult<IBotResult?>(null);
            }

            public sealed class SignupView : View
            {
                [StepScreen(Signup.Name)] public Message NameScreen() => Message();
                [StepScreen(Signup.Age)] public Message AgeScreen() => Message();
            }

            public sealed class OtherView : View
            {
                [StepScreen(Signup.Age)] public Message AgeAgain() => Message();
            }
            """);

        Assert.Equal(["BOTF009", "BOTF010"], diagnostics.Select(diagnostic => diagnostic.Id).Order().ToArray());
        Assert.Contains("Signup.City", diagnostics.Single(diagnostic => diagnostic.Id == "BOTF009").GetMessage());
        Assert.Contains("OtherView.AgeAgain", diagnostics.Single(diagnostic => diagnostic.Id == "BOTF010").GetMessage());
    }

    [Fact]
    public void Loaders_and_binders_are_unique_and_needed_data_has_a_loader()
    {
        var diagnostics = Analyze("""
            public sealed record Account(long Id);
            public sealed record Profile(long Id);
            public sealed record Device(int Id);

            public sealed class AccountLoader : IViewDataLoader<Account>
            {
                public Task<Account> LoadAsync(BotContext context, CancellationToken ct) => Task.FromResult(new Account(1));
            }

            public sealed class DeviceBinder : IParameterBinder<Device>
            {
                public ValueTask<ValidationCheck> BindAsync(BotContext context, IReadOnlyDictionary<string, object?> route, CancellationToken ct) =>
                    ValueTask.FromResult(ValidationCheck.Success(new Device(1)));
            }

            public sealed class CachedDeviceBinder : IParameterBinder<Device>
            {
                public ValueTask<ValidationCheck> BindAsync(BotContext context, IReadOnlyDictionary<string, object?> route, CancellationToken ct) =>
                    ValueTask.FromResult(ValidationCheck.Success(new Device(1)));
            }

            public abstract class LoaderBase : IViewDataLoader<Account>
            {
                public abstract Task<Account> LoadAsync(BotContext context, CancellationToken ct);
            }

            [Needs<Account>, Needs<Profile>]
            public sealed class ProfileController : BotController;
            """);

        Assert.Equal(["BOTF011 CachedDeviceBinder", "BOTF011 DeviceBinder", "BOTF012 Profile"], diagnostics
            .Select(diagnostic => diagnostic.Id + " " + (diagnostic.Id == "BOTF012" ? "Profile" : diagnostic.Location.SourceTree!
                .GetRoot().FindToken(diagnostic.Location.SourceSpan.Start).Text))
            .Order(StringComparer.Ordinal).ToArray());
        Assert.Contains("AddParameterBinder<DeviceBinder>", diagnostics.First(diagnostic => diagnostic.Id == "BOTF011" &&
            diagnostic.GetMessage().Contains("<DeviceBinder>")).GetMessage());
    }

    private static string Flow(string options, string members) => $$"""
        public enum Steps { One }

        [Flow("rename", typeof(Steps), {{options}})]
        public sealed class RenameController : FlowController
        {
        {{members}}
            public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct) => Task.FromResult<IBotResult?>(null);
        }

        public sealed class RenameView : View
        {
            [StepScreen(Steps.One)] public Message One() => Message();
        }
        """;

    private static ImmutableArray<Diagnostic> Analyze(string source)
    {
        var compilation = CSharpCompilation.Create("Analyzer" + Guid.NewGuid().ToString("N"), [CSharpSyntaxTree.ParseText(Usings + source)], References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.Empty(compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        return compilation.WithAnalyzers([new AskAnalyzer(), new FlowAnalyzer(), new ImplementationAnalyzer()])
            .GetAnalyzerDiagnosticsAsync().Result
            .OrderBy(diagnostic => diagnostic.Location.SourceSpan.Start).ToImmutableArray();
    }
}
