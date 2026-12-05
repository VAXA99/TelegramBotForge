using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using TelegramBotForge.Routing;

namespace TelegramBotForge.Generators;

/// <summary>Generates typed callback links from controller annotations, using the runtime's shared route syntax.</summary>
[Generator(LanguageNames.CSharp)]
public sealed class CallbackRoutesGenerator : IIncrementalGenerator
{
    private const string CallbackAttribute = "TelegramBotForge.Controllers.CallbackAttribute";
    private const string MappingAttribute = "TelegramBotForge.Controllers.UpdateMappingAttribute";
    private static readonly DiagnosticDescriptor MissingParameter = Descriptor("TBF001", "Missing callback parameter", "Action '{0}': template '{1}' has no action parameter named '{2}'");
    private static readonly DiagnosticDescriptor ConstraintMismatch = Descriptor("TBF002", "Incompatible callback constraint", "Action '{0}': parameter '{1}' of type '{2}' cannot use constraint ':{3}' in '{4}'");
    private static readonly DiagnosticDescriptor Unsupported = Descriptor("TBF003", "Unsupported callback signature", "Action '{0}': {1}");
    private static readonly DiagnosticDescriptor Ambiguous = Descriptor("TBF004", "Ambiguous callback variants", "Action '{0}': conflicting callback templates '{1}' and '{2}' cannot be selected uniquely from optional defaults");
    private static readonly DiagnosticDescriptor MethodConflict = Descriptor("TBF005", "Generated method conflict", "Controller '{0}': callback actions conflict with generated method '{1}'; use distinct action names or route parameter signatures");
    private static readonly DiagnosticDescriptor TypeConflict = Descriptor("TBF006", "Generated Routes type conflict", "Controller '{0}': generated type '{1}' conflicts with another controller or an existing type; remove or rename the manual Routes type");
    private static readonly DiagnosticDescriptor InvalidTemplate = Descriptor("TBF007", "Invalid callback template or prefix", "Action '{0}': invalid callback template/prefix '{1}': {2}");

