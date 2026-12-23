using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Razorpier.Verification;

/// <summary>
/// Finds the markup whitespace of a view that is redundant because it meets other whitespace across C# that writes
/// nothing. HTML collapses a whitespace run in text to one space and ignores the run next to a block-level tag, so
/// moving indentation across <c>@{ }</c> or <c>@if { }</c> does not change rendering - as long as nothing in between
/// can write. The analysis is a conservative data flow over the generated <c>ExecuteAsync</c> body (syntax only).
/// <para>
/// A syntax scan cannot follow every way C# can write (method groups, delegates stored anywhere, base classes, implicit
/// calls into user types), so the rule runs only for views whose C# is simple enough to follow - an allow-list gate.
/// Every other document keeps the strict comparison. The gate admits a view (not a component) only if:
/// </para>
/// <list type="bullet">
/// <item>its base class is the framework <c>RazorPage&lt;T&gt;</c> or <c>Page</c> (no <c>@inherits</c>), there is no
/// <c>using static</c>, and the class holds nothing beyond what Razor generates (<c>ExecuteAsync</c>, <c>@inject</c>
/// properties, the <c>ViewData</c>/<c>Model</c> properties of a page, and the tag helper members matched token for
/// token or by shape in <see cref="IsTagHelperMember"/>): no <c>@functions</c>, so no user methods, properties, fields
/// or nested types;</item>
/// <item>every tag helper element is a unit (<see cref="CollectUnit"/>): the sibling statements from
/// <c>__tagHelperExecutionContext = __tagHelperScopeManager.Begin("tag", TagMode.X, "id", async() =&gt; { content });</c>
/// to <c>__tagHelperExecutionContext = __tagHelperScopeManager.End();</c> in a block or switch section, each of the
/// statements in between of a known generated shape (<see cref="MatchUnitStatement"/>). Their generated tokens (the
/// skeleton) are exempt from the rules below; the child content body is judged by all the rules (it may hold units);
/// the user expressions inside the skeleton (holes: attribute values, non-string tag helper property values) follow
/// the rules below plus <see cref="AdmitsHole"/>: no <c>this</c>/<c>base</c>, compiler <c>__</c> name or tag helper
/// machinery, and every bare name used as a value is a local in scope or <c>Model</c> (<see cref="IsModelProperty"/>)
/// unless it is the whole written value. A model expression lambda must be <c>__model =&gt; __model.Chain</c> or
/// <c>__model =&gt; Model.Chain</c> (<see cref="IsPureModelLambda"/>). Outside the skeletons, no tag helper member or
/// machinery name is mentioned;</item>
/// <item>the body has no local function, query expression, lambda or anonymous method (except the body of
/// <c>DefineSection(name, lambda)</c> and a pure lambda inside a written expression, see
/// <see cref="IsPureWrittenLambda"/>), try statement, goto, label or yield, and no loop body or switch section that can
/// jump out early (break/continue/return/throw, other than a switch section's final <c>break</c>);</item>
/// <item>no <c>using</c>/<c>lock</c>/<c>fixed</c> statement or <c>using</c> declaration has a header that calls anything
/// or may write (its implicit Dispose runs after the body);</item>
/// <item>every call without a receiver goes to a known <c>RazorPage</c> member (<see cref="ReceiverlessCalls"/>) or a
/// Razor-generated <c>__</c> name - with the base class fixed and no user members these are the framework's - or is
/// directly written with no ref/out argument (<c>@await DisplayAsync(x)</c>, a method of a base class set in
/// <c>_ViewImports</c>: it runs right before the write, where the output is already unknown, and its result goes only
/// to the write); any other callee (a delegate local, an indexer result, a call result) is not invoked;</item>
/// <item>no method group of a writer: no name that is a writer or a receiver-less framework member is used as a value
/// instead of being called, and no other bare name used as a value where a method group compiles unless it is a local
/// or <c>Model</c> (<see cref="IsPossibleMethodGroup"/>);</item>
/// <item>the mention ban (<see cref="PassesMentionBan"/>): the writer machinery (<see cref="WriterMachinery"/>,
/// <c>this</c>, <c>base</c>) is mentioned only inside a member chain that is directly the argument of a receiver-less
/// Write/WriteAttributeValue/BeginWriteAttribute call, or that is the whole value of a hole written in place (an
/// attribute value buffer's Write/WriteLiteral, an <c>AddHtmlAttributeValue</c> value), except the framework
/// <c>Html</c> of <c>Html.GetEnumSelectList</c> as a whole property value (<see cref="IsEnumSelectListReceiver"/>); reflection and delegate invocation names
/// (<see cref="Forbidden"/>) and <c>@inject</c> properties of writer-like types are not mentioned at all; and the result
/// of a writer call is never kept (stored, passed on, or handed back through ref/out).</item>
/// </list>
/// <para>
/// So an admitted view never touches the output writer machinery or reflection. Inside it a "writer" is code that may
/// write output: a call to Write*/Flush*/Render*/Begin*/End* (BeginContext/EndContext excepted, they are no-ops) and any
/// code that mentions Html, Output, Writer, ViewContext, Component, <c>this</c>, <c>base</c> or a compiler <c>__</c>
/// name. The remaining assumptions: calls on other objects (Model, injected services, static types) do not write unless
/// they are handed such an object; and code that runs inside a written expression (an <c>Html</c> helper, a base-class
/// method) writes only in place - it does not keep the writer or redirect later output. The same assumption covers a
/// tag helper: it writes only in place, between the start and the end of its unit (not before, after, or later). A base
/// class (possibly set in <c>_ViewImports</c>) adds no <c>Write</c>/<c>WriteAttributeValue</c> overload taking a delegate.
/// </para>
/// <list type="bullet">
/// <item>Backward state: "on every path, the previous output ends with whitespace". Forward state: "on every path, the
/// next output starts with whitespace or a block-level tag". Method start and end are false (document-edge whitespace
/// renders). Unreachable is true. Blocks are sequences; if/else, loops (zero or more iterations, loop-carried state to a
/// fixed point) and switch sections (plus the skip when there is no default) join with AND; using/lock/checked/unsafe/
/// fixed bodies run in sequence; return/throw end the path. A statement whose header may write counts as unknown output
/// (false). <c>DefineSection</c> writes nothing in place: the section runs where the layout renders it. A tag helper
/// unit is one statement of unknown output (false both ways); its markup (content, attribute literals) is never trimmed
/// or dropped and does not disable the rule. A generated throw inside a unit (a null dictionary property) ends the
/// request and is not an early loop exit.</item>
/// <item>Backward rule: a chunk that starts in plain text (the normaliser is in text mode, no open tag, attribute value
/// or raw element) right after code, whose previous output ends with whitespace on every path, loses its leading
/// whitespace. Forward rule (on the texts left by the backward rule): such a chunk that is whitespace only, whose next
/// output starts with whitespace or a block-level tag on every path, is dropped.</item>
/// <item>The text-mode check uses the linear scan of the markup, which matches every execution path only if every branch,
/// loop body, switch section, section body and tag helper content body that holds markup starts and ends in plain
/// text; otherwise (or when an unmodelled statement holds markup) the rule is disabled for the document. The view is
/// also rejected unless no tag helper content body can return or throw before its end, and the normaliser is in plain
/// text at each unit's first token and right after its last one - or in a raw element at both (a unit inside a
/// <c>pre</c>) - with a content body that starts and ends in plain text, or holds no markup with a '&lt;'
/// (<see cref="UnitsMatchTheTextScan"/>: the content of an inline <c>script</c>, a <c>textarea</c> or an
/// <c>option</c> without <c>value</c>, which the normaliser keeps exactly, then cannot change the state after the
/// element), or, in plain text at both ends, the raw text content of a <c>script</c>, <c>style</c>, <c>xmp</c> or
/// <c>textarea</c> that cannot leave its raw text state (<see cref="HasRawTextContent"/>).</item>
/// </list>
/// </summary>
internal sealed partial class WhitespaceBoundaries
{
    /// <summary>Names whose use (receiver, argument or value) may write: they are, or reach, the output writer.</summary>
    private static readonly HashSet<string> WriterRoots = new(StringComparer.Ordinal)
    {
        "Html",
        "Output",
        "Writer",
        "ViewContext",
        "Component",
    };

