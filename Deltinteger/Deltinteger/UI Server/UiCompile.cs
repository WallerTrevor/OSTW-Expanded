#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse;
using Deltin.Deltinteger.LanguageServer.Settings;

namespace Deltin.Deltinteger.Ui;

/// <summary>Compiles and decompiles for the editor.</summary>
static class UiCompile
{
    /// <summary>Compiles a project from its entry file. Files the user changed but has not saved are given as
    /// buffers (full path to text); every other file the script imports is read from disk.</summary>
    public static object Compile(string entryPath, Dictionary<string, string> buffers)
    {
        var stopwatch = Stopwatch.StartNew();

        var sources = new List<IFileGetter>();
        foreach (var buffer in buffers)
            sources.Add(new StaticFileGetter(new Uri(buffer.Key), buffer.Value));
        sources.Add(new LsFileGetter(null, new DefaultSettingsResolver()));

        var diagnostics = new Diagnostics();
        var script = new DeltinScript(new TranslateSettings(new Uri(entryPath), diagnostics, new MultiSourceFileGetter(sources.ToArray())));

        var diagnosticList = new List<object>();
        foreach (var file in diagnostics.GetPublishDiagnostics())
            foreach (var diagnostic in file.Diagnostics)
                diagnosticList.Add(new
                {
                    file = file.Uri.ToUri().LocalPath,
                    message = diagnostic.Message,
                    severity = (diagnostic.Severity?.ToString() ?? "Error").ToLowerInvariant(),
                    r = new[] { diagnostic.Range.Start.Line, diagnostic.Range.Start.Character, diagnostic.Range.End.Line, diagnostic.Range.End.Character }
                });

        // The compiler puts a crash report where the workshop code would go.
        string? code = script.WorkshopCode;
        string? crash = null;
        if (code is not null && code.StartsWith("An exception was thrown"))
        {
            crash = code;
            code = null;
        }

        var (globals, players, enums) = ScriptNames(script);

        return new
        {
            code,
            crash,
            globals,
            players,
            enums,
            events = ScriptEvents(script),
            sequences = ScriptSequences(script),
            machines = ScriptMachines(script),
            interfaces = ScriptInterfaces(script),
            // The compiled files in the order the compiler read them: the order rules and listeners run in.
            fileOrder = FileOrder(script),
            elementCount = script.ElementCount,
            hasErrors = diagnostics.ContainsErrors(),
            diagnostics = diagnosticList,
            milliseconds = stopwatch.ElapsedMilliseconds
        };
    }

    /// <summary>The names of every global and player variable and every enum in the compiled files, imports from
    /// outside the project folder included, so the editor can write them the way the workshop does ("Global.Score").</summary>
    static (string[] globals, string[] players, SortedDictionary<string, string[]> enums) ScriptNames(DeltinScript script)
    {
        var globals = new SortedSet<string>();
        var players = new SortedSet<string>();
        var enums = new SortedDictionary<string, string[]>();
        try
        {
            foreach (var file in script.Importer.ScriptFiles)
                if (file.Context?.RootItems is not null)
                    RootElement.Iter(file.Context.RootItems,
                        declaration: declaration =>
                        {
                            if (declaration is not VariableDeclaration variable || variable.Identifier?.Text is not string name) return;
                            if (variable.Attributes?.GlobalVar is not null) globals.Add(name);
                            else if (variable.Attributes?.PlayerVar is not null) players.Add(name);
                        },
                        enumContext: enumContext =>
                        {
                            if (enumContext.Identifier?.Text is string name)
                                enums[name] = enumContext.Values.Select(value => value.Identifier?.Text).OfType<string>().ToArray();
                        });
        }
        catch (Exception)
        {
            // A script that failed partway through still gives what it has.
        }
        return (globals.ToArray(), players.ToArray(), enums);
    }

    static string[] FileOrder(DeltinScript script)
    {
        try { return script.Importer.ScriptFiles.Select(file => file.Uri.LocalPath).ToArray(); }
        catch (Exception) { return []; }
    }

    /// <summary>Every event in the compiled files, imports from outside the project folder included: its parameters,
    /// subroutine and how many listeners it has, so the editor can word firing it and offer it in the picker.</summary>
    static SortedDictionary<string, object> ScriptEvents(DeltinScript script)
    {
        var events = new SortedDictionary<string, object>();
        try
        {
            if (!script.IsComponent<Parse.Events.EventsComponent>(out var component)) return events;
            foreach (var eventProvider in component.Events)
                events[eventProvider.Name] = new
                {
                    @params = eventProvider.ParameterProviders.Select((parameter, i) => new
                    {
                        name = parameter.Name,
                        type = parameter.Type?.GetName(),
                        // The default value as written, for a parameter that can be left out.
                        def = eventProvider.Context.Parameters[i].InitialValue is null ? null : "default",
                        attrs = parameter.Attributes.Ref ? new[] { "ref" } : parameter.Attributes.In ? new[] { "in" } : null
                    }).ToArray(),
                    subroutine = eventProvider.SubroutineName,
                    doc = eventProvider.Context.MetaComment?.GetContents(),
                    // Where its listeners are, in the order they run.
                    listeners = eventProvider.Listeners.Select(listener => new
                    {
                        file = listener.Script.Uri.LocalPath,
                        line = listener.Context.EventName.Range.Start.Line
                    }).ToArray(),
                    file = eventProvider.DefinedAt.uri.LocalPath
                };
        }
        catch (Exception)
        {
            // A script that failed partway through still gives what it has.
        }
        return events;
    }

