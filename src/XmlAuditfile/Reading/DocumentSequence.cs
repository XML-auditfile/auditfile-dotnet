using System.Xml;
using XmlAuditfile.Diagnostics;
using XmlAuditfile.Versioning;

namespace XmlAuditfile.Reading;

/// <summary>
/// Follows the root elements of a source of several parts, which is read as an XML fragment. A part that follows a complete
/// document is a complete audit file itself: its root element is the next one at depth 0. Every root element after the first
/// must start in a later part than where the one before it ended, and be the root element of the version (XAF-V005).
/// </summary>
/// <param name="version">The version of the first part.</param>
/// <param name="partOf">The part of a line (the first part, for a line on the border of two parts).</param>
/// <param name="lastPartOf">The last part a line can belong to (the next part, for a line on the border of two parts).</param>
internal sealed class DocumentSequence(AuditfileVersion version, Func<int, int> partOf, Func<int, int> lastPartOf)
{
    /// <summary>The message for text outside the root element, as the parser gives it for a single document.</summary>
    private const string TextOutsideRoot = "Data at the root level is invalid.";

    private int _endPart;

    /// <summary>Number of root elements so far: the number of the document being read.</summary>
    public int Count { get; private set; }

    /// <summary>At a root element. Returns false after a diagnostic that stops reading.</summary>
    public bool Start(XmlReader reader, DiagnosticCollector diagnostics)
    {
        Count++;
        var (line, position) = Position(reader);
        if (Count > 1)
        {
            // A part that ends with a line break shares its last line with the next part, where the next root element may start.
            var location = new Location(lastPartOf(line), line, position, null);
            if (location.Part <= _endPart)
            {
                diagnostics.Add("XAF-X001", location, ("detail", "There are multiple root elements."));
                return false;
            }

            if (reader.LocalName != version.RootElement || reader.NamespaceURI != version.Namespace)
            {
                // With the namespace when that is what differs.
                var (element, expected) = reader.LocalName == version.RootElement
                    ? ($"{{{reader.NamespaceURI}}}{reader.LocalName}", $"{{{version.Namespace}}}{version.RootElement}")
                    : (reader.LocalName, version.RootElement);
                diagnostics.Add("XAF-V005", location, ("element", element), ("expected", expected));
                return false;
            }
        }

        if (reader.IsEmptyElement)
        {
            _endPart = partOf(line);
        }

        return true;
    }

    /// <summary>At an end tag: remembers the part in which a root element ends.</summary>
    public void End(XmlReader reader)
    {
        if (reader.Depth == 0)
        {
            _endPart = partOf(Position(reader).Line);
        }
    }

    /// <summary>
    /// At text outside the root element, which only a fragment allows: XAF-X001 at its first character that is not white
    /// space, as the text may start on the last line of the part before.
    /// </summary>
    public void TextOutsideRootElement(XmlReader reader, DiagnosticCollector diagnostics, string? path)
    {
        var (line, position) = Position(reader);
        var lines = reader.Value.TakeWhile(char.IsWhiteSpace).Count(c => c == '\n');
        if (lines > 0)
        {
            line += lines;
            position = 1;
        }

        diagnostics.Add("XAF-X001", new Location(lastPartOf(line), line, position, path), ("detail", TextOutsideRoot));
    }

    private static (int Line, int Position) Position(XmlReader reader) =>
        reader is IXmlLineInfo info ? (info.LineNumber, info.LinePosition) : (0, 0);
}
