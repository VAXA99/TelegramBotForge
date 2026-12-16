using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using TelegramBotForge.Controllers;
using TelegramBotForge.Generators;

namespace TelegramBotForge.Docs.Tests;

public sealed class DocsCompileTests
{
    public static TheoryData<string> Files() => new(DocSnippets.Files().Where(file => DocSnippets.Read(file).Count > 0));

    [Theory]
    [MemberData(nameof(Files))]
    public void Csharp_blocks_compile(string file)
    {
        var errors = Compile(file);
        Assert.True(errors.Count == 0, $"{file}: {errors.Count} errors\n" + string.Join('\n', errors));
    }

    [Fact]
    public void English_and_russian_pages_have_the_same_code_blocks()
    {
        foreach (var english in DocSnippets.Files().Where(file => file.StartsWith("docs/en/", StringComparison.Ordinal)))
        {
            var russian = "docs/ru/" + english["docs/en/".Length..];
            Assert.True(DocSnippets.Read(english).Count == DocSnippets.Read(russian).Count,
                $"{english} and {russian} have a different number of C# blocks.");
        }
    }

    private static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Append(typeof(BotController).Assembly.Location)
        .Append(typeof(SnippetBase).Assembly.Location)
        .Distinct()
        .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
        .ToArray();

    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);

    // The keys that the localization pages use as Str.* constants.
    private sealed class SampleResx : AdditionalText
    {
        public override string Path => "Resources/Strings.resx";

        public override Microsoft.CodeAnalysis.Text.SourceText GetText(CancellationToken cancellationToken = default) =>
            Microsoft.CodeAnalysis.Text.SourceText.From("<root>" + string.Concat(
                new[] { "Menu.Title", "Common.Back", "Command.Devices.Rename", "Device.Renamed" }
                    .Select(key => $"<data name=\"{key}\"><value>{key}</value></data>")) + "</root>");
    }

    // Lower-case names a block uses without declaring them are the reader's own values (view, ct, devices): the
    // first pass finds them and the second declares them as dynamic, so everything else is checked strictly.
    private static List<string> Compile(string file)
    {
        var snippets = DocSnippets.Read(file);
        var values = new Dictionary<int, HashSet<string>>();
        var errors = Compile(file, snippets, values, out var compilation);
        foreach (var diagnostic in compilation.GetDiagnostics().Where(diagnostic => diagnostic.Id == "CS0103"))
        {
            var tree = diagnostic.Location.SourceTree!;
            var node = tree.GetRoot().FindNode(diagnostic.Location.SourceSpan);
            var name = node.ToString();
            if (name.Length > 0 && char.IsLower(name[0]) && DocSnippets.SnippetOf(node) is { } snippet)
                (values.TryGetValue(snippet, out var set) ? set : values[snippet] = []).Add(name);
        }
        return values.Count == 0 ? errors : Compile(file, snippets, values, out _);
    }

    private static List<string> Compile(string file, IReadOnlyList<DocSnippet> snippets,
        IReadOnlyDictionary<int, HashSet<string>> values, out Compilation result)
    {
        var trees = new[]
        {
            CSharpSyntaxTree.ParseText(SnippetBase.Usings, ParseOptions, "GlobalUsings.cs"),
            CSharpSyntaxTree.ParseText(DocSnippets.Wrap(snippets, values), ParseOptions, file + ".cs"),
        };
        var compilation = CSharpCompilation.Create("MyBot", trees, References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        CSharpGeneratorDriver.Create([new CallbackRoutesGenerator().AsSourceGenerator(), new StringKeysGenerator().AsSourceGenerator()],
                [new SampleResx()])
            .WithUpdatedParseOptions(ParseOptions)
            .RunGeneratorsAndUpdateCompilation(compilation, out var generated, out _);
        result = generated;
        return generated.GetDiagnostics()
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(diagnostic =>
            {
                var span = diagnostic.Location.GetMappedLineSpan();
                return $"{span.Path}:{span.StartLinePosition.Line + 1}: {diagnostic.Id} {diagnostic.GetMessage()}";
            })
            .ToList();
    }
}
