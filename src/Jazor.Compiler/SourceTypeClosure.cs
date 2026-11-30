using System.Collections.Immutable;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Jazor.Compiler;

/// <summary>
/// Finds source declarations used by a compilation root, without treating host metadata as
/// permission to translate an unrelated CLR assembly. Shared by lowering and early analysis.
/// </summary>
internal static class SourceTypeClosure
{
    public static ImmutableArray<INamedTypeSymbol> Collect(
        Compilation compilation,
        IEnumerable<INamedTypeSymbol> roots,
        Func<ISymbol, bool>? includeMember = null,
        CancellationToken cancellationToken = default,
        bool includeTypeAnnotations = false,
        Func<INamedTypeSymbol, bool>? includeDependency = null,
        SemanticModel? rootModel = null,
        Dictionary<SyntaxTree, SemanticModel>? models = null)
    {
        var included = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var rootTypes = roots.Select(static root => root.OriginalDefinition)
            .ToImmutableHashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var pending = new Queue<INamedTypeSymbol>();
        models ??= new();
        if (rootModel is { IgnoresAccessibility: false, IsSpeculativeSemanticModel: false })
            models.Add(rootModel.SyntaxTree, rootModel);
        foreach (var root in rootTypes)
            Add(root, isRoot: true);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var type = pending.Dequeue();
            foreach (var reference in type.DeclaringSyntaxReferences)
            {
                var declaration = reference.GetSyntax(cancellationToken);
                // Preserve Roslyn's member binding cache across declarations in one tree.
                if (!models.TryGetValue(declaration.SyntaxTree, out var model))
                {
                    model = compilation.GetSemanticModel(declaration.SyntaxTree);
                    models.Add(declaration.SyntaxTree, model);
                }
                bool includeAllMembers = includeMember is null || !rootTypes.Contains(type);
                foreach (var node in declaration.DescendantNodes(VisitChildren))
                {
                    switch (node)
                    {
                        case SimpleNameSyntax name when model.GetSymbolInfo(name, cancellationToken).Symbol is { } symbol:
                            var owner = symbol as INamedTypeSymbol ?? symbol.ContainingType;
                            Add(owner is { IsExtension: true } ? owner.ContainingType : owner);
                            break;
                        case AssignmentExpressionSyntax { Left: TupleExpressionSyntax or DeclarationExpressionSyntax } assignment
                            when assignment.IsKind(SyntaxKind.SimpleAssignmentExpression):
                            AddExtensionDeconstructTypes(model.GetDeconstructionInfo(assignment));
                            break;
                        case ForEachVariableStatementSyntax forEach:
                            AddExtensionDeconstructTypes(model.GetDeconstructionInfo(forEach));
                            break;
                    }
                }

                bool VisitChildren(SyntaxNode node)
                {
                    // Skip metadata and erased annotations as subtrees. A generic
                    // name itself is still a candidate for a runtime dependency.
                    if (node is AttributeSyntax || !includeTypeAnnotations && node is
                        TypeArgumentListSyntax or InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } })
                        return false;
                    return includeAllMembers || node is not MemberDeclarationSyntax { Parent: TypeDeclarationSyntax } member ||
                        model.GetDeclaredSymbol(member, cancellationToken) is not { } symbol || includeMember!(symbol);
                }
            }
        }

        return included.OrderBy(static type => type.ToDisplayString(), StringComparer.Ordinal).ToImmutableArray();

        void AddExtensionDeconstructTypes(DeconstructionInfo deconstruction)
        {
            // 隐式扩展调用的静态声明类型不会出现在源码的名称引用中。
            foreach (var method in EnumerateDeconstructMethods(deconstruction))
                if (SourceExtensionMember.IsInstanceExtension(method))
                    Add(method.ContainingType.IsExtension ? method.ContainingType.ContainingType : method.ContainingType);
        }

        void Add(INamedTypeSymbol? type, bool isRoot = false)
        {
            if (type is null)
                return;
            type = type.OriginalDefinition;
            if (type.IsAnonymousType ||
                !SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly) ||
                included.Contains(type) || type.DeclaringSyntaxReferences.Length == 0 ||
                !isRoot && (Util.HasECMAScriptSupportMarker(type) || Util.HasECMAScriptSupportMarkerBaseType(type) ||
                    includeDependency?.Invoke(type) == false))
                return;
            if (included.Add(type))
                pending.Enqueue(type);
        }
    }

    internal static IEnumerable<IMethodSymbol> EnumerateDeconstructMethods(DeconstructionInfo deconstruction)
    {
        if (deconstruction.Method is { } method)
            yield return method.ReducedFrom ?? method;

        if (!deconstruction.Nested.IsDefaultOrEmpty)
            foreach (var nested in deconstruction.Nested)
                foreach (var nestedMethod in EnumerateDeconstructMethods(nested))
                    yield return nestedMethod;
    }

    public static void ValidateModuleOwnership(Compilation compilation,
        INamedTypeSymbol moduleRoot, IEnumerable<INamedTypeSymbol> sourceTypes)
    {
        var runtimeTypes = sourceTypes.Where(static type => type.TypeKind == TypeKind.Class && !type.IsRecord)
            .ToImmutableHashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        if (runtimeTypes.Count == 0 || !Util.IsECMAScriptModuleType(moduleRoot))
            return;
        foreach (var root in EnumerateTypes(compilation.Assembly.GlobalNamespace)
                     .Where(type => Util.IsECMAScriptModuleType(type) &&
                         !SymbolEqualityComparer.Default.Equals(type, moduleRoot)))
        {
            var shared = Collect(compilation, [root]).FirstOrDefault(runtimeTypes.Contains);
            if (shared is not null)
                // Copying the same class into two modules splits static state and instanceof
                // identity. Existing module exports provide the supported shared ownership seam.
                throw new NotSupportedException($"Source class '{shared.ToDisplayString()}' is shared by generated modules '{moduleRoot.ToDisplayString()}' and '{root.ToDisplayString()}'. Declare its implementation in a shared [ECMAScriptModule] and import that module instead of duplicating runtime identity.");
        }

        static IEnumerable<INamedTypeSymbol> EnumerateTypes(INamespaceOrTypeSymbol owner)
        {
            foreach (var member in owner.GetMembers())
            {
                if (member is INamedTypeSymbol type)
                    yield return type;
                if (member is INamespaceOrTypeSymbol container)
                    foreach (var nested in EnumerateTypes(container))
                        yield return nested;
            }
        }
    }
}