    /// <summary>
    /// Names that are, or reach, the output writer, the section writers or the request. An admitted view mentions them
    /// (as a name or as a member name) only inside a chain whose value is written directly.
    /// </summary>
    private static readonly HashSet<string> WriterMachinery = new(StringComparer.Ordinal)
    {
        "Output",
        "Writer",
        "ViewContext",
        "SectionWriters",
        "PreviousSectionWriters",
        "BodyContent",
        "HtmlEncoder",
        "Url",
        "Context",
        "HttpContext",
        "PageContext",
        "Response",
        "PushWriter",
        "PopWriter",
        "Html",
        "Component",
    };

    /// <summary>Delegate invocation and reflection names: an admitted view does not mention them at all.</summary>
    private static readonly HashSet<string> Forbidden = new(StringComparer.Ordinal)
    {
        "Invoke",
        "DynamicInvoke",
        "GetType",
        "GetProperty",
        "GetProperties",
        "GetMethod",
        "GetMethods",
        "GetField",
        "GetFields",
        "GetValue",
        "SetValue",
        "GetMember",
        "Activator",
        "AppDomain",
        "Assembly",
        "Type",
        "Marshal",
        "Unsafe",
    };

    /// <summary>An <c>@inject</c> property whose type name contains one of these is forbidden like <see cref="Forbidden"/>.</summary>
    private static readonly string[] WriterTypeParts =
    [
        "Writer",
        "HtmlHelper",
        "UrlHelper",
        "ViewContext",
        "HttpContext",
        "Encoder",
    ];

    /// <summary>
    /// The <c>RazorPage</c> members a view may call without a receiver. Writers among them are classified by
    /// <see cref="IsWriterName"/>; any other receiver-less call might be a writer the analysis cannot see.
    /// </summary>
    private static readonly HashSet<string> ReceiverlessCalls = new(StringComparer.Ordinal)
    {
        "Write",
        "WriteLiteral",
        "WriteAttributeValue",
        "BeginWriteAttribute",
        "EndWriteAttribute",
        "BeginContext",
        "EndContext",
        "DefineSection",
        "RenderBody",
        "RenderSection",
        "RenderSectionAsync",
        "FlushAsync",
        "PushWriter",
        "PopWriter",
        "IsSectionDefined",
        "IgnoreBody",
        "IgnoreSection",
        "Href",
        "nameof",
    };

    private const string ViewBase = "global::Microsoft.AspNetCore.Mvc.Razor.RazorPage";
    private const string PageBase = "global::Microsoft.AspNetCore.Mvc.RazorPages.Page";

    private readonly IReadOnlyDictionary<int, (int End, string Text)> _markup;
    private readonly IReadOnlyDictionary<int, bool?> _plainTextAt;
    private readonly IReadOnlyDictionary<int, bool?> _rawAt;
    private readonly Dictionary<int, string> _trimmed = [];
    private readonly HashSet<int> _dropped = [];
    private bool _disabled;

    private WhitespaceBoundaries(
        IReadOnlyDictionary<int, (int End, string Text)> markup,
        IReadOnlyDictionary<int, bool?> plainTextAt,
        IReadOnlyDictionary<int, bool?> rawAt
    )
    {
        _markup = markup;
        _plainTextAt = plainTextAt;
        _rawAt = rawAt;
    }

    /// <summary>
    /// Returns the replacement text (possibly empty) of each markup statement, keyed by its start. <paramref name="plainTextAt"/>
    /// tells, for a token start, whether the normaliser is in plain text there with nothing pending, and
    /// <paramref name="rawAt"/> whether it is inside a raw element with nothing pending (null: unknown).
    /// </summary>
    public static Dictionary<int, string> Analyse(
        SyntaxNode root,
        IReadOnlyDictionary<int, (int End, string Text)> markup,
        IReadOnlyDictionary<int, bool?> plainTextAt,
        IReadOnlyDictionary<int, bool?> rawAt
    )
    {
        var execute = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .FirstOrDefault(method =>
                method.Identifier.Text == "ExecuteAsync" && method.Body is not null
            );
        if (execute?.Parent is not TypeDeclarationSyntax type)
        {
            return [];
        }

        var analysis = new WhitespaceBoundaries(markup, plainTextAt, rawAt);
        if (!analysis.Admits(root, type, execute.Body!))
        {
            return [];
        }

        analysis.Backward(execute.Body!, state: false);
        if (analysis._disabled)
        {
            return [];
        }

        analysis.Forward(execute.Body!, state: false);
        if (analysis._disabled)
        {
            return [];
        }

        var result = new Dictionary<int, string>(analysis._trimmed);
        foreach (var dropped in analysis._dropped)
        {
            result[dropped] = "";
        }

        return result;
    }

