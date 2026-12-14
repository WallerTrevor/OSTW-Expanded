#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;

namespace Deltin.Deltinteger.Ui;

/// <summary>
/// Turns a script's syntax tree into plain objects for the editor. Every node carries its range as
/// [startLine, startCharacter, endLine, endCharacter] (counted from 0), so the editor can show a node and replace
/// exactly its text when the user edits it. Short keys keep the JSON small: k = kind, r = range, e = expression,
/// cm = the # comment above a statement (Overwatch shows it as the action's comment).
/// </summary>
class UiSyntax
{
    // Deeper nodes are sent as { k: "deep" } and shown as code.
    const int MaxDepth = 60;
    // Bigger array literals (map data, node tables) are sent as a count only.
    const int MaxArrayValues = 64;
    // Longest text sent for a summary (default values, macro bodies).
    const int MaxSummaryLength = 240;

    readonly string[] lines;

    UiSyntax(string text) => lines = text.Split('\n');

    public static object Export(string text)
    {
        var document = new Document(new Uri("inmemory://ostw-ui/script.ostw"), text);
        var parse = document.ParseResult;
        var exporter = new UiSyntax(text);
        var items = new List<object?>();

        if (parse is not null)
            foreach (var rootItem in parse.Syntax.RootItems)
                rootItem.Match(
                    import => items.Add(exporter.ExportImport(import)),
                    rule => items.Add(exporter.ExportRule(rule)),
                    classContext => items.Add(exporter.ExportClass(classContext)),
                    enumContext => items.Add(exporter.ExportEnum(enumContext)),
                    declaration => items.Add(exporter.ExportDeclaration(declaration)),
                    variables => items.Add(new { k = "vanillaVariables", r = R(variables.Range) }),
                    vanillaRule => items.Add(exporter.ExportVanillaRule(vanillaRule)),
                    typeAlias => items.Add(new { k = "typeAlias", r = R(typeAlias.Range), name = typeAlias.NewTypeName?.Text, type = exporter.TypeText(typeAlias.OtherType) }),
                    vanillaSettings => items.Add(new { k = "vanillaSettings", r = R(Span(vanillaSettings.Opener?.Range, vanillaSettings.Settings?.Range)) }),
                    eventContext => items.Add(exporter.ExportEvent(eventContext)),
                    listener => items.Add(exporter.ExportListener(listener)),
                    sequence => items.Add(exporter.ExportSequence(sequence)),
                    machine => items.Add(exporter.ExportMachine(machine)),
                    interfaceContext => items.Add(exporter.ExportInterface(interfaceContext)));

        var errors = parse?.ParserErrors.Select(error => new { message = error.Message(), r = R(error.Range) }).ToArray();

        // Namespaces (Parse/Namespaces.cs): the one each item is written in (by its place in items), the file's
        // namespaces and its usings.
        var itemNs = parse?.Syntax.RootItems.Select(item => item.Namespace?.FullNameText).ToArray();
        var namespaces = parse?.Syntax.Namespaces.Select(syntax => new
        {
            name = syntax.FullNameText,
            r = R(syntax.Range),
            keywordR = R(syntax.Keyword?.Range),
            nameR = R(Span(syntax.Name.FirstOrDefault()?.Range, syntax.Name.LastOrDefault()?.Range)),
            fileScoped = syntax.FileScoped ? true : (bool?)null,
            openR = R(syntax.Open?.Range),
            closeR = R(syntax.Close?.Range),
            doc = syntax.MetaComment?.GetContents()
        }).ToArray();
        var usings = parse?.Syntax.Usings.Select(syntax => new
        {
            name = syntax.NameText,
            r = R(syntax.Range),
            nameR = R(Span(syntax.Name.FirstOrDefault()?.Range, syntax.Name.LastOrDefault()?.Range)),
            inside = syntax.Inside is null ? (bool?)null : true
        }).ToArray();
        return new { items, errors, itemNs, namespaces, usings };
    }

    // ~ Root items ~

    object ExportImport(Import import) => new
    {
        k = "import",
        r = R(import.File?.Range),
        file = import.File?.Text,
        alias = import.Identifier?.Text
    };

