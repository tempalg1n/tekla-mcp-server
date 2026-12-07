using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace TeklaMcp.Scripting;

/// <summary>One syntax-policy pass: violations plus conservative mutation detection.</summary>
public sealed class ScriptPolicyAnalysis
{
    internal ScriptPolicyAnalysis(
        IReadOnlyList<string> violations,
        IReadOnlyList<string> hardViolations,
        IReadOnlyList<string> mutatingMembers)
    {
        Violations = violations;
        HardViolations = hardViolations;
        MutatingMembers = mutatingMembers;
    }

    public IReadOnlyList<string> Violations { get; }

    /// <summary>Policy violations unrelated to allowMutations (banned APIs, length, directives, etc.).</summary>
    public IReadOnlyList<string> HardViolations { get; }

    public IReadOnlyList<string> MutatingMembers { get; }
}

/// <summary>
/// Static (syntax-tree) safety policy for agent-authored scripts, applied BEFORE compilation.
///
/// This is a pragmatic barrier for well-behaved agents, not a cryptographic sandbox: it bans
/// the API families a Tekla model script never needs (file system, network, processes,
/// reflection, threads, Console) and — unless mutations are explicitly allowed — the Tekla
/// members that write to the model. Checks are purely syntactic (identifier names), so they
/// can produce false positives; the violation messages tell the agent how to rephrase.
/// </summary>
public static class ScriptPolicy
{
    public const int MaxCodeLength = 32_000;

    // Using-directives are allowed only for these exact namespaces / this prefix.
    private static readonly HashSet<string> AllowedUsings = new HashSet<string>(StringComparer.Ordinal)
    {
        "System",
        "System.Collections",
        "System.Collections.Generic",
        "System.Globalization",
        "System.Linq",
        "System.Text",
    };

    private const string AllowedUsingPrefix = "Tekla.Structures";

    // Identifiers that give scripts capabilities they must not have. Syntactic ban:
    // even a local variable with one of these names is rejected (rename it).
    private static readonly HashSet<string> BannedIdentifiers = new HashSet<string>(StringComparer.Ordinal)
    {
        // process / host
        "Process", "ProcessStartInfo", "Environment", "AppDomain", "Console",
        // file system
        "File", "Directory", "Path", "FileInfo", "DirectoryInfo", "FileStream",
        "StreamReader", "StreamWriter", "TextReader", "TextWriter",
        // network
        "WebClient", "HttpClient", "WebRequest", "HttpWebRequest", "Socket",
        "TcpClient", "UdpClient", "Dns",
        // reflection / dynamic code
        // Do not ban the bare names Assembly or Task: Tekla has legitimate model types with
        // those names. System.Reflection/System.Threading namespaces remain banned, and the
        // reflection entry points below close the string-based Type.GetType route.
        "Activator", "Marshal", "DynamicMethod", "ILGenerator", "Delegate",
        "GetType", "GetTypes", "GetMethod", "GetMethods", "GetProperty", "GetProperties",
        "GetField", "GetFields", "GetConstructor", "GetConstructors", "Invoke",
        "InvokeMember", "CreateDelegate", "MakeGenericType", "dynamic",
        // threading (scripts are synchronous; the host owns the timeout)
        "Thread", "ThreadPool", "Timer", "CancellationTokenSource",
        // other host state
        "Registry", "GC",
    };

    // Namespace segments that reveal a qualified use of a banned area (System.IO.File, ...).
    private static readonly HashSet<string> BannedNamespaceSegments = new HashSet<string>(StringComparer.Ordinal)
    {
        "IO", "Net", "Sockets", "Http", "Reflection", "Emit", "Diagnostics",
        "InteropServices", "Win32", "Threading", "Timers",
    };

