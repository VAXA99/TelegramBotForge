using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;
using Telegram.Bot.Types;
using TelegramBotForge.Controllers;
using TelegramBotForge.Routing;
using TelegramBotForge.Views;

namespace TelegramBotForge.Generators.Tests;

public sealed class CallbackRoutesTests
{
    [Fact]
    public void Duplicate_checks_use_effective_root_route_and_prefixes_are_literal()
    {
        var generated = Generate("""
            [UpdateMapping("profile")]
            public sealed class RootController : BotController { [Callback("")] public void Open() { } }
            public sealed class OtherController : BotController { [Callback("profile")] public void Open() { } }
            [UpdateMapping("device")]
            public sealed class LiteralController : BotController { [Callback("edit")] public void Open() { } }
            """);
        var assembly = Compile(generated);
        Assert.Equal("deviceedit", Call(assembly, "LiteralRoutes", "Open").Data);
        var exception = Assert.Throws<InvalidOperationException>(() => ActionRegistry.Build([assembly]));
        Assert.Contains("callback profile", exception.Message);
    }

    [Fact]
    public void Root_callback_generates_a_link_and_matches_the_effective_runtime_route()
    {
        var generated = Generate("""
            [UpdateMapping("profile")]
            public sealed class ProfileController : BotController
            {
                [Callback("")] public void Open() { }
            }
            """);
        var assembly = Compile(generated);
        var link = Call(assembly, "ProfileRoutes", "Open");
        Assert.Equal("profile", link.Data);
        using var services = new ServiceCollection().BuildServiceProvider();
        var context = new BotContext(new Update { CallbackQuery = new CallbackQuery { Data = link.Data } }, null!, services, default);
        Assert.True(Assert.Single(ActionRegistry.Build([assembly]).Actions).TryMatch(context, out _));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("", null)]
    [InlineData(null, "")]
    [InlineData("                                                                 ", "")]
    [InlineData("abcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuvwxyzabcdefghijklm", "")]
    public void Invalid_root_routes_are_rejected_by_generator_and_runtime(string? prefix, string? template)
    {
        var prefixLiteral = prefix is null ? "null!" : Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(prefix, true);
        var templateLiteral = template is null ? "null!" : Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(template, true);
        var generated = Generate($$"""
            [UpdateMapping({{prefixLiteral}})]
            public sealed class ProfileController : BotController
            {
                [Callback({{templateLiteral}})] public void Open() { }
            }
            """);
        Assert.Contains(generated.Diagnostics, diagnostic => diagnostic.Id == "TBF007");
        var ungenerated = CSharpCompilation.Create("RootInvalid" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(Imports + "\n" + $$"""
            [UpdateMapping({{prefixLiteral}})]
            public sealed class ProfileController : BotController { [Callback({{templateLiteral}})] public void Open() { } }
            """)], References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        Assert.True(ungenerated.Emit(stream).Success);
        stream.Position = 0;
        var assembly = AssemblyLoadContext.Default.LoadFromStream(stream);
        Assert.Throws<InvalidOperationException>(() => ActionRegistry.Build([assembly]));
    }

    private const string Imports = """
        #nullable enable
        using System;
        using System.Threading;
        using System.Threading.Tasks;
        using TelegramBotForge;
        using TelegramBotForge.Controllers;
        using TelegramBotForge.Results;
        using TelegramBotForge.Routing;
        using TelegramBotForge.Views;
        namespace Example;
        """;
    private static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        .Append(typeof(BotController).Assembly.Location).Distinct().Select(path => MetadataReference.CreateFromFile(path)).ToArray();

