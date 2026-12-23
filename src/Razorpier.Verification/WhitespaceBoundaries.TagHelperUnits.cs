using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Razorpier.Verification;

/// <summary>
/// Tag helper units: the gate's view of a tag helper element (see the class summary). Razor writes each element as
/// sibling statements from <c>__tagHelperExecutionContext = __tagHelperScopeManager.Begin(...)</c> to
/// <c>__tagHelperExecutionContext = __tagHelperScopeManager.End();</c>. The skeleton of a unit (every generated token)
/// is matched exactly; the user expressions inside it (holes) and the child content lambda body are judged by the
/// normal rules plus the hole rules.
/// </summary>
internal sealed partial class WhitespaceBoundaries
{
    private const string ExecutionContext = "__tagHelperExecutionContext";
    private const string StringValueBuffer = "__tagHelperStringValueBuffer";
    private const string RuntimeNamespace =
        "global::Microsoft.AspNetCore.Razor.Runtime.TagHelpers.";
    private const string TagHelpersNamespace = "global::Microsoft.AspNetCore.Razor.TagHelpers.";

    /// <summary>The members Razor generates for any view with a tag helper, token for token.</summary>
    private static readonly HashSet<string> TagHelperInfrastructure =
    [
        .. new[]
        {
            $"private {RuntimeNamespace}TagHelperExecutionContext {ExecutionContext};",
            $"private {RuntimeNamespace}TagHelperRunner __tagHelperRunner = new {RuntimeNamespace}TagHelperRunner();",
            $"private string {StringValueBuffer};",
            $"private {RuntimeNamespace}TagHelperScopeManager __backed__tagHelperScopeManager = null;",
            $"private {RuntimeNamespace}TagHelperScopeManager __tagHelperScopeManager {{ get {{ if (__backed__tagHelperScopeManager == null) {{ "
                + $"__backed__tagHelperScopeManager = new {RuntimeNamespace}TagHelperScopeManager(StartTagHelperWritingScope, EndTagHelperWritingScope); }} "
                + "return __backed__tagHelperScopeManager; } }",
        }.Select(member => Tokens(SyntaxFactory.ParseMemberDeclaration(member)!)),
    ];

    /// <summary>
    /// The receiver-less RazorPage members only generated tag helper code calls. User code that mentions them could
    /// start or end a writing scope (redirect later output), so they appear only in a unit's skeleton.
    /// </summary>
    private static readonly HashSet<string> TagHelperMachinery = new(StringComparer.Ordinal)
    {
        "CreateTagHelper",
        "StartTagHelperWritingScope",
        "EndTagHelperWritingScope",
        "BeginWriteTagHelperAttribute",
        "EndWriteTagHelperAttribute",
        "BeginAddHtmlAttributeValues",
        "AddHtmlAttributeValue",
        "EndAddHtmlAttributeValues",
        "InvalidTagHelperIndexerAssignment",
    };

    private static readonly string EndStatement = StatementTokens(
        $"{ExecutionContext} = __tagHelperScopeManager.End();"
    );
    private static readonly string RunStatement = StatementTokens(
        $"await __tagHelperRunner.RunAsync({ExecutionContext});"
    );
    private static readonly string ContentStatement = StatementTokens(
        $"if (!{ExecutionContext}.Output.IsContentModified) {{ await {ExecutionContext}.SetOutputContentAsync(); }}"
    );
    private static readonly string WriteOutputStatement = StatementTokens(
        $"Write({ExecutionContext}.Output);"
    );
    private static readonly string BeginBufferStatement = StatementTokens(
        "BeginWriteTagHelperAttribute();"
    );
    private static readonly string EndBufferStatement = StatementTokens(
        $"{StringValueBuffer} = EndWriteTagHelperAttribute();"
    );
    private static readonly string AttributeType = ExpressionTokens(
        TagHelpersNamespace + "TagHelperAttribute"
    );
    private static readonly string HtmlStringType = ExpressionTokens(
        "global::Microsoft.AspNetCore.Html.HtmlString"
    );
    private static readonly string StyleType = ExpressionTokens(
        TagHelpersNamespace + "HtmlAttributeValueStyle"
    );
    private static readonly string TagModeType = ExpressionTokens(TagHelpersNamespace + "TagMode");

    /// <summary>The fields holding tag helper instances (<c>__Namespace_Type</c>), from the class members.</summary>
    private readonly HashSet<string> _tagHelperFields = new(StringComparer.Ordinal);

