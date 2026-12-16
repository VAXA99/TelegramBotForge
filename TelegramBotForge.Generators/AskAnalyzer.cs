using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace TelegramBotForge.Generators;

// BOTF004, BOTF005: Ask(prompt, answer, values) is checked only when the user presses the button; the build checks it now.
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AskAnalyzer : DiagnosticAnalyzer
{
    internal static readonly DiagnosticDescriptor UnknownAnswer = new(
        "BOTF004", "Ask answer is not an [Answer] method",
        "Controller '{0}': Ask sends the answer to '{1}', which is not a public instance method marked [Answer]",
        "TelegramBotForge.Controllers", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor MissingValues = new(
        "BOTF005", "Ask misses values of [Answer]",
        "Ask for '{0}' needs the values {1}: pass them as new {{ {1} }}",
        "TelegramBotForge.Controllers", DiagnosticSeverity.Error, true);

    /// <summary>Diagnostics reported by this analyzer: BOTF004 and BOTF005.</summary>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(UnknownAnswer, MissingValues);

    /// <summary>Registers analysis of Ask calls inside controllers.</summary>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var controller = start.Compilation.GetTypeByMetadataName("TelegramBotForge.Controllers.BotController");
            var answer = start.Compilation.GetTypeByMetadataName("TelegramBotForge.Controllers.AnswerAttribute");
            if (controller is null || answer is null) return;
            start.RegisterOperationAction(operation => Analyze(operation, controller, answer), OperationKind.Invocation);
        });
    }

    private static void Analyze(OperationAnalysisContext operation, INamedTypeSymbol controller, INamedTypeSymbol answerAttribute)
    {
        var invocation = (IInvocationOperation)operation.Operation;
        if (invocation.TargetMethod.Name != "Ask" || !SymbolEqualityComparer.Default.Equals(invocation.TargetMethod.ContainingType, controller))
            return;
        var owner = operation.ContainingSymbol.ContainingType;
        var answerArgument = invocation.Arguments.FirstOrDefault(argument => argument.Parameter?.Name == "answer");
        if (owner is null || owner.IsAbstract || answerArgument?.Value.ConstantValue is not { HasValue: true, Value: string name })
            return;

        var method = Hierarchy(owner).SelectMany(type => type.GetMembers(name)).OfType<IMethodSymbol>()
            .FirstOrDefault(candidate => candidate is { DeclaredAccessibility: Accessibility.Public, IsStatic: false, MethodKind: MethodKind.Ordinary });
        var attribute = method is null ? null : AnswerOf(method, answerAttribute);
        if (attribute is null)
        {
            operation.ReportDiagnostic(Diagnostic.Create(UnknownAnswer, answerArgument.Syntax.GetLocation(), owner.Name, name));
            return;
        }

        var required = attribute.ConstructorArguments.FirstOrDefault() is { Kind: TypedConstantKind.Array } names
            ? names.Values.Select(value => value.Value as string).OfType<string>().ToList()
            : new List<string>();
        if (required.Count == 0) return;
        var valuesArgument = invocation.Arguments.FirstOrDefault(argument => argument.Parameter?.Name == "values");
        var given = Given(valuesArgument);
        if (given is null) return;
        var missing = required.Where(value => !given.Contains(value)).ToList();
        if (missing.Count > 0)
            operation.ReportDiagnostic(Diagnostic.Create(MissingValues,
                (valuesArgument is { ArgumentKind: ArgumentKind.Explicit } ? valuesArgument.Syntax : invocation.Syntax).GetLocation(),
                name, string.Join(", ", missing)));
    }

    // The names Ask receives: the properties of new { ... }, none for null or an omitted argument, unknown otherwise.
    private static HashSet<string>? Given(IArgumentOperation? argument)
    {
        if (argument is null || argument.ArgumentKind == ArgumentKind.DefaultValue) return new HashSet<string>();
        var value = argument.Value;
        while (value is IConversionOperation conversion) value = conversion.Operand;
        if (value.ConstantValue is { HasValue: true, Value: null }) return new HashSet<string>();
        return value is IAnonymousObjectCreationOperation creation
            ? new HashSet<string>(creation.Initializers.OfType<ISimpleAssignmentOperation>()
                .Select(assignment => (assignment.Target as IPropertyReferenceOperation)?.Property.Name).OfType<string>(), StringComparer.Ordinal)
            : null;
    }

    private static AttributeData? AnswerOf(IMethodSymbol method, INamedTypeSymbol answer)
    {
        for (var current = method; current is not null; current = current.OverriddenMethod)
        {
            var found = current.GetAttributes().FirstOrDefault(attribute => SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, answer));
            if (found is not null) return found;
        }
        return null;
    }

    private static IEnumerable<INamedTypeSymbol> Hierarchy(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
            yield return current;
    }
}