    /// <summary>Registers incremental semantic discovery of controller classes.</summary>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var controllers = context.SyntaxProvider.CreateSyntaxProvider(
            static (node, _) => node is ClassDeclarationSyntax,
            static (syntax, ct) => syntax.SemanticModel.GetDeclaredSymbol((ClassDeclarationSyntax)syntax.Node, ct))
            .Where(static symbol => symbol is not null && IsController(symbol));
        context.RegisterSourceOutput(controllers.Collect().Combine(context.CompilationProvider),
            static (production, input) => Generate(production, input.Left, input.Right));
    }

    private static bool IsController(INamedTypeSymbol symbol)
    {
        for (var current = symbol.BaseType; current is not null; current = current.BaseType)
            if (current.ToDisplayString() == "TelegramBotForge.Controllers.BotController") return true;
        return false;
    }

    private static void Generate(SourceProductionContext context, ImmutableArray<INamedTypeSymbol?> candidates, Compilation compilation)
    {
        var controllers = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var candidate in candidates)
            if (candidate is not null) controllers.Add(candidate);
        var generatedNames = new Dictionary<string, INamedTypeSymbol>(StringComparer.Ordinal);
        foreach (var controller in controllers.OrderBy(symbol => symbol.ToDisplayString(), StringComparer.Ordinal))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var actions = Methods(controller).Select(method => (Method: method, Attributes: Callbacks(method).ToArray()))
                .Where(action => action.Attributes.Length != 0).ToArray();
            if (actions.Length == 0) continue;
            var className = (controller.Name.EndsWith("Controller", StringComparison.Ordinal)
                ? controller.Name.Substring(0, controller.Name.Length - "Controller".Length) : controller.Name) + "Routes";
            var namespaceName = controller.ContainingNamespace.IsGlobalNamespace ? "" : controller.ContainingNamespace.ToDisplayString();
            var qualified = namespaceName + "." + className;
            if (controller.ContainingNamespace.GetTypeMembers(className).Length != 0 || generatedNames.TryGetValue(qualified, out _))
            {
                context.ReportDiagnostic(Diagnostic.Create(TypeConflict, LocationOf(controller), controller.Name, qualified));
                continue;
            }
            generatedNames.Add(qualified, controller);
            if (controller.IsGenericType || Containers(controller).Any(container => container.IsGenericType))
            {
                context.ReportDiagnostic(Diagnostic.Create(Unsupported, LocationOf(controller), controller.Name, "generic controller types are not supported"));
                continue;
            }
            var prefix = Mapping(controller);
            var methods = new List<GeneratedMethod>();
            foreach (var action in actions)
            {
                var generated = ReadMethod(context, compilation, controller, action.Method, action.Attributes, prefix);
                if (generated is not null) methods.Add(generated);
            }
            var conflicts = new HashSet<GeneratedMethod>(methods.GroupBy(method => method.Symbol.Name + "(" + string.Join(",", method.Parameters.Select(parameter =>
                    parameter.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))) + ")", StringComparer.Ordinal)
                .Where(group => group.Count() > 1).SelectMany(group => group));
            foreach (var method in methods.Where(method => method.Symbol.Name == className || conflicts.Contains(method)))
                context.ReportDiagnostic(Diagnostic.Create(MethodConflict, LocationOf(method.Symbol), controller.Name, method.Symbol.Name));
            var source = new StringBuilder("#nullable enable\n");
            if (namespaceName.Length != 0) source.Append("namespace ").Append(namespaceName).Append("\n{\n");
            var publicType = controller.DeclaredAccessibility == Accessibility.Public && Containers(controller).All(container => container.DeclaredAccessibility == Accessibility.Public);
            source.Append(publicType ? "public" : "internal").Append(" static class @").Append(className).Append("\n{\n");
            foreach (var method in methods.Where(method => method.Symbol.Name != className && !conflicts.Contains(method))) Emit(source, method);
            source.Append("}\n");
            if (namespaceName.Length != 0) source.Append("}\n");
            context.AddSource(qualified + ".g.cs", source.ToString());
        }
    }

    private static GeneratedMethod? ReadMethod(SourceProductionContext context, Compilation compilation, INamedTypeSymbol controller,
        IMethodSymbol method, AttributeData[] attributes, string? prefix)
    {
        var name = controller.Name + "." + method.Name;
        var failed = false;
        if (method.DeclaredAccessibility != Accessibility.Public || method.IsStatic || method.IsGenericMethod || method.MethodKind != MethodKind.Ordinary)
        {
            context.ReportDiagnostic(Diagnostic.Create(Unsupported, LocationOf(method), name, "callback actions must be public, nonstatic and nongeneric"));
            return null;
        }
        var variants = new List<Variant>();
        var used = new HashSet<IParameterSymbol>(SymbolEqualityComparer.Default);
        foreach (var attribute in attributes)
        {
            var template = attribute.ConstructorArguments.FirstOrDefault().Value as string;
            var effectiveTemplate = (prefix ?? "<null>") + (template ?? "<null>");
            RouteSyntax syntax;
            try
            {
                if (prefix is null) throw new ArgumentException("UpdateMapping prefix cannot be null.");
                if (template is null) throw new ArgumentException("Callback template cannot be null.");
                _ = new RouteSyntax(template);
                template = prefix + template;
                syntax = new RouteSyntax(template);
                if (Encoding.UTF8.GetByteCount(syntax.Literal) + syntax.Parameters.Count > RouteSyntax.MaxCallbackDataBytes)
                    throw new ArgumentException("No parameter values can fit Telegram's 64-byte limit.");
            }
            catch (ArgumentException exception)
            {
                context.ReportDiagnostic(Diagnostic.Create(InvalidTemplate, LocationOf(attribute, method), name, effectiveTemplate, exception.Message));
                failed = true;
                continue;
            }
            var parameters = new List<IParameterSymbol>();
            foreach (var placeholder in syntax.Parameters)
            {
                var parameter = method.Parameters.FirstOrDefault(parameter => string.Equals(parameter.Name, placeholder.Name, StringComparison.OrdinalIgnoreCase));
                if (parameter is null)
                {
                    context.ReportDiagnostic(Diagnostic.Create(MissingParameter, LocationOf(attribute, method), name, template, placeholder.Name));
                    failed = true;
                    continue;
                }
                parameters.Add(parameter);
                used.Add(parameter);
                var type = Underlying(parameter.Type);
                var typeName = type.ToDisplayString();
                var metadataName = MetadataName(type);
                var isEnum = type.TypeKind == TypeKind.Enum;
                if (!RouteValueRules.IsSupported(metadataName, isEnum) || parameter.RefKind != RefKind.None || type.IsRefLikeType)
                {
                    context.ReportDiagnostic(Diagnostic.Create(Unsupported, LocationOf(parameter), name, $"parameter '{parameter.Name}' ({typeName}) has no supported callback formatter"));
                    failed = true;
                }
                else if (!compilation.IsSymbolAccessibleWithin(type, compilation.Assembly))
                {
                    context.ReportDiagnostic(Diagnostic.Create(Unsupported, LocationOf(parameter), name, $"parameter '{parameter.Name}' ({typeName}) is not accessible to a namespace-level Routes class"));
                    failed = true;
                }
                else if (!RouteValueRules.AcceptsConstraint(metadataName, isEnum, placeholder.Constraint))
                {
                    context.ReportDiagnostic(Diagnostic.Create(ConstraintMismatch, LocationOf(attribute, method), name, parameter.Name, typeName, placeholder.Constraint, template));
                    failed = true;
                }
            }
            variants.Add(new Variant(template, attribute, parameters));
        }
        if (failed) return null;
        var routeParameters = method.Parameters.Where(parameter => used.Contains(parameter)).ToArray();
        var defaults = new Dictionary<IParameterSymbol, string>(SymbolEqualityComparer.Default);
        foreach (var parameter in routeParameters)
        {
            if (parameter.HasExplicitDefaultValue) defaults.Add(parameter, Default(parameter));
            else if (parameter.IsOptional)
            {
                context.ReportDiagnostic(Diagnostic.Create(Unsupported, LocationOf(parameter), name, $"parameter '{parameter.Name}' has an unsupported optional default"));
                failed = true;
            }
            foreach (var variant in variants.Where(variant => !variant.Parameters.Contains(parameter, SymbolEqualityComparer.Default)))
            {
                if (parameter.HasExplicitDefaultValue) continue;
                context.ReportDiagnostic(Diagnostic.Create(Unsupported, LocationOf(variant.Attribute, method), name,
                    $"parameter '{parameter.Name}' is absent from '{variant.Template}' and needs a default value"));
                failed = true;
            }
        }
        var ordered = variants.OrderBy(variant => variant.Parameters.Count).ThenBy(variant => variant.Template, StringComparer.Ordinal).ToArray();
        for (var first = 0; first < ordered.Length; first++)
        for (var second = first + 1; second < ordered.Length; second++)
        {
            var intersection = ordered[first].Parameters.Intersect(ordered[second].Parameters, SymbolEqualityComparer.Default).ToArray();
            if (ordered[first].Parameters.Count != ordered[second].Parameters.Count &&
                intersection.Length == Math.Min(ordered[first].Parameters.Count, ordered[second].Parameters.Count)) continue;
            if (intersection.Length < ordered[first].Parameters.Count && intersection.Length < ordered[second].Parameters.Count &&
                ordered.Any(variant => variant.Parameters.Count == intersection.Length &&
                    intersection.All(parameter => variant.Parameters.Contains(parameter, SymbolEqualityComparer.Default)))) continue;
            context.ReportDiagnostic(Diagnostic.Create(Ambiguous, LocationOf(ordered[second].Attribute, method),
                new[] { LocationOf(ordered[first].Attribute, method) }, null, name, ordered[first].Template, ordered[second].Template));
            failed = true;
        }
        return failed ? null : new GeneratedMethod(method, routeParameters, ordered, defaults);
    }

    private static void Emit(StringBuilder source, GeneratedMethod method)
    {
        source.Append("    public static global::TelegramBotForge.Routing.CallbackLink @").Append(method.Symbol.Name).Append('(');
        source.Append(string.Join(", ", method.Parameters.Select(parameter => TypeName(parameter.Type) + " @" + parameter.Name +
            (method.Defaults.TryGetValue(parameter, out var value) ? " = " + value : ""))));
        source.Append(")\n    {\n");
        foreach (var variant in method.Variants)
        {
            var missing = method.Parameters.Where(parameter => !variant.Parameters.Contains(parameter, SymbolEqualityComparer.Default)).ToArray();
            var conditions = missing.Select(parameter => "global::System.Collections.Generic.EqualityComparer<" + TypeName(parameter.Type) +
                ">.Default.Equals(@" + parameter.Name + ", " + method.Defaults[parameter] + ")");
            source.Append("        ");
            if (missing.Length != 0) source.Append("if (").Append(string.Join(" && ", conditions)).Append(") ");
            source.Append("return global::TelegramBotForge.Routing.CallbackLink.Create(").Append(Literal(variant.Template));
            foreach (var parameter in variant.Parameters) source.Append(", @").Append(parameter.Name);
            source.Append(");\n");
            if (missing.Length == 0) break;
        }
        if (!method.Variants.Any(variant => variant.Parameters.Count == method.Parameters.Length))
            source.Append("        throw new global::System.ArgumentException(\"No callback template represents this combination of optional arguments.\");\n");
        source.Append("    }\n");
    }

    private static IEnumerable<IMethodSymbol> Methods(INamedTypeSymbol controller)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var current = controller; current is not null && current.ToDisplayString() != "TelegramBotForge.Controllers.BotController"; current = current.BaseType)
            foreach (var method in current.GetMembers().OfType<IMethodSymbol>())
                if (seen.Add(method.Name + "(" + string.Join(",", method.Parameters.Select(parameter => parameter.Type.ToDisplayString())) + ")")) yield return method;
    }

    private static IEnumerable<AttributeData> Callbacks(IMethodSymbol method)
    {
        for (var current = method; current is not null; current = current.OverriddenMethod)
            foreach (var attribute in current.GetAttributes().Where(attribute => attribute.AttributeClass?.ToDisplayString() == CallbackAttribute)) yield return attribute;
    }

    private static string? Mapping(INamedTypeSymbol controller)
    {
        for (var current = controller; current is not null; current = current.BaseType)
        {
            var attribute = current.GetAttributes().FirstOrDefault(attribute => attribute.AttributeClass?.ToDisplayString() == MappingAttribute);
            if (attribute is not null) return attribute.ConstructorArguments.FirstOrDefault().Value as string;
        }
        return "";
    }

    private static IEnumerable<INamedTypeSymbol> Containers(INamedTypeSymbol controller)
    {
        for (var current = controller.ContainingType; current is not null; current = current.ContainingType) yield return current;
    }

    private static ITypeSymbol Underlying(ITypeSymbol type) => type is INamedTypeSymbol named && named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
        ? named.TypeArguments[0] : type;
    private static string MetadataName(ITypeSymbol type) => type.ContainingNamespace.ToDisplayString() + "." + type.MetadataName;
    private static string TypeName(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(
        SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier));
    private static string Literal(string text) => Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(text, true);

    private static string Default(IParameterSymbol parameter)
    {
        var value = parameter.ExplicitDefaultValue;
        if (value is null && parameter.Type.IsReferenceType)
            return parameter.Type.NullableAnnotation == NullableAnnotation.Annotated ? "null" : "null!";
        if (value is null) return parameter.Type.NullableAnnotation == NullableAnnotation.Annotated ||
            parameter.Type is INamedTypeSymbol named && named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T ? "null" : "default(" + TypeName(parameter.Type) + ")";
        var literal = value switch
        {
            string text => Literal(text),
            bool boolean => boolean ? "true" : "false",
            double number when double.IsNaN(number) => "global::System.Double.NaN",
            double number when double.IsPositiveInfinity(number) => "global::System.Double.PositiveInfinity",
            double number when double.IsNegativeInfinity(number) => "global::System.Double.NegativeInfinity",
            float number when float.IsNaN(number) => "global::System.Single.NaN",
            float number when float.IsPositiveInfinity(number) => "global::System.Single.PositiveInfinity",
            float number when float.IsNegativeInfinity(number) => "global::System.Single.NegativeInfinity",
            double number => number.ToString("R", CultureInfo.InvariantCulture) + "D",
            float number => number.ToString("R", CultureInfo.InvariantCulture) + "F",
            decimal number => number.ToString(CultureInfo.InvariantCulture) + "M",
            long number => number.ToString(CultureInfo.InvariantCulture) + "L",
            ulong number => number.ToString(CultureInfo.InvariantCulture) + "UL",
            uint number => number.ToString(CultureInfo.InvariantCulture) + "U",
            IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
            _ => "default(" + TypeName(parameter.Type) + ")"
        };
        return Underlying(parameter.Type).TypeKind == TypeKind.Enum ? "(" + TypeName(parameter.Type) + ")" + literal : literal;
    }

    private static Location LocationOf(ISymbol symbol) => symbol.Locations.FirstOrDefault(location => location.IsInSource) ?? Location.None;
    private static Location LocationOf(AttributeData attribute, ISymbol fallback) => attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation() ?? LocationOf(fallback);
    private static DiagnosticDescriptor Descriptor(string id, string title, string message) => new(id, title, message, "TelegramBotForge.Routes", DiagnosticSeverity.Error, true);

    private sealed class Variant(string template, AttributeData attribute, IReadOnlyList<IParameterSymbol> parameters)
    {
        internal string Template { get; } = template;
        internal AttributeData Attribute { get; } = attribute;
        internal IReadOnlyList<IParameterSymbol> Parameters { get; } = parameters;
    }

    private sealed class GeneratedMethod(IMethodSymbol symbol, IParameterSymbol[] parameters, Variant[] variants, Dictionary<IParameterSymbol, string> defaults)
    {
        internal IMethodSymbol Symbol { get; } = symbol;
        internal IParameterSymbol[] Parameters { get; } = parameters;
        internal Variant[] Variants { get; } = variants;
        internal Dictionary<IParameterSymbol, string> Defaults { get; } = defaults;
    }
}