    /// <summary>The <c>__tagHelperAttribute_N</c> fields, from the class members.</summary>
    private readonly HashSet<string> _attributeFields = new(StringComparer.Ordinal);

    /// <summary>The Begin statement, the End statement, the child content body and the tag name of each unit.</summary>
    private readonly List<(
        StatementSyntax Begin,
        StatementSyntax End,
        BlockSyntax Content,
        string TagName
    )> _units = [];

    /// <summary>The Begin statement of each unit: the analysis models the whole unit there as unknown output.</summary>
    private readonly HashSet<StatementSyntax> _unitStarts = [];

    /// <summary>The statements of each unit after its Begin statement (through End): the analysis skips them.</summary>
    private readonly HashSet<StatementSyntax> _unitInner = [];

    /// <summary>The generated nodes of the units, matched exactly: the normal rules do not apply to them.</summary>
    private readonly HashSet<SyntaxNode> _skeleton = [];

    /// <summary>The user expressions inside the units.</summary>
    private readonly HashSet<ExpressionSyntax> _holes = [];

    /// <summary>The holes whose value is written in place (an attribute value buffer or an HTML attribute value part).</summary>
    private readonly HashSet<ExpressionSyntax> _writtenHoles = [];

    private static string Tokens(SyntaxNode node) =>
        string.Join(" ", node.DescendantTokens().Select(token => token.Text));

    private static string StatementTokens(string statement) =>
        Tokens(SyntaxFactory.ParseStatement(statement));

    private static string ExpressionTokens(string expression) =>
        Tokens(SyntaxFactory.ParseExpression(expression));

    private static bool Same(SyntaxNode node, string tokens) => Tokens(node) == tokens;

    /// <summary>
    /// A member Razor generates for tag helpers: the infrastructure fields and property (token for token), a tag helper
    /// instance field <c>private global::N.T __N_T;</c> without initializer, or a
    /// <c>private static readonly TagHelperAttribute __tagHelperAttribute_N = new TagHelperAttribute(name[, value[, style]])</c>
    /// whose value is a string literal or <c>new HtmlString(literal)</c>. Records the field names.
    /// </summary>
    private bool IsTagHelperMember(MemberDeclarationSyntax member)
    {
        if (TagHelperInfrastructure.Contains(Tokens(member)))
        {
            return true;
        }

        if (
            member
            is not FieldDeclarationSyntax
            {
                AttributeLists.Count: 0,
                Declaration: { Variables: [var variable] } declaration
            } field
        )
        {
            return false;
        }

        var modifiers = string.Join(" ", field.Modifiers.Select(modifier => modifier.Text));
        var name = variable.Identifier.ValueText;
        if (
            modifiers == "private"
            && variable.Initializer is null
            && variable.ArgumentList is null
            && MangledTagHelperName(declaration.Type) is { } mangled
            && mangled == name
        )
        {
            _tagHelperFields.Add(name);
            return true;
        }

        if (
            modifiers == "private static readonly"
            && AttributeFieldName().IsMatch(name)
            && Same(declaration.Type, AttributeType)
            && variable.ArgumentList is null
            && variable.Initializer?.Value
                is ObjectCreationExpressionSyntax
                {
                    Initializer: null,
                    ArgumentList: { } arguments
                } creation
            && Same(creation.Type, AttributeType)
            && PlainArguments(arguments) is [var attributeName, .. var rest]
            && IsStringLiteral(attributeName)
            && rest switch
            {
                [] => true,
                [var value] => IsAttributeValue(value),
                [var value, var style] => IsAttributeValue(value) && IsStyle(style),
                _ => false,
            }
        )
        {
            _attributeFields.Add(name);
            return true;
        }

        return false;
    }

    /// <summary>
    /// The field name Razor gives a tag helper of the type: <c>global::A.B.C</c> becomes <c>__A_B_C</c>. Null for any
    /// other type syntax (a generic or unqualified type).
    /// </summary>
    private static string? MangledTagHelperName(TypeSyntax type)
    {
        if (
            type is not QualifiedNameSyntax qualified
            || !qualified
                .DescendantNodesAndSelf()
                .All(node =>
                    node is QualifiedNameSyntax or AliasQualifiedNameSyntax or IdentifierNameSyntax
                )
        )
        {
            return null;
        }

        var text = string.Concat(type.DescendantTokens().Select(token => token.Text));
        return text.StartsWith("global::", StringComparison.Ordinal)
            ? "__" + text["global::".Length..].Replace('.', '_')
            : null;
    }

