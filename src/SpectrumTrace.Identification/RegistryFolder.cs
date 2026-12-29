using System.Globalization;
using SpectrumTrace.Domain;

namespace SpectrumTrace.Identification;

/// <summary>
/// A folder with the lists of the IEEE and the Bluetooth SIG, which it can download from these publishers. Nothing is
/// downloaded unless <see cref="UpdateAsync"/> is called.
/// </summary>
/// <remarks>The files keep their published names, so that lists downloaded by hand can be put there as well.</remarks>
/// <param name="path">Is created by the first download.</param>
public sealed class RegistryFolder(string path) {
    /// <summary>Several times the size of the largest list. Protects against a server that never stops sending.</summary>
    private const int MaximumBytes = 64 * 1024 * 1024;

    private const string AssignedNumbers = "https://bitbucket.org/bluetooth-SIG/public/raw/main/assigned_numbers";

    /// <summary>For each list. The time limit of an <see cref="HttpClient"/> ends when the first bytes arrive.</summary>
    private static readonly TimeSpan TimeLimit = TimeSpan.FromMinutes(5);

    /// <summary>Where the publishers offer their lists. The service numbers are spread over three files.</summary>
    public static IReadOnlyList<RegistrySource> Sources { get; } = [
        new(RegistryKind.IeeeMaL, new("https://standards-oui.ieee.org/oui/oui.csv")),
        new(RegistryKind.IeeeMaM, new("https://standards-oui.ieee.org/oui28/mam.csv")),
        new(RegistryKind.IeeeMaS, new("https://standards-oui.ieee.org/oui36/oui36.csv")),
        new(RegistryKind.IeeeIab, new("https://standards-oui.ieee.org/iab/iab.csv")),
        new(RegistryKind.IeeeCid, new("https://standards-oui.ieee.org/cid/cid.csv")),
        new(RegistryKind.BtCompany, new($"{AssignedNumbers}/company_identifiers/company_identifiers.yaml")),
        new(RegistryKind.BtService, new($"{AssignedNumbers}/uuids/service_uuids.yaml")),
        new(RegistryKind.BtService, new($"{AssignedNumbers}/uuids/member_uuids.yaml")),
        new(RegistryKind.BtService, new($"{AssignedNumbers}/uuids/sdo_uuids.yaml")),
        new(RegistryKind.BtAppearance, new($"{AssignedNumbers}/core/appearance_values.yaml")),
        new(RegistryKind.BtClass, new($"{AssignedNumbers}/core/class_of_device.yaml")),
    ];

    /// <summary>
    /// How old a file may be before <see cref="UpdateAsync"/> downloads it again. Seven days unless it is changed.
    /// </summary>
    public TimeSpan MaximumAge { get; set; } = TimeSpan.FromDays(7);

    /// <summary>The lists that are in the folder now, without any network request. Files that can't be read are left out.</summary>
    public IReadOnlyList<Registry> Load() => [.. Sources.Select(Load).OfType<Registry>()];

    /// <summary>Downloads the lists that are missing, damaged or too old, one after the other.</summary>
    /// <param name="client">Its settings apply, such as a proxy. If it names no user agent, a neutral one is sent.</param>
    /// <param name="maximumAge">Counts for this call instead of <see cref="MaximumAge"/>. Zero downloads every list.</param>
    /// <param name="kinds">Which lists. All of them if left out.</param>
    /// <returns>
    /// What happened to each list. A failed download doesn't stop the others, and never replaces a file that is there.
    /// </returns>
    /// <exception cref="IOException">A file in the folder can't be read or written.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder may not be written to.</exception>
    public async Task<IReadOnlyList<RegistryUpdate>> UpdateAsync(
        HttpClient client,
        TimeSpan? maximumAge = null,
        IEnumerable<RegistryKind>? kinds = null,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(client);
        List<RegistryUpdate> updates = [];
        HashSet<RegistryKind>? wanted = kinds?.ToHashSet();
        foreach (RegistrySource source in Sources.Where(s => wanted?.Contains(s.Kind) ?? true)) {
            updates.Add(await UpdateOneAsync(client, source, maximumAge ?? MaximumAge, cancellationToken).ConfigureAwait(false));
        }

        return updates;
    }

    private async Task<RegistryUpdate> UpdateOneAsync(
        HttpClient client, RegistrySource source, TimeSpan maximumAge, CancellationToken cancellationToken) {
        Registry? stored = Load(source);
        TimeSpan age = DateTime.UtcNow - File.GetLastWriteTimeUtc(FileOf(source));

        // A file from the future says nothing about its age.
        if (stored is not null && age >= TimeSpan.Zero && age < maximumAge) {
            return new RegistryUpdate(source, RegistryUpdateStatus.Current, stored);
        }

        Result<byte[]> download = await DownloadAsync(client, source.Address, cancellationToken).ConfigureAwait(false);
        if (!download.IsSuccess) {
            return new RegistryUpdate(source, RegistryUpdateStatus.Failed, stored, download.Error);
        }

        if (Read(new MemoryStream(download.Value), source.Kind) is not { } registry) {
            return new RegistryUpdate(
                source, RegistryUpdateStatus.Failed, stored, new Error($"What {source.Address.Host} sent isn't the expected list."));
        }

        await SaveAsync(FileOf(source), download.Value, cancellationToken).ConfigureAwait(false);
        return new RegistryUpdate(source, RegistryUpdateStatus.Downloaded, registry);
    }

    private static async Task<Result<byte[]>> DownloadAsync(HttpClient client, Uri source, CancellationToken cancellationToken) {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeLimit);
        try {
            using HttpRequestMessage request = new(HttpMethod.Get, source);
            if (client.DefaultRequestHeaders.UserAgent.Count == 0) {
                // Some servers refuse requests that name none.
                request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (compatible)");
            }

            using HttpResponseMessage response =
                await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) {
                string status = ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
                return new Error($"{source.Host} refused the download with status {status}.");
            }

            using Stream content = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            using MemoryStream copy = new();
            byte[] buffer = new byte[1 << 16];
            while (await content.ReadAsync(buffer, limit.Token).ConfigureAwait(false) is > 0 and int count) {
                if (copy.Length + count > MaximumBytes) {
                    return new Error($"{source.Host} sent far more than the list can have.");
                }

                copy.Write(buffer, 0, count);
            }

            return copy.ToArray();
        } catch (Exception e) when (e is HttpRequestException or IOException) {
            return new Error($"The download from {source.Host} failed: {e.Message}");
        } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
            return new Error($"{source.Host} took too long.");
        }
    }

    /// <summary>Puts the file in place in one step, so that an interruption can't leave half a list behind.</summary>
    private static async Task SaveAsync(string file, byte[] content, CancellationToken cancellationToken) {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temporary = $"{file}.{Guid.NewGuid():N}.tmp";
        try {
            await File.WriteAllBytesAsync(temporary, content, cancellationToken).ConfigureAwait(false);
            File.Move(temporary, file, overwrite: true);
        } finally {
            File.Delete(temporary);
        }
    }

    private static Registry? Read(Stream content, RegistryKind kind) =>
        RegistryFile.Read(content) is { } registry && registry.Kind == kind ? registry : null;

    private Registry? Load(RegistrySource source) {
        string file = FileOf(source);
        if (!File.Exists(file)) {
            return null;
        }

        using FileStream content = File.OpenRead(file);
        return Read(content, source.Kind);
    }

    private string FileOf(RegistrySource source) => Path.Combine(Path.GetFullPath(path), source.FileName);
}