    [Fact]
    public void Generates_only_callbacks_and_no_context_tokens_or_services_and_does_not_construct_the_controller()
    {
        var result = Generate("""
            [UpdateMapping("premium:")]
            [RequirePrivateChat]
            public sealed class PremiumController : BotController
            {
                public PremiumController() => throw new Exception("Must not construct");
                [Callback("plan:{planId:long}")]
                [Callback("plan:{planId:long}:{source}")]
                [RequirePrivateChat(Message = "Private chat only", ShowAlert = true)]
                public Task<IBotResult?> Plan(BotContext context, CancellationToken ct, IServiceProvider services, long planId, string source = "") => throw new Exception("Must not execute");
                [Command("buy")] public void Buy() { }
                public void Helper() { }
            }
            public static class Screen
            {
                public static CallbackLink Default() => PremiumRoutes.Plan(planId: 42);
                public static CallbackLink ExplicitDefault() => PremiumRoutes.Plan(planId: 42, source: "");
                public static CallbackLink FromProfile() => PremiumRoutes.Plan(planId: 42, source: "profile");
            }
            """);
        var assembly = Compile(result);
        Assert.Equal("premium:plan:42", Call(assembly, "Screen", "Default").Data);
        Assert.Equal("premium:plan:42", Call(assembly, "Screen", "ExplicitDefault").Data);
        Assert.Equal("premium:plan:42:profile", Call(assembly, "Screen", "FromProfile").Data);
        var method = assembly.GetType("Example.PremiumRoutes")!.GetMethod("Plan")!;
        Assert.Equal(new[] { "planId", "source" }, method.GetParameters().Select(parameter => parameter.Name));
        Assert.Equal(typeof(long), method.GetParameters()[0].ParameterType);
        Assert.Equal("", method.GetParameters()[1].DefaultValue);
        Assert.Single(assembly.GetType("Example.PremiumRoutes")!.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly));
    }

    [Fact]
    public void No_parameter_links_and_multiple_parameters_compile_and_remain_typed()
    {
        var result = Generate("""
            public sealed class MatchesController : BotController
            {
                [Callback("matches")] public void Open() { }
                [Callback("matches:profile:{profileId:int}:{page:int}")]
                public void Profile(int profileId, int page) { }
            }
            public static class Screen
            {
                public static CallbackLink Link() => MatchesRoutes.Profile(profileId: 7, page: 2);
            }
            """);
        var assembly = Compile(result);
        Assert.Equal("matches", Call(assembly, "MatchesRoutes", "Open").Data);
        Assert.Equal("matches:profile:7:2", Call(assembly, "Screen", "Link").Data);
    }

    [Theory]
    [InlineData("MatchesRoutes.Profile(profileId: \"7\", page: 2)", "CS1503")]
    [InlineData("MatchesRoutes.Profile(profileId: 7)", "CS7036")]
    [InlineData("MatchesRoutes.Profile(profileId: 7, missing: 2)", "CS1739")]
    public void Invalid_usage_is_an_ordinary_compilation_error(string call, string expected)
    {
        var result = Generate($$"""
            public sealed class MatchesController : BotController
            {
                [Callback("matches:{profileId:int}:{page:int}")] public void Profile(int profileId, int page) { }
            }
            public static class Screen { public static CallbackLink Link() => {{call}}; }
            """);
        Assert.Empty(result.Diagnostics);
        Assert.Contains(result.Output.GetDiagnostics(), diagnostic => diagnostic.Id == expected);
    }

    [Fact]
    public void Generated_values_round_trip_through_existing_action_matching_and_conversion()
    {
        var result = Generate("""
            public enum Choice { One = 1, Two = 2 }
            [UpdateMapping("value:")]
            public sealed class ValuesController : BotController
            {
                [Callback("integer:{number:int}")] public void Integer(int number) { }
                [Callback("long:{number:long}")] public void Long(long number) { }
                [Callback("enum:{choice}")] public void Enum(Choice choice) { }
                [Callback("guid:{id}")] public void Guid(Guid id) { }
            }
            """);
        var assembly = Compile(result);
        using var services = new ServiceCollection().BuildServiceProvider();
        var registry = ActionRegistry.Build([assembly]);
        var choice = Enum.Parse(assembly.GetType("Example.Choice")!, "Two");
        var guid = Guid.Parse("fe4be672-5cd8-473d-95c5-5699b151ad9a");
        foreach (var (method, parameter, value) in new (string, string, object)[]
                 { ("Integer", "number", -7), ("Long", "number", long.MaxValue), ("Enum", "choice", choice), ("Guid", "id", guid) })
        {
            var link = Call(assembly, "ValuesRoutes", method, value);
            var context = new BotContext(new Update { CallbackQuery = new CallbackQuery { Data = link.Data } }, null!, services, CancellationToken.None);
            var action = registry.Actions.Single(action => action.Method.Name == method);
            Assert.True(action.TryMatch(context, out var values));
            Assert.Equal(value, values[parameter]);
        }
    }

    [Fact]
    public void Formatting_is_invariant_for_numbers_booleans_and_constrained_enums()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
            var result = Generate("""
                public enum Choice { One = 1, Two = 2 }
                public sealed class ValuesController : BotController
                {
                    [Callback("numbers:{price}:{ratio}:{flag}")] public void Numbers(decimal price, double ratio, bool flag) { }
                    [Callback("enum:{choice:int}")] public void Choice(Choice choice) { }
                }
                """);
            var assembly = Compile(result);
            Assert.Equal("numbers:12.5:0.25:1", Call(assembly, "ValuesRoutes", "Numbers", 12.5m, 0.25, true).Data);
            Assert.Equal("enum:2", Call(assembly, "ValuesRoutes", "Choice", Enum.Parse(assembly.GetType("Example.Choice")!, "Two")).Data);
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Fact]
    public void Preserves_numeric_enum_nullable_and_struct_defaults_and_chooses_the_shorter_variant()
    {
        var result = Generate("""
            public enum Choice { One = 1, Two = 2 }
            public sealed class DefaultsController : BotController
            {
                [Callback("defaults")]
                [Callback("defaults:{page}:{choice}:{optional}:{id}:{amount}")]
                public void Open(int page = 2, Choice choice = Choice.Two, long? optional = null, Guid id = default, decimal amount = 1.25m) { }
            }
            public static class Screen { public static CallbackLink Link() => DefaultsRoutes.Open(); }
            """);
        Assert.Equal("defaults", Call(Compile(result), "Screen", "Link").Data);
    }

    [Fact]
    public void Preserves_null_defaults_without_new_nullable_warnings_and_escapes_keyword_identifiers()
    {
        var result = Generate("""
            public sealed class KeywordsController : BotController
            {
                [Callback("default")]
                [Callback("event:{event}")]
                public void @return(string @event = null!) { }
            }
            public static class Screen
            {
                public static CallbackLink Default() => KeywordsRoutes.@return();
                public static CallbackLink Explicit() => KeywordsRoutes.@return(@event: "profile");
            }
            """);
        var assembly = Compile(result);
        Assert.DoesNotContain(result.Output.GetDiagnostics(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning);
        Assert.Equal("default", Call(assembly, "Screen", "Default").Data);
        Assert.Equal("event:profile", Call(assembly, "Screen", "Explicit").Data);
    }

    [Fact]
    public void Branch_variants_with_a_shared_shorter_default_are_not_ambiguous()
    {
        var result = Generate("""
            public sealed class BranchesController : BotController
            {
                [Callback("open")]
                [Callback("source:{source}")]
                [Callback("page:{page:int}")]
                public void Open(string source = "", int page = 1) { }
            }
            """);
        var assembly = Compile(result);
        Assert.Equal("open", Call(assembly, "BranchesRoutes", "Open", "", 1).Data);
        Assert.Equal("source:profile", Call(assembly, "BranchesRoutes", "Open", "profile", 1).Data);
        Assert.Equal("page:2", Call(assembly, "BranchesRoutes", "Open", "", 2).Data);
        Assert.IsType<ArgumentException>(Assert.Throws<TargetInvocationException>(() => Call(assembly, "BranchesRoutes", "Open", "profile", 2)).InnerException);
    }

    [Fact]
    public void Inherits_prefix_and_callback_annotations_without_generating_builtin_flow_navigation()
    {
        var result = Generate("""
            [UpdateMapping("base:")]
            public abstract class BaseController : BotController
            {
                [Callback("item:{id:int}")] public virtual void Item(int id) { }
            }
            public sealed class ChildController : BaseController { public override void Item(int id) { } }
            public abstract class EditorController : FlowController { [Callback("toggle")] public void Toggle() { } }
            """);
        var assembly = Compile(result);
        Assert.Equal("base:item:7", Call(assembly, "ChildRoutes", "Item", 7).Data);
        Assert.Equal(new[] { "Toggle" }, assembly.GetType("Example.EditorRoutes")!.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly).Select(method => method.Name));
    }

    [Theory]
    [InlineData("[Callback(\"x:{missing}\")] public void Open(int id) { }", "TBF001")]
    [InlineData("[Callback(\"x:{id:int}\")] public void Open(Guid id) { }", "TBF002")]
    [InlineData("[Callback(\"x:{id:long}\")] public void Open(string id) { }", "TBF002")]
    [InlineData("[Callback(\"x:{date}\")] public void Open(DateTime date) { }", "TBF003")]
    [InlineData("[Callback(\"x\")][Callback(\"y\")] public void Open() { }", "TBF004")]
    [InlineData("[Callback(\"x:{id}\")][Callback(\"y:{id}\")] public void Open(int id) { }", "TBF004")]
    [InlineData("[Callback(\"x:{id}\")][Callback(\"y\")] public void Open(int id) { }", "TBF003")]
    [InlineData("[Callback(\"x:{id:guid}\")] public void Open(Guid id) { }", "TBF007")]
    [InlineData("[Callback(\"x:{id}:{id}\")] public void Open(int id) { }", "TBF007")]
    [InlineData("[Callback(\"x:{id\")] public void Open(int id) { }", "TBF007")]
    public void Diagnostics_point_to_the_user_declaration(string action, string expected)
    {
        var result = Generate("public sealed class BadController : BotController { " + action + " }");
        var diagnostic = Assert.Single(result.Diagnostics.Where(diagnostic => diagnostic.Id == expected));
        Assert.Contains("BadController.Open", diagnostic.GetMessage());
        Assert.Equal("Controllers.cs", diagnostic.Location.SourceTree!.FilePath);
        Assert.True(diagnostic.Location.SourceSpan.Length > 0);
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Id == "CS8785");
    }

    [Fact]
    public void Equal_size_optional_variants_without_a_shared_default_are_diagnosed_with_both_attributes()
    {
        var result = Generate("""
            public sealed class BadController : BotController
            {
                [Callback("source:{source}")][Callback("page:{page}")]
                public void Open(string source = "", int page = 1) { }
            }
            """);
        var diagnostic = Assert.Single(result.Diagnostics.Where(diagnostic => diagnostic.Id == "TBF004"));
        Assert.Contains("source:{source}", diagnostic.GetMessage());
        Assert.Contains("page:{page}", diagnostic.GetMessage());
        Assert.Single(diagnostic.AdditionalLocations);
    }

    [Theory]
    [InlineData("[Callback(\"a:{first}\")][Callback(\"b:{second}:{third}\")]")]
    [InlineData("[Callback(\"a:{first}:{second}:{third}\")][Callback(\"b:{first}:{fourth}:{fifth}\")][Callback(\"c:{first}:{sixth}\")]")]
    public void Incomparable_variants_cannot_be_disambiguated_by_length_or_an_unrelated_shorter_variant(string attributes)
    {
        var result = Generate("public sealed class BadController : BotController { " + attributes +
            " public void Open(int first = 1, int second = 2, int third = 3, int fourth = 4, int fifth = 5, int sixth = 6) { } }");
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "TBF004");
    }

    [Fact]
    public void Private_route_parameter_types_are_diagnosed_before_generating_inaccessible_signatures()
    {
        var result = Generate("""
            public class Container
            {
                private enum Choice { One }
                private sealed class NestedController : BotController
                {
                    [Callback("choice:{value}")] public void Open(Choice value) { }
                }
            }
            """);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "TBF003" && diagnostic.GetMessage().Contains("accessible"));
        Assert.DoesNotContain(result.Output.GetDiagnostics(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void Method_name_collisions_after_removing_services_are_diagnosed()
    {
        var result = Generate("""
            public sealed class BadController : BotController
            {
                [Callback("x:{id}")] public void Open(int id, BotContext context) { }
                [Callback("y:{id}")] public void Open(int id, CancellationToken ct) { }
            }
            """);
        Assert.Equal(2, result.Diagnostics.Count(diagnostic => diagnostic.Id == "TBF005"));
    }

    [Theory]
    [InlineData("public static class BadRoutes { }", "[Callback(\"open\")] public void Open() { }")]
    [InlineData("", "[Callback(\"open\")] public void BadRoutes() { }")]
    public void Existing_Routes_types_and_method_names_matching_the_class_are_diagnosed(string existing, string action)
    {
        var result = Generate(existing + " public sealed class BadController : BotController { " + action + " }");
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == (existing.Length == 0 ? "TBF005" : "TBF006"));
    }

    [Theory]
    [InlineData("bad{", "open")]
    [InlineData("{id}:", "open:{id}")]
    [InlineData("", " ")]
    public void Invalid_prefix_template_combinations_are_diagnosed(string prefix, string template)
    {
        var result = Generate($$"""
            [UpdateMapping("{{prefix}}")]
            public sealed class BadController : BotController { [Callback("{{template}}")] public void Open(int id = 0) { } }
            """);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "TBF007");
    }

    [Fact]
    public void Prefix_literal_utf8_limits_are_checked_during_generation()
    {
        var result = Generate("[UpdateMapping(\"" + new string('я', 32) + ":\")] public sealed class BadController : BotController { [Callback(\"open\")] public void Open() { } }");
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "TBF007");
    }

    [Theory]
    [InlineData(62, false, false)]
    [InlineData(63, true, false)]
    [InlineData(31, false, true)]
    [InlineData(32, true, true)]
    public void Dynamic_utf8_byte_limits_include_cyrillic(int length, bool invalid, bool cyrillic = false)
    {
        var text = new string(cyrillic ? 'я' : 'a', length);
        if (invalid) Assert.Throws<ArgumentException>(() => CallbackLink.Create("x:{value}", text));
        else Assert.Equal("x:" + text, CallbackLink.Create("x:{value}", text).Data);
    }

    [Theory]
    [InlineData("")]
    [InlineData("two:parts")]
    public void Invalid_unescaped_values_are_rejected(string text)
    {
        Assert.Throws<ArgumentException>(() => CallbackLink.Create("x:{value}", text));
    }

    [Fact]
    public void Link_building_rejects_null_undefined_enum_and_ambiguous_value_boundaries()
    {
        Assert.Throws<ArgumentException>(() => CallbackLink.Create("x:{value}", new object?[] { null }));
        Assert.Throws<ArgumentException>(() => CallbackLink.Create("x:{value}", (ButtonStyle)999));
        Assert.Throws<ArgumentException>(() => CallbackLink.Create("x:{first}{second}", "ab", "cd"));
        Assert.Throws<ArgumentException>(() => CallbackLink.Create("x:{value}", DateTime.UtcNow));
    }

    [Fact]
    public void Action_buttons_preserve_all_existing_settings_and_manual_callbacks_still_work()
    {
        var route = CallbackLink.Create("profile:{id:int}", 42);
        var button = Buttons.Action("Profile", route).Style(ButtonStyle.Primary).Icon("123", "*").Label(Text.Bold("Open")).Disabled();
        Assert.Equal(ButtonKind.Callback, button.Kind);
        Assert.Equal("profile:42", button.Value);
        Assert.Equal(ButtonStyle.Primary, button.Appearance);
        Assert.Equal("123", button.IconId);
        Assert.Equal("*", button.IconFallback);
        Assert.NotNull(button.RichLabel);
        Assert.True(button.IsDisabled);
        Assert.Equal(Buttons.Callback("Profile", "profile:42"), Buttons.Action("Profile", route));
        Assert.Equal(route.Data, route.ToString());
    }

    private static Generated Generate(string source)
    {
        var compilation = CSharpCompilation.Create("RoutesTests" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(Imports + "\n" + source, path: "Controllers.cs")], References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new CallbackRoutesGenerator().AsSourceGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        return new Generated(output, diagnostics, driver.GetRunResult());
    }

    private static Assembly Compile(Generated generated)
    {
        Assert.Empty(generated.Diagnostics);
        using var output = new MemoryStream();
        var emitted = generated.Output.Emit(output);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics));
        output.Position = 0;
        return AssemblyLoadContext.Default.LoadFromStream(output);
    }

    private static CallbackLink Call(Assembly assembly, string type, string method, params object?[] arguments) =>
        (CallbackLink)assembly.GetType("Example." + type)!.GetMethod(method)!.Invoke(null, arguments)!;

    private sealed record Generated(Compilation Output, ImmutableArray<Diagnostic> Diagnostics, GeneratorDriverRunResult Run);
}