    private static bool IsAttributeValue(ExpressionSyntax value) =>
        IsStringLiteral(value)
        || value
            is ObjectCreationExpressionSyntax
            {
                Initializer: null,
                ArgumentList: { } arguments
            } creation
            && Same(creation.Type, HtmlStringType)
            && PlainArguments(arguments) is [var text]
            && IsStringLiteral(text);

    private static bool IsStringLiteral(ExpressionSyntax expression) =>
        expression.IsKind(SyntaxKind.StringLiteralExpression);

    private static bool IsNumericLiteral(ExpressionSyntax expression) =>
        expression.IsKind(SyntaxKind.NumericLiteralExpression);

    private static bool IsEnumValue(
        ExpressionSyntax expression,
        string type,
        params string[] names
    ) =>
        expression
            is MemberAccessExpressionSyntax
            {
                Name: IdentifierNameSyntax { Identifier.ValueText: var name }
            } member
        && member.IsKind(SyntaxKind.SimpleMemberAccessExpression)
        && names.Contains(name)
        && Same(member.Expression, type);

    private static bool IsStyle(ExpressionSyntax expression) =>
        IsEnumValue(expression, StyleType, "DoubleQuotes", "SingleQuotes", "NoQuotes", "Minimized");

    /// <summary>The argument expressions, or null if any argument is named or passed by reference.</summary>
    private static ExpressionSyntax[]? PlainArguments(BaseArgumentListSyntax arguments) =>
        arguments.Arguments.All(argument =>
            argument.NameColon is null && argument.RefKindKeyword.RawKind == 0
        )
            ? [.. arguments.Arguments.Select(argument => argument.Expression)]
            : null;

    private static bool IsName(ExpressionSyntax expression, string name) =>
        expression is IdentifierNameSyntax { Identifier.ValueText: var text } && text == name;

    private bool IsTagHelperField(ExpressionSyntax expression) =>
        expression is IdentifierNameSyntax { Identifier.ValueText: var text }
        && _tagHelperFields.Contains(text);

    private bool IsAttributeField(ExpressionSyntax expression) =>
        expression is IdentifierNameSyntax { Identifier.ValueText: var text }
        && _attributeFields.Contains(text);

    /// <summary>A name only generated tag helper code uses: user code that mentions it is rejected outside a unit's skeleton.</summary>
    private bool IsTagHelperName(string text) =>
        text.StartsWith("__tagHelper", StringComparison.Ordinal)
        || text.StartsWith("__backed__", StringComparison.Ordinal)
        || _tagHelperFields.Contains(text)
        || TagHelperMachinery.Contains(text);

    /// <summary>
    /// Finds every unit of the body and matches its skeleton. False (the view is rejected) if a Begin or End call is
    /// not part of a unit of the exact generated shape.
    /// </summary>
    private bool CollectUnits(BlockSyntax body)
    {
        foreach (var invocation in body.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (EmittedCode.IsTagHelperScopeCall(invocation, "Begin") && !CollectUnit(invocation))
            {
                return false;
            }
        }

        var ends = _units.Select(unit => unit.End).ToHashSet();
        return body.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Where(invocation => EmittedCode.IsTagHelperScopeCall(invocation, "End"))
            .All(invocation =>
                invocation.Parent?.Parent is StatementSyntax statement && ends.Contains(statement)
            );
    }