    object ExportRule(RuleContext rule) => new
    {
        k = "rule",
        r = R(rule.Range),
        name = rule.NameToken is null ? null : rule.Name,
        nameR = R(rule.NameToken?.Range),
        ruleR = R(rule.RuleToken?.Range),
        disabledR = R(rule.Disabled?.Range),
        order = rule.Order?.Value,
        orderR = R(rule.Order?.Range),
        settings = rule.Settings?.Select(setting => new
        {
            r = R(setting.Range),
            name = setting.Setting?.Text,
            nameR = R(setting.Setting?.Range),
            value = setting.Value?.Text,
            valueR = R(setting.Value?.Range)
        }).ToArray(),
        conditions = rule.Conditions?.Select(ExportCondition).ToArray(),
        body = ExportStatement(rule.Statement, 0)
    };

    object ExportCondition(IfCondition condition)
    {
        var first = condition.Disabled ?? condition.If;
        var last = condition.RightParen?.Range ?? condition.Expression?.Range ?? first?.Range;
        return new
        {
            r = R(Span(first?.Range, last)),
            disabledR = R(condition.Disabled?.Range),
            e = ExportExpression(condition.Expression, 0),
            cm = condition.Comment?.GetContents(),
            cmR = R(condition.Comment?.Range)
        };
    }

    object ExportClass(ClassContext classContext) => new
    {
        k = "class",
        r = R(classContext.Range),
        kind = classContext.DeclaringToken?.Text,
        single = classContext.Single is null ? (bool?)null : true,
        // 'abstract' or 'sealed' before 'class', with where it is written so the editor can change it (ClassModifiers.cs).
        modifier = (classContext.Abstract ?? classContext.Sealed)?.Text,
        modifierR = R((classContext.Abstract ?? classContext.Sealed)?.Range),
        keywordR = R(classContext.DeclaringToken?.Range),
        name = classContext.Identifier?.Text,
        nameR = R(classContext.Identifier?.Range),
        generics = classContext.Generics?.Select(generic => generic.Identifier?.Text).ToArray(),
        inherits = classContext.Inheriting?.Select(TypeText).ToArray(),
        // The ':' and where each type after it is written, so the editor can add and remove the interfaces it implements.
        inheritR = R(classContext.InheritToken?.Range),
        inheritsR = classContext.Inheriting?.Select(type => R(type.Range)).ToArray(),
        members = classContext.Declarations.Select(ExportDeclaration).ToArray(),
        constructors = classContext.Constructors.Select(constructor => new
        {
            // The whole constructor, from its first attribute ("public") to the end of its block.
            r = R(Span((constructor.Attributes?.AllAttributes.FirstOrDefault() ?? constructor.ConstructorToken)?.Range, constructor.Block?.Range)),
            // The word "constructor", where the compiler places the constructor.
            keyR = R(constructor.ConstructorToken?.Range),
            @params = constructor.Parameters?.Select(ExportParameter).ToArray(),
            attrs = Attributes(constructor.Attributes),
            accessR = R(AccessToken(constructor.Attributes)?.Range),
            subroutine = constructor.SubroutineName is null ? null : Extras.RemoveQuotes(constructor.SubroutineName.Text),
            body = ExportStatement(constructor.Block, 0),
            // Its '#' comment, shown on its page and deleted with it.
            doc = constructor.Doc?.GetContents(),
            cmR = R(constructor.Doc?.Range)
        }).ToArray(),
        // Its destructor (Destructors.cs), which delete runs: the first, as a class has one (the compiler says so).
        destructor = classContext.Destructors.Select(destructor => new
        {
            // The whole destructor, from the word "destructor" to the end of its block.
            r = R(Span((destructor.Attributes?.AllAttributes.FirstOrDefault() ?? destructor.DestructorToken)?.Range, destructor.Block?.Range)),
            keyR = R(destructor.DestructorToken?.Range),
            subroutine = destructor.SubroutineName is null ? null : Extras.RemoveQuotes(destructor.SubroutineName.Text),
            body = ExportStatement(destructor.Block, 0),
            // Its '#' comment, shown on its page and deleted with it.
            doc = destructor.Doc?.GetContents(),
            cmR = R(destructor.Doc?.Range)
        }).FirstOrDefault(),
        doc = classContext.Doc?.GetContents(),
        // A record: its values are the members with recordField, made from what its parentheses hold.
        record = classContext.Record is null ? null : new
        {
            keywordR = R(classContext.Record.Keyword?.Range),
            openR = R(classContext.Record.OpenParen?.Range),
            closeR = R(classContext.Record.CloseParen?.Range)
        }
    };

