using System.Net;
using System.Text;

namespace SpectrumTrace.Identification.Tests;

/// <summary>Nothing here goes over the network: a stand-in answers instead of the publishers, with made-up lists.</summary>
public sealed class RegistryFolderTests : IDisposable {
    private const string Header = "Registry,Assignment,Organization Name,Organization Address\r\n";

    private static readonly Dictionary<string, string> Published = new() {
        ["oui.csv"] = Header + "MA-L,A00001,Nest Labs Inc.,Somewhere\r\n",
        ["mam.csv"] = Header + "MA-M,A000021,Medium,Somewhere\r\n",
        ["oui36.csv"] = Header + "MA-S,A00003456,Small,Somewhere\r\n",
        ["iab.csv"] = Header + "IAB,A00004567,Old,Somewhere\r\n",
        ["cid.csv"] = Header + "CID,AA0001,Identified,Somewhere\r\n",
        ["company_identifiers.yaml"] = "company_identifiers:\n\n  - value: 0x0002\n    name: 'Radios'\n",
        ["service_uuids.yaml"] = "uuids:\n - uuid: 0x18FF\n   name: Standard\n   id: org.bluetooth.service.standard\n",
        ["member_uuids.yaml"] = "uuids:\n - uuid: 0xFE01\n   name: Company\n",
        ["sdo_uuids.yaml"] = "uuids:\n - uuid: 0xFFF1\n   name: Organization\n",
        ["appearance_values.yaml"] = "appearance_values:\n - category: 0x003\n   name: Timepiece\n",
        ["class_of_device.yaml"] = "cod_services:\n - bit: 21\n   name: Humming\ncod_device_class:\n - major: 4\n   name: Sound\n",
    };

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"spectrumtrace-{Guid.NewGuid():N}");
    private readonly RegistryFolder _folder;
    private readonly Publishers _publishers = new();
    private readonly HttpClient _client;

    public RegistryFolderTests() {
        _folder = new RegistryFolder(_path);
        _client = new HttpClient(_publishers);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() {
        _client.Dispose();
        _publishers.Dispose();
        if (Directory.Exists(_path)) {
            Directory.Delete(_path, recursive: true);
        }
    }

    [Fact]
    public async Task Downloads_every_list_and_identifies_devices_with_them() {
        IReadOnlyList<RegistryUpdate> updates = await _folder.UpdateAsync(_client, cancellationToken: Token);

        Assert.Equal(Enum.GetValues<RegistryKind>(), updates.Select(u => u.Source.Kind).Distinct().Order());
        Assert.All(updates, u => Assert.Equal((RegistryUpdateStatus.Downloaded, null), (u.Status, u.Error)));
        Assert.Equal(
            Published.Keys.Order(StringComparer.Ordinal),
            Directory.GetFiles(_path).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal));
        Assert.Equal(updates.Select(u => u.Source.Kind), _folder.Load().Select(r => r.Kind));
        Assert.Empty(DeviceIdentifier.WithStarterRules().Identify("wifi", "a0:00:01:00:00:01"));
        Assert.NotEmpty(DeviceIdentifier.WithStarterRules(_folder.Load()).Identify("wifi", "a0:00:01:00:00:01"));

        VendorDirectory directory = VendorDirectory.From(_folder.Load());
        Assert.Equal("Standard", directory.ServiceOf("18FF"));
        Assert.Equal("Company", directory.ServiceOf("FE01"));
        Assert.Equal("Organization", directory.ServiceOf("FFF1"));
    }

    [Fact]
    public async Task Downloads_only_what_is_missing_damaged_or_too_old() {
        await _folder.UpdateAsync(_client, cancellationToken: Token);
        _publishers.Asked.Clear();
        File.Delete(FileOf("mam.csv"));
        File.WriteAllText(FileOf("oui36.csv"), "damaged");
        File.SetLastWriteTimeUtc(FileOf("oui.csv"), DateTime.UtcNow.AddDays(-7.1));

        IReadOnlyList<RegistryUpdate> updates = await _folder.UpdateAsync(_client, cancellationToken: Token);

        Assert.Equal(
            ["oui.csv", "mam.csv", "oui36.csv"], _publishers.Asked);
        Assert.Equal(RegistryUpdateStatus.Current, updates.Single(u => u.Source.Kind == RegistryKind.BtCompany).Status);
        Assert.All(updates, u => Assert.NotNull(u.Registry));
    }

    [Fact]
    public async Task Keeps_a_list_for_seven_days_unless_told_otherwise() {
        await UpdateMaL();
        File.SetLastWriteTimeUtc(FileOf("oui.csv"), DateTime.UtcNow.AddDays(-6.9));
        Assert.Equal(RegistryUpdateStatus.Current, (await UpdateMaL()).Status);

        _folder.MaximumAge = TimeSpan.FromDays(6);
        Assert.Equal(RegistryUpdateStatus.Current, (await UpdateMaL(TimeSpan.FromDays(30))).Status);
        Assert.Equal(RegistryUpdateStatus.Downloaded, (await UpdateMaL()).Status);
    }

    [Fact]
    public async Task Downloads_a_file_whose_time_lies_in_the_future() {
        await UpdateMaL();
        File.SetLastWriteTimeUtc(FileOf("oui.csv"), DateTime.UtcNow.AddDays(30));

        Assert.Equal(RegistryUpdateStatus.Downloaded, (await UpdateMaL()).Status);
    }

    [Fact]
    public async Task Downloads_the_requested_lists_only_and_a_recent_one_if_told_to() {
        await UpdateMaL();
        Assert.Equal(RegistryUpdateStatus.Current, (await UpdateMaL()).Status);
        Assert.Equal(RegistryUpdateStatus.Downloaded, (await UpdateMaL(TimeSpan.Zero)).Status);

        Assert.Equal(["oui.csv", "oui.csv"], _publishers.Asked);
    }

    [Fact]
    public async Task A_failure_leaves_the_old_file_alone_and_the_other_lists_go_on() {
        await _folder.UpdateAsync(_client, cancellationToken: Token);
        string before = File.ReadAllText(FileOf("oui.csv"));
        _publishers.Answers["oui.csv"] = () => new HttpResponseMessage(HttpStatusCode.Forbidden);

        IReadOnlyList<RegistryUpdate> updates = await _folder.UpdateAsync(_client, TimeSpan.Zero, cancellationToken: Token);

        RegistryUpdate failed = Assert.Single(updates, u => u.Status == RegistryUpdateStatus.Failed);
        Assert.Equal(RegistryKind.IeeeMaL, failed.Source.Kind);
        Assert.Contains("403", failed.Error!.Message, StringComparison.Ordinal);
        Assert.Equal("Nest Labs Inc.", failed.Registry!.Entries["A00001"]);
        Assert.Equal(before, File.ReadAllText(FileOf("oui.csv")));
    }

    [Fact]
    public async Task Refuses_a_web_page_another_list_and_a_broken_connection() {
        Func<HttpResponseMessage>[] answers = [
            () => Text("<!DOCTYPE html><html><body>Please wait</body></html>"),
            () => Text(Published["oui36.csv"]),
            () => new HttpResponseMessage { Content = new StreamContent(new BrokenStream()) },
            () => throw new HttpRequestException("No such host"),
            () => throw new TaskCanceledException("Timeout"),
        ];
        foreach (Func<HttpResponseMessage> answer in answers) {
            _publishers.Answers["oui.csv"] = answer;

            RegistryUpdate update = await UpdateMaL();

            Assert.Equal((RegistryUpdateStatus.Failed, null), (update.Status, update.Registry));
            Assert.NotNull(update.Error);
        }

        Assert.Empty(_folder.Load());
    }

    [Fact]
    public async Task Stops_when_the_caller_cancels() {
        using CancellationTokenSource source = new();
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _folder.UpdateAsync(_client, cancellationToken: source.Token));
    }

    [Fact]
    public async Task Names_a_user_agent_unless_the_client_does() {
        await UpdateMaL();
        Assert.Equal("Mozilla/5.0 (compatible)", _publishers.UserAgent);

        _client.DefaultRequestHeaders.UserAgent.ParseAdd("Example/1.0");
        await UpdateMaL(TimeSpan.Zero);
        Assert.Equal("Example/1.0", _publishers.UserAgent);
    }

    [Fact]
    public void An_absent_folder_has_no_lists() => Assert.Empty(_folder.Load());

    private static HttpResponseMessage Text(string text) => new() { Content = new StringContent(text, Encoding.UTF8) };

    private async Task<RegistryUpdate> UpdateMaL(TimeSpan? maximumAge = null) =>
        Assert.Single(await _folder.UpdateAsync(_client, maximumAge, [RegistryKind.IeeeMaL], Token));

    private string FileOf(string name) => Path.Combine(_path, name);

    private sealed class Publishers : HttpMessageHandler {
        public Dictionary<string, Func<HttpResponseMessage>> Answers { get; } =
            Published.ToDictionary(p => p.Key, p => (Func<HttpResponseMessage>)(() => Text(p.Value)));

        public List<string> Asked { get; } = [];

        public string? UserAgent { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            cancellationToken.ThrowIfCancellationRequested();
            RegistrySource source = RegistryFolder.Sources.Single(s => s.Address == request.RequestUri);
            Asked.Add(source.FileName);
            UserAgent = request.Headers.UserAgent.ToString();
            return Task.FromResult(Answers[source.FileName]());
        }
    }

    /// <summary>A connection that is lost after the first bytes.</summary>
    private sealed class BrokenStream : MemoryStream {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<int>(new IOException("Connection lost"));
    }
}