    /// <summary>
    /// Matches the unit opened by a Begin call: <c>__tagHelperExecutionContext = __tagHelperScopeManager.Begin("tag",
    /// TagMode.X, "id", async() =&gt; { ... });</c> as a statement of a block or switch section, then each following
    /// sibling against the known generated shapes up to the first End statement.
    /// </summary>
    private bool CollectUnit(InvocationExpressionSyntax begin)
    {
        if (
            begin.Parent
                is not AssignmentExpressionSyntax
                {
                    Left: var left,
                    Parent: ExpressionStatementSyntax statement
                } assignment
            || !assignment.IsKind(SyntaxKind.SimpleAssignmentExpression)
            || !IsName(left, ExecutionContext)
            || PlainArguments(begin.ArgumentList) is not [var tagName, var mode, var id, var lambda]
            || !IsStringLiteral(tagName)
            || !IsEnumValue(mode, TagModeType, "StartTagAndEndTag", "SelfClosing", "StartTagOnly")
            || !IsStringLiteral(id)
            || lambda
                is not ParenthesizedLambdaExpressionSyntax
                {
                    AsyncKeyword.RawKind: not 0,
                    ParameterList.Parameters.Count: 0,
                    Block: { } content,
                    ExpressionBody: null,
                    Modifiers.Count: 1,
                }
        )
        {
            return false;
        }

        var siblings = statement.Parent switch
        {
            BlockSyntax block => block.Statements,
            SwitchSectionSyntax section => section.Statements,
            _ => default,
        };
        var start = siblings.IndexOf(statement);
        var holes = new List<(ExpressionSyntax Hole, bool Written)>();
        var buffering = false;
        for (var i = start + 1; start >= 0 && i < siblings.Count; i++)
        {
            var sibling = siblings[i];
            if (Same(sibling, EndStatement))
            {
                if (buffering)
                {
                    return false;
                }

                _units.Add(
                    (
                        statement,
                        sibling,
                        content,
                        ((LiteralExpressionSyntax)tagName).Token.ValueText
                    )
                );
                _unitStarts.Add(statement);
                foreach (var (hole, written) in holes)
                {
                    _holes.Add(hole);
                    if (written)
                    {
                        _writtenHoles.Add(hole);
                    }
                }

                // The child content body and the holes are judged by the normal rules; everything else was matched.
                for (var j = start; j <= i; j++)
                {
                    if (j > start)
                    {
                        _unitInner.Add(siblings[j]);
                    }

                    var generated = siblings[j]
                        .DescendantNodesAndSelf(node => node != content && !_holes.Contains(node));
                    _skeleton.UnionWith(
                        generated.Where(node => node != content && !_holes.Contains(node))
                    );
                }

                return true;
            }

            if (!MatchUnitStatement(sibling, ref buffering, holes))
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a statement inside a unit has a known generated shape; records its holes. Inside an attribute value
    /// buffer (<c>BeginWriteTagHelperAttribute();</c> to <c>__tagHelperStringValueBuffer = EndWriteTagHelperAttribute();</c>)
    /// only <c>Write(hole)</c> and <c>WriteLiteral(hole)</c> may appear.
    /// </summary>
    private bool MatchUnitStatement(
        StatementSyntax statement,
        ref bool buffering,
        List<(ExpressionSyntax Hole, bool Written)> holes
    )
    {
        if (buffering)
        {
            if (Same(statement, EndBufferStatement))
            {
                buffering = false;
                return true;
            }

            if (
                statement
                    is ExpressionStatementSyntax
                    {
                        Expression: InvocationExpressionSyntax
                        {
                            Expression: IdentifierNameSyntax
                            {
                                Identifier.ValueText: "Write" or "WriteLiteral"
                            }
                        } write,
                    }
                && PlainArguments(write.ArgumentList) is [var value]
            )
            {
                holes.Add((value, true));
                return true;
            }

            return false;
        }

        if (Same(statement, BeginBufferStatement))
        {
            buffering = true;
            return true;
        }

        if (
            Same(statement, RunStatement)
            || Same(statement, ContentStatement)
            || Same(statement, WriteOutputStatement)
        )
        {
            return true;
        }

        if (statement is IfStatementSyntax @if)
        {
            return IsIndexerGuard(@if);
        }

        if (statement is not ExpressionStatementSyntax { Expression: var expression })
        {
            return false;
        }

        switch (expression)
        {
            case AssignmentExpressionSyntax { Left: var target, Right: var value } assignment
                when assignment.IsKind(SyntaxKind.SimpleAssignmentExpression):
                if (IsTagHelperField(target))
                {
                    // __N_T = CreateTagHelper<global::N.T>();
                    return value
                            is InvocationExpressionSyntax
                            {
                                Expression: GenericNameSyntax
                                {
                                    Identifier.ValueText: "CreateTagHelper",
                                    TypeArgumentList.Arguments: [var type]
                                },
                                ArgumentList.Arguments.Count: 0,
                            }
                        && MangledTagHelperName(type)
                            == ((IdentifierNameSyntax)target).Identifier.ValueText;
                }

                if (!IsTagHelperProperty(target))
                {
                    return false;
                }

                // __N_T.Prop = (string)__tagHelperAttribute_N.Value; / = __tagHelperStringValueBuffer; / = model
                // expression; or = <user expression> for a non-string property.
                if (!IsGeneratedPropertyValue(value))
                {
                    holes.Add((value, false));
                }

                return true;

            case InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax
                {
                    Expression: var receiver,
                    Name: IdentifierNameSyntax { Identifier.ValueText: var method }
                }
            } call when IsName(receiver, ExecutionContext):
                return (method, PlainArguments(call.ArgumentList)) switch
                {
                    ("Add", [var field]) => IsTagHelperField(field),
                    ("AddTagHelperAttribute", [var attribute]) => IsAttributeField(attribute),
                    ("AddTagHelperAttribute", [var name, var property, var style]) =>
                        IsStringLiteral(name) && IsTagHelperProperty(property) && IsStyle(style),
                    ("AddHtmlAttribute", [var attribute]) => IsAttributeField(attribute),
                    ("AddHtmlAttribute", [var name, var raw, var style]) => IsStringLiteral(name)
                        && raw
                            is InvocationExpressionSyntax
                            {
                                Expression: MemberAccessExpressionSyntax
                                {
                                    Expression: IdentifierNameSyntax
                                    {
                                        Identifier.ValueText: "Html"
                                    },
                                    Name: IdentifierNameSyntax { Identifier.ValueText: "Raw" }
                                },
                            } rawCall
                        && PlainArguments(rawCall.ArgumentList) is [var buffer]
                        && IsName(buffer, StringValueBuffer)
                        && IsStyle(style),
                    _ => false,
                };

            case InvocationExpressionSyntax
            {
                Expression: IdentifierNameSyntax { Identifier.ValueText: var method }
            } call:
                switch (method, PlainArguments(call.ArgumentList))
                {
                    case (
                        "BeginAddHtmlAttributeValues",
                        [var context, var name, var count, var style]
                    ):
                        return IsName(context, ExecutionContext)
                            && IsStringLiteral(name)
                            && IsNumericLiteral(count)
                            && IsStyle(style);
                    case (
                        "AddHtmlAttributeValue",
                        [
                            var prefix,
                            var prefixOffset,
                            var value,
                            var valueOffset,
                            var valueLength,
                            var isLiteral,
                        ]
                    ):
                        if (
                            !IsStringLiteral(prefix)
                            || !IsNumericLiteral(prefixOffset)
                            || !IsNumericLiteral(valueOffset)
                            || !IsNumericLiteral(valueLength)
                            || !isLiteral.IsKind(SyntaxKind.TrueLiteralExpression)
                                && !isLiteral.IsKind(SyntaxKind.FalseLiteralExpression)
                        )
                        {
                            return false;
                        }

                        holes.Add((value, true));
                        return true;
                    case ("EndAddHtmlAttributeValues", [var context]):
                        return IsName(context, ExecutionContext);
                    default:
                        return false;
                }

            default:
                return false;
        }
    }

    /// <summary>A tag helper property <c>__N_T.Prop</c> or a dictionary entry <c>__N_T.Prop["key"]</c>.</summary>
    private bool IsTagHelperProperty(ExpressionSyntax expression) =>
        expression switch
        {
            MemberAccessExpressionSyntax { Name: IdentifierNameSyntax } member => member.IsKind(
                SyntaxKind.SimpleMemberAccessExpression
            ) && IsTagHelperField(member.Expression),
            ElementAccessExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax { Name: IdentifierNameSyntax } member,
                ArgumentList: var arguments
            } => member.IsKind(SyntaxKind.SimpleMemberAccessExpression)
                && IsTagHelperField(member.Expression)
                && PlainArguments(arguments) is [var key]
                && IsStringLiteral(key),
            _ => false,
        };

