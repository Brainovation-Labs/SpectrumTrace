namespace SpectrumTrace.Importers;

/// <summary>Looks inside files that hold other files, such as zip files.</summary>
public interface IArchiveReader {
    /// <summary>Recognizes an archive by its contents, never by its name.</summary>
    /// <returns>Null when the file isn't an archive.</returns>
    /// <exception cref="InvalidDataException">It is an archive, but a damaged one.</exception>
    IArchive? Open(IFileSource file);
}

public interface IArchive : IDisposable {
    IReadOnlyList<IArchivedFile> Files { get; }
}

/// <summary>
/// A file inside an archive. Its name was chosen by whoever made the archive: show it, but never use it as a path.
/// Reading it to the end throws an <see cref="InvalidDataException"/> if it isn't what the archive says it should be.
/// </summary>
public interface IArchivedFile : IFileSource {
    /// <summary>The size it claims to have once unpacked.</summary>
    long Length { get; }

    bool IsEncrypted { get; }
}
