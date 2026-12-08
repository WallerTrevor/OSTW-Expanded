using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.LanguageServer;

namespace Deltin.Deltinteger.Parse
{
    public class SymbolLinkComponent : IComponent
    {
        readonly Dictionary<object, List<SymbolLink>> _calls = new Dictionary<object, List<SymbolLink>>();
        // Keys that are one name to rename and find the uses of: each points toward the key that holds the links of all
        // of them (see Join).
        readonly Dictionary<object, object> _joined = new Dictionary<object, object>();
        DeltinScript _deltinScript;

        void IComponent.Init(DeltinScript deltinScript)
        {
            _deltinScript = deltinScript;
        }

        public void Collect()
        {
            // Merge declaration calls.
            foreach (var script in _deltinScript.Importer.ScriptFiles)
                foreach (var call in script.Elements.DeclarationCalls)
                    _calls.GetValueOrAddKey(call.Key).AddRange(call.Value.Select(call => new SymbolLink(script.GetLocation(call.CallRange), call.IsDeclaration)));

            // Joined keys: the links of each go to the key that stands for all of them.
            foreach (var key in _joined.Keys.ToArray())
            {
                var target = Resolve(key);
                if (target != key && _calls.TryGetValue(key, out var links))
                    _calls.GetValueOrAddKey(target).AddRange(links);
            }

            // A name can be linked twice at the same place (a type named in an expression, Weapon.Made, is linked
            // when it is looked up and again when the expression takes it): keep one link for each place, so a rename
            // does not edit a place twice and references are not counted twice.
            foreach (var key in _calls.Keys.ToArray())
                _calls[key] = _calls[key]
                    .GroupBy(link => (link.Location.uri, link.Location.range.Start.Line, link.Location.range.Start.Character, link.Location.range.End.Line, link.Location.range.End.Character))
                    .Select(same => same.FirstOrDefault(link => link.IsDeclaration) ?? same.First())
                    .ToList();
        }

        public IReadOnlyList<SymbolLink> CallsFromDeclaration(object key) => _calls[Resolve(key)].AsReadOnly();

        /// <summary>
        /// Makes two keys one name: renaming or finding the uses of either covers both, and anything already joined to
        /// them. An interface's method and the class methods that implement it are joined, so renaming one renames
        /// them all (and the calls of each).
        /// </summary>
        public void Join(object key, object other)
        {
            var first = Resolve(key);
            var second = Resolve(other);
            if (first != second)
                _joined[first] = second;
        }

        object Resolve(object key)
        {
            for (int depth = 0; depth < 1000 && _joined.TryGetValue(key, out var next); depth++)
                key = next;
            return key;
        }
    }

    public class SymbolLink
    {
        public Location Location { get; }
        public bool IsDeclaration { get; }

        public SymbolLink(Location location, bool declarer)
        {
            Location = location;
            IsDeclaration = declarer;
        }
    }
}