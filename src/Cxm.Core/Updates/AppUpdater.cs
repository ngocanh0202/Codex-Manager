using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cxm.Core.Updates;

public sealed record AppUpdate(string Version, Uri Page, Uri Installer, Uri Checksums);

public interface IAppUpdater
{
    string CurrentVersion { get; }
    /// <summary>Null when this is the newest version.</summary>
    Task<AppUpdate?> CheckAsync(CancellationToken ct);
    /// <summary>Returns the installer's path once its checksum is verified. Progress is 0 to 100.</summary>
    Task<string> DownloadAsync(AppUpdate update, Action<int> progress, CancellationToken ct);
}

/// <summary>Finds and downloads new versions from this project's GitHub releases. Nothing about the user is sent.</summary>
public sealed partial class AppUpdater : IAppUpdater
{
    public const string LatestRelease = "https://api.github.com/repos/ngocanh0202/Codex-Manager/releases/latest";
    private const string Downloads = "https://github.com/ngocanh0202/Codex-Manager/releases/download/";
    private readonly string _folder;
    private readonly HttpClient _http;

    public AppUpdater(string currentVersion, string folder, HttpMessageHandler? handler = null)
    {
        (CurrentVersion, _folder) = (currentVersion.Split('+')[0], folder);
        _http = new HttpClient(handler ?? new HttpClientHandler()) { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("CodexManager");
    }

    public string CurrentVersion { get; }

    [GeneratedRegex(@"^v?(\d+\.\d+\.\d+)$")]
    private static partial Regex ReleaseTag();

    public async Task<AppUpdate?> CheckAsync(CancellationToken ct)
    {
        const string failed = "Không kiểm tra được bản cập nhật. Hãy thử lại sau.";
        DeleteDownloads();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            using var response = await _http.GetAsync(LatestRelease, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound) return null; // nothing released yet
            response.EnsureSuccessStatusCode();
            var release = JsonElement.Parse(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
            if (ReleaseTag().Match(release.GetProperty("tag_name").GetString()!) is not { Success: true } tag) throw new CxmException(failed);
            var version = tag.Groups[1].Value;
            var current = CurrentVersion.Split('-');
            var order = Version.Parse(version).CompareTo(Version.Parse(current[0]));
            if (order < 0 || (order == 0 && current.Length == 1)) return null; // a "-beta" comes before the version itself
            return new AppUpdate(version, new Uri(release.GetProperty("html_url").GetString()!),
                Asset(release, $"CodexManager-Setup-{version}-x64.exe"), Asset(release, "SHA256SUMS.txt"));
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException
            || (error is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new CxmException(failed);
        }
    }

    private static Uri Asset(JsonElement release, string name)
    {
        var url = release.GetProperty("assets").EnumerateArray().Single(asset => asset.GetProperty("name").GetString() == name)
            .GetProperty("browser_download_url").GetString()!;
        return url.StartsWith(Downloads, StringComparison.Ordinal) ? new Uri(url) : throw new CxmException("Bản cập nhật có địa chỉ tải không hợp lệ.");
    }

    public async Task<string> DownloadAsync(AppUpdate update, Action<int> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(_folder);
        var name = Path.GetFileName(update.Installer.LocalPath);
        var file = Path.Combine(_folder, name);
        var verified = false;
        try
        {
            var sums = await _http.GetStringAsync(update.Checksums, ct).ConfigureAwait(false);
            var expected = sums.Split('\n').Select(line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                .FirstOrDefault(parts => parts.Length == 2 && parts[1].TrimStart('*') == name)?[0];
            await SaveAsync(update.Installer, file, progress, ct).ConfigureAwait(false);
            await using (var saved = File.OpenRead(file))
                verified = string.Equals(expected, Convert.ToHexString(await SHA256.HashDataAsync(saved, ct).ConfigureAwait(false)), StringComparison.OrdinalIgnoreCase);
            return verified ? file : throw new CxmException("Bộ cài tải về không khớp mã kiểm tra nên đã bị xóa. Hãy thử lại.");
        }
        catch (Exception error) when (error is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            throw new CxmException("Không tải được bản cập nhật. Hãy kiểm tra mạng rồi thử lại.");
        }
        finally { if (!verified) DeleteDownloads(); }
    }

    private async Task SaveAsync(Uri from, string file, Action<int> progress, CancellationToken ct)
    {
        using var response = await _http.GetAsync(from, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var target = File.Create(file);
        var buffer = new byte[128 * 1024];
        var (done, shown) = (0L, -1);
        for (int count; (count = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0;)
        {
            await target.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
            done += count;
            if (response.Content.Headers.ContentLength is not { } total || total == 0) continue;
            var percent = (int)(done * 100 / total);
            if (percent != shown) progress(shown = percent);
        }
    }

    private void DeleteDownloads()
    {
        if (!Directory.Exists(_folder)) return;
        foreach (var file in Directory.GetFiles(_folder, "CodexManager-Setup-*.exe"))
        {
            try { File.Delete(file); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* the installer is still running */ }
        }
    }
}
