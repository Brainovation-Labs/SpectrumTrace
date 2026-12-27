using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace SpectrumTrace.Importers;

/// <summary>
/// One pass over an XML file, which a stranger may have written: nothing it refers to is ever fetched, and it can't
/// define entities. Elements are found by their local names, because programs disagree about namespaces.
/// </summary>
internal sealed class XmlCapture : IDisposable {
    private readonly XmlTextFilter _text;

    /// <param name="allowDocumentType">Skips a document type instead of refusing the file.</param>
    /// <param name="fallback">Decides what becomes of bytes that aren't valid UTF-8.</param>
    public XmlCapture(Stream content, bool allowDocumentType = false, DecoderFallback? fallback = null) {
        _text = new XmlTextFilter(OpenText(content, fallback ?? DecoderFallback.ReplacementFallback));
        Reader = XmlReader.Create(_text, new XmlReaderSettings {
            CheckCharacters = false,
            CloseInput = true,
            DtdProcessing = allowDocumentType ? DtdProcessing.Ignore : DtdProcessing.Prohibit,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = true,
            XmlResolver = null,
        });
    }

    public XmlReader Reader { get; }

    /// <summary>How many characters weren't valid text so far. Each was replaced by U+FFFD.</summary>
    public long Replaced => _text.Replaced;

    public bool IsAt(string name) => Reader.NodeType == XmlNodeType.Element && Reader.LocalName == name;

    /// <summary>Reads the whole element that the reader is on, and leaves the reader at its end.</summary>
    public XElement Element() {
        using XmlReader element = Reader.ReadSubtree();
        return XElement.Load(element);
    }

    public void Dispose() => Reader.Dispose();

    /// <summary>The parser gets text rather than bytes, so the encoding that the file declares has to be found here.</summary>
    private static StreamReader OpenText(Stream content, DecoderFallback fallback) {
        byte[] start = new byte[128];
        int length = content.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
        string declaration = Encoding.ASCII.GetString(start, 0, length).Split("?>")[0];
        bool isLatin = declaration.Contains("ISO-8859-1", StringComparison.OrdinalIgnoreCase);
        return new StreamReader(new JoinedStream(start.AsMemory(0, length), content), isLatin ? Encoding.Latin1 : Encoding.GetEncoding("utf-8", EncoderFallback.ReplacementFallback, fallback));
    }

    /// <summary>
    /// Replaces the characters that XML forbids. Programs copy network names into their files as they are, and one odd
    /// name would otherwise make a file of a hundred thousand devices unreadable.
    /// </summary>
    private sealed class XmlTextFilter(TextReader source) : TextReader {
        private const char Replacement = '\uFFFD';

        private bool _afterHighSurrogate;

        public long Replaced { get; private set; }

        public override int Read(char[] buffer, int index, int count) {
            int length = source.Read(buffer, index, count);
            foreach (ref char c in buffer.AsSpan(index, length)) {
                bool allowed = c switch {
                    '\t' or '\n' or '\r' => true,
                    < ' ' or '\uFFFE' or '\uFFFF' => false,
                    _ => !char.IsLowSurrogate(c) || _afterHighSurrogate,
                };
                _afterHighSurrogate = char.IsHighSurrogate(c);
                if (!allowed) {
                    c = Replacement;
                }

                // Bytes that aren't valid UTF-8 were already replaced when they were decoded.
                if (c == Replacement) {
                    Replaced++;
                }
            }

            return length;
        }

        public override int Read() {
            char[] single = new char[1];
            return Read(single, 0, 1) == 0 ? -1 : single[0];
        }

        /// <summary>"Can't say", which every caller has to accept.</summary>
        public override int Peek() => -1;

        protected override void Dispose(bool disposing) {
            if (disposing) {
                source.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}

internal static class XmlElementExtensions {
    public static XElement? Child(this XElement parent, string name) => parent.Children(name).FirstOrDefault();

    public static IEnumerable<XElement> Children(this XElement parent, string name) =>
        parent.Elements().Where(e => e.Name.LocalName == name);

    /// <summary>The trimmed text of a child, or null when there is none.</summary>
    public static string? ChildText(this XElement parent, string name) =>
        parent.Child(name)?.Value.Trim() is { Length: > 0 } text ? text : null;
}
