#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

namespace Deltin.Deltinteger.Compiler.Parse
{
    public class ParserSettings
    {
        public static readonly ParserSettings Default = new ParserSettings()
        {
        };

        /// <summary>The build's symbols, which #if tests (Directives.cs). Sorted, without repeats.</summary>
        public IReadOnlyList<string> Symbols { get; private init; } = Array.Empty<string>();

        /// <summary>The settings of a build with these symbols.</summary>
        public static ParserSettings ForSymbols(IEnumerable<string>? symbols)
        {
            var sorted = (symbols ?? []).Where(symbol => !string.IsNullOrWhiteSpace(symbol)).Select(symbol => symbol.Trim())
                .Distinct().OrderBy(symbol => symbol, StringComparer.Ordinal).ToArray();
            return sorted.Length == 0 ? Default : new ParserSettings() { Symbols = sorted };
        }

        // Equal settings parse a file the same way, so a document isn't parsed again for them.
        public override bool Equals(object? obj) => obj is ParserSettings other && Symbols.SequenceEqual(other.Symbols);
        public override int GetHashCode() => Symbols.Aggregate(17, (hash, symbol) => HashCode.Combine(hash, symbol));
    }
}
