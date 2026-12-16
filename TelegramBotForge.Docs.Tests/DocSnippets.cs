using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace TelegramBotForge.Docs.Tests;

public sealed record DocSnippet(string File, int Line, string Code, string Setup);

public static partial class DocSnippets
{
    /// <summary>The repository root: the folder that holds TelegramBotForge.sln.</summary>
    public static string Root { get; } = FindRoot();

    /// <summary>Markdown files whose C# blocks are compiled, relative to <see cref="Root"/>.</summary>
    public static IEnumerable<string> Files() =>
        new[] { "README.md", "README.ru.md" }
            .Concat(Directory.GetFiles(Path.Combine(Root, "docs"), "*.md", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(Root, path).Replace('\\', '/'))
                .Order(StringComparer.Ordinal));

    /// <summary>
    /// Reads the ```csharp blocks of a markdown file. An HTML comment right above a block,
    /// <c>&lt;!-- csharp: IReadOnlyList&lt;Device&gt; devices; --&gt;</c>, is code the reader does not see: the
    /// block's own values, methods and types; <c>&lt;!-- csharp-page: ... --&gt;</c> anywhere in the file applies to
    /// every block of it. A block whose info string has more words after csharp (```csharp no-compile) is skipped.
    /// </summary>
    public static IReadOnlyList<DocSnippet> Read(string file)
    {
        var lines = System.IO.File.ReadAllLines(Path.Combine(Root, file));
        var snippets = new List<DocSnippet>();
        var page = string.Concat(lines.Select(line => PageSetupComment().Match(line)).Where(match => match.Success)
            .Select(match => match.Groups[1].Value + "\n"));
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].Trim() != "```csharp")
                continue;
            var start = i + 1;
            var end = start;
            while (end < lines.Length && lines[end].Trim() != "```")
                end++;
            var setup = page + (i > 0 && SetupComment().Match(lines[i - 1]) is { Success: true } match ? match.Groups[1].Value : "");
            snippets.Add(new DocSnippet(file, start + 1, string.Join('\n', lines[start..end]), setup));
            i = end;
        }
        return snippets;
    }

    /// <summary>
    /// Turns the snippets of one file into a compilable source: each snippet gets its own namespace, its types stay
    /// as written, loose members go into a controller and loose statements into an async method of it. #line
    /// directives point every diagnostic back to the markdown line.
    /// </summary>
    /// <param name="snippets">The blocks of one markdown file.</param>
    /// <param name="values">Per block: lower-case names it uses without declaring them, the reader's own values.</param>
    public static string Wrap(IReadOnlyList<DocSnippet> snippets, IReadOnlyDictionary<int, HashSet<string>> values)
    {
        var source = new StringBuilder();
        for (var n = 0; n < snippets.Count; n++)
            WrapOne(source, snippets[n], n, snippets.Count, values.GetValueOrDefault(n) ?? []);
        return source.ToString();
    }

    /// <summary>The block a line of the wrapped source belongs to, from its namespace.</summary>
    public static int? SnippetOf(SyntaxNode node) =>
        node.AncestorsAndSelf().OfType<NamespaceDeclarationSyntax>().LastOrDefault()?.Name.ToString() is { } name
        && name.StartsWith("Snippet", StringComparison.Ordinal) && int.TryParse(name["Snippet".Length..], out var n)
            ? n
            : null;

    private static void WrapOne(StringBuilder source, DocSnippet snippet, int n, int count, HashSet<string> values)
    {
        var code = Placeholders(snippet.Code);
        var root = ParseScript(code);
        // A list of values, one per line without ";" ("result.Text  // comment"), gets one at the end of each line.
        if (HasErrors(root) && ParseBody(code) is null && !HasErrors(ParseScript(LineMode(code))))
            root = ParseScript(code = LineMode(code));
        // "await using var bot = ..." does not parse as a script: a block of statements is read as a method body,
        // one line below its own text.
        var body = root.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error) ? ParseBody(code) : null;
        var usings = new StringBuilder();
        var types = new StringBuilder();
        var members = new StringBuilder();
        var statements = new StringBuilder();
        var setupFields = new StringBuilder();
        var setupTypes = new StringBuilder();
        string? controllerBase = null;
        foreach (var member in ParseScript(snippet.Setup).Members)
        {
            // A setup "partial class SnippetController : FlowController<Draft> { ... }" gives the block's own members
            // another base class.
            if (member is ClassDeclarationSyntax { Identifier.Text: "SnippetController" } controller)
            {
                types.Append(controller.ToFullString()).Append('\n');
                controllerBase = "";
                continue;
            }
            if (member is FieldDeclarationSyntax field)
                setupFields.Append("public static ").Append(field.Declaration.ToString()).Append(";\n");
            else if (member is GlobalStatementSyntax { Statement: LocalDeclarationStatementSyntax local })
                setupFields.Append("public static ").Append(local.Declaration.ToString()).Append(";\n");
            else if (member is MethodDeclarationSyntax method)
                setupFields.Append("public static ").Append(method.WithoutLeadingTrivia().ToString()).Append('\n');
            else if (member is GlobalStatementSyntax { Statement: LocalFunctionStatementSyntax function })
                setupFields.Append("public static ").Append(function.WithoutLeadingTrivia().ToString()).Append('\n');
            else
                setupTypes.Append(member.ToFullString()).Append('\n');
        }
        // A block of screen methods (bare Message() calls) lives in a View, everything else in a controller.
        var inView = ViewCall().IsMatch(code) && !ControllerCall().IsMatch(code);
        foreach (var statement in body ?? [])
            Emit(statements, snippet, statement, Statement(statement), -1);
        if (body is not null)
            root = SyntaxFactory.CompilationUnit();
        foreach (var directive in root.Usings)
            Emit(usings, snippet, directive, directive.ToFullString());
        var incomplete = 0;
        foreach (var member in root.Members)
        {
            switch (member)
            {
                case GlobalStatementSyntax statement:
                    Emit(statements, snippet, member, Statement(statement.Statement));
                    break;
                case FieldDeclarationSyntax field when field.Modifiers.Count == 0:
                    Emit(statements, snippet, member, field.ToFullString());
                    break;
                case BaseTypeDeclarationSyntax or DelegateDeclarationSyntax or BaseNamespaceDeclarationSyntax:
                    Emit(types, snippet, member, member.ToFullString());
                    break;
                case IncompleteMemberSyntax:
                    Emit(members, snippet, member, member.ToFullString() + $" public void __Incomplete{incomplete++}() {{ }}");
                    break;
                default:
                    Emit(members, snippet, member, member.ToFullString());
                    break;
            }
        }

        // Blocks of a page see each other's types; a block's own setup types win over them, and nobody else sees them.
        var others = string.Concat(Enumerable.Range(0, count).Where(m => m != n).Select(m => $"using Snippet{m}.Code;\n"));
        var kind = inView ? "SnippetView : global::TelegramBotForge.Views.View"
            : "SnippetController" + (controllerBase ?? " : global::TelegramBotForge.Docs.Tests.SnippetBase");
        var fields = string.Concat(values.Order(StringComparer.Ordinal).Select(name => $"public static dynamic {name} = default!;\n"))
            + setupFields;
        source.Append($$"""
            #line hidden
            namespace Snippet{{n}}
            {
            {{others}}
                namespace Setup
                {
            {{setupTypes}}
                    public static class Values
                    {
            {{fields}}
                    }
                }

                namespace Code
                {
                using global::Snippet{{n}}.Setup;
                using static global::Snippet{{n}}.Setup.Values;
            {{usings}}
            #line hidden
            {{types}}
            #line hidden
                public partial class {{kind}}
                {
            {{members}}
            #line hidden
                    public async global::System.Threading.Tasks.Task<object?> SnippetBody()
                    {
            {{statements}}
            #line hidden
                        await global::System.Threading.Tasks.Task.CompletedTask;
                        return null;
                    }
                }
                }
            }

            """);
    }

    // "result.Text   // comment" is a list of what a value has: it becomes "_ = result.Text;". A missing ";"
    // goes before the trailing comment.
    private static string Statement(StatementSyntax statement)
    {
        if (statement is not ExpressionStatementSyntax { Expression: var expression } expressionStatement)
            return statement.ToFullString();
        var discard = expression is not (InvocationExpressionSyntax or AssignmentExpressionSyntax or AwaitExpressionSyntax
            or ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax or PostfixUnaryExpressionSyntax
            or PrefixUnaryExpressionSyntax);
        if (!discard && !expressionStatement.SemicolonToken.IsMissing)
            return statement.ToFullString();
        var semicolon = expressionStatement.SemicolonToken.IsMissing ? expression.GetTrailingTrivia().ToFullString() : "";
        return statement.GetLeadingTrivia().ToFullString() + (discard ? "_ = " : "")
            + expression.WithoutTrivia().ToFullString() + ";"
            + (expressionStatement.SemicolonToken.IsMissing ? semicolon : expressionStatement.SemicolonToken.TrailingTrivia.ToFullString());
    }

    private static void Emit(StringBuilder target, DocSnippet snippet, SyntaxNode node, string text, int offset = 0)
    {
        var line = node.SyntaxTree.GetLineSpan(node.FullSpan).StartLinePosition.Line + offset;
        target.Append($"#line {snippet.Line + line} \"{snippet.File}\"\n").Append(text);
        if (!text.EndsWith('\n'))
            target.Append('\n');
    }

    // "=> ..." and "{ ... }" stand for code the reader writes; they become code that compiles without changing lines.
    private static string Placeholders(string code)
    {
        // A block that starts with ".Row(...)" continues a Message() chain.
        code = ChainStart().Replace(code, "$1Message()$2", 1);
        code = ArrowPlaceholder().Replace(code, "=> default!;");
        code = BlockPlaceholder().Replace(code, "{ }");
        code = code.Replace("await ...;", "await Task.CompletedTask;");
        return LinePlaceholder().Replace(code, "");
    }

    // A loose expression may end without ";" in a snippet; the parser is asked where one is missing.
    private static CompilationUnitSyntax ParseScript(string code)
    {
        var options = new CSharpParseOptions(LanguageVersion.Latest, kind: SourceCodeKind.Script);
        for (var attempt = 0; ; attempt++)
        {
            var tree = CSharpSyntaxTree.ParseText(code, options);
            var missing = tree.GetDiagnostics().FirstOrDefault(diagnostic => diagnostic.Id == "CS1002");
            if (missing is null || attempt == 50)
                return tree.GetCompilationUnitRoot();
            code = code.Insert(missing.Location.SourceSpan.Start, ";");
        }
    }

    private static bool HasErrors(SyntaxNode root) =>
        root.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

    private static string LineMode(string code)
    {
        var lines = code.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var comment = lines[i].IndexOf("//", StringComparison.Ordinal);
            var text = comment < 0 ? lines[i] : lines[i][..comment];
            var next = lines.Skip(i + 1).FirstOrDefault(line => line.Trim().Length > 0 && !line.TrimStart().StartsWith("//", StringComparison.Ordinal));
            if (text.Trim().Length == 0 || text.TrimEnd()[^1] is ';' or '{' or '}' or ',' or '(' or '[' or '=' or '>'
                || next?.TrimStart() is ['.', ..] or ['?', ..] or [':', ..] or ['{', ..])
                continue;
            lines[i] = text.TrimEnd() + ";" + (comment < 0 ? "" : " " + lines[i][comment..]);
        }
        return string.Join('\n', lines);
    }

    private static IReadOnlyList<StatementSyntax>? ParseBody(string code)
    {
        var tree = CSharpSyntaxTree.ParseText("async System.Threading.Tasks.Task __Body() {\n" + code + "\n}",
            new CSharpParseOptions(LanguageVersion.Latest, kind: SourceCodeKind.Script));
        if (tree.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
            return null;
        return tree.GetCompilationUnitRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().FirstOrDefault()?.Body?.Statements
            ?? tree.GetCompilationUnitRoot().DescendantNodes().OfType<LocalFunctionStatementSyntax>().FirstOrDefault()?.Body?.Statements
            as IReadOnlyList<StatementSyntax>;
    }

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !System.IO.File.Exists(Path.Combine(directory.FullName, "TelegramBotForge.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("TelegramBotForge.sln was not found above the test folder.");
    }

    [GeneratedRegex(@"^<!--\s*csharp:(.*)-->\s*$")]
    private static partial Regex SetupComment();

    [GeneratedRegex(@"^<!--\s*csharp-page:(.*)-->\s*$")]
    private static partial Regex PageSetupComment();

    [GeneratedRegex(@"\A((?:\s*//[^\n]*\n)*\s*)(\.\w)")]
    private static partial Regex ChainStart();

    [GeneratedRegex(@"(?<![\w.])Message\(")]
    private static partial Regex ViewCall();

    [GeneratedRegex(@"(?<![\w.])(Reply|Edit|Send|Flow|Next|Complete|Ask|Delete)\(")]
    private static partial Regex ControllerCall();

    [GeneratedRegex(@"=>\s*\.\.\.;?")]
    private static partial Regex ArrowPlaceholder();

    [GeneratedRegex(@"\{\s*\.\.\.\s*\}")]
    private static partial Regex BlockPlaceholder();

    [GeneratedRegex(@"^\s*\.\.\.\s*$", RegexOptions.Multiline)]
    private static partial Regex LinePlaceholder();
}