    // Member names that mutate the model/drawing, change shared Tekla state, export/print, or
    // run arbitrary macros. Rejected unless the caller passed allowMutations=true — which the
    // agent may only do for LIVE execution after the user explicitly confirmed the change.
    // Compile-only checks intentionally opt in so a proposed write can be verified safely
    // before approval. Detection is syntax-only and therefore deliberately conservative.
    private static readonly HashSet<string> MutatingMembers = new HashSet<string>(StringComparer.Ordinal)
    {
        // Common database-object writes.
        "Insert", "Delete", "Modify", "CommitChanges",
        "SetUserProperty", "SetUserProperties", "SetDynamicStringProperty", "SetAttribute",

        // Model state and relationships that are not always followed by an obvious Modify().
        "Save", "AutoFetch", "SetCurrentTransformationPlane", "SetPhase", "SetLabel", "SetMainPart",
        "SetMainObject", "SetOperativePart", "SetPrimaryObject", "SetSecondaryObject",
        "SetSecondaryObjects", "SetComponentInput", "AddToPourUnit", "RemoveFromPourUnit",
        "AddObjectsToTask", "RemoveObjectsFromTask",

        // Operations/macros/export helpers. Qualified Operation.* calls are caught by the
        // "Operation" token; explicit names also cover `using static` and wrapper helpers.
        "Operation", "RunMacro", "RunMacroAndWait", "RunCommand", "PlaceComponents",
        // NOT "Split": the mutating call is Operation.Split, and the "Operation" token above
        // already catches it. Listing the bare name only ever fired on string.Split(...), which
        // forced scripts to hand-roll their own tokenizer. "SplitSlab" is distinctive enough to
        // keep.
        "MoveObject", "CopyObject", "SplitSlab",
        "CreateIFC4ExportFromAll", "CreateIFC4ExportFromSelected",
        "CreateReportFromAll", "CreateReportFromSelected",
        "CreateNCFilesFromAll", "CreateNCFilesFromSelected", "CreateNCFilesByPartId",
        "InsertView", "InsertViewByStandardFile", "UpdateModificationStampToLatest",
        "RefreshFile", "SetAsCurrentRevision", "RemoveRevision",

        // Environment catalogs (CatalogHandler, 2021–2023 verified from the NuGet assemblies):
        // imports overwrite same-named catalog entries, and a field report ran a custom-component
        // import through compile-check with no mutation detected.
        "ImportBoltItems", "ImportCustomComponentItems", "ImportDrawingItems",
        "ImportLibraryProfileItems", "ImportMaterialItems", "ImportMeshItems",
        "ImportParametricProfileItems", "ImportRebarItems", "ImportShapeItems",
        "SaveProfileDatabase",

        // ModelHandler: switching, closing or creating a model. Bare Open/Close are acceptable
        // here only because matching is invocation-only and File/Stream/Process are banned, so
        // the realistic callee is ModelHandler.
        "Open", "Close", "CreateNewSingleUserModel", "CreateNewMultiUserModel",

        // Drawing lifecycle / output.
        "SaveActiveDrawing", "CloseActiveDrawing", "IssueDrawing", "UnissueDrawing",
        "UpdateDrawing", "PrintDrawing", "PrintDrawings", "CreateDrawings",
        "SetActiveDrawing",

        // Drawing content and placement. Many of these ultimately call Insert/Modify, but some
        // handlers create database objects immediately and must be gated in their own right.
        "PlaceViews", "CopyTo", "AddToDimensionSet", "MoveObjectRelative",
        "MergeMarks", "SplitMarks", "Resize", "Scale", "Group", "Clone",
        "HideFromDrawing", "HideFromDrawingView", "ShowInDrawing", "ShowInDrawingView",
        "RotateViewOnAxisX", "RotateViewOnAxisY", "RotateViewOnAxisZ",
        "RotateViewOnDrawingPlane",
        "CreateDimensionSet", "CreateCurvedDimensionSetOrthogonal",
        "CreateCurvedDimensionSetRadial", "CreateSectionView", "CreateCurvedSectionView",
        "CreateDetailView", "CreateFrontView", "CreateBackView", "CreateTopView",
        "CreateBottomView", "Create3dView",
    };

    /// <summary>Validate <paramref name="code"/>; empty violation list = allowed to compile.</summary>
    public static IReadOnlyList<string> Validate(string code, bool allowMutations)
        => Analyze(code, allowMutations).Violations;