    /// <summary>
    /// A generated tag helper property value: <c>(string)__tagHelperAttribute_N.Value</c>, <c>__tagHelperStringValueBuffer</c>
    /// or <c>ModelExpressionProvider.CreateModelExpression(ViewData, __model =&gt; __model.Chain)</c> with a pure chain.
    /// </summary>
    private bool IsGeneratedPropertyValue(ExpressionSyntax value) =>
        value switch
        {
            CastExpressionSyntax
            {
                Type: PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.StringKeyword },
                Expression: MemberAccessExpressionSyntax member
            } => member.IsKind(SyntaxKind.SimpleMemberAccessExpression)
                && IsAttributeField(member.Expression)
                && member.Name.Identifier.ValueText == "Value",
            IdentifierNameSyntax => IsName(value, StringValueBuffer),
            InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax
                {
                    Expression: IdentifierNameSyntax
                    {
                        Identifier.ValueText: "ModelExpressionProvider"
                    },
                    Name: IdentifierNameSyntax { Identifier.ValueText: "CreateModelExpression" },
                },
            } call => PlainArguments(call.ArgumentList)
                is [var viewData, SimpleLambdaExpressionSyntax lambda]
                && IsName(viewData, "ViewData")
                && IsPureModelLambda(lambda),
            _ => false,
        };

    /// <summary>
    /// <c>__model =&gt; __model.A[0].B</c>: a member and element access chain (in parentheses or not) on the parameter, or on
    /// the view's <c>Model</c> property (<c>asp-for="@Model.A"</c> compiles to <c>__model =&gt; Model.A</c>; see
    /// <see cref="IsModelProperty"/>), whose indexes are literals or locals in scope (a local cannot be a method group). It
    /// reads only; anything else is rejected. The bare parameter is not a model expression Razor generates; bare
    /// <c>Model</c> is (<c>asp-for="@Model"</c>).
    /// </summary>
    private static bool IsPureModelLambda(SimpleLambdaExpressionSyntax lambda)
    {
        if (
            lambda
            is not {
                Parameter.Identifier.ValueText: "__model",
                AsyncKeyword.RawKind: 0,
                Modifiers.Count: 0,
                Body: ExpressionSyntax body
            }
        )
        {
            return false;
        }

        var current = body;
        while (true)
        {
            switch (current)
            {
                case IdentifierNameSyntax { Identifier.ValueText: "__model" }:
                    return current != body;
                case IdentifierNameSyntax model when IsModelProperty(model):
                    return true;
                case ParenthesizedExpressionSyntax parenthesized:
                    current = parenthesized.Expression;
                    break;
                case MemberAccessExpressionSyntax
                {
                    Name: IdentifierNameSyntax { Identifier.ValueText: var name }
                } member
                    when member.IsKind(SyntaxKind.SimpleMemberAccessExpression)
                        && IsPureMemberName(name):
                    current = member.Expression;
                    break;
                case ElementAccessExpressionSyntax access
                    when PlainArguments(access.ArgumentList) is { Length: > 0 } indexes
                        && indexes.All(index =>
                            index is LiteralExpressionSyntax
                            || index is IdentifierNameSyntax local
                                && IsLocalInScope(local)
                                && IsPureMemberName(local.Identifier.ValueText)
                        ):
                    current = access.Expression;
                    break;
                default:
                    return false;
            }
        }
    }

    /// <summary>
    /// <c>if (__N_T.Prop == null) { throw new InvalidOperationException(InvalidTagHelperIndexerAssignment("a", "T", "Prop")); }</c>
    /// before the first dictionary entry assignment. The throw ends the request; the unit is unknown output anyway.
    /// </summary>
    private bool IsIndexerGuard(IfStatementSyntax @if) =>
        @if
            is {
                Else: null,
                Condition: BinaryExpressionSyntax
                {
                    Left: MemberAccessExpressionSyntax property,
                    Right: LiteralExpressionSyntax nullLiteral
                } condition,
                Statement: BlockSyntax
                {
                    Statements: [
                        ThrowStatementSyntax
                        {
                            Expression: ObjectCreationExpressionSyntax
                            {
                                Type: IdentifierNameSyntax
                                {
                                    Identifier.ValueText: "InvalidOperationException"
                                },
                                Initializer: null,
                                ArgumentList: { } arguments,
                            },
                        },
                    ],
                },
            }
        && condition.IsKind(SyntaxKind.EqualsExpression)
        && nullLiteral.IsKind(SyntaxKind.NullLiteralExpression)
        && IsTagHelperProperty(property)
        && PlainArguments(arguments)
            is [
                InvocationExpressionSyntax
                {
                    Expression: IdentifierNameSyntax
                    {
                        Identifier.ValueText: "InvalidTagHelperIndexerAssignment"
                    }
                } message,
            ]
        && PlainArguments(message.ArgumentList) is [var a, var b, var c]
        && IsStringLiteral(a)
        && IsStringLiteral(b)
        && IsStringLiteral(c);

    /// <summary>
    /// The hole rules, on top of the normal rules: a user expression inside a unit runs in place, where the output is
    /// already unknown, but must not keep or redirect the writer. So no <c>this</c>/<c>base</c>, no compiler <c>__</c>
    /// name or tag helper machinery, and every bare name used as a value is a local in scope or the <c>Model</c> property
    /// (not a possible method group the tag helper could keep and call later, see <see cref="IsModelProperty"/>), unless
    /// it is the whole value of a written hole.
    /// </summary>
    private bool AdmitsHole(ExpressionSyntax hole) =>
        hole.DescendantNodesAndSelf()
            .All(node =>
                node switch
                {
                    ThisExpressionSyntax or BaseExpressionSyntax => false,
                    SimpleNameSyntax { Identifier.ValueText: var text }
                        when text.StartsWith("__", StringComparison.Ordinal)
                            || TagHelperMachinery.Contains(text) => false,
                    SimpleNameSyntax name when IsValueUse(name) => IsLocalInScope(name)
                        || IsModelProperty(name)
                        || name == hole && _writtenHoles.Contains(hole),
                    _ => true,
                }
            );

    /// <summary>Whether the node heads a member chain that is the whole value of a written hole.</summary>
    private bool IsWrittenInUnit(SyntaxNode node)
    {
        var current = node;
        while (current.Parent is { } parent && IsChainStep(parent, current))
        {
            current = parent;
        }

        return current is ExpressionSyntax expression && _writtenHoles.Contains(expression);
    }

    /// <summary>
    /// The linear text scan matches every path through a unit only if the child content body (a region: it may run any
    /// number of times, or never) runs to its end - a return or throw in it would leave the element's content cut where
    /// the scan does not look - and one of these holds:
    /// <list type="bullet">
    /// <item>the normaliser is in plain text at the unit's first token and right after its last one, and the content body
    /// holds no markup or starts and ends in plain text (like any other region);</item>
    /// <item>the content is opaque (<see cref="HasOpaqueContent"/>) and the normaliser is in plain text at both ends of
    /// the unit (the content of a raw element such as an inline <c>&lt;script&gt;</c> or <c>&lt;textarea&gt;</c>, or
    /// of an <c>&lt;option&gt;</c> without <c>value</c>, which the normaliser keeps exactly) or inside a raw element at
    /// both ends (a unit inside <c>&lt;pre&gt;</c>);</item>
    /// <item>the normaliser is in plain text at both ends of the unit and the content is raw text
    /// (<see cref="HasRawTextContent"/>): the content of a <c>script</c>, <c>style</c>, <c>xmp</c> or <c>textarea</c>
    /// element that may hold a '&lt;', but nothing that can leave the element's raw text state.</item>
    /// </list>
    /// </summary>
    private bool UnitsMatchTheTextScan() =>
        _units.All(unit =>
        {
            var first = unit.Begin.GetFirstToken();
            var after = unit.End.GetLastToken().GetNextToken();
            // HTML never ends a plaintext element, so nothing after its start tag is plain text.
            if (
                HasJump(unit.Content, loop: true)
                || unit.TagName.Equals("plaintext", StringComparison.OrdinalIgnoreCase)
            )
            {
                return false;
            }

            if (PlainTextAt(first) && PlainTextAt(after) && StartsAndEndsInPlainText(unit.Content))
            {
                return true;
            }

            return HasOpaqueContent(unit.Content, unit.TagName)
                    && (PlainTextAt(first) && PlainTextAt(after) || RawAt(first) && RawAt(after))
                || PlainTextAt(first)
                    && PlainTextAt(after)
                    && HasRawTextContent(unit.Content, unit.TagName);
        });

    /// <summary>
    /// Whether the content of a <c>script</c> (script data), <c>style</c> or <c>xmp</c> (RAWTEXT) or <c>textarea</c>
    /// (RCDATA) element, whose start tag the tag helper writes in plain text, cannot leave that raw text state. There the
    /// HTML tokenizer leaves the state only through "&lt;/" (an end tag) or, in a script, "&lt;!" (an escape, after which
    /// a "&lt;script" can hide the end tag). So the content body must hold only markup and written values
    /// (<c>Write(x)</c>; HTML encoding never yields a '&lt;', and like every written value it is assumed not to change
    /// the tokenizer's state): no nested unit, no attribute written by code (its literal parts are not markup chunks),
    /// no other code. No markup chunk holds "&lt;/" or "&lt;!" or ends with '&lt;' (the tokenizer would then wait for
    /// the next character, which a written value, even an encoded one, or the next run of the content could supply), or
    /// starts with '/' or '!' (a written value before it, such as <c>@Html.Raw("&lt;")</c>, would complete the "&lt;/").
    /// The content then runs any number of times without
    /// leaving the raw text state, the tag helper's end tag ends the element, and the normaliser, which keeps the
    /// element's text exactly, is in the same state after the unit as before it.
    /// </summary>
    private bool HasRawTextContent(BlockSyntax content, string tagName) =>
        tagName.ToLowerInvariant() is "script" or "style" or "xmp" or "textarea"
        && content.Statements.All(statement =>
            IsMarkup(statement)
                ? _markup[statement.SpanStart].Text is var text
                    && !text.Contains("</", StringComparison.Ordinal)
                    && !text.Contains("<!", StringComparison.Ordinal)
                    && !text.EndsWith('<')
                    && !text.StartsWith('/')
                    && !text.StartsWith('!')
                : statement
                    is ExpressionStatementSyntax
                    {
                        Expression: InvocationExpressionSyntax
                        {
                            Expression: IdentifierNameSyntax { Identifier.ValueText: "Write" },
                            ArgumentList.Arguments: [{ RefKindKeyword.RawKind: 0, NameColon: null }]
                        },
                    }
        );

    /// <summary>
    /// <c>Html.GetEnumSelectList&lt;T&gt;()</c> or <c>Html.GetEnumSelectList(typeof(T))</c>, in parentheses or not, as the
    /// whole value of a non-string tag helper property (<c>asp-items</c>), with <paramref name="node"/> its <c>Html</c>.
    /// The call runs in place inside the unit, where the output is already unknown (code in a written expression writes
    /// only in place), and what the tag helper keeps is the framework's list of <c>SelectListItem</c> values, data that
    /// cannot write. Only when <c>Html</c> is the framework helper Razor injects
    /// (<paramref name="frameworkHtml"/>, see <see cref="IsFrameworkHtml"/>).
    /// </summary>
    private bool IsEnumSelectListReceiver(SyntaxNode node, bool frameworkHtml)
    {
        if (
            !frameworkHtml
            || node is not IdentifierNameSyntax { Identifier.ValueText: "Html" } html
            || html.Parent
                is not MemberAccessExpressionSyntax
                {
                    Parent: InvocationExpressionSyntax call
                } member
            || !member.IsKind(SyntaxKind.SimpleMemberAccessExpression)
            || member.Expression != html
        )
        {
            return false;
        }

        var shape = (member.Name, PlainArguments(call.ArgumentList)) switch
        {
            (
                GenericNameSyntax
                {
                    Identifier.ValueText: "GetEnumSelectList",
                    TypeArgumentList.Arguments.Count: 1
                },
                []
            ) => true,
            (
                IdentifierNameSyntax { Identifier.ValueText: "GetEnumSelectList" },
                [TypeOfExpressionSyntax]
            ) => true,
            _ => false,
        };
        SyntaxNode whole = call;
        while (whole.Parent is ParenthesizedExpressionSyntax parenthesized)
        {
            whole = parenthesized;
        }

        return shape
            && whole is ExpressionSyntax value
            && _holes.Contains(value)
            && !_writtenHoles.Contains(value);
    }

    /// <summary>
    /// Whether the class's <c>Html</c> is the framework helper: the <c>@inject</c> property Razor generates, of type
    /// <c>IHtmlHelper&lt;T&gt;</c> (an <c>@inject X Html</c> in the view or a <c>_ViewImports</c> replaces its type).
    /// With the base class fixed and no user members, no other <c>Html</c> member exists.
    /// </summary>
    private static bool IsFrameworkHtml(TypeDeclarationSyntax type) =>
        type
            .Members.OfType<PropertyDeclarationSyntax>()
            .Where(property => property.Identifier.ValueText == "Html")
            .ToList()
            is [var html]
        && IsInjected(html)
        && string.Concat(html.Type.DescendantTokens().Select(token => token.Text))
            .StartsWith(
                "global::Microsoft.AspNetCore.Mvc.Rendering.IHtmlHelper<",
                StringComparison.Ordinal
            );

    /// <summary>
    /// Whether no markup in the content body (nested units included) holds a '&lt;', and the element is not a
    /// <c>plaintext</c>, whose end tag does not end it in HTML. Such markup never changes the HTML tokenizer's state, in
    /// plain text, in a <c>pre</c>, or in the text of a <c>script</c>, <c>style</c> or <c>textarea</c> (only a '&lt;' can
    /// start a tag, a comment or an end tag there), nor the normaliser's (in plain text only '&lt;' leaves it, and inside
    /// a raw element text is not read at all). So whether the content runs once, several times or never, both are in the
    /// same state after the element's end tag as before its start tag: the state the linear scan records. Like every
    /// written expression, a written value in the content (<c>@x</c>) is assumed not to change the tokenizer's state,
    /// and the tag helper to write a start tag and the matching end tag, or nothing. Regions inside the content
    /// (branches, loops) still have to start and end in plain text.
    /// </summary>
    private bool HasOpaqueContent(BlockSyntax content, string tagName) =>
        !tagName.Equals("plaintext", StringComparison.OrdinalIgnoreCase)
        && content
            .DescendantNodes()
            .OfType<ExpressionStatementSyntax>()
            .Where(IsMarkup)
            .All(statement => !_markup[statement.SpanStart].Text.Contains('<'));

    [GeneratedRegex(@"\A__tagHelperAttribute_[0-9]+\z")]
    private static partial Regex AttributeFieldName();
}
