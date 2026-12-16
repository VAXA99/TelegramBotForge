using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace TelegramBotForge.Generators;

// BOTF011, BOTF012: loaders and binders are found by type, so exactly one implementation must exist for each type.
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ImplementationAnalyzer : DiagnosticAnalyzer
{
    internal static readonly DiagnosticDescriptor SeveralImplementations = new(
        "BOTF011", "Several loaders or binders for one type",
        "{0} is implemented by {1}, so none of them is found automatically: keep one, or register it with bot.{2}<{3}>()",
        "TelegramBotForge.Views", DiagnosticSeverity.Warning, true, customTags: WellKnownDiagnosticTags.CompilationEnd);

    internal static readonly DiagnosticDescriptor MissingLoader = new(
        "BOTF012", "[Needs<T>] without a loader",
        "[Needs<{0}>] has no IViewDataLoader<{0}>: add a class that implements it, or register one with bot.AddViewDataLoader<TLoader>()",
        "TelegramBotForge.Views", DiagnosticSeverity.Warning, true, customTags: WellKnownDiagnosticTags.CompilationEnd);

    /// <summary>Diagnostics reported by this analyzer: BOTF011 and BOTF012.</summary>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(SeveralImplementations, MissingLoader);

    /// <summary>Registers analysis of IViewDataLoader and IParameterBinder implementations and [Needs] attributes.</summary>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var loader = start.Compilation.GetTypeByMetadataName("TelegramBotForge.Views.IViewDataLoader`1");
            var binder = start.Compilation.GetTypeByMetadataName("TelegramBotForge.Routing.IParameterBinder`1");
            var needs = start.Compilation.GetTypeByMetadataName("TelegramBotForge.Views.NeedsAttribute`1");
            if (loader is null || binder is null || needs is null) return;
            var implementations = new ConcurrentBag<(INamedTypeSymbol Contract, INamedTypeSymbol Type)>();
            var needed = new ConcurrentBag<(ITypeSymbol Data, Location? Location)>();

            start.RegisterSymbolAction(symbol =>
            {
                var type = (INamedTypeSymbol)symbol.Symbol;
                foreach (var attribute in type.GetAttributes().Concat(type.GetMembers().OfType<IMethodSymbol>().SelectMany(method => method.GetAttributes())))
                    if (SymbolEqualityComparer.Default.Equals(attribute.AttributeClass?.OriginalDefinition, needs))
                        needed.Add((attribute.AttributeClass!.TypeArguments[0],
                            attribute.ApplicationSyntaxReference?.GetSyntax(symbol.CancellationToken).GetLocation()));
                if (type is not { TypeKind: TypeKind.Class, IsAbstract: false } || type.TypeParameters.Length > 0) return;
                foreach (var contract in type.AllInterfaces)
                    if (SymbolEqualityComparer.Default.Equals(contract.OriginalDefinition, loader) ||
                        SymbolEqualityComparer.Default.Equals(contract.OriginalDefinition, binder))
                        implementations.Add((contract, type));
            }, SymbolKind.NamedType);

            start.RegisterCompilationEndAction(end =>
            {
                foreach (var group in implementations.GroupBy(item => item.Contract, SymbolEqualityComparer.Default))
                {
                    var types = group.Select(item => item.Type).OrderBy(type => type.ToDisplayString(), StringComparer.Ordinal).ToList();
                    if (types.Count < 2) continue;
                    var contract = (INamedTypeSymbol)group.Key!;
                    var register = SymbolEqualityComparer.Default.Equals(contract.OriginalDefinition, loader) ? "AddViewDataLoader" : "AddParameterBinder";
                    foreach (var type in types)
                        end.ReportDiagnostic(Diagnostic.Create(SeveralImplementations, type.Locations.FirstOrDefault(),
                            contract.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                            string.Join(" and ", types.Select(item => item.Name)), register, type.Name));
                }

                var loaded = new HashSet<ITypeSymbol>(implementations
                    .Where(item => SymbolEqualityComparer.Default.Equals(item.Contract.OriginalDefinition, loader))
                    .Select(item => item.Contract.TypeArguments[0]), SymbolEqualityComparer.Default);
                foreach (var (data, location) in needed)
                    if (!loaded.Contains(data) && !LoaderIn(data.ContainingAssembly, loader, data, end.Compilation.Assembly))
                        end.ReportDiagnostic(Diagnostic.Create(MissingLoader, location,
                            data.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
            });
        });
    }

    // The library also looks in the assembly that declares the data type.
    private static bool LoaderIn(IAssemblySymbol? assembly, INamedTypeSymbol loader, ITypeSymbol data, IAssemblySymbol current)
    {
        if (assembly is null || SymbolEqualityComparer.Default.Equals(assembly, current)) return false;
        return Types(assembly.GlobalNamespace).Any(type => type is { TypeKind: TypeKind.Class, IsAbstract: false } &&
            type.AllInterfaces.Any(contract => SymbolEqualityComparer.Default.Equals(contract.OriginalDefinition, loader) &&
                                               SymbolEqualityComparer.Default.Equals(contract.TypeArguments[0], data)));
    }

    private static IEnumerable<INamedTypeSymbol> Types(INamespaceSymbol space)
    {
        foreach (var type in space.GetTypeMembers())
            yield return type;
        foreach (var nested in space.GetNamespaceMembers())
            foreach (var type in Types(nested))
                yield return type;
    }
}