    object ExportEnum(EnumContext enumContext) => new
    {
        k = "enum",
        r = R(enumContext.Range),
        name = enumContext.Identifier?.Text,
        nameR = R(enumContext.Identifier?.Range),
        single = enumContext.Single is null ? (bool?)null : true,
        generics = enumContext.Generics?.Count > 0 ? enumContext.Generics.Select(generic => generic.Identifier?.Text).ToArray() : null,
        values = enumContext.Values?.Select(value => new
        {
            // The whole choice: its # comment, name, carried types and value.
            r = R(value.Range),
            name = value.Identifier?.Text,
            nameR = R(value.Identifier?.Range),
            value = value.Value is null ? null : Summary(value.Value.Range),
            valueR = R(value.Value?.Range),
            // "Hit(Number, Player)": the types of the values the choice carries.
            holds = value.ValueType?.Items.Select(TypeText).ToArray(),
            doc = value.Doc?.GetContents()
        }).ToArray(),
        doc = enumContext.Doc?.GetContents()
    };

    /// <summary>An event: "event ZombieKilled(Player killer, Vector position);", maybe with a subroutine name.</summary>
    object ExportEvent(EventContext eventContext) => new
    {
        k = "event",
        // The whole event, from its # comment to its ';'.
        r = R(eventContext.Range),
        name = eventContext.Identifier?.Text,
        nameR = R(eventContext.Identifier?.Range),
        @params = eventContext.Parameters?.Select(ExportParameter).ToArray(),
        // Where the parameters are written, between the brackets (empty when there are none).
        paramsR = R(eventContext.Parameters?.Count > 0 ? Span(eventContext.Parameters[0].Range, eventContext.Parameters[^1].Range) : null),
        subroutine = eventContext.Subroutine?.Name is null ? null : Extras.RemoveQuotes(eventContext.Subroutine.Name.Text),
        subroutineR = R(eventContext.Subroutine?.Name?.Range),
        playervar = eventContext.PlayerVar is null ? (bool?)null : true,
        doc = eventContext.MetaComment?.GetContents(),
        cmR = R(eventContext.MetaComment?.Range)
    };

    /// <summary>A sequence: "playervar sequence Burn(Number damage) { ... }", actions that run over time once started.</summary>
    object ExportSequence(SequenceContext sequence) => new
    {
        k = "sequence",
        // The whole sequence, from its # comment to the end of its block.
        r = R(sequence.Range),
        name = sequence.Identifier?.Text,
        nameR = R(sequence.Identifier?.Range),
        @params = sequence.Parameters?.Select(ExportParameter).ToArray(),
        // From the first parameter to the last, to replace them all.
        paramsR = R(sequence.Parameters?.Count > 0 ? Span(sequence.Parameters[0].Range, sequence.Parameters[^1].Range) : null),
        // One runs for each player (playervar), or one for the whole game.
        playervar = sequence.PlayerVar is null ? (bool?)null : true,
        // The "playervar" or "globalvar" written before "sequence", and the word "sequence".
        scopeR = R((sequence.PlayerVar ?? sequence.GlobalVar)?.Range),
        sequenceR = R(sequence.SequenceToken?.Range),
        doc = sequence.MetaComment?.GetContents(),
        cmR = R(sequence.MetaComment?.Range),
        body = ExportStatement(sequence.Block, 0)
    };

    /// <summary>A machine: "playervar machine Brain { state Idle { ... } state Chase { ... } exit { ... } }", in one state
    /// at a time, running that state's actions.</summary>
    object ExportMachine(MachineContext machine) => new
    {
        k = "machine",
        // The whole machine, from its # comment to its closing brace.
        r = R(machine.Range),
        name = machine.Identifier?.Text,
        nameR = R(machine.Identifier?.Range),
        // One for each player (playervar), or one for the whole game.
        playervar = machine.PlayerVar is null ? (bool?)null : true,
        // The "playervar" or "globalvar" written before "machine", and the word "machine".
        scopeR = R((machine.PlayerVar ?? machine.GlobalVar)?.Range),
        machineR = R(machine.MachineToken?.Range),
        doc = machine.MetaComment?.GetContents(),
        cmR = R(machine.MetaComment?.Range),
        states = machine.States.Select(ExportMachineState).ToArray()
    };