    /// <summary>
    /// Validate and report every detected mutating member in one syntax-tree pass. Mutation
    /// names are returned even when <paramref name="allowMutations"/> is true.
    /// </summary>
    public static ScriptPolicyAnalysis Analyze(string code, bool allowMutations)
    {
        var violations = new List<string>();
        var mutations = new SortedSet<string>(StringComparer.Ordinal);

        if (string.IsNullOrWhiteSpace(code))
        {
            violations.Add("Script is empty.");
            return new ScriptPolicyAnalysis(violations, violations.ToList(), mutations.ToList());
        }

        if (code.Length > MaxCodeLength)
        {
            violations.Add($"Script is too long ({code.Length} chars, max {MaxCodeLength}). Split the work into smaller scripts.");
            return new ScriptPolicyAnalysis(violations, violations.ToList(), mutations.ToList());
        }

        var tree = CSharpSyntaxTree.ParseText(code, new CSharpParseOptions(kind: SourceCodeKind.Script));
        var root = tree.GetRoot();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void Add(string message)
        {
            if (seen.Add(message) && violations.Count < 20)
                violations.Add(message);
        }

        // #r / #load / any preprocessor directive: could pull in arbitrary assemblies.
        if (root.DescendantTrivia().Any(t => t.IsDirective))
            Add("Preprocessor directives (#r, #load, #if, ...) are not allowed.");

        foreach (var token in root.DescendantTokens())
        {
            switch (token.Kind())
            {
                case SyntaxKind.UnsafeKeyword:
                case SyntaxKind.FixedKeyword:
                case SyntaxKind.StackAllocKeyword:
                case SyntaxKind.ExternKeyword:
                    Add($"'{token.ValueText}' is not allowed in scripts.");
                    break;
            }
        }

        if (root.DescendantNodes().OfType<AwaitExpressionSyntax>().Any())
            Add("'await' is not allowed — scripts are synchronous (the host enforces the timeout).");

        foreach (var u in root.DescendantNodes().OfType<UsingDirectiveSyntax>())
        {
            var ns = u.Name?.ToString() ?? "";
            var allowed = AllowedUsings.Contains(ns)
                          || ns == AllowedUsingPrefix
                          || ns.StartsWith(AllowedUsingPrefix + ".", StringComparison.Ordinal);
            if (!allowed)
                Add($"'using {ns}' is not allowed. Allowed: {AllowedUsingPrefix}.*, " +
                    string.Join(", ", AllowedUsings.OrderBy(n => n)) + ".");
        }

        // Banned names the script DECLARES itself (a local function called Process, ...). Every
        // later use of such a name is a use of that declaration, so the whole script gets the
        // "rename your declaration" message instead of an accusation about System.Diagnostics.
        var declaredBanned = new HashSet<string>(StringComparer.Ordinal);
        foreach (var token in root.DescendantTokens()
                     .Where(t => t.IsKind(SyntaxKind.IdentifierToken)))
            if (BannedIdentifiers.Contains(token.ValueText) && IsDeclarationName(token))
                declaredBanned.Add(token.ValueText);

        foreach (var token in root.DescendantTokens()
                     .Where(t => t.IsKind(SyntaxKind.IdentifierToken)))
        {
            var name = token.ValueText;
            if (name == "GetType" && IsTypeNameRead(token))
                continue; // x.GetType().Name / .FullName: a label, not reflection (issue #40)
            if (BannedIdentifiers.Contains(name))
                Add(declaredBanned.Contains(name)
                    ? $"'{name}' is a reserved capability name and cannot be used even for your own " +
                      "function, variable or parameter — rename it (e.g. " + name + "Row). The check " +
                      "is syntax-only, so it cannot tell your declaration from the banned type of the " +
                      "same name."
                    : $"'{name}' is not allowed — scripts have no file/network/process/reflection/thread/Console access. " +
                      "Use Print(...) for output and return a value as the last expression. " +
                      "Reflection and 'dynamic' are banned because the Tekla API is fully typed: cast to the " +
                      "concrete type instead (e.g. 'if (e.Current is Beam b)' or 'var c = mo as Connection;') " +
                      "and verify the member with tekla_search_api. " +
                      "(If this is just your variable name, rename it.)");
            else if (BannedNamespaceSegments.Contains(name) && !IsStopwatchQualifier(token))
                Add($"'{name}' looks like a banned namespace (System.{name}.*) — not allowed in scripts. " +
                    "(If this is just your variable name, rename it. Fully-qualified " +
                    "System.Diagnostics.Stopwatch is allowed for timing.)");
            else if (MutatingMembers.Contains(name) && IsMutatingUse(token))
                mutations.Add(name);
        }

        var hardViolations = violations.ToList();
        if (!allowMutations && mutations.Count > 0)
            Add(FormatMutationViolation(mutations));

        return new ScriptPolicyAnalysis(violations, hardViolations, mutations.ToList());
    }

