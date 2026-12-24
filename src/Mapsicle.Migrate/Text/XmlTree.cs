using System.Net;

namespace Mapsicle.Migrate.Text;

internal sealed class XmlSyntaxException(string message) : Exception(message);

internal sealed record XmlAttributeSpan(string Name, string Value, int Start, int ValueStart, int ValueEnd, int End);

/// <summary>An element and where every part of it sits in the text.</summary>
internal sealed class XmlElementSpan
{
    public required string Name { get; init; }
    public required int Start { get; init; }
    public required int OpenEnd { get; init; }
    public required bool SelfClosing { get; init; }
    public required XmlElementSpan? Parent { get; init; }
    public required IReadOnlyList<XmlAttributeSpan> Attributes { get; init; }
    public List<XmlElementSpan> Children { get; } = [];

    /// <summary>Where the closing tag starts, or the end of the element when it closes itself.</summary>
    public int CloseStart { get; set; }
    public int End { get; set; }

    public XmlAttributeSpan? Attribute(string name)
        => Attributes.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public XmlElementSpan? Child(string name)
        => Children.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public string InnerText(string text)
        => SelfClosing ? "" : WebUtility.HtmlDecode(text[OpenEnd..CloseStart]).Trim();

    public IEnumerable<XmlElementSpan> DescendantsAndSelf()
    {
        yield return this;
        foreach (var child in Children)
        {
            foreach (var descendant in child.DescendantsAndSelf())
                yield return descendant;
        }
    }
}

/// <summary>
/// Reads the elements of an XML file with their exact positions. A parser that builds a document and
/// writes it back would reformat attributes, quotes and blank lines in files people review by hand.
/// </summary>
internal static class XmlTree
{
    public static XmlElementSpan Parse(string text)
    {
        XmlElementSpan? root = null;
        XmlElementSpan? open = null;
        var i = 0;
        while (true)
        {
            var next = text.IndexOf('<', i);
            if (next < 0)
                break;
            i = next;
            if (StartsWith(text, i, "<!--"))
                i = After(text, i + 4, "-->");
            else if (StartsWith(text, i, "<![CDATA["))
                i = After(text, i + 9, "]]>");
            else if (StartsWith(text, i, "<?"))
                i = After(text, i + 2, "?>");
            else if (StartsWith(text, i, "<!"))
                i = After(text, i + 2, ">");
            else if (StartsWith(text, i, "</"))
            {
                var end = After(text, i + 2, ">");
                var name = text[(i + 2)..(end - 1)].Trim();
                if (open is null || open.Name != name)
                    throw new XmlSyntaxException($"</{name}> closes nothing at position {i}.");
                open.CloseStart = i;
                open.End = end;
                open = open.Parent;
                i = end;
            }
            else
            {
                var element = ReadOpenTag(text, i, open);
                if (open is null)
                    root = root is null ? element : throw new XmlSyntaxException("More than one root element.");
                else
                    open.Children.Add(element);
                if (!element.SelfClosing)
                    open = element;
                i = element.OpenEnd;
            }
        }
        if (open is not null)
            throw new XmlSyntaxException($"<{open.Name}> is never closed.");
        return root ?? throw new XmlSyntaxException("No root element.");
    }

    private static XmlElementSpan ReadOpenTag(string text, int start, XmlElementSpan? parent)
    {
        var i = start + 1;
        var name = ReadName(text, ref i);
        var attributes = new List<XmlAttributeSpan>();
        while (true)
        {
            SkipSpace(text, ref i);
            if (i >= text.Length)
                throw new XmlSyntaxException($"<{name}> is never finished.");
            if (text[i] == '>')
                return Element(i + 1, selfClosing: false);
            if (StartsWith(text, i, "/>"))
                return Element(i + 2, selfClosing: true);

            var attributeStart = i;
            var attributeName = ReadName(text, ref i);
            SkipSpace(text, ref i);
            if (i >= text.Length || text[i] != '=')
                throw new XmlSyntaxException($"Attribute {attributeName} has no value.");
            i++;
            SkipSpace(text, ref i);
            if (i >= text.Length || text[i] is not ('"' or '\''))
                throw new XmlSyntaxException($"Attribute {attributeName} is not quoted.");
            var quote = text[i];
            var valueStart = i + 1;
            var valueEnd = text.IndexOf(quote, valueStart);
            if (valueEnd < 0)
                throw new XmlSyntaxException($"Attribute {attributeName} is never closed.");
            i = valueEnd + 1;
            attributes.Add(new XmlAttributeSpan(
                attributeName, WebUtility.HtmlDecode(text[valueStart..valueEnd]), attributeStart, valueStart, valueEnd, i));
        }

        XmlElementSpan Element(int openEnd, bool selfClosing) => new()
        {
            Name = name,
            Start = start,
            OpenEnd = openEnd,
            SelfClosing = selfClosing,
            Parent = parent,
            Attributes = attributes,
            CloseStart = openEnd,
            End = openEnd,
        };
    }

    private static string ReadName(string text, ref int i)
    {
        var start = i;
        while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not ('=' or '>' or '/' or '<' or '"' or '\''))
            i++;
        return i > start ? text[start..i] : throw new XmlSyntaxException($"A name is missing at position {start}.");
    }

    private static void SkipSpace(string text, ref int i)
    {
        while (i < text.Length && char.IsWhiteSpace(text[i]))
            i++;
    }

    private static bool StartsWith(string text, int i, string value)
        => string.CompareOrdinal(text, i, value, 0, value.Length) == 0;

    private static int After(string text, int from, string value)
    {
        var at = text.IndexOf(value, from, StringComparison.Ordinal);
        return at < 0 ? throw new XmlSyntaxException($"{value} is missing after position {from}.") : at + value.Length;
    }
}