    /// <summary>A machine's state: "state Chase { ... }", then its exit actions if it has some: "exit { ... }".</summary>
    object ExportMachineState(MachineStateContext state) => new
    {
        k = "machineState",
        // From its # comment to the end of its exit actions (or of its own actions).
        r = R(state.Range),
        name = state.Identifier?.Text,
        nameR = R(state.Identifier?.Range),
        stateR = R(state.StateToken?.Range),
        doc = state.MetaComment?.GetContents(),
        cmR = R(state.MetaComment?.Range),
        body = ExportStatement(state.Block, 0),
        // The word "exit" and its actions, when it has some.
        exitR = R(state.ExitToken?.Range),
        exitBody = state.ExitBlock is null ? null : ExportStatement(state.ExitBlock, 0)
    };

    /// <summary>An interface: "interface Damageable : Named { void TakeDamage(Number amount); }", methods that every class
    /// implementing it has, so code can call them on an object of any of those classes.</summary>
    object ExportInterface(InterfaceContext context) => new
    {
        k = "interface",
        // The whole interface, from its # comment to its closing brace.
        r = R(context.Range),
        name = context.Identifier?.Text,
        nameR = R(context.Identifier?.Range),
        interfaceR = R(context.InterfaceToken?.Range),
        // The interfaces it includes, as written after ':', the ':' and where each is written.
        inherits = context.Inheriting is null || context.Inheriting.Count == 0 ? null : context.Inheriting.Select(TypeText).ToArray(),
        inheritR = R(context.InheritToken?.Range),
        inheritsR = context.Inheriting is null || context.Inheriting.Count == 0 ? null : context.Inheriting.Select(type => R(type.Range)).ToArray(),
        doc = context.MetaComment?.GetContents(),
        cmR = R(context.MetaComment?.Range),
        methods = context.Methods?.Select(ExportInterfaceMethod).ToArray()
    };

    /// <summary>A method of an interface: "Number Health();", maybe with a subroutine name. It has no body.</summary>
    object ExportInterfaceMethod(InterfaceMethodContext method) => new
    {
        k = "interfaceMethod",
        // From its # comment to its ';'.
        r = R(method.Range),
        name = method.Identifier?.Text,
        nameR = R(method.Identifier?.Range),
        ret = TypeText(method.Type),
        retR = R(method.Type?.Range),
        @params = method.Parameters?.Select(ExportParameter).ToArray(),
        // From the first parameter to the last, to replace them all.
        paramsR = R(method.Parameters?.Count > 0 ? Span(method.Parameters[0].Range, method.Parameters[^1].Range) : null),
        subroutine = method.Subroutine?.Name is null ? null : Extras.RemoveQuotes(method.Subroutine.Name.Text),
        subroutineR = R(method.Subroutine?.Name?.Range),
        playervar = method.PlayerVar is null ? (bool?)null : true,
        doc = method.MetaComment?.GetContents(),
        cmR = R(method.MetaComment?.Range)
    };

    /// <summary>A listener: "on ZombieKilled { ... }", run each time its event is fired.</summary>
    object ExportListener(ListenerContext listener) => new
    {
        k = "listener",
        r = R(listener.Range),
        // The event it listens to.
        name = listener.EventName?.Text,
        nameR = R(listener.EventName?.Range),
        onR = R(listener.OnToken?.Range),
        doc = listener.MetaComment?.GetContents(),
        cmR = R(listener.MetaComment?.Range),
        body = ExportStatement(listener.Block, 0)
    };

    object ExportVanillaRule(VanillaRule vanillaRule)
    {
        var first = vanillaRule.Disabled ?? vanillaRule.Keyword ?? vanillaRule.Name;
        var last = vanillaRule.End?.Range ?? vanillaRule.Content?.LastOrDefault()?.Range ?? first?.Range;
        return new
        {
            k = "vanillaRule",
            r = R(Span(first?.Range, last)),
            name = vanillaRule.Name?.Text,
            disabled = vanillaRule.Disabled is null ? (bool?)null : true
        };
    }