    /// <summary>Standard policy error message when mutating members appear with allowMutations=false.</summary>
    public static string FormatMutationViolation(IEnumerable<string> mutations) =>
        $"Script uses mutating members ({string.Join(", ", mutations)}) but allowMutations=false. " +
        "Scripts are READ-ONLY by default. First check whether a dedicated tekla_create_* / tekla_modify_* / " +
        "tekla_delete_* tool covers this (preview-by-default, reversible). If a scripted mutation is really " +
        "needed: show the script to the user, get their explicit go-ahead, then retry with allowMutations=true.";

    // BCL namespaces whose non-delegate collection/string methods (List<T>.Insert, String.Insert,
    // StringBuilder.Insert, Array.Resize/CopyTo, ...) never mutate Tekla state (issue #46).
    private static readonly HashSet<string> SafeMutationExemptNamespaces = new HashSet<string>(StringComparer.Ordinal)
    {
        "System",
        "System.Collections",
        "System.Collections.Generic",
        "System.Globalization",
        "System.Linq",
        "System.Text",
    };

    /// <summary>
    /// Refine syntactic mutation hits using Roslyn's semantic model (issue #46). Drops calls that
    /// unambiguously resolve to safe BCL collection/string methods such as <c>List&lt;T&gt;.Insert</c>,
    /// while staying fail-closed on Tekla types, delegates, <c>ICloneable</c> and unresolved symbols.
    /// Evaluated per syntax occurrence, so a script that calls both <c>List&lt;T&gt;.Insert</c> and
    /// <c>Beam.Insert</c> still reports <c>Insert</c>.
    /// </summary>
    public static IReadOnlyList<string> RefineMutations(Compilation compilation)
    {
        var mutations = new SortedSet<string>(StringComparer.Ordinal);
        if (compilation == null) throw new ArgumentNullException(nameof(compilation));

        foreach (var tree in compilation.SyntaxTrees)
        {
            var root = tree.GetRoot();
            var semanticModel = tree.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error)
                ? null : compilation.GetSemanticModel(tree);
            foreach (var token in root.DescendantTokens()
                         .Where(t => t.IsKind(SyntaxKind.IdentifierToken)))
            {
                var name = token.ValueText;
                if (!MutatingMembers.Contains(name) || !IsMutatingUse(token)) continue;
                if (semanticModel != null && IsExemptBclMutationCall(token, semanticModel)) continue;
                mutations.Add(name);
            }
        }
        return mutations.ToList();
    }

    private static bool IsExemptBclMutationCall(SyntaxToken token, SemanticModel semanticModel)
    {
        var name = token.ValueText;
        if (name == "Operation" || name == "AutoFetch") return false;
        if (!(token.Parent is IdentifierNameSyntax identifier)) return false;

        SyntaxNode expression = identifier;
        var memberAccess = identifier.Parent as MemberAccessExpressionSyntax;
        if (memberAccess != null && ReferenceEquals(memberAccess.Name, identifier))
            expression = memberAccess;

        if (!(expression.Parent is InvocationExpressionSyntax invocation) ||
            !ReferenceEquals(invocation.Expression, expression))
            return false;

        var symbolInfo = semanticModel.GetSymbolInfo(invocation);
        if (!(symbolInfo.Symbol is IMethodSymbol method)) return false;

        var target = method.ReducedFrom ?? method;
        if (target.MethodKind == MethodKind.DelegateInvoke) return false;

        var containingType = target.ContainingType;
        if (containingType == null ||
            containingType.TypeKind == TypeKind.Error ||
            containingType.TypeKind == TypeKind.Delegate)
            return false;

        if (containingType.Name == "ICloneable") return false;
        if (!IsSafeBclNamespace(containingType.ContainingNamespace)) return false;

        if (memberAccess != null)
        {
            var receiverType = semanticModel.GetTypeInfo(memberAccess.Expression).Type;
            if (receiverType == null || receiverType.TypeKind == TypeKind.Error)
                return false;
            if (receiverType.TypeKind == TypeKind.Array)
                return true;
            if (receiverType.Name == "ICloneable" || !IsSafeBclNamespace(receiverType.ContainingNamespace))
                return false;
        }
        return true;
    }

    private static bool IsSafeBclNamespace(INamespaceSymbol? ns)
    {
        if (ns == null || ns.IsGlobalNamespace) return false;
        return SafeMutationExemptNamespaces.Contains(ns.ToDisplayString());
    }

    /// <summary>
    /// The one sanctioned use of a banned namespace segment: fully-qualified
    /// <c>System.Diagnostics.Stopwatch</c>. Timing a scan is a legitimate read-only need, and
    /// the qualification requirement keeps the rest of System.Diagnostics (Process, ...)
    /// unreachable — a bare <c>using System.Diagnostics;</c> is still rejected. True when the
    /// "Diagnostics" token is the right-hand side of <c>System.Diagnostics</c> whose parent
    /// member access / qualified name is <c>.Stopwatch</c>.
    /// </summary>
    private static bool IsStopwatchQualifier(SyntaxToken token)
    {
        if (token.ValueText != "Diagnostics")
            return false;

        var identifier = token.Parent as IdentifierNameSyntax;
        if (identifier == null)
            return false;

        // "Diagnostics" must be the Name of a member access (expression context) or the Right
        // of a qualified name (type context) — i.e. the "System.Diagnostics" node...
        SyntaxNode node;
        var memberAccess = identifier.Parent as MemberAccessExpressionSyntax;
        var qualifiedName = identifier.Parent as QualifiedNameSyntax;
        if (memberAccess != null && ReferenceEquals(memberAccess.Name, identifier))
            node = memberAccess;
        else if (qualifiedName != null && ReferenceEquals(qualifiedName.Right, identifier))
            node = qualifiedName;
        else
            return false;

        // ...whose own parent selects exactly Stopwatch.
        var parentAccess = node.Parent as MemberAccessExpressionSyntax;
        if (parentAccess != null && ReferenceEquals(parentAccess.Expression, node))
            return (parentAccess.Name as IdentifierNameSyntax)?.Identifier.ValueText == "Stopwatch";
        var parentQualified = node.Parent as QualifiedNameSyntax;
        if (parentQualified != null && ReferenceEquals(parentQualified.Left, node))
            return (parentQualified.Right as IdentifierNameSyntax)?.Identifier.ValueText == "Stopwatch";
        return false;
    }

    /// <summary>
    /// True when the token is the NAME being declared (local function, method, variable,
    /// parameter, foreach/pattern designation) rather than a use of the banned type. The ban
    /// still applies — a syntax-only policy cannot distinguish the two once the name is in
    /// scope — but the message can at least say "rename your declaration" instead of accusing
    /// the script of reaching for System.Diagnostics.Process.
    /// </summary>
    private static bool IsDeclarationName(SyntaxToken token)
    {
        var parent = token.Parent;
        if (parent == null) return false;

        switch (parent)
        {
            case LocalFunctionStatementSyntax localFunction:
                return localFunction.Identifier == token;
            case MethodDeclarationSyntax method:
                return method.Identifier == token;
            case VariableDeclaratorSyntax variable:
                return variable.Identifier == token;
            case ParameterSyntax parameter:
                return parameter.Identifier == token;
            case ForEachStatementSyntax forEach:
                return forEach.Identifier == token;
            case SingleVariableDesignationSyntax designation:
                return designation.Identifier == token;
            default:
                return false;
        }
    }

    /// <summary>
    /// Avoid flagging innocent property reads/local names such as Drawing attributes'
    /// <c>Scale</c>. Almost every entry is a method and therefore only counts when used as an
    /// invocation target. AutoFetch is the one static property assignment we gate explicitly.
    /// Operation remains conservative because its mutating surface is too broad and versioned —
    /// except for a direct call of one of <see cref="ReadOnlyOperationMembers"/> (issue #23).
    /// </summary>
    private static bool IsMutatingUse(SyntaxToken token)
    {
        var name = token.ValueText;
        if (name == "Operation")
            return !IsReadOnlyOperationCall(token);

        var identifier = token.Parent as IdentifierNameSyntax;
        if (identifier == null)
            return false;

        SyntaxNode expression = identifier;
        var memberAccess = identifier.Parent as MemberAccessExpressionSyntax;
        if (memberAccess != null && ReferenceEquals(memberAccess.Name, identifier))
            expression = memberAccess;

        if (name == "AutoFetch")
        {
            var assignment = expression.Parent as AssignmentExpressionSyntax;
            return assignment != null && ReferenceEquals(assignment.Left, expression);
        }

        var invocation = expression.Parent as InvocationExpressionSyntax;
        return invocation != null && ReferenceEquals(invocation.Expression, expression);
    }

    /// <summary>
    /// Numbering-status QUERIES of <c>Operation</c> (Tekla documents them as checks; they do
    /// not number). Allowed only as a direct call, <c>[Namespace.]Operation.Member(...)</c>:
    /// a method group, an alias or <c>using static</c> keeps the whole type gated.
    /// </summary>
    private static readonly HashSet<string> ReadOnlyOperationMembers = new HashSet<string>(StringComparer.Ordinal)
    {
        "IsNumberingUpToDate", "IsNumberingUpToDateAll", "IsNumberingAllowed",
    };

    /// <summary>
    /// <c>expr.GetType().Name</c> or <c>.FullName</c> — reading a type's name to label output.
    /// Anything else on the returned <c>Type</c> (Assembly, GetMethod, …), a static
    /// <c>Type.GetType("…")</c> (it takes an argument) and a bare <c>GetType()</c> stay banned.
    /// </summary>
    private static bool IsTypeNameRead(SyntaxToken token)
    {
        if (!(token.Parent is IdentifierNameSyntax identifier)) return false;
        if (!(identifier.Parent is MemberAccessExpressionSyntax access) || !ReferenceEquals(access.Name, identifier))
            return false;
        if (!(access.Parent is InvocationExpressionSyntax call) || !ReferenceEquals(call.Expression, access) ||
            call.ArgumentList.Arguments.Count != 0)
            return false;
        return call.Parent is MemberAccessExpressionSyntax nameRead &&
               ReferenceEquals(nameRead.Expression, call) &&
               (nameRead.Name.Identifier.ValueText == "Name" || nameRead.Name.Identifier.ValueText == "FullName");
    }

    private static bool IsReadOnlyOperationCall(SyntaxToken token)
    {
        if (!(token.Parent is IdentifierNameSyntax identifier)) return false;
        SyntaxNode typeExpression = identifier;
        if (identifier.Parent is MemberAccessExpressionSyntax qualified && ReferenceEquals(qualified.Name, identifier))
            typeExpression = qualified; // Tekla.Structures.Model.Operations.Operation
        if (!(typeExpression.Parent is MemberAccessExpressionSyntax member) ||
            !ReferenceEquals(member.Expression, typeExpression) ||
            !ReadOnlyOperationMembers.Contains(member.Name.Identifier.ValueText))
            return false;
        return member.Parent is InvocationExpressionSyntax call && ReferenceEquals(call.Expression, member);
    }
}
