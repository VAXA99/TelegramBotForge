using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace TelegramBotForge.Generators;

// BOTF006-BOTF010: flow mistakes that otherwise stop the bot at startup, or fail only when a button is pressed.
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class FlowAnalyzer : DiagnosticAnalyzer
{
    internal static readonly DiagnosticDescriptor EditOriginWithoutManagedMessages = new(
        "BOTF006", "EditOrigin needs ManageMessages",
        "Flow '{0}': EditOrigin works only with [Flow(..., ManageMessages = true)]",
        "TelegramBotForge.Flows", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor FlowWithoutController = new(
        "BOTF007", "FlowController and [Flow] go together",
        "'{0}': {1}",
        "TelegramBotForge.Flows", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor WrongStep = new(
        "BOTF008", "Step of another enum",
        "Flow '{0}': {1} must be a {2} value",
        "TelegramBotForge.Flows", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor MissingScreen = new(
        "BOTF009", "Step without a screen",
        "Flow '{0}': step {1}.{2} has no [StepScreen({1}.{2})] method in a View",
        "TelegramBotForge.Flows", DiagnosticSeverity.Warning, true, customTags: WellKnownDiagnosticTags.CompilationEnd);

    internal static readonly DiagnosticDescriptor DuplicateScreen = new(
        "BOTF010", "Two screens for one step",
        "Step {0}.{1} already has the screen '{2}'",
        "TelegramBotForge.Flows", DiagnosticSeverity.Error, true, customTags: WellKnownDiagnosticTags.CompilationEnd);

    /// <summary>Diagnostics reported by this analyzer: BOTF006 to BOTF010.</summary>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(EditOriginWithoutManagedMessages, FlowWithoutController, WrongStep, MissingScreen, DuplicateScreen);

    /// <summary>Registers analysis of flow controllers, their steps and step screens.</summary>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var symbols = Symbols.Create(start.Compilation);
            if (symbols is null) return;
            var flows = new ConcurrentBag<(INamedTypeSymbol Controller, INamedTypeSymbol Steps)>();
            var screens = new ConcurrentBag<(IMethodSymbol Method, TypedConstant Step)>();

            start.RegisterSymbolAction(symbol => AnalyzeType(symbol, symbols, flows, screens), SymbolKind.NamedType);
            start.RegisterOperationAction(operation => AnalyzeEditOrigin(operation, symbols), OperationKind.Invocation);
            start.RegisterCompilationEndAction(end => ReportScreens(end, flows, screens));
        });
    }

    private static void AnalyzeType(SymbolAnalysisContext context, Symbols symbols,
        ConcurrentBag<(INamedTypeSymbol, INamedTypeSymbol)> flows, ConcurrentBag<(IMethodSymbol, TypedConstant)> screens)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
            foreach (var screen in method.GetAttributes().Where(attribute => Is(attribute, symbols.StepScreen)))
                if (screen.ConstructorArguments.Length == 1)
                    screens.Add((method, screen.ConstructorArguments[0]));

        if (type.TypeKind != TypeKind.Class || type.IsAbstract || type.TypeParameters.Length > 0) return;
        var flow = type.GetAttributes().FirstOrDefault(attribute => Is(attribute, symbols.Flow));
        var isController = DerivesFrom(type, symbols.FlowController);
        var location = type.Locations.FirstOrDefault();
        if (isController != (flow is not null))
        {
            context.ReportDiagnostic(Diagnostic.Create(FlowWithoutController, location, type.Name, isController
                ? "a FlowController needs [Flow(\"id\", typeof(Steps))]"
                : "[Flow] works only on a class derived from FlowController"));
            return;
        }
        if (flow is null || flow.ConstructorArguments.Length < 2 || flow.ConstructorArguments[1].Value is not INamedTypeSymbol { TypeKind: TypeKind.Enum } steps)
            return;
        flows.Add((type, steps));

        CheckStep(context, type, steps, flow, Named(flow, "Start"), "Start");
        foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
        {
            foreach (var attribute in method.GetAttributes())
            {
                if (Is(attribute, symbols.Step))
                {
                    if (attribute.ConstructorArguments.Length == 1)
                        CheckStep(context, type, steps, attribute, attribute.ConstructorArguments[0], $"[Step] of {method.Name}");
                    CheckStep(context, type, steps, attribute, Named(attribute, "Next"), $"Next of {method.Name}");
                    CheckStep(context, type, steps, attribute, Named(attribute, "Previous"), $"Previous of {method.Name}");
                }
                else if (Is(attribute, symbols.OnEdited) && attribute.ConstructorArguments.Length == 1)
                    CheckStep(context, type, steps, attribute, attribute.ConstructorArguments[0], $"[OnEdited] of {method.Name}");
            }
        }
    }

    private static void CheckStep(SymbolAnalysisContext context, INamedTypeSymbol flow, INamedTypeSymbol steps, AttributeData attribute,
        TypedConstant? value, string place)
    {
        if (value is not { IsNull: false } step || SymbolEqualityComparer.Default.Equals(step.Type, steps)) return;
        context.ReportDiagnostic(Diagnostic.Create(WrongStep,
            attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation() ?? flow.Locations.FirstOrDefault(),
            flow.Name, place, steps.Name));
    }

    private static void AnalyzeEditOrigin(OperationAnalysisContext context, Symbols symbols)
    {
        var invocation = (IInvocationOperation)context.Operation;
        if (invocation.TargetMethod.Name != "EditOrigin" ||
            !SymbolEqualityComparer.Default.Equals(invocation.TargetMethod.ContainingType, symbols.FlowController))
            return;
        var owner = context.ContainingSymbol.ContainingType;
        var flow = owner?.GetAttributes().FirstOrDefault(attribute => Is(attribute, symbols.Flow));
        if (owner is null || flow is null || Named(flow, "ManageMessages") is { Value: true }) return;
        context.ReportDiagnostic(Diagnostic.Create(EditOriginWithoutManagedMessages, invocation.Syntax.GetLocation(), owner.Name));
    }

    private static void ReportScreens(CompilationAnalysisContext context,
        ConcurrentBag<(INamedTypeSymbol Controller, INamedTypeSymbol Steps)> flows, ConcurrentBag<(IMethodSymbol Method, TypedConstant Step)> screens)
    {
        var shown = new Dictionary<(INamedTypeSymbol, long), IMethodSymbol>(new StepComparer());
        foreach (var (method, step) in screens.OrderBy(screen => screen.Method.ContainingType.ToDisplayString(), StringComparer.Ordinal)
                     .ThenBy(screen => screen.Method.Name, StringComparer.Ordinal))
        {
            if (step.Type is not INamedTypeSymbol { TypeKind: TypeKind.Enum } steps || step.Value is null) continue;
            var key = (steps, Convert.ToInt64(step.Value));
            if (shown.TryGetValue(key, out var first))
                context.ReportDiagnostic(Diagnostic.Create(DuplicateScreen, method.Locations.FirstOrDefault(), steps.Name,
                    NameOf(steps, key.Item2), $"{first.ContainingType.Name}.{first.Name}"));
            else
                shown[key] = method;
        }
        foreach (var (controller, steps) in flows)
            foreach (var member in steps.GetMembers().OfType<IFieldSymbol>().Where(field => field.HasConstantValue))
                if (!shown.ContainsKey((steps, Convert.ToInt64(member.ConstantValue))))
                    context.ReportDiagnostic(Diagnostic.Create(MissingScreen, controller.Locations.FirstOrDefault(), controller.Name, steps.Name, member.Name));
    }

    private static string NameOf(INamedTypeSymbol steps, long value) =>
        steps.GetMembers().OfType<IFieldSymbol>().FirstOrDefault(field => field.HasConstantValue && Convert.ToInt64(field.ConstantValue) == value)?.Name
        ?? value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static TypedConstant? Named(AttributeData attribute, string name)
    {
        foreach (var argument in attribute.NamedArguments)
            if (argument.Key == name)
                return argument.Value;
        return null;
    }

    private static bool Is(AttributeData attribute, INamedTypeSymbol type) =>
        SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, type);

    private static bool DerivesFrom(INamedTypeSymbol type, INamedTypeSymbol baseType)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
            if (SymbolEqualityComparer.Default.Equals(current, baseType))
                return true;
        return false;
    }

    private sealed class StepComparer : IEqualityComparer<(INamedTypeSymbol Type, long Value)>
    {
        public bool Equals((INamedTypeSymbol Type, long Value) x, (INamedTypeSymbol Type, long Value) y) =>
            x.Value == y.Value && SymbolEqualityComparer.Default.Equals(x.Type, y.Type);

        public int GetHashCode((INamedTypeSymbol Type, long Value) obj) =>
            SymbolEqualityComparer.Default.GetHashCode(obj.Type) * 31 + obj.Value.GetHashCode();
    }

    private sealed class Symbols
    {
        private Symbols(INamedTypeSymbol flowController, INamedTypeSymbol flow, INamedTypeSymbol step, INamedTypeSymbol onEdited, INamedTypeSymbol stepScreen)
        {
            FlowController = flowController;
            Flow = flow;
            Step = step;
            OnEdited = onEdited;
            StepScreen = stepScreen;
        }

        public INamedTypeSymbol FlowController { get; }
        public INamedTypeSymbol Flow { get; }
        public INamedTypeSymbol Step { get; }
        public INamedTypeSymbol OnEdited { get; }
        public INamedTypeSymbol StepScreen { get; }

        public static Symbols? Create(Compilation compilation) =>
            compilation.GetTypeByMetadataName("TelegramBotForge.Controllers.FlowController") is { } flowController &&
            compilation.GetTypeByMetadataName("TelegramBotForge.Controllers.FlowAttribute") is { } flow &&
            compilation.GetTypeByMetadataName("TelegramBotForge.Controllers.StepAttribute") is { } step &&
            compilation.GetTypeByMetadataName("TelegramBotForge.Controllers.OnEditedAttribute") is { } onEdited &&
            compilation.GetTypeByMetadataName("TelegramBotForge.Views.StepScreenAttribute") is { } stepScreen
                ? new Symbols(flowController, flow, step, onEdited, stepScreen)
                : null;
    }
}