    object ExportDeclaration(IDeclaration declaration) => declaration switch
    {
        VariableDeclaration variable => new
        {
            k = "var",
            r = R(variable.Range),
            name = variable.Identifier?.Text,
            nameR = R(variable.Identifier?.Range),
            type = TypeText(variable.Type),
            // Where the type is written, so the editor can change it (a struct's fields).
            typeR = R(variable.Type?.Range),
            scope = variable.Attributes?.GlobalVar is not null ? "global" : variable.Attributes?.PlayerVar is not null ? "player" : null,
            id = variable.ID?.Text,
            extended = variable.Extended is null ? (bool?)null : true,
            macro = variable.MacroSymbol is null ? (bool?)null : true,
            attrs = Attributes(variable.Attributes),
            attrsR = AttributeRanges(variable.Attributes),
            accessR = R(AccessToken(variable.Attributes)?.Range),
            value = ExportExpression(variable.InitialValue, 0),
            valueR = R(variable.InitialValue?.Range),
            cm = variable.Comment?.GetContents(),
            cmR = R(variable.Comment?.Range),
            recordField = variable.RecordField ? true : (bool?)null,
            // Its tags (@Setting, @Hud, @Inspect): the editor reads each one's text from the source.
            tags = variable.Tags.Count == 0 ? null : variable.Tags.Select(tag => new { name = tag.Name?.Text, r = R(tag.Range) }).ToArray(),
            // A property: value is its get's. Its set runs when it is assigned, with value (the new value) as a local.
            property = variable.Property is null ? null : new
            {
                getR = R(variable.Property.Get?.Range),
                setR = R(variable.Property.Set?.Range),
                setAccess = AccessToken(variable.Property.SetAttributes)?.Text,
                setAccessR = R(AccessToken(variable.Property.SetAttributes)?.Range),
                subroutine = variable.Property.Setter?.Subroutine?.Name is null ? null : Extras.RemoveQuotes(variable.Property.Setter.Subroutine.Name.Text),
                setBody = variable.Property.SetBlock is null ? null : ExportStatement(variable.Property.SetBlock, 0)
            }
        },
        FunctionContext function => new
        {
            k = "function",
            r = R(function.Range),
            name = function.Identifier?.Text,
            nameR = R(function.Identifier?.Range),
            ret = TypeText(function.Type),
            typeArgs = function.TypeArguments?.Select(typeArg => typeArg.Identifier?.Text).ToArray(),
            @params = function.Parameters?.Select(ExportParameter).ToArray(),
            attrs = Attributes(function.Attributes),
            attrsR = AttributeRanges(function.Attributes),
            accessR = R(AccessToken(function.Attributes)?.Range),
            macro = function.Colon is null && function.MacroValue is null ? (bool?)null : true,
            macroValue = function.MacroValue is null ? null : Summary(function.MacroValue.Range),
            // Where its value is written, so the editor can change it.
            macroValueR = R(function.MacroValue?.Range),
            // An operator of a struct (OperatorOverloads.cs): name is the operator, "+"; the word 'operator' is at operatorR.
            @operator = function.OperatorWord is null ? (bool?)null : true,
            operatorR = R(function.OperatorWord?.Range),
            subroutine = function.Subroutine?.Name is null ? null : Extras.RemoveQuotes(function.Subroutine.Name.Text),
            doc = function.MetaComment?.GetContents(),
            // The # comment above the function, which its range includes.
            cmR = R(function.MetaComment?.Range),
            body = ExportStatement(function.Block, 0)
        },
        MacroVarDeclaration macroVariable => new
        {
            k = "macroVar",
            r = R(macroVariable.Range),
            name = macroVariable.Identifier?.Text,
            nameR = R(macroVariable.Identifier?.Range),
            type = TypeText(macroVariable.Type),
            attrs = Attributes(macroVariable.Attributes),
            value = macroVariable.Value is null ? null : Summary(macroVariable.Value.Range)
        },
        _ => new { k = "declaration", name = declaration.Identifier?.Text, r = R(declaration.Identifier?.Range) }
    };

    object ExportParameter(VariableDeclaration parameter) => new
    {
        r = R(parameter.Range),
        name = parameter.Identifier?.Text,
        nameR = R(parameter.Identifier?.Range),
        type = TypeText(parameter.Type),
        def = parameter.InitialValue is null ? null : Summary(parameter.InitialValue.Range),
        attrs = Attributes(parameter.Attributes),
        // Where "this" (an extension method's first parameter) is written: the editor removes it there.
        attrsR = AttributeRanges(parameter.Attributes)
    };

    static string[]? Attributes(AttributeTokens? attributes) =>
        attributes is null || attributes.AllAttributes.Count == 0 ? null : attributes.AllAttributes.Select(token => token.Text).ToArray();

    /// <summary>Where each of the attributes is written, in the order of Attributes().</summary>
    static int[]?[]? AttributeRanges(AttributeTokens? attributes) =>
        attributes is null || attributes.AllAttributes.Count == 0 ? null : attributes.AllAttributes.Select(token => R(token.Range)).ToArray();

