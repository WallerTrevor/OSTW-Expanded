#nullable enable

namespace Deltin.Deltinteger.Compiler.SyntaxTree;

using System.Collections.Generic;
using System.Linq;

/// <summary>
/// A namespace: <c>namespace Shapes { ... }</c> around what it holds, or <c>namespace Shapes;</c> for the rest of the
/// file. The name can be dotted (<c>namespace Shapes.Round</c>) and blocks can sit inside each other. 'namespace' is a
/// word with this meaning only at the top of a file (or of a namespace block).
/// </summary>
public class NamespaceSyntax : Node
{
    public MetaComment? MetaComment { get; }
    public Token Keyword { get; }
    /// <summary>The parts of the name: Shapes, Round in <c>namespace Shapes.Round</c>.</summary>
    public List<Token> Name { get; }
    /// <summary>The block this one is written in, or the file's <c>namespace X;</c>, or null.</summary>
    public NamespaceSyntax? Parent { get; }
    /// <summary><c>namespace Shapes;</c>: the rest of the file is in it.</summary>
    public bool FileScoped { get; }
    /// <summary>A block's braces (null for <c>namespace Shapes;</c>, or when missing).</summary>
    public Token? Open { get; set; }
    public Token? Close { get; set; }

    public NamespaceSyntax(MetaComment? metaComment, Token keyword, List<Token> name, NamespaceSyntax? parent, bool fileScoped)
    {
        MetaComment = metaComment;
        Keyword = keyword;
        Name = name;
        Parent = parent;
        FileScoped = fileScoped;
    }

    /// <summary>The whole name, with the blocks it is in: Shapes.Round.</summary>
    public IEnumerable<Token> FullName => (Parent?.FullName ?? Enumerable.Empty<Token>()).Concat(Name);

    public string FullNameText => string.Join(".", FullName.Select(token => token.Text));
}

/// <summary>
/// <c>using Shapes;</c> at the top of a file: Shapes's names can be written without "Shapes." in that file. 'using' is
/// a word with this meaning only at the top of a file.
/// </summary>
public class UsingSyntax : Node
{
    public Token Keyword { get; }
    /// <summary>The parts of the namespace's name: Shapes, Round in <c>using Shapes.Round;</c>.</summary>
    public List<Token> Name { get; }
    /// <summary>The namespace block it was written in, which is not allowed; null at the top of the file.</summary>
    public NamespaceSyntax? Inside { get; }

    public UsingSyntax(Token keyword, List<Token> name, NamespaceSyntax? inside)
    {
        Keyword = keyword;
        Name = name;
        Inside = inside;
    }

    public string NameText => string.Join(".", Name.Select(token => token.Text));
}