    /// <summary>The allow-list gate (see the class summary).</summary>
    private bool Admits(SyntaxNode root, TypeDeclarationSyntax type, BlockSyntax body)
    {
        if (
            !HasFrameworkBase(type, out var isPage)
            || root.DescendantNodes()
                .OfType<UsingDirectiveSyntax>()
                .Any(directive => directive.StaticKeyword.RawKind != 0)
        )
        {
            return false;
        }

        if (
            !type.Members.All(member =>
                member is MethodDeclarationSyntax { Body: var methodBody } && methodBody == body
                || IsGeneratedProperty(member, isPage)
                || IsTagHelperMember(member)
            ) || !CollectUnits(body)
        )
        {
            return false;
        }

        foreach (var node in body.DescendantNodes())
        {
            if (_skeleton.Contains(node))
            {
                continue; // matched exactly by CollectUnits
            }

            var admitted = node switch
            {
                SimpleNameSyntax { Identifier.ValueText: var text } when IsTagHelperName(text) =>
                    false,
                LocalFunctionStatementSyntax
                or QueryExpressionSyntax
                or TryStatementSyntax
                or GotoStatementSyntax
                or LabeledStatementSyntax
                or YieldStatementSyntax => false,
                AnonymousFunctionExpressionSyntax function => IsSectionBody(function)
                    || IsPureWrittenLambda(function),
                WhileStatementSyntax
                or DoStatementSyntax
                or ForStatementSyntax
                or CommonForEachStatementSyntax => !HasJump(
                    LoopBody((StatementSyntax)node),
                    loop: true
                ),
                SwitchSectionSyntax section => section.Statements.LastOrDefault()
                    is BreakStatementSyntax
                    && !section
                        .Statements.SkipLast(1)
                        .Any(statement => HasJump(statement, loop: false)),
                InvocationExpressionSyntax invocation => !IsMarkupWriteInUserCode(invocation)
                    && (IsAdmittedCall(invocation) || IsWrittenReceiverlessCall(invocation)),
                SimpleNameSyntax name => !IsWriterMethodGroup(name) && !IsPossibleMethodGroup(name),
                ExpressionSyntax expression => !IsWriterMethodGroup(expression),
                _ => true,
            };
            if (!admitted)
            {
                return false;
            }
        }

        if (!_holes.All(AdmitsHole) || !PassesMentionBan(type, body))
        {
            return false;
        }

        foreach (var node in body.DescendantNodes())
        {
            SyntaxNode? header = node switch
            {
                UsingStatementSyntax @using => (SyntaxNode?)@using.Declaration ?? @using.Expression,
                LockStatementSyntax @lock => @lock.Expression,
                FixedStatementSyntax @fixed => @fixed.Declaration,
                LocalDeclarationStatementSyntax { UsingKeyword.RawKind: not 0 } declaration =>
                    declaration.Declaration,
                _ => null,
            };
            if (
                header is not null
                && (
                    header
                        .DescendantNodesAndSelf()
                        .Any(child => child is InvocationExpressionSyntax) || MayWrite(header)
                )
            )
            {
                return false;
            }
        }

        // The linear text scan matches every path only if each region that may be skipped, repeated or run elsewhere
        // starts and ends in plain text. A unit's content body is checked with its unit.
        var contents = _units.Select(unit => (SyntaxNode)unit.Content).ToHashSet();
        return Regions(body)
                .All(region => contents.Contains(region) || StartsAndEndsInPlainText(region))
            && UnitsMatchTheTextScan();
    }

    private static bool HasFrameworkBase(TypeDeclarationSyntax type, out bool isPage)
    {
        isPage = false;
        if (type.BaseList is not { Types: [{ Type: var baseType }] })
        {
            return false;
        }

        // The text without trivia: #line directives may sit between the tokens of a model type.
        var text = string.Concat(baseType.DescendantTokens().Select(token => token.Text));
        isPage = text == PageBase;
        return isPage
            || baseType
                is QualifiedNameSyntax
                {
                    Right: GenericNameSyntax { TypeArgumentList.Arguments.Count: 1 }
                }
                && text.StartsWith(ViewBase + "<", StringComparison.Ordinal);
    }

    /// <summary>An <c>@inject</c> property, or the <c>ViewData</c>/<c>Model</c> property Razor generates for a page.</summary>
    private static bool IsGeneratedProperty(MemberDeclarationSyntax member, bool isPage) =>
        member is PropertyDeclarationSyntax property
        && (
            IsInjected(property)
                && property.AccessorList is { } accessors
                && accessors.Accessors.All(accessor =>
                    accessor.Body is null && accessor.ExpressionBody is null
                )
            || isPage
                && property.Identifier.Text is "ViewData" or "Model"
                && property.ExpressionBody is not null
                && property.AccessorList is null
        );

    private static bool IsInjected(PropertyDeclarationSyntax property) =>
        property
            .AttributeLists.SelectMany(list => list.Attributes)
            .Any(attribute =>
                attribute.Name.ToString().EndsWith("RazorInjectAttribute", StringComparison.Ordinal)
            );