    /// <summary>A member's "public", "private" or "protected", if it has one.</summary>
    static Token? AccessToken(AttributeTokens? attributes) => attributes?.Public ?? attributes?.Private ?? attributes?.Protected;

    // ~ Statements ~

    object? ExportStatement(IParseStatement? statement, int depth)
    {
        if (statement is null) return null;
        var r = R(statement.Range);
        string? cm = statement.Comment?.GetContents();
        var cmR = R(statement.Comment?.Range);
        if (depth > MaxDepth) return new { k = "deep", r };
        int next = depth + 1;

        return statement switch
        {
            Block block => new
            {
                k = "block",
                r,
                cm,
                cmR,
                body = block.Statements?.Select(child => ExportStatement(child, next)).ToArray(),
                endCm = block.EndComment?.GetContents()
            },
            ExpressionStatement expressionStatement => new { k = "expr", r, cm, cmR, e = ExportExpression(expressionStatement.Expression, next) },
            FunctionExpression call => new { k = "expr", r, cm, cmR, e = ExportExpression(call, next) },
            NewExpression newExpression => new { k = "expr", r, cm, cmR, e = ExportExpression(newExpression, next) },
            Assignment assignment => new
            {
                k = "assign",
                r,
                cm,
                cmR,
                target = ExportExpression(assignment.VariableExpression, next),
                op = assignment.AssignmentToken?.Text,
                value = ExportExpression(assignment.Value, next)
            },
            Increment increment => new { k = "increment", r, cm, cmR, target = ExportExpression(increment.VariableExpression, next), dec = increment.Decrement ? true : (bool?)null },
            // A tuple taken apart: (x, y) = Find(); define (health, at) = Find(); (Destructuring.cs).
            Destructuring destructuring => new
            {
                k = "destructure",
                r,
                cm,
                cmR,
                define = destructuring.Define is null ? (bool?)null : true,
                targets = ExportPattern(destructuring.Pattern, next),
                op = destructuring.AssignmentToken?.Text,
                value = ExportExpression(destructuring.Value, next)
            },
            VariableDeclaration variable => new
            {
                k = "define",
                r,
                cm,
                cmR,
                name = variable.Identifier?.Text,
                nameR = R(variable.Identifier?.Range),
                type = TypeText(variable.Type),
                value = ExportExpression(variable.InitialValue, next)
            },
            If ifStatement => new
            {
                k = "if",
                r,
                cm,
                cmR,
                cond = ExportExpression(ifStatement.Expression, next),
                then = ExportStatement(ifStatement.Statement, next),
                elseIfs = ifStatement.ElseIfs?.Count > 0 ? ifStatement.ElseIfs.Select(elseIf => new
                {
                    r = R(elseIf.Range),
                    cond = ExportExpression(elseIf.Expression, next),
                    then = ExportStatement(elseIf.Statement, next)
                }).ToArray() : null,
                @else = ifStatement.Else is null ? null : new { r = R(ifStatement.Else.Range), then = ExportStatement(ifStatement.Else.Statement, next) }
            },
            ElseIf elseIf => new { k = "elseif", r, cm, cmR, cond = ExportExpression(elseIf.Expression, next), then = ExportStatement(elseIf.Statement, next) },
            Else elseStatement => new { k = "else", r, cm, cmR, then = ExportStatement(elseStatement.Statement, next) },
            While whileLoop => new { k = "while", r, cm, cmR, cond = ExportExpression(whileLoop.Condition, next), body = ExportStatement(whileLoop.Statement, next) },
            For forLoop => new
            {
                k = "for",
                r,
                cm,
                cmR,
                init = ExportStatement(forLoop.Initializer, next),
                cond = ExportExpression(forLoop.Condition, next),
                iter = ExportStatement(forLoop.Iterator, next),
                body = ExportStatement(forLoop.Block, next)
            },
            Foreach foreachLoop => new
            {
                k = "foreach",
                r,
                cm,
                cmR,
                name = foreachLoop.Identifier?.Text,
                type = TypeText(foreachLoop.Type),
                // Each value taken apart in place of a variable: foreach ((Number id, Vector at) in pairs).
                targets = foreachLoop.Pattern is null ? null : ExportPattern(foreachLoop.Pattern, next),
                define = foreachLoop.PatternDefine is null ? (bool?)null : true,
                of = ExportExpression(foreachLoop.Expression, next),
                body = ExportStatement(foreachLoop.Statement, next)
            },
            Switch switchStatement => new
            {
                k = "switch",
                r,
                cm,
                cmR,
                value = ExportExpression(switchStatement.Expression, next),
                body = switchStatement.Statements?.Select(child => ExportStatement(child, next)).ToArray()
            },
            SwitchCase switchCase => new { k = "case", r, cm, cmR, value = ExportExpression(switchCase.Value, next), isDefault = switchCase.IsDefault ? true : (bool?)null },
            Return returnStatement => new { k = "return", r, cm, cmR, value = ExportExpression(returnStatement.Expression, next) },
            Break => new { k = "break", r, cm, cmR },
            Continue => new { k = "continue", r, cm, cmR },
            Delete delete => new { k = "delete", r, cm, cmR, value = ExportExpression(delete.Deleting, next) },
            MissingElement => new { k = "missing", r },
            _ => new { k = "other", r, cm, cmR, type = statement.GetType().Name }
        };
    }

