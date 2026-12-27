namespace SpectrumTrace.Importers;

/// <summary>A file the user supplied: a local file on the desktop, an upload on the web.</summary>
public interface IFileSource {
    string Name { get; }

    Stream OpenRead();
}
