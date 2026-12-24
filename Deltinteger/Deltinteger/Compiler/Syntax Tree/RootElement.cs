#nullable enable

namespace Deltin.Deltinteger.Compiler.SyntaxTree;

using System;
using System.Collections.Generic;

public readonly struct RootElement
{
    readonly Import? _import = null;
    readonly RuleContext? _rule = null;
    readonly ClassContext? _classContext = null;
    readonly EnumContext? _enumContext = null;
    readonly IDeclaration? _declaration = null;
    readonly VanillaVariableCollection? _variables = null;
    readonly VanillaRule? _vanillaRule = null;
    readonly TypeAliasContext? _typeAlias = null;
    readonly VanillaSettingsSyntax? _vanillaSettings = null;
    readonly EventContext? _event = null;
    readonly ListenerContext? _listener = null;
    readonly SequenceContext? _sequence = null;
    readonly MachineContext? _machine = null;
    readonly InterfaceContext? _interface = null;
    readonly WorkQueueContext? _workQueue = null;
    readonly ShowContext? _show = null;
    readonly TestContext? _test = null;
    readonly SaveCodeContext? _saveCode = null;

    public RootElement(Import import) => _import = import;
    public RootElement(RuleContext rule) => _rule = rule;
    public RootElement(ClassContext classContext) => _classContext = classContext;
    public RootElement(EnumContext enumContext) => _enumContext = enumContext;
    public RootElement(IDeclaration declaration) => _declaration = declaration;
    public RootElement(VanillaVariableCollection variables) => _variables = variables;
    public RootElement(VanillaRule vanillaRule) => _vanillaRule = vanillaRule;
    public RootElement(TypeAliasContext typeAlias) => _typeAlias = typeAlias;
    public RootElement(VanillaSettingsSyntax vanillaSettings) => _vanillaSettings = vanillaSettings;
    public RootElement(EventContext eventContext) => _event = eventContext;
    public RootElement(ListenerContext listener) => _listener = listener;
    public RootElement(SequenceContext sequence) => _sequence = sequence;
    public RootElement(MachineContext machine) => _machine = machine;
    public RootElement(InterfaceContext interfaceContext) => _interface = interfaceContext;
    public RootElement(WorkQueueContext workQueue) => _workQueue = workQueue;
    public RootElement(ShowContext show) => _show = show;
    public RootElement(TestContext test) => _test = test;
    public RootElement(SaveCodeContext saveCode) => _saveCode = saveCode;

    /// <summary>The namespace it is written in (Namespaces.cs), or null at the top of a file without
    /// <c>namespace X;</c>.</summary>
    public NamespaceSyntax? Namespace { get; init; }

    public bool IsImport => _import is not null;

    /// <summary>The item itself: its rule, class, declaration, event...</summary>
    public object? Syntax => (object?)_import ?? _rule ?? (object?)_classContext ?? _enumContext ?? (object?)_declaration ?? _variables ??
        (object?)_vanillaRule ?? _typeAlias ?? (object?)_vanillaSettings ?? _event ?? (object?)_listener ?? _sequence ?? (object?)_machine ?? _interface ?? (object?)_workQueue ?? _show ?? (object?)_test ?? _saveCode;

    public static void Iter(
        IEnumerable<RootElement> rootObjects,
        Action<Import>? import = null,
        Action<RuleContext>? rule = null,
        Action<ClassContext>? classContext = null,
        Action<EnumContext>? enumContext = null,
        Action<IDeclaration>? declaration = null,
        Action<VanillaVariableCollection>? variables = null,
        Action<VanillaRule>? vanillaRule = null,
        Action<TypeAliasContext>? typeAlias = null,
        Action<VanillaSettingsSyntax>? vanillaSettings = null,
        Action<EventContext>? eventDeclaration = null,
        Action<ListenerContext>? listener = null,
        Action<SequenceContext>? sequence = null,
        Action<MachineContext>? machine = null,
        Action<InterfaceContext>? interfaceContext = null,
        Action<WorkQueueContext>? workQueue = null,
        Action<ShowContext>? show = null,
        Action<TestContext>? test = null,
        Action<SaveCodeContext>? saveCode = null)
    {
        foreach (var rootObject in rootObjects)
        {
            rootObject.Match(
                import,
                rule,
                classContext,
                enumContext,
                declaration,
                variables,
                vanillaRule,
                typeAlias,
                vanillaSettings,
                eventDeclaration,
                listener,
                sequence,
                machine,
                interfaceContext,
                workQueue,
                show,
                test,
                saveCode);
        }
    }

    public void Match(
        Action<Import>? import = null,
        Action<RuleContext>? rule = null,
        Action<ClassContext>? classContext = null,
        Action<EnumContext>? enumContext = null,
        Action<IDeclaration>? declaration = null,
        Action<VanillaVariableCollection>? variables = null,
        Action<VanillaRule>? vanillaRule = null,
        Action<TypeAliasContext>? typeAlias = null,
        Action<VanillaSettingsSyntax>? vanillaSettings = null,
        Action<EventContext>? eventDeclaration = null,
        Action<ListenerContext>? listener = null,
        Action<SequenceContext>? sequence = null,
        Action<MachineContext>? machine = null,
        Action<InterfaceContext>? interfaceContext = null,
        Action<WorkQueueContext>? workQueue = null,
        Action<ShowContext>? show = null,
        Action<TestContext>? test = null,
        Action<SaveCodeContext>? saveCode = null)
    {
        if (_import is not null) import?.Invoke(_import);
        else if (_rule is not null) rule?.Invoke(_rule);
        else if (_classContext is not null) classContext?.Invoke(_classContext);
        else if (_enumContext is not null) enumContext?.Invoke(_enumContext);
        else if (_declaration is not null) declaration?.Invoke(_declaration);
        else if (_variables is not null) variables?.Invoke(_variables);
        else if (_vanillaRule is not null) vanillaRule?.Invoke(_vanillaRule);
        else if (_typeAlias is not null) typeAlias?.Invoke(_typeAlias);
        else if (_vanillaSettings is not null) vanillaSettings?.Invoke(_vanillaSettings);
        else if (_event is not null) eventDeclaration?.Invoke(_event);
        else if (_listener is not null) listener?.Invoke(_listener);
        else if (_sequence is not null) sequence?.Invoke(_sequence);
        else if (_machine is not null) machine?.Invoke(_machine);
        else if (_interface is not null) interfaceContext?.Invoke(_interface);
        else if (_workQueue is not null) workQueue?.Invoke(_workQueue);
        else if (_show is not null) show?.Invoke(_show);
        else if (_test is not null) test?.Invoke(_test);
        else if (_saveCode is not null) saveCode?.Invoke(_saveCode);
    }
}