using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using TelegramBotForge.Controllers;

namespace TelegramBotForge.Generators.Tests;

public sealed class StringsAndAnalyzerTests
{
    private static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        .Append(typeof(BotController).Assembly.Location).Distinct().Select(path => MetadataReference.CreateFromFile(path)).ToArray();

    [Fact]
    public void Message_outside_a_public_screen_is_an_error()
    {
        var diagnostics = Analyze("""
            using System.Threading.Tasks;
            using TelegramBotForge.Views;
            namespace Example;
            public sealed class CardView : View
            {
                public Message Open() => Message().Paragraph("ok");
                public async Task<Message> Load() { await Task.Yield(); return Message(); }
                public Message Lambda() { System.Func<Message> make = () => Message(); return make(); }
                public Message Named() => Helper();
                private Message Helper() => Message();
                public string Text() { Message(); return ""; }
                private Message Explicit() => Message("Open");
            }
            """);

        Assert.Equal(["Helper", "Text"], diagnostics.Where(diagnostic => diagnostic.Id == "BOTF001")
            .Select(diagnostic => diagnostic.GetMessage().Split('\'')[3]).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Resource_keys_become_constants()
    {
        var (assembly, diagnostics) = Generate(
            ("Resources.resx", Resx("Command.Devices.Rename", "Command.Devices", "Common.Next", "Start-Menu")),
            ("Resources.ru.resx", Resx("Command.Devices.Rename", "Command.Devices", "Common.Next", "Start-Menu")));

        Assert.Empty(diagnostics);
        var str = assembly.GetType("Example.Str")!;
        Assert.Equal("Command.Devices.Rename", Constant(str, "Command+Devices", "Rename"));
        Assert.Equal("Command.Devices", Constant(str, "Command", "DevicesKey"));
        Assert.Equal("Common.Next", Constant(str, "Common", "Next"));
        Assert.Equal("Start-Menu", (string)str.GetField("Start_Menu")!.GetRawConstantValue()!);
    }

    [Fact]
    public void A_key_missing_in_a_language_is_reported()
    {
        var (_, diagnostics) = Generate(
            ("Resources.resx", Resx("Common.Next", "Common.Back")),
            ("Resources.ka.resx", Resx("Common.Next")));

        var missing = Assert.Single(diagnostics);
        Assert.Equal("BOTF002", missing.Id);
        Assert.Contains("Common.Back", missing.GetMessage());
        Assert.Contains("ka", missing.GetMessage());
    }

    private static string Constant(Type str, string nested, string name)
    {
        var type = nested.Split('+').Aggregate(str, (current, part) => current.GetNestedType(part)!);
        return (string)type.GetField(name)!.GetRawConstantValue()!;
    }

    private static string Resx(params string[] keys) =>
        "<?xml version=\"1.0\" encoding=\"utf-8\"?><root>" +
        string.Concat(keys.Select(key => $"<data name=\"{key}\" xml:space=\"preserve\"><value>{key}</value></data>")) +
        "<data name=\"Logo\" type=\"System.Resources.ResXFileRef, System.Windows.Forms\"><value>logo.png</value></data></root>";

    private static ImmutableArray<Diagnostic> Analyze(string source)
    {
        var compilation = CSharpCompilation.Create("Analyzer" + Guid.NewGuid().ToString("N"), [CSharpSyntaxTree.ParseText(source)], References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.Empty(compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        return compilation.WithAnalyzers([new ViewMessageAnalyzer()]).GetAnalyzerDiagnosticsAsync().Result;
    }

    private static (Assembly Assembly, ImmutableArray<Diagnostic> Diagnostics) Generate(params (string Path, string Text)[] files)
    {
        var compilation = CSharpCompilation.Create("Example", [CSharpSyntaxTree.ParseText("namespace Example; public static class Marker { }")], References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver driver = CSharpGeneratorDriver.Create([new StringKeysGenerator().AsSourceGenerator()],
            files.Select(file => (AdditionalText)new MemoryText(file.Path, file.Text)));
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        using var stream = new MemoryStream();
        var emitted = output.Emit(stream);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics));
        stream.Position = 0;
        return (new AssemblyLoadContext(null, true).LoadFromStream(stream), diagnostics);
    }

    private sealed class MemoryText(string path, string text) : AdditionalText
    {
        public override string Path => path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }
}
