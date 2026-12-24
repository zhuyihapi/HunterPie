using HunterPie.Core.Client;
using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace HunterPie.Core.Remote;

public static class CDN
{
    private static readonly MonsterIconCache Icons = new(
        ClientInfo.GetPathFor("Assets/Monsters/Icons"),
        new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });

    public static Task<string?> GetMonsterIconUrl(string imageName) => Icons.GetAsync(imageName);

    public static Task<string> GetAsset(string uri) => Task.FromResult(string.Empty);

    public static Task GetFile(string path, string outPath) => Task.CompletedTask;
}

// Only the fixed monster icon endpoint is available in the offline client.
internal sealed class MonsterIconCache(string directory, HttpMessageHandler handler) : IDisposable
{
    private readonly HttpClient _client = new(handler)
    {
        BaseAddress = new Uri("https://cdn.hunterpie.com/Assets/Monsters/Icons/"),
        Timeout = TimeSpan.FromSeconds(5),
        MaxResponseContentBufferSize = 2 * 1024 * 1024
    };
    private readonly SemaphoreSlim _slots = new(3);
    private readonly ConcurrentDictionary<string, Lazy<Task<string?>>> _pending = new();
    private readonly ConcurrentDictionary<string, DateTime> _retryAfter = new();

    public Task<string?> GetAsync(string name)
    {
        if (string.IsNullOrEmpty(name) || !Regex.IsMatch(name, @"\A(Rise|World|Wilds)_([0-9]{1,6}|Unknown)\z"))
            return Task.FromResult<string?>(null);

        string path = Path.Combine(directory, name + ".png");
        if (File.Exists(path))
            return Task.FromResult<string?>(path);

        return _pending.GetOrAdd(name, key => new Lazy<Task<string?>>(
            () => DownloadAsync(key, path))).Value;
    }

    private async Task<string?> DownloadAsync(string name, string path)
    {
        await _slots.WaitAsync().ConfigureAwait(false);
        try
        {
            if (File.Exists(path))
                return path;
            if (_retryAfter.TryGetValue(name, out DateTime retry) && retry > DateTime.UtcNow)
                return null;

            _retryAfter[name] = DateTime.UtcNow.AddMinutes(1);
            using var response = await _client.GetAsync(name + ".png").ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK)
                return null;

            byte[] bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            if (!LooksLikeIcon(bytes))
                return null;

            Directory.CreateDirectory(directory);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllBytesAsync(temp, bytes).ConfigureAwait(false);
                File.Move(temp, path);
                _retryAfter.TryRemove(name, out _);
                return path;
            }
            finally
            {
                File.Delete(temp);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException
            or IOException or UnauthorizedAccessException)
        {
            return File.Exists(path) ? path : null;
        }
        finally
        {
            _pending.TryRemove(name, out _);
            _slots.Release();
        }
    }

    private static bool LooksLikeIcon(ReadOnlySpan<byte> data) =>
        data.Length >= 57 && data.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
        && data.Slice(12, 4).SequenceEqual("IHDR"u8)
        && BinaryPrimitives.ReadUInt32BigEndian(data[16..]) is > 0 and <= 4096
        && BinaryPrimitives.ReadUInt32BigEndian(data[20..]) is > 0 and <= 4096
        && data[^8..^4].SequenceEqual("IEND"u8);

    public void Dispose()
    {
        _client.Dispose();
        _slots.Dispose();
    }
}