    /// <summary>
    /// Where each value of a tuple taken apart goes: { k: "new", name, type } a new variable (type null after 'define ('),
    /// { k: "set", e } a variable that exists, { k: "skip", type } a value skipped, { k: "nested", targets } a tuple in
    /// it taken apart too.
    /// </summary>
    object?[]? ExportPattern(DestructuringPattern? pattern, int depth) => pattern?.Elements?.Select(element => element switch
    {
        { Nested: not null } => new { k = "nested", r = R(element.Range), targets = depth > MaxDepth ? null : ExportPattern(element.Nested, depth + 1) },
        { IsSkip: true } => new { k = "skip", r = R(element.Range), type = TypeText(element.Type) },
        { Name: not null } => new { k = "new", r = R(element.Range), name = element.Name.Text, nameR = R(element.Name.Range), type = TypeText(element.Type) },
        _ => (object)new { k = "set", r = R(element.Range), e = ExportExpression(element.Expression, depth + 1) }
    }).ToArray();

    // ~ Expressions ~

    object? ExportExpression(IParseExpression? expression, int depth)
    {
        if (expression is null) return null;
        var r = R(expression.Range);
        if (depth > MaxDepth) return new { k = "deep", r };
        int next = depth + 1;

        return expression switch
        {
            FunctionExpression call => new
            {
                k = "call",
                r,
                target = ExportExpression(call.Target, next),
                args = call.Parameters?.Select(parameter => new
                {
                    name = parameter.PickyParameter?.Text,
                    v = ExportExpression(parameter.Expression, next)
                }).ToArray()
            },
            Identifier identifier => new
            {
                k = "id",
                r,
                name = identifier.Token?.Text,
                index = identifier.Index?.Count > 0 ? identifier.Index.Select(index => ExportExpression(index.Expression, next)).ToArray() : null,
                typeArgs = identifier.TypeArgs?.Count > 0 ? identifier.TypeArgs.Select(TypeText).ToArray() : null
            },
            BinaryOperatorExpression binary => new
            {
                k = binary.IsDotExpression() ? "dot" : "binary",
                r,
                op = binary.Operator.Text,
                left = ExportExpression(binary.Left, next),
                right = ExportExpression(binary.Right, next)
            },
            UnaryOperatorExpression unary => new { k = "unary", r, op = unary.Operator.Text, value = ExportExpression(unary.Value, next) },
            TernaryExpression ternary => new
            {
                k = "ternary",
                r,
                cond = ExportExpression(ternary.Condition, next),
                then = ExportExpression(ternary.Consequent, next),
                @else = ExportExpression(ternary.Alternative, next)
            },
            NumberExpression number => new { k = "number", r, value = number.Value },
            StringExpression text => new
            {
                k = "string",
                r,
                text = text.Token?.Text,
                localized = text.Localized is null ? (bool?)null : true,
                formats = text.Formats?.Count > 0 ? text.Formats.Select(format => ExportExpression(format, next)).ToArray() : null
            },
            InterpolatedStringExpression => new { k = "interpolatedString", r },
            BooleanExpression boolean => new { k = "boolean", r, value = boolean.Value },
            NullExpression => new { k = "null", r },
            ThisExpression => new { k = "this", r },
            RootExpression => new { k = "root", r },
            ExpressionGroup group => new { k = "group", r, value = ExportExpression(group.Expression, next) },
            // A tuple value: (5, v), (health: 5, at: v) (Tuples.cs).
            TupleExpression tuple => new
            {
                k = "tuple",
                r,
                values = tuple.Values?.Select(value => new { name = value.Name?.Text, nameR = R(value.Name?.Range), v = ExportExpression(value.Value, next) }).ToArray()
            },
            ValueInArray valueInArray => new { k = "index", r, array = ExportExpression(valueInArray.Array, next), index = ExportExpression(valueInArray.Index, next) },
            CreateArray array => new
            {
                k = "array",
                r,
                count = array.Values?.Count ?? 0,
                values = array.Values is not null && array.Values.Count <= MaxArrayValues ? array.Values.Select(value => ExportExpression(value, next)).ToArray() : null
            },
            NewExpression newExpression => new
            {
                k = "new",
                r,
                type = TypeText(newExpression.Type),
                args = newExpression.Parameters?.Select(parameter => new { name = parameter.PickyParameter?.Text, v = ExportExpression(parameter.Expression, next) }).ToArray()
            },
            TypeCast cast => new { k = "cast", r, type = TypeText(cast.Type), value = ExportExpression(cast.Expression, next) },
            LambdaExpression lambda => new { k = "lambda", r, @params = lambda.Parameters?.Select(parameter => parameter.Identifier?.Text).ToArray() },
            AsyncContext asyncContext => new { k = "async", r, value = ExportExpression(asyncContext.Expression, next) },
            StructDeclarationContext => new { k = "structValue", r },
            // A value said not to be null: value!.
            NonNullExpression nonNull => new { k = "nonNull", r, value = ExportExpression(nonNull.Value, next) },
            // A switch expression: value switch { A or B => x, _ => y }.
            SwitchExpression switchExpression => new
            {
                k = "switchExpr",
                r,
                value = ExportExpression(switchExpression.Value, next),
                arms = switchExpression.Arms?.Select(arm => new
                {
                    discard = arm.Discard is null ? (bool?)null : true,
                    patterns = arm.Patterns?.Select(pattern => ExportExpression(pattern, next)).ToArray(),
                    result = ExportExpression(arm.Result, next)
                }).ToArray()
            },
            // A changed copy: source with { Name = value, ... }.
            WithExpression with => new
            {
                k = "with",
                r,
                source = ExportExpression(with.Source, next),
                changes = with.Changes?.Values?.Select(change => new { name = change.Identifier?.Text, nameR = R(change.Identifier?.Range), v = ExportExpression(change.Value, next) }).ToArray()
            },
            ImportJsonSyntax importJson => new { k = "importJson", r, file = importJson.File?.Text },
            MissingElement => new { k = "missing", r },
            _ => new { k = "other", r, type = expression.GetType().Name }
        };
    }

