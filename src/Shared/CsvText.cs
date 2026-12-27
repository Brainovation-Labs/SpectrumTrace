using System.IO.Compression;
using System.Text;

namespace SpectrumTrace.Text;

/// <summary>
/// Reads the lines of a CSV file. Only a line feed ends a line, so a carriage return inside a network name stays there.
/// </summary>
internal sealed class CsvLines(StreamReader text) : IDisposable {
    /// <summary>How many lines a quoted field may span. Real network names have at most 32 characters.</summary>
    private const int MaximumSpan = 4;

    private readonly Queue<string> _ahead = [];
    private readonly char[] _buffer = new char[1 << 16];
    private int _position;
    private int _length;

    /// <summary>The next line, or null at the end of the file.</summary>
    public string? Next() => _ahead.Count > 0 ? _ahead.Dequeue() : ReadLine();

    /// <summary>
    /// Splits a line into fields, taking in the lines after it when a quoted field continues there. If the field
    /// doesn't end within a few lines, the quote was a stray one, and the lines after it are left alone. Network names
    /// are chosen by strangers, so one of them must not be able to swallow the rest of the file.
    /// </summary>
    /// <returns>The fields, or null when they can't be told apart, and how many further lines were used.</returns>
    public (List<string>? Fields, int Used) Split(string line) {
        List<string>? fields = CsvText.Split(line);
        string joined = line;
        for (int used = 1; fields is null && used < MaximumSpan; used++) {
            while (_ahead.Count < used) {
                if (ReadLine() is not { } following) {
                    return (null, 0);
                }

                _ahead.Enqueue(following);
            }

            joined += "\n" + _ahead.ElementAt(used - 1);
            fields = CsvText.Split(joined);
            if (fields is not null) {
                for (int i = 0; i < used; i++) {
                    _ahead.Dequeue();
                }

                return (fields, used);
            }
        }

        return (fields, 0);
    }

    public void Dispose() => text.Dispose();

    private string? ReadLine() {
        StringBuilder? partial = null;
        while (true) {
            if (_position == _length) {
                _position = 0;
                _length = text.Read(_buffer, 0, _buffer.Length);
                if (_length == 0) {
                    return partial?.ToString().TrimEnd('\r');
                }
            }

            int end = Array.IndexOf(_buffer, '\n', _position, _length - _position);
            ReadOnlySpan<char> part = _buffer.AsSpan(_position, (end < 0 ? _length : end) - _position);
            _position = end < 0 ? _length : end + 1;
            if (end >= 0 && partial is null) {
                return part.TrimEnd('\r').ToString();
            }

            partial = (partial ?? new StringBuilder()).Append(part);
            if (end >= 0) {
                return partial.ToString().TrimEnd('\r');
            }
        }
    }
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

    /// <returns>Null when a quoted field is malformed or doesn't end.</returns>
    public static List<string>? Split(string line) {
        List<string> fields = [];
        int position = 0;
        while (true) {
            if (position < line.Length && line[position] == '"') {
                StringBuilder text = new();
                position++;
                while (true) {
                    int quote = line.IndexOf('"', position);
                    if (quote < 0) {
                        return null;
                    }

                    text.Append(line, position, quote - position);
                    position = quote + 1;
                    if (position == line.Length || line[position] != '"') {
                        break;
                    }

                    text.Append('"');
                    position++;
                }

                fields.Add(text.ToString());
                if (position < line.Length && line[position] != ',') {
                    return null;
                }
            } else {
                int comma = line.IndexOf(',', position);
                int end = comma < 0 ? line.Length : comma;
                fields.Add(line[position..end]);
                position = end;
            }

            if (position == line.Length) {
                return fields;
            }

            position++;
        }
    }
}
