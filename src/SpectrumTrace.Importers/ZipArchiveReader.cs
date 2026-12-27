using System.IO.Compression;

namespace SpectrumTrace.Importers;

/// <summary>Reads zip files. An archive inside an archive is not opened.</summary>
internal sealed class ZipArchiveReader : IArchiveReader {
    /// <summary>Far more than any export holds. Keeps a hostile file from making us look at millions of entries.</summary>
    private const int MaximumFiles = 10_000;

    public IArchive? Open(IFileSource file) {
        ArgumentNullException.ThrowIfNull(file);
        using (Stream start = file.OpenRead()) {
            byte[] signature = new byte[4];
            int length = start.ReadAtLeast(signature, signature.Length, throwOnEndOfStream: false);

            // An empty zip file has no entries to begin with, only the closing record.
            if (length < signature.Length || !(signature.AsSpan().SequenceEqual("PK\x03\x04"u8) || signature.AsSpan().SequenceEqual("PK\x05\x06"u8))) {
                return null;
            }
        }

        Stream content = file.OpenRead();
        try {
            return new OpenZip(new ZipArchive(content, ZipArchiveMode.Read));
        } catch {
            content.Dispose();
            throw;
        }
    }

    private sealed class OpenZip : IArchive {
        private readonly ZipArchive _zip;

        public OpenZip(ZipArchive zip) {
            _zip = zip;
            if (zip.Entries.Count > MaximumFiles) {
                throw new InvalidDataException("There are too many files in the archive.");
            }

            // Folders have entries too, without a name. macOS adds a shadow of every file in a folder of its own.
            Files =
            [
                .. zip.Entries.Where(e => e.Name.Length > 0 && !e.FullName.StartsWith("__MACOSX/", StringComparison.Ordinal))
                    .Select(e => new ZippedFile(e)),
            ];
        }

        public IReadOnlyList<IArchivedFile> Files { get; }

        public void Dispose() => _zip.Dispose();
    }

    private sealed class ZippedFile(ZipArchiveEntry entry) : IArchivedFile {
        public string Name { get; } = string.Concat(entry.FullName.Where(c => !char.IsControl(c)));

        public long Length => entry.Length;

        public bool IsEncrypted => entry.IsEncrypted;

        public Stream OpenRead() => new CheckedStream(entry.Open(), entry.Length, entry.Crc32);
    }
}