    private static bool IsSectionBody(AnonymousFunctionExpressionSyntax function) =>
        function.Parent
            is ArgumentSyntax
            {
                Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax invocation }
            }
        && IsDefineSection(invocation);

    /// <summary>The receiver-less writers that emit literal markup; Razor calls them for markup and attributes.</summary>
    private static readonly HashSet<string> MarkupWriters = new(StringComparer.Ordinal)
    {
        "WriteLiteral",
        "BeginWriteAttribute",
        "WriteAttributeValue",
        "EndWriteAttribute",
    };

    /// <summary>
    /// A markup writer called from the view's own code (<c>@{ WriteLiteral("&lt;pre&gt;"); }</c>): the text scan only
    /// reads markup Razor generates, so such a call writes markup it cannot see, which may change the HTML state (open
    /// a <c>pre</c>). Razor wraps every C# code span in a numbered <c>#line</c> directive that a <c>#line default</c>
    /// or <c>#line hidden</c> ends; generated calls start outside those spans.
    /// </summary>
    private static bool IsMarkupWriteInUserCode(InvocationExpressionSyntax invocation) =>
        invocation.Expression is SimpleNameSyntax { Identifier.ValueText: var name }
        && MarkupWriters.Contains(name)
        && IsInCodeSpan(invocation);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<
        SyntaxTree,
        (int Start, bool Code)[]
    > LineDirectives = [];

    private static bool IsInCodeSpan(SyntaxNode node)
    {
        var directives = LineDirectives.GetValue(node.SyntaxTree, tree =>
            tree.GetRoot()
                .DescendantTrivia(descendIntoTrivia: true)
                .Select(trivia => trivia.GetStructure())
                .OfType<LineDirectiveTriviaSyntax>()
                .Select(directive =>
                    (directive.SpanStart, directive.Line.IsKind(SyntaxKind.NumericLiteralToken))
                )
                .ToArray()
        );

        // The last directive before the node decides: numbered opens a code span, default/hidden closes it.
        var inCode = false;
        foreach (var (start, code) in directives)
        {
            if (start >= node.SpanStart)
            {
                break;
            }

            inCode = code;
        }

        return inCode;
    }

    private static bool IsAdmittedCall(InvocationExpressionSyntax invocation) =>
        invocation.Expression switch
        {
            SimpleNameSyntax name => ReceiverlessCalls.Contains(name.Identifier.Text)
                || name.Identifier.Text.StartsWith("__", StringComparison.Ordinal),
            MemberAccessExpressionSyntax or MemberBindingExpressionSyntax => true,
            _ => false,
        };

    /// <summary>
    /// A receiver-less call (a base-class method such as <c>DisplayAsync</c>) whose value is written directly, with no
    /// ref/out argument: it runs right before that write, so any output it makes lands where the analysis already
    /// assumes unknown output, and its result goes nowhere but the write.
    /// </summary>
    private static bool IsWrittenReceiverlessCall(InvocationExpressionSyntax invocation) =>
        invocation.Expression is SimpleNameSyntax
        && invocation.ArgumentList.Arguments.All(argument => argument.RefKindKeyword.RawKind == 0)
        && IsDirectlyWritten(invocation);

    /// <summary>
    /// Whether the node is inside an argument of a receiver-less Write/WriteAttributeValue/BeginWriteAttribute call,
    /// without a lambda or statement in between: it runs right before that write.
    /// </summary>
    private static bool IsInWriteArgument(SyntaxNode node)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            switch (current)
            {
                case AnonymousFunctionExpressionSyntax or StatementSyntax:
                    return false;
                case ArgumentSyntax
                {
                    RefKindKeyword.RawKind: 0,
                    Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax call }
                }
                    when call.Expression
                        is IdentifierNameSyntax
                        {
                            Identifier.ValueText: "Write"
                                or "WriteAttributeValue"
                                or "BeginWriteAttribute"
                        }:
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// A lambda inside a written expression (<c>Html.HiddenFor(o =&gt; o.Name)</c>) whose body is a side-effect-free
    /// expression: member and element access, literals, operators, casts, conditionals, <c>typeof</c>/<c>default</c>/
    /// <c>nameof</c> - no call, assignment, object creation, await, nested lambda or interpolation. The callee may keep it
    /// and call it later, but such a body cannot write (getters and operators on other receivers are the receiver
    /// assumption). A name that is not a parameter appears only where it cannot be a method group (a receiver, an
    /// index target, a comparison or logical operand): a base-class method group returned by a kept lambda could write
    /// when invoked. Such an operand (<c>m =&gt; !Flag</c>) can only be a property or field, since a method group is not a
    /// valid operand there; the remaining assumption is that a base-class property getter does not write.
    /// </summary>
    private static bool IsPureWrittenLambda(AnonymousFunctionExpressionSyntax function)
    {
        if (
            function
                is not LambdaExpressionSyntax
                {
                    Body: ExpressionSyntax body,
                    AsyncKeyword.RawKind: 0
                } lambda
            || !IsInWriteArgument(function)
        )
        {
            return false;
        }

        HashSet<string> parameters = lambda switch
        {
            SimpleLambdaExpressionSyntax simple => [simple.Parameter.Identifier.ValueText],
            ParenthesizedLambdaExpressionSyntax parenthesized =>
            [
                .. parenthesized.ParameterList.Parameters.Select(parameter =>
                    parameter.Identifier.ValueText
                ),
            ],
            _ => [],
        };
        return IsPureExpression(body, parameters);
    }

    private static bool IsPureExpression(ExpressionSyntax expression, HashSet<string> parameters) =>
        expression switch
        {
            LiteralExpressionSyntax
            or TypeOfExpressionSyntax
            or DefaultExpressionSyntax
            or PredefinedTypeSyntax => true,
            IdentifierNameSyntax name => IsPureName(name, parameters),
            ParenthesizedExpressionSyntax parenthesized => IsPureExpression(
                parenthesized.Expression,
                parameters
            ),
            MemberAccessExpressionSyntax member => member.IsKind(
                SyntaxKind.SimpleMemberAccessExpression
            )
                && member.Name is IdentifierNameSyntax { Identifier.ValueText: var memberName }
                && IsPureMemberName(memberName)
                && IsPureExpression(member.Expression, parameters),
            ConditionalAccessExpressionSyntax conditional => IsPureExpression(
                conditional.Expression,
                parameters
            ) && IsPureExpression(conditional.WhenNotNull, parameters),
            MemberBindingExpressionSyntax binding => binding.Name
                is IdentifierNameSyntax { Identifier.ValueText: var bound }
                && IsPureMemberName(bound),
            ElementAccessExpressionSyntax access => IsPureExpression(access.Expression, parameters)
                && IsPureArguments(access.ArgumentList, parameters),
            ElementBindingExpressionSyntax binding => IsPureArguments(
                binding.ArgumentList,
                parameters
            ),
            CastExpressionSyntax cast => IsPureExpression(cast.Expression, parameters),
            BinaryExpressionSyntax binary => IsPureExpression(binary.Left, parameters)
                && (
                    binary.Kind() is SyntaxKind.AsExpression or SyntaxKind.IsExpression
                    || IsPureExpression(binary.Right, parameters)
                ),
            PrefixUnaryExpressionSyntax prefix => prefix.Kind()
                is SyntaxKind.LogicalNotExpression
                    or SyntaxKind.UnaryMinusExpression
                    or SyntaxKind.UnaryPlusExpression
                    or SyntaxKind.BitwiseNotExpression
                && IsPureExpression(prefix.Operand, parameters),
            PostfixUnaryExpressionSyntax postfix => postfix.IsKind(
                SyntaxKind.SuppressNullableWarningExpression
            ) && IsPureExpression(postfix.Operand, parameters),
            ConditionalExpressionSyntax conditional => IsPureExpression(
                conditional.Condition,
                parameters
            )
                && IsPureExpression(conditional.WhenTrue, parameters)
                && IsPureExpression(conditional.WhenFalse, parameters),
            // nameof does not evaluate its argument; only a plain name or member chain is accepted.
            InvocationExpressionSyntax
            {
                Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" },
                ArgumentList.Arguments: [{ RefKindKeyword.RawKind: 0, Expression: var argument }]
            } => argument is IdentifierNameSyntax or MemberAccessExpressionSyntax
                && argument
                    .DescendantNodesAndSelf()
                    .All(node => node is IdentifierNameSyntax or MemberAccessExpressionSyntax),
            _ => false,
        };

    private static bool IsPureArguments(
        BracketedArgumentListSyntax arguments,
        HashSet<string> parameters
    ) =>
        arguments.Arguments.All(argument =>
            argument.RefKindKeyword.RawKind == 0
            && argument.NameColon is null
            && IsPureExpression(argument.Expression, parameters)
        );

    private static bool IsPureMemberName(string name) =>
        !name.StartsWith("__", StringComparison.Ordinal)
        && !WriterMachinery.Contains(name)
        && !WriterRoots.Contains(name)
        && !Forbidden.Contains(name);

    private static bool IsPureName(IdentifierNameSyntax name, HashSet<string> parameters)
    {
        var text = name.Identifier.ValueText;
        if (!IsPureMemberName(text) || IsWriterName(text) || ReceiverlessCalls.Contains(text))
        {
            return false;
        }

        if (parameters.Contains(text))
        {
            return true;
        }

        return name.Parent switch
        {
            MemberAccessExpressionSyntax access => access.Expression == name,
            ElementAccessExpressionSyntax access => access.Expression == name,
            ConditionalAccessExpressionSyntax access => access.Expression == name,
            BinaryExpressionSyntax binary => binary.Kind()
                is SyntaxKind.EqualsExpression
                    or SyntaxKind.NotEqualsExpression
                    or SyntaxKind.LessThanExpression
                    or SyntaxKind.LessThanOrEqualExpression
                    or SyntaxKind.GreaterThanExpression
                    or SyntaxKind.GreaterThanOrEqualExpression
                    or SyntaxKind.LogicalAndExpression
                    or SyntaxKind.LogicalOrExpression,
            PrefixUnaryExpressionSyntax prefix => prefix.IsKind(SyntaxKind.LogicalNotExpression),
            _ => false,
        };
    }

    /// <summary>
    /// A bare name used as a value where a method group could go: unless it is a local in scope, it may be a method
    /// group of a base class (one set in <c>_ViewImports</c> is not visible here), which could be stored
    /// (<c>@{ Action a = Stars; }</c>), passed on (<c>@Stash(Stars)</c>, <c>@Model.Keep(new Action(Stars))</c>) and invoked
    /// later, where it could write. A generic name (<c>Stars&lt;int&gt;</c>) is never a local. Only places where a method
    /// group does not compile are exempt, and so is <c>Model</c> (<see cref="IsModelProperty"/>): an operand of an
    /// operator other than <c>??</c>, <c>+</c>, <c>-</c> and
    /// <c>&amp;</c>, an assignment target (<c>Layout = "_L"</c>), a condition, a foreach or switch expression, an interpolation,
    /// an expression statement, and the whole value of a write (<c>@Model</c>), assuming a base class adds no
    /// <c>Write</c> overload that takes a delegate. Lambda bodies are judged by <see cref="IsPureWrittenLambda"/>, and their
    /// parameters count as locals. Receivers (<c>h.Zones</c>), callees, argument names and types are not values.
    /// </summary>
    private static bool IsPossibleMethodGroup(SimpleNameSyntax name)
    {
        if (!IsValueUse(name) || IsLocalInScope(name) || IsModelProperty(name))
        {
            return false;
        }

        SyntaxNode current = name;
        while (current.Parent is ParenthesizedExpressionSyntax parenthesized)
        {
            current = parenthesized;
        }

        return current.Parent switch
        {
            // ?? and delegate + and - take a method group operand, and so does & (a function pointer).
            BinaryExpressionSyntax binary => binary.Kind()
                is SyntaxKind.CoalesceExpression
                    or SyntaxKind.AddExpression
                    or SyntaxKind.SubtractExpression,
            PrefixUnaryExpressionSyntax prefix => prefix.Kind()
                is not (
                    SyntaxKind.LogicalNotExpression
                    or SyntaxKind.UnaryMinusExpression
                    or SyntaxKind.UnaryPlusExpression
                    or SyntaxKind.BitwiseNotExpression
                ),
            InterpolationSyntax or ExpressionStatementSyntax => false,
            AssignmentExpressionSyntax assignment => assignment.Left != current,
            IfStatementSyntax @if => @if.Condition != current,
            WhileStatementSyntax @while => @while.Condition != current,
            DoStatementSyntax @do => @do.Condition != current,
            CommonForEachStatementSyntax @foreach => @foreach.Expression != current,
            SwitchStatementSyntax @switch => @switch.Expression != current,
            ArgumentSyntax
            {
                RefKindKeyword.RawKind: 0,
                NameColon: null,
                Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax call }
            } => call.Expression
                is not IdentifierNameSyntax
                {
                    Identifier.ValueText: "Write" or "WriteAttributeValue" or "nameof"
                },
            _ => true,
        };
    }

    /// <summary>
    /// The bare name <c>Model</c>: with the base class fixed to the framework <c>RazorPage&lt;T&gt;</c> or <c>Page</c> and no
    /// user members, it is the model property (<c>RazorPage&lt;T&gt;.Model</c>, or the one Razor generates for a page) or a
    /// local that hides it, never a method group (C# looks up locals, then members of the class and its bases, before
    /// types and namespaces, and a type is not a value). A generic name <c>Model&lt;T&gt;</c> is not it.
    /// </summary>
    private static bool IsModelProperty(SimpleNameSyntax name) =>
        name is IdentifierNameSyntax { Identifier.ValueText: "Model" };

    /// <summary>Whether a bare name is used as a value: not a receiver, callee, member name, argument name or type.</summary>
    private static bool IsValueUse(SimpleNameSyntax name) =>
        name.Parent switch
        {
            MemberAccessExpressionSyntax
            or MemberBindingExpressionSyntax
            or QualifiedNameSyntax
            or AliasQualifiedNameSyntax
            or NameColonSyntax
            or NameEqualsSyntax => false,
            InvocationExpressionSyntax invocation => invocation.Expression != name,
            ConditionalAccessExpressionSyntax access => access.Expression != name,
            ElementAccessExpressionSyntax access => access.Expression != name,
            _ => !SyntaxFacts.IsInTypeOnlyContext(name),
        };

    /// <summary>
    /// Whether the name refers to a local declared before it in an enclosing block, or to the variable of an enclosing
    /// foreach, for or using statement, or to a parameter of an enclosing lambda: a local hides any member of the same
    /// name, so it is not a method group.
    /// </summary>
    private static bool IsLocalInScope(SimpleNameSyntax name)
    {
        if (name is GenericNameSyntax)
        {
            return false; // a generic name is a method or a type, never a local
        }

        var text = name.Identifier.ValueText;
        foreach (var ancestor in name.Ancestors())
        {
            var declares = ancestor switch
            {
                CommonForEachStatementSyntax forEach => forEach
                    is ForEachStatementSyntax { Identifier.ValueText: var variable }
                    && variable == text,
                ForStatementSyntax @for => @for.Declaration?.Variables.Any(variable =>
                    variable.Identifier.ValueText == text
                ) == true,
                UsingStatementSyntax @using => @using.Declaration?.Variables.Any(variable =>
                    variable.Identifier.ValueText == text
                ) == true,
                SimpleLambdaExpressionSyntax simple => simple.Parameter.Identifier.ValueText
                    == text,
                ParenthesizedLambdaExpressionSyntax lambda => lambda.ParameterList.Parameters.Any(
                    parameter => parameter.Identifier.ValueText == text
                ),
                BlockSyntax block => block
                    .Statements.TakeWhile(statement => statement.SpanStart < name.SpanStart)
                    .OfType<LocalDeclarationStatementSyntax>()
                    .Any(declaration =>
                        declaration.Declaration.Variables.Any(variable =>
                            variable.Identifier.ValueText == text
                        )
                    ),
                _ => false,
            };
            if (declares)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// A name used as a value (not called, not a receiver, not a type) that names a writer or a receiver-less framework
    /// member: a method group, which could be stored and called where the analysis cannot see it.
    /// </summary>
    private static bool IsWriterMethodGroup(ExpressionSyntax expression)
    {
        // The name of a member access is judged with the access; a bare name may also be a receiver-less framework member.
        var isWriter = expression switch
        {
            SimpleNameSyntax
                when expression.Parent is MemberAccessExpressionSyntax { Name: var right }
                    && right == expression => false,
            SimpleNameSyntax when expression.Parent is MemberBindingExpressionSyntax => false,
            SimpleNameSyntax simple => IsWriterName(simple.Identifier.Text)
                || ReceiverlessCalls.Contains(simple.Identifier.Text),
            MemberAccessExpressionSyntax member => IsWriterName(member.Name.Identifier.Text),
            MemberBindingExpressionSyntax binding => IsWriterName(binding.Name.Identifier.Text),
            _ => false,
        };
        if (!isWriter)
        {
            return false;
        }

        // Only a value use counts: called, receiver of a further access, or part of a type name is fine.
        var outer =
            expression.Parent is ConditionalAccessExpressionSyntax conditional
            && conditional.WhenNotNull == expression
                ? conditional
                : expression;
        return outer.Parent switch
        {
            InvocationExpressionSyntax invocation => invocation.Expression != outer,
            MemberAccessExpressionSyntax access => access.Expression != outer,
            ConditionalAccessExpressionSyntax access => access.Expression != outer,
            QualifiedNameSyntax
            or AliasQualifiedNameSyntax
            or NameColonSyntax
            or NameEqualsSyntax => false,
            _ => !SyntaxFacts.IsInTypeOnlyContext(expression),
        };
    }

    /// <summary>Whether the code mentions a writer root, <c>this</c>/<c>base</c> or a compiler name.</summary>
    private static bool Mentions(SyntaxNode node) =>
        node.DescendantNodesAndSelf()
            .Any(child =>
                child switch
                {
                    IdentifierNameSyntax { Identifier.ValueText: var text } => WriterRoots.Contains(
                        text
                    ) || text.StartsWith("__", StringComparison.Ordinal),
                    ThisExpressionSyntax or BaseExpressionSyntax => true,
                    _ => false,
                }
            );

    /// <summary>
    /// The mention ban: no identifier that reaches the writer machinery outside an expression whose value is written
    /// directly, no reflection or delegate invocation name anywhere, no use of an injected writer-like service, and no
    /// writer call whose result is kept (a stored task or form could write later, where the analysis does not look).
    /// </summary>
    private bool PassesMentionBan(TypeDeclarationSyntax type, BlockSyntax body)
    {
        var forbidden = new HashSet<string>(Forbidden, StringComparer.Ordinal);
        foreach (var property in type.Members.OfType<PropertyDeclarationSyntax>().Where(IsInjected))
        {
            var typeName = string.Concat(
                property.Type.DescendantTokens().Select(token => token.ValueText)
            );
            if (
                WriterTypeParts.Any(part => typeName.Contains(part, StringComparison.Ordinal))
                && !WriterMachinery.Contains(property.Identifier.ValueText)
            )
            {
                forbidden.Add(property.Identifier.ValueText);
            }
        }

        // The skeleton of a unit is generated code, matched exactly; its writer machinery stays inside the unit.
        var frameworkHtml = IsFrameworkHtml(type);
        foreach (
            var token in body.DescendantTokens().Where(token => !_skeleton.Contains(token.Parent!))
        )
        {
            var banned = token.Kind() switch
            {
                SyntaxKind.IdentifierToken when forbidden.Contains(token.ValueText) => true,
                SyntaxKind.IdentifierToken when WriterMachinery.Contains(token.ValueText) =>
                    !IsDirectlyWritten(token.Parent!)
                        && !IsWrittenInUnit(token.Parent!)
                        && !IsEnumSelectListReceiver(token.Parent!, frameworkHtml),
                SyntaxKind.ThisKeyword or SyntaxKind.BaseKeyword => !IsDirectlyWritten(
                    token.Parent!
                ),
                _ => false,
            };
            if (banned)
            {
                return false;
            }
        }

        return body.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Where(invocation =>
                !_skeleton.Contains(invocation) && IsWriterName(InvokedName(invocation))
            )
            .All(IsResultDiscarded);
    }

    /// <summary>
    /// Whether the node is part of a member chain (<c>Html.Raw(x)</c>, <c>await Html.PartialAsync("p")</c>) that is
    /// itself an argument of a receiver-less Write/WriteAttributeValue/BeginWriteAttribute call - its value is written
    /// and nothing can keep it. An argument of a call inside the chain is not part of it.
    /// </summary>
    private static bool IsDirectlyWritten(SyntaxNode node)
    {
        var current = node;
        while (current.Parent is { } parent && IsChainStep(parent, current))
        {
            current = parent;
        }

        return current.Parent
                is ArgumentSyntax
                {
                    RefKindKeyword.RawKind: 0,
                    Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax call }
                }
            && call.Expression
                is IdentifierNameSyntax
                {
                    Identifier.ValueText: "Write" or "WriteAttributeValue" or "BeginWriteAttribute"
                };
    }

    private static bool IsChainStep(SyntaxNode parent, SyntaxNode child) =>
        parent switch
        {
            MemberAccessExpressionSyntax
            or MemberBindingExpressionSyntax
            or ConditionalAccessExpressionSyntax
            or AwaitExpressionSyntax
            or ParenthesizedExpressionSyntax => true,
            InvocationExpressionSyntax invocation => invocation.Expression == child,
            ElementAccessExpressionSyntax access => access.Expression == child,
            CastExpressionSyntax cast => cast.Expression == child,
            PostfixUnaryExpressionSyntax postfix => postfix.IsKind(
                SyntaxKind.SuppressNullableWarningExpression
            ),
            _ => false,
        };

    /// <summary>
    /// Whether the result of a writer call is used up where it is made: the call is a statement, is awaited as one, is
    /// written, or is tested in a condition. Anything else (a local, an assignment, an argument, a collection) keeps it.
    /// </summary>
    private static bool IsResultDiscarded(InvocationExpressionSyntax invocation)
    {
        if (invocation.ArgumentList.Arguments.Any(argument => argument.RefKindKeyword.RawKind != 0))
        {
            return false;
        }

        SyntaxNode current = invocation;
        while (
            current.Parent is AwaitExpressionSyntax or ParenthesizedExpressionSyntax
            || current.Parent is ConditionalAccessExpressionSyntax conditional
                && conditional.WhenNotNull == current
            || current.Parent is PrefixUnaryExpressionSyntax prefix
                && prefix.IsKind(SyntaxKind.LogicalNotExpression)
            || current.Parent is BinaryExpressionSyntax binary
                && binary.Kind()
                    is SyntaxKind.LogicalAndExpression
                        or SyntaxKind.LogicalOrExpression
        )
        {
            current = current.Parent;
        }

        return current.Parent switch
        {
            ExpressionStatementSyntax => true,
            IfStatementSyntax @if => @if.Condition == current,
            WhileStatementSyntax @while => @while.Condition == current,
            DoStatementSyntax @do => @do.Condition == current,
            ArgumentSyntax
            {
                RefKindKeyword.RawKind: 0,
                Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax call }
            } => call.Expression
                is IdentifierNameSyntax { Identifier.ValueText: "Write" or "WriteAttributeValue" },
            _ => false,
        };
    }

    private static IEnumerable<SyntaxNode> Regions(BlockSyntax body)
    {
        foreach (var node in body.DescendantNodes())
        {
            switch (node)
            {
                case IfStatementSyntax statement:
                    yield return statement.Statement;
                    break;
                case ElseClauseSyntax clause:
                    yield return clause.Statement;
                    break;
                case CommonForEachStatementSyntax statement:
                    yield return statement.Statement;
                    break;
                case WhileStatementSyntax statement:
                    yield return statement.Statement;
                    break;
                case DoStatementSyntax statement:
                    yield return statement.Statement;
                    break;
                case ForStatementSyntax statement:
                    yield return statement.Statement;
                    break;
                case SwitchSectionSyntax section:
                    yield return section;
                    break;
                case AnonymousFunctionExpressionSyntax function:
                    yield return function.Body;
                    break;
            }
        }
    }

    private bool PlainTextAt(SyntaxToken token) =>
        _plainTextAt.TryGetValue(token.SpanStart, out var plain) && plain == true;

    private bool RawAt(SyntaxToken token) =>
        _rawAt.TryGetValue(token.SpanStart, out var raw) && raw == true;

    private bool StartsAndEndsInPlainText(SyntaxNode region) =>
        !ContainsMarkup(region)
        || PlainTextAt(region.GetFirstToken()) && PlainTextAt(region.GetLastToken().GetNextToken());

    private bool ContainsMarkup(SyntaxNode node) =>
        node.DescendantNodesAndSelf().OfType<ExpressionStatementSyntax>().Any(IsMarkup);

    private bool IsMarkup(StatementSyntax statement) =>
        statement is ExpressionStatementSyntax && _markup.ContainsKey(statement.SpanStart);

    private static bool IsDefineSection(InvocationExpressionSyntax invocation) =>
        invocation.Expression is IdentifierNameSyntax { Identifier.Text: "DefineSection" };

    /// <summary>
    /// Whether the code may write output in place. Section bodies are skipped: they run where the layout renders them.
    /// </summary>
    private static bool MayWrite(SyntaxNode node)
    {
        foreach (
            var child in node.DescendantNodesAndSelf(descend =>
                descend == node || descend is not AnonymousFunctionExpressionSyntax
            )
        )
        {
            switch (child)
            {
                case AnonymousFunctionExpressionSyntax when child != node:
                    continue;
                case InvocationExpressionSyntax invocation
                    when IsWriterName(InvokedName(invocation)):
                    return true;
                case IdentifierNameSyntax
                or ThisExpressionSyntax
                or BaseExpressionSyntax when Mentions(child):
                    return true;
            }
        }

        return false;
    }

    private static string? InvokedName(InvocationExpressionSyntax invocation) =>
        invocation.Expression switch
        {
            SimpleNameSyntax name => name.Identifier.Text,
            MemberAccessExpressionSyntax member => member.Name.Identifier.Text,
            MemberBindingExpressionSyntax binding => binding.Name.Identifier.Text,
            _ => null,
        };

    private static bool IsWriterName(string? name) =>
        name is not null
        && name is not ("BeginContext" or "EndContext")
        && (
            name is "PushWriter" or "PopWriter" or "DefineSection"
            || name.StartsWith("Write", StringComparison.Ordinal)
            || name.StartsWith("Flush", StringComparison.Ordinal)
            || name.StartsWith("Render", StringComparison.Ordinal)
            || name.StartsWith("Begin", StringComparison.Ordinal)
            || name.StartsWith("End", StringComparison.Ordinal)
        );

    private enum Shape
    {
        NoOutput,
        Unknown,
        Markup,
        Sequence,
        If,
        Loop,
        DoLoop,
        Switch,
        End,
    }

    private Shape Classify(StatementSyntax statement)
    {
        switch (statement)
        {
            case ExpressionStatementSyntax when _unitStarts.Contains(statement):
                // A whole tag helper unit: unknown output, and its markup is never trimmed (the rest of it is skipped).
                return Shape.Unknown;
            case ExpressionStatementSyntax when IsMarkup(statement):
                return Shape.Markup;
            case ExpressionStatementSyntax { Expression: InvocationExpressionSyntax invocation }
                when IsDefineSection(invocation):
                // The section body runs where the layout renders it; the arguments are a name and the lambda.
                return
                    invocation.ArgumentList.Arguments.Count == 2
                    && invocation.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax
                    && invocation.ArgumentList.Arguments[1].Expression
                        is AnonymousFunctionExpressionSyntax
                    ? Shape.NoOutput
                    : Shape.Unknown;
            case ExpressionStatementSyntax or LocalDeclarationStatementSyntax:
                return MayWrite(statement) ? Shape.Unknown : Shape.NoOutput;
            case LocalFunctionStatementSyntax or EmptyStatementSyntax:
                return Shape.NoOutput;
            case ReturnStatementSyntax or ThrowStatementSyntax:
                return Shape.End;
            case BreakStatementSyntax or ContinueStatementSyntax:
                // Only a section-final break is modelled (it is skipped); the gate rejects every other jump.
                _disabled = true;
                return Shape.Unknown;
            case BlockSyntax or CheckedStatementSyntax or UnsafeStatementSyntax:
                return Shape.Sequence;
            case UsingStatementSyntax or LockStatementSyntax or FixedStatementSyntax:
                return Shape.Sequence; // the gate admits only headers that call nothing and cannot write
            case IfStatementSyntax @if:
                return MayWrite(@if.Condition) ? Shape.Unknown : Shape.If;
            case WhileStatementSyntax @while:
                return LoopShape(Shape.Loop, @while.Condition);
            case DoStatementSyntax @do:
                return LoopShape(Shape.DoLoop, @do.Condition);
            case ForStatementSyntax @for:
                return LoopShape(
                    Shape.Loop,
                    [@for.Declaration, .. @for.Initializers, @for.Condition, .. @for.Incrementors]
                );
            case CommonForEachStatementSyntax @foreach:
                return LoopShape(Shape.Loop, @foreach.Expression);
            case SwitchStatementSyntax @switch:
                // The gate guarantees each section ends with its only break.
                return
                    MayWrite(@switch.Expression)
                    || @switch.Sections.SelectMany(section => section.Labels).Any(MayWrite)
                    ? Shape.Unknown
                    : Shape.Switch;
            default:
                return Unknown(statement);
        }
    }

    // The gate guarantees the body cannot jump out early.
    private static Shape LoopShape(Shape shape, params SyntaxNode?[] header) =>
        header.Any(part => part is not null && MayWrite(part)) ? Shape.Unknown : shape;

    // An unmodelled statement is unknown output. If it holds markup, its paths may also break the text-mode check.
    private Shape Unknown(SyntaxNode statement)
    {
        if (ContainsMarkup(statement))
        {
            _disabled = true;
        }

        return Shape.Unknown;
    }

    /// <summary>
    /// Whether the statement can leave the enclosing loop body (loop) or switch section early: return, throw, or a
    /// break/continue that is not owned by a nested loop or switch. Lambdas and local functions are their own scope. The
    /// generated throw of a unit (<see cref="IsIndexerGuard"/>) is not counted: the unit is unknown output, and a path
    /// that ends there constrains nothing after it.
    /// </summary>
    private bool HasJump(StatementSyntax statement, bool loop)
    {
        foreach (
            var node in statement.DescendantNodesAndSelf(child =>
                child is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)
            )
        )
        {
            switch (node)
            {
                case ThrowStatementSyntax when _skeleton.Contains(node):
                    break;
                case ReturnStatementSyntax or ThrowStatementSyntax or ThrowExpressionSyntax:
                    return true;
                case BreakStatementSyntax when !InsideNested(node, statement, breakTarget: true):
                    return true;
                case ContinueStatementSyntax
                    when !loop || !InsideNested(node, statement, breakTarget: false):
                    return true;
            }
        }

        return false;
    }

    private static bool InsideNested(SyntaxNode jump, SyntaxNode scope, bool breakTarget)
    {
        for (var node = jump.Parent; node is not null && node != scope; node = node.Parent)
        {
            if (
                node
                    is WhileStatementSyntax
                        or DoStatementSyntax
                        or ForStatementSyntax
                        or CommonForEachStatementSyntax
                || breakTarget && node is SwitchStatementSyntax
            )
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<StatementSyntax> Children(StatementSyntax statement) =>
        statement switch
        {
            BlockSyntax block => block.Statements,
            CheckedStatementSyntax @checked => @checked.Block.Statements,
            UnsafeStatementSyntax @unsafe => @unsafe.Block.Statements,
            UsingStatementSyntax @using => [@using.Statement],
            LockStatementSyntax @lock => [@lock.Statement],
            FixedStatementSyntax @fixed => [@fixed.Statement],
            _ => [],
        };

    private static StatementSyntax LoopBody(StatementSyntax loop) =>
        loop switch
        {
            WhileStatementSyntax @while => @while.Statement,
            DoStatementSyntax @do => @do.Statement,
            ForStatementSyntax @for => @for.Statement,
            CommonForEachStatementSyntax @foreach => @foreach.Statement,
            _ => throw new InvalidOperationException(),
        };

    private bool Eligible(int start) =>
        _plainTextAt.TryGetValue(start, out var plain) && plain == true;

    /// <summary>Takes "the previous output ends with whitespace" before the statement and returns it after.</summary>
    private bool Backward(StatementSyntax statement, bool state)
    {
        if (_unitInner.Contains(statement))
        {
            return state; // part of the unit modelled at its Begin statement
        }

        switch (Classify(statement))
        {
            case Shape.NoOutput:
                return state;
            case Shape.Unknown:
                return false;
            case Shape.End:
                return true; // nothing follows on this path
            case Shape.Markup:
                var start = statement.SpanStart;
                var text = _markup[start].Text;
                if (state && Eligible(start) && text.Length > 0 && IsSpace(text[0]))
                {
                    text = text.TrimStart(Spaces);
                    _trimmed[start] = text;
                }
                else
                {
                    _trimmed.Remove(start);
                }

                return text.Length == 0 ? state : IsSpace(text[^1]);
            case Shape.Sequence:
                foreach (var child in Children(statement))
                {
                    state = Backward(child, state);
                }

                return state;
            case Shape.If:
                var @if = (IfStatementSyntax)statement;
                var then = Backward(@if.Statement, state);
                return then && (@if.Else is { } @else ? Backward(@else.Statement, state) : state);
            case Shape.Loop or Shape.DoLoop:
                // The loop head is reached from before the loop and from the end of the body.
                var body = LoopBody(statement);
                var head = state;
                bool end;
                while (true)
                {
                    end = Backward(body, head);
                    var next = state && end;
                    if (next == head)
                    {
                        break;
                    }

                    head = next;
                }

                // A while/for/foreach exits from the head; a do loop runs its body first and exits after it.
                return statement is DoStatementSyntax ? end : head;
            case Shape.Switch:
                var @switch = (SwitchStatementSyntax)statement;
                var result = HasDefault(@switch) || state;
                foreach (var section in @switch.Sections)
                {
                    var sectionState = state;
                    foreach (var child in section.Statements.SkipLast(1))
                    {
                        sectionState = Backward(child, sectionState);
                    }

                    result &= sectionState;
                }

                return result;
            default:
                throw new InvalidOperationException();
        }
    }

    /// <summary>Takes "the next output starts with whitespace or a block tag" after the statement and returns it before.</summary>
    private bool Forward(StatementSyntax statement, bool state)
    {
        if (_unitInner.Contains(statement))
        {
            return state; // part of the unit modelled at its Begin statement
        }

        switch (Classify(statement))
        {
            case Shape.NoOutput:
                return state;
            case Shape.Unknown:
                return false;
            case Shape.End:
                return false; // the method end follows
            case Shape.Markup:
                var start = statement.SpanStart;
                var text = _trimmed.TryGetValue(start, out var trimmed)
                    ? trimmed
                    : _markup[start].Text;
                if (text.Length == 0)
                {
                    return state;
                }

                if (state && Eligible(start) && text.All(IsSpace))
                {
                    _dropped.Add(start);
                    return state;
                }

                _dropped.Remove(start);
                return IsSpace(text[0]) || BlockTagStart().IsMatch(text);
            case Shape.Sequence:
                foreach (var child in Children(statement).Reverse())
                {
                    state = Forward(child, state);
                }

                return state;
            case Shape.If:
                var @if = (IfStatementSyntax)statement;
                var then = Forward(@if.Statement, state);
                return then && (@if.Else is { } @else ? Forward(@else.Statement, state) : state);
            case Shape.Loop:
            {
                // At the head, the loop either exits or runs the body and comes back to the head.
                var body = LoopBody(statement);
                var head = true;
                while (true)
                {
                    var next = state && Forward(body, head);
                    if (next == head)
                    {
                        return head;
                    }

                    head = next;
                }
            }
            case Shape.DoLoop:
            {
                // The body start is reached from before the loop and from the condition, which may also exit.
                var body = LoopBody(statement);
                var bodyStart = true;
                while (true)
                {
                    var next = Forward(body, state && bodyStart);
                    if (next == bodyStart)
                    {
                        return bodyStart;
                    }

                    bodyStart = next;
                }
            }
            case Shape.Switch:
                var @switch = (SwitchStatementSyntax)statement;
                var result = HasDefault(@switch) || state;
                foreach (var section in @switch.Sections)
                {
                    var sectionState = state;
                    foreach (var child in section.Statements.SkipLast(1).Reverse())
                    {
                        sectionState = Forward(child, sectionState);
                    }

                    result &= sectionState;
                }

                return result;
            default:
                throw new InvalidOperationException();
        }
    }

    private static bool HasDefault(SwitchStatementSyntax statement) =>
        statement
            .Sections.SelectMany(section => section.Labels)
            .Any(label => label is DefaultSwitchLabelSyntax);

    private static readonly char[] Spaces = [' ', '\t', '\n', '\r', '\f'];

    private static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f';

    // The tag name must end inside the chunk: <div-x> is a custom inline element, and code may continue a name.
    [GeneratedRegex(
        @"^</?(?:" + EmittedCode.BlockTags + @")(?=[ \t\n\r\f/>])",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex BlockTagStart();
}