    // ~ Helpers ~

    static int[]? R(DocRange? range) =>
        range?.Start is null || range.End is null ? null : [range.Start.Line, range.Start.Character, range.End.Line, range.End.Character];

    static DocRange? Span(DocRange? first, DocRange? last) =>
        first?.Start is null || last?.End is null ? first ?? last : new DocRange(first.Start, last.End);

    string? TypeText(IParseType? type) => type is null ? null : type.Range is not null ? Slice(type.Range) : type.GenericToken?.Text;

    string? Summary(DocRange? range)
    {
        if (range is null) return null;
        string text = Slice(range);
        return text.Length <= MaxSummaryLength ? text : text.Substring(0, MaxSummaryLength) + "…";
    }

    /// <summary>The script's text inside a range.</summary>
    string Slice(DocRange range)
    {
        if (range.Start is null || range.End is null) return "";
        int startLine = range.Start.Line, endLine = Math.Min(range.End.Line, lines.Length - 1);
        if (startLine < 0 || startLine >= lines.Length || endLine < startLine) return "";

        if (startLine == endLine)
            return Cut(lines[startLine], range.Start.Character, range.End.Character);

        var builder = new StringBuilder(Cut(lines[startLine], range.Start.Character, int.MaxValue));
        for (int line = startLine + 1; line < endLine; line++)
            builder.Append('\n').Append(lines[line].TrimEnd('\r'));
        builder.Append('\n').Append(Cut(lines[endLine], 0, range.End.Character));
        return builder.ToString();
    }

    static string Cut(string line, int start, int end)
    {
        line = line.TrimEnd('\r');
        start = Math.Clamp(start, 0, line.Length);
        end = Math.Clamp(end, start, line.Length);
        return line.Substring(start, end - start);
    }
}
