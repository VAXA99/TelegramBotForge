using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace TelegramBotForge.Generators;

// BOTF001: Message() works only directly in a public screen method; elsewhere it fails when the screen is built.
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ViewMessageAnalyzer : DiagnosticAnalyzer
{
    internal static readonly DiagnosticDescriptor MessageOutsideScreen = new(
        "BOTF001", "Message() outside a public screen",
        "View '{0}': Message() is called in '{1}', which is not a public screen returning Message, Task<Message> or ValueTask<Message>; call it in the public screen and pass the message to helpers",
        "TelegramBotForge.Views", DiagnosticSeverity.Error, true);

    /// <summary>Diagnostics reported by this analyzer: BOTF001.</summary>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(MessageOutsideScreen);

    /// <summary>Registers analysis of Message() calls inside views.</summary>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var view = start.Compilation.GetTypeByMetadataName("TelegramBotForge.Views.View");
            var message = start.Compilation.GetTypeByMetadataName("TelegramBotForge.Views.Message");
            if (view is null || message is null) return;
            var task = start.Compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1");
            var valueTask = start.Compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1");
            start.RegisterOperationAction(operation =>
            {
                var invocation = (IInvocationOperation)operation.Operation;
                if (invocation.TargetMethod.Name != "Message" || !SymbolEqualityComparer.Default.Equals(invocation.TargetMethod.ContainingType, view) ||
                    invocation.Arguments.Any(argument => argument.ArgumentKind == ArgumentKind.Explicit))
                    return;
                var screen = operation.ContainingSymbol as IMethodSymbol;
                while (screen is { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction })
                    screen = screen.ContainingSymbol as IMethodSymbol;
                if (screen is null || IsScreen(screen, message, task, valueTask)) return;
                operation.ReportDiagnostic(Diagnostic.Create(MessageOutsideScreen, invocation.Syntax.GetLocation(),
                    screen.ContainingType.Name, screen.Name));
            }, OperationKind.Invocation);
        });
    }

    private static bool IsScreen(IMethodSymbol method, INamedTypeSymbol message, INamedTypeSymbol? task, INamedTypeSymbol? valueTask)
    {
        if (method.MethodKind != MethodKind.Ordinary || method.DeclaredAccessibility != Accessibility.Public || method.IsStatic) return false;
        var returns = method.ReturnType;
        if (SymbolEqualityComparer.Default.Equals(returns, message)) return true;
        return returns is INamedTypeSymbol { IsGenericType: true } generic &&
               (SymbolEqualityComparer.Default.Equals(generic.OriginalDefinition, task) || SymbolEqualityComparer.Default.Equals(generic.OriginalDefinition, valueTask)) &&
               SymbolEqualityComparer.Default.Equals(generic.TypeArguments[0], message);
    }
}
