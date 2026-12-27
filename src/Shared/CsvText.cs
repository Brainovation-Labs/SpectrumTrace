using System.IO.Compression;
using System.Text;

namespace SpectrumTrace.Text;

/// <summary>A row of a CSV file, which can span several lines.</summary>
/// <param name="Line">The number of its first line in the file, counted from 1.</param>
/// <param name="Text">The row as it is in the file, with the line breaks inside it but without NUL characters.</param>
/// <param name="NulCharacters">How many NUL characters were left out. Some phones write them into a file after a crash.</param>
internal readonly record struct CsvRow(long Line, string Text, List<string> Fields, int NulCharacters);

/// <summary>Reads a text file line by line, or a CSV file row by row. A line ends with LF, CR or both.</summary>
internal sealed class CsvLines(StreamReader text) : IDisposable {
    /// <summary>
    /// How many lines a row may span. A network name has at most 32 bytes and a Bluetooth name 248, so real ones have few
    /// line breaks.
    /// </summary>
    private const int MaximumSpan = 16;

    private readonly List<Line> _ahead = [];
    private readonly char[] _buffer = new char[1 << 16];
    private int _position;
    private int _length;
    private long _taken;

    /// <summary>The next line, or null at the end of the file.</summary>
    public string? Next() => Take()?.Text;

    /// <summary>
    /// The next row, or null at the end of the file. A line break inside a quoted field doesn't end a row, but real files
    /// also have stray quotation marks, and network names are chosen by strangers: none of them must be able to swallow
    /// the rows after it. So lines are joined only if the first isn't complete by itself, none of those after it is a
    /// row of its own, and the result has exactly the expected number of fields. Otherwise each line stands alone.
    /// </summary>
    /// <param name="columns">How many fields a complete row has.</param>
    /// <param name="isRow">Whether fields of that number really are a row, and not the rest of a name that has commas.</param>
    public CsvRow? NextRow(int columns, Predicate<List<string>> isRow) {
        if (Take() is not { } first) {
            return null;
        }

        long number = _taken;
        string line = WithoutNul(first.Text, out int nuls);
        List<string> fields = CsvText.Split(line, out bool isOpen);
        return isOpen && fields.Count < columns && Join(line + first.Break, nuls, columns, isRow) is { } joined
            ? joined with { Line = number }
            : new CsvRow(number, line, fields, nuls);
    }

    public void Dispose() => text.Dispose();

    private static string WithoutNul(string line, out int count) {
        string clean = line.Contains('\0', StringComparison.Ordinal) ? line.Replace("\0", null, StringComparison.Ordinal) : line;
        count = line.Length - clean.Length;
        return clean;
    }

    private CsvRow? Join(string start, int nuls, int columns, Predicate<List<string>> isRow) {
        string joined = start;
        for (int used = 1; used < MaximumSpan; used++) {
            if (_ahead.Count < used) {
                if (ReadLine() is not { } read) {
                    return null;
                }

                _ahead.Add(read);
            }

            string line = WithoutNul(_ahead[used - 1].Text, out int more);
            List<string> own = CsvText.Split(line, out bool isOpen);
            if (!isOpen && own.Count == columns && isRow(own)) {
                return null;
            }

            joined += line;
            nuls += more;
            List<string> fields = CsvText.Split(joined, out isOpen);
            if (!isOpen) {
                if (fields.Count != columns) {
                    return null;
                }

                _ahead.RemoveRange(0, used);
                _taken += used;
                return new CsvRow(0, joined, fields, nuls);
            }

            joined += _ahead[used - 1].Break;
        }

        return null;
    }

    private Line? Take() {
        Line? line;
        if (_ahead.Count > 0) {
            line = _ahead[0];
            _ahead.RemoveAt(0);
        } else {
            line = ReadLine();
        }

        _taken += line is null ? 0 : 1;
        return line;
    }

    private Line? ReadLine() {
        string line = string.Empty;
        while (_position < _length || Fill()) {
            ReadOnlySpan<char> rest = _buffer.AsSpan(_position, _length - _position);
            int end = rest.IndexOfAny('\r', '\n');
            if (end < 0) {
                line += new string(rest);
                _position = _length;
                continue;
            }

            string part = new(rest[..end]);
            line = line.Length == 0 ? part : line + part;
            _position += end + 1;
            if (rest[end] == '\n') {
                return new Line(line, "\n");
            }

            // Both characters may be on different sides of the end of the buffer.
            if ((_position < _length || Fill()) && _buffer[_position] == '\n') {
                _position++;
                return new Line(line, "\r\n");
            }

            return new Line(line, "\r");
        }

        return line.Length > 0 ? new Line(line, string.Empty) : null;
    }

    private bool Fill() {
        _position = 0;
        _length = text.Read(_buffer, 0, _buffer.Length);
        return _length > 0;
    }

    /// <param name="Break">The characters that ended it. None at the end of the file.</param>
    private readonly record struct Line(string Text, string Break);
}

internal static class CsvText {
    /// <summary>Opens a text file, unpacking it when its contents (not its name) say it is compressed.</summary>
    public static StreamReader Open(string path) => Open(File.OpenRead(path));

    /// <param name="content">Must be able to seek. Belongs to the reader from here on.</param>
    public static StreamReader Open(Stream content) {
        bool compressed = content.ReadByte() == 0x1F && content.ReadByte() == 0x8B;
        content.Position = 0;
        return new StreamReader(compressed ? new GZipStream(content, CompressionMode.Decompress) : content, Encoding.UTF8);
    }

    /// <summary>
    /// Splits a row into fields. A quotation mark means something only at the beginning of a field; inside one, it is part
    /// of the text.
    /// </summary>
    /// <param name="isOpen">Whether the text ends inside a quoted field, so that the next line may belong to it.</param>
    public static List<string> Split(string line, out bool isOpen) {
        List<string> fields = [];
        int position = 0;
        while (true) {
            string quoted = string.Empty;
            isOpen = false;
            if (position < line.Length && line[position] == '"') {
                quoted = Quoted(line, ref position, out isOpen);
            }

            int comma = line.IndexOf(',', position);
            int end = comma < 0 ? line.Length : comma;
            fields.Add(quoted.Length == 0 ? line[position..end] : end == position ? quoted : quoted + line[position..end]);
            if (comma < 0) {
                return fields;
            }

            position = comma + 1;
        }
    }

    /// <summary>Reads from the quotation mark at <paramref name="position"/> to behind the one that ends the field.</summary>
    private static string Quoted(string line, ref int position, out bool isOpen) {
        StringBuilder text = new();
        position++;
        while (true) {
            int quote = line.IndexOf('"', position);
            if (quote < 0) {
                text.Append(line, position, line.Length - position);
                position = line.Length;
                isOpen = true;
                return text.ToString();
            }

            text.Append(line, position, quote - position);
            position = quote + 1;
            if (position == line.Length || line[position] != '"') {
                isOpen = false;
                return text.ToString();
            }

            text.Append('"');
            position++;
        }
    }
}