    /// <summary>Every sequence in the compiled files, imports from outside the project folder included: its parameters
    /// and whether it runs for each player, so the editor can word starting it and offer it in the picker.</summary>
    static SortedDictionary<string, object> ScriptSequences(DeltinScript script)
    {
        var sequences = new SortedDictionary<string, object>();
        try
        {
            if (!script.IsComponent<Parse.Sequences.SequencesComponent>(out var component)) return sequences;
            foreach (var sequence in component.Sequences)
                sequences[sequence.Name] = new
                {
                    @params = sequence.ParameterProviders.Select((parameter, i) => new
                    {
                        name = parameter.Name,
                        type = parameter.Type?.GetName(),
                        // A parameter with a default value can be left out.
                        def = sequence.Context.Parameters[i].InitialValue is null ? null : "default"
                    }).ToArray(),
                    playervar = sequence.IsPlayer,
                    doc = sequence.Context.MetaComment?.GetContents(),
                    file = sequence.DefinedAt.uri.LocalPath
                };
        }
        catch (Exception)
        {
            // A script that failed partway through still gives what it has.
        }
        return sequences;
    }

    /// <summary>Every machine in the compiled files, imports from outside the project folder included: its states and
    /// whether it runs for each player, so the editor can word changing its state and offer it in the picker.</summary>
    static SortedDictionary<string, object> ScriptMachines(DeltinScript script)
    {
        var machines = new SortedDictionary<string, object>();
        try
        {
            if (!script.IsComponent<Parse.Machines.MachinesComponent>(out var component)) return machines;
            foreach (var machine in component.Machines)
                machines[machine.Name] = new
                {
                    states = machine.States.Select(state => state.Name).ToArray(),
                    playervar = machine.IsPlayer,
                    doc = machine.Context.MetaComment?.GetContents(),
                    file = machine.DefinedAt.uri.LocalPath
                };
        }
        catch (Exception)
        {
            // A script that failed partway through still gives what it has.
        }
        return machines;
    }

    /// <summary>Every interface in the compiled files, imports from outside the project folder included: its own methods,
    /// the interfaces it includes and the classes that say they implement it, so the editor can check a class has every
    /// method and list who implements it.</summary>
    static SortedDictionary<string, object> ScriptInterfaces(DeltinScript script)
    {
        var interfaces = new SortedDictionary<string, object>();
        try
        {
            if (!script.IsComponent<Parse.Interfaces.InterfacesComponent>(out var component)) return interfaces;
            foreach (var provider in component.Interfaces)
                interfaces[provider.Name] = new
                {
                    methods = provider.Methods.Select(method => new
                    {
                        name = method.Name,
                        ret = method.ReturnType?.GetName() ?? "void",
                        @params = method.ParameterProviders.Select(parameter => new
                        {
                            name = parameter.Name,
                            type = parameter.Type?.GetName(),
                            attrs = parameter.Attributes.Ref ? new[] { "ref" } : parameter.Attributes.In ? new[] { "in" } : null
                        }).ToArray(),
                        subroutine = method.SubroutineName,
                        doc = method.Context.MetaComment?.GetContents()
                    }).ToArray(),
                    includes = provider.Bases.Select(included => included.Name).ToArray(),
                    implementers = provider.Implementers.ToArray(),
                    doc = provider.Context.MetaComment?.GetContents(),
                    file = provider.DefinedAt.uri.LocalPath
                };
        }
        catch (Exception)
        {
            // A script that failed partway through still gives what it has.
        }
        return interfaces;
    }

    /// <summary>Turns workshop code copied from Overwatch into OSTW.</summary>
    public static object Decompile(string workshopCode)
    {
        var result = Decompiler.Decompiler.DecompileWorkshop(workshopCode);
        if (result.Success) return new { ostw = result.Code };
        if (result.Exception is not null)
            return new { problem = "The decompiler failed: " + result.Exception.Split('\n')[0].Trim() };
        var range = result.ErrorRange;
        return new
        {
            problem = range is null
                ? "It stopped partway through."
                : $"It stopped at line {range.Start.Line + 1}, character {range.Start.Character + 1}."
        };
    }
}

/// <summary>The workshop's values, actions and enumerators, for the editor's search, dropdowns and to show
/// OSTW names in the in-game editor's wording ("ClosestPlayerTo" is shown as "Closest Player To").</summary>
static class UiElements
{
    public static object Export()
    {
        var root = ElementRoot.Instance;
        return new
        {
            values = root.Values.Select(value => Function(value, value.ReturnType)).ToArray(),
            actions = root.Actions.Select(action => Function(action, action.ReturnValue)).ToArray(),
            enums = root.Enumerators.Select(enumerator => new
            {
                name = enumerator.Name,
                hidden = enumerator.Hidden ? true : (bool?)null,
                members = enumerator.Members.Select(member => new { name = member.Name, code = member.CodeName() }).ToArray()
            }).ToArray()
        };
    }

    static object Function(ElementBaseJson element, string? type) => new
    {
        name = element.Name,
        code = element.CodeName(),
        doc = element.Documentation,
        type,
        hidden = element.IsHidden ? true : (bool?)null,
        restricted = element.Restricted,
        @params = element.Parameters?.Select(parameter => new
        {
            name = parameter.Name,
            type = parameter.Type,
            def = parameter.HasDefaultValue ? parameter.DefaultValue : null,
            hasDefault = parameter.HasDefaultValue ? true : (bool?)null,
            variableReference = parameter.IsVariableReference ? true : (bool?)null,
            doc = parameter.Documentation
        }).ToArray()
    };
}
