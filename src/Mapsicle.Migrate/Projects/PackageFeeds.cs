using System.Net;
using System.Text.Json;

namespace Mapsicle.Migrate.Projects;

/// <summary>
/// Reads version lists and nuspec files over HTTP: from the feed given with --source first, when that
/// is a URL, and from nuget.org for what it does not have.
/// </summary>
internal sealed class PackageFeeds : IDisposable
{
    private const string NuGetOrg = "https://api.nuget.org/v3-flatcontainer/";
    private const int Attempts = 3;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private string? _problem;
    private volatile bool _down;
    private readonly Lazy<Task<IReadOnlyList<string>>> _bases;

    public PackageFeeds(string? source)
        => _bases = new(async () => source is not null && await BaseAddressAsync(source) is { } first ? [first, NuGetOrg] : [NuGetOrg]);

    public async Task<string?> ProblemAsync()
    {
        await _bases.Value;
        return _problem;
    }

    public async Task<string?> NuspecAsync(string id, string version)
    {
        foreach (var address in await _bases.Value)
        {
            if (version.Length > 0 && !version.Contains('*') && await GetAsync(NuspecUrl(address, id, version)) is { } exact)
                return exact;
            if (ChooseVersion(await PublishedAsync(address, id), version) is { } resolved && await GetAsync(NuspecUrl(address, id, resolved)) is { } nuspec)
                return nuspec;
        }
        return null;
    }

    public async Task<byte[]?> PackageAsync(string id, string version)
    {
        foreach (var address in await _bases.Value)
        {
            if (version.Length > 0 && !version.Contains('*') && await GetAsync(PackageUrl(address, id, version), c => c.ReadAsByteArrayAsync()) is { } exact)
                return exact;
            if (ChooseVersion(await PublishedAsync(address, id), version) is { } resolved && await GetAsync(PackageUrl(address, id, resolved), c => c.ReadAsByteArrayAsync()) is { } package)
                return package;
        }
        return null;
    }

    public async Task<string?> NewestAsync(string id)
    {
        foreach (var address in await _bases.Value)
        {
            if ((await PublishedAsync(address, id)).LastOrDefault() is { } newest)
                return newest;
        }
        return null;
    }

    /// <summary>
    /// The version a restore would take: the newest one a floating version allows, and otherwise the
    /// lowest one that is not below what was asked for, since not every number was published.
    /// </summary>
    internal static string? ChooseVersion(IReadOnlyList<string> versions, string asked)
    {
        if (asked.Length == 0)
            return versions.Count > 0 ? versions[0] : null;
        if (asked.Contains('*'))
        {
            var prefix = asked.TrimEnd('*');
            return versions.LastOrDefault(v => v.StartsWith(prefix, StringComparison.Ordinal));
        }
        return PackageVersionNumber.Lowest(asked) is { } lowest ? versions.FirstOrDefault(v => PackageVersionNumber.Lowest(v) >= lowest) : null;
    }

    private static string NuspecUrl(string address, string id, string version) => $"{address}{id}/{version}/{id}.nuspec";

    private static string PackageUrl(string address, string id, string version) => $"{address}{id}/{version}/{id}.{version}.nupkg";

    private async Task<IReadOnlyList<string>> PublishedAsync(string address, string id)
    {
        if (await GetAsync($"{address}{id}/index.json") is not { } index)
            return [];
        try
        {
            using var document = JsonDocument.Parse(index);
            return document.RootElement.GetProperty("versions").EnumerateArray().Select(v => v.GetString()!).Where(v => !v.Contains('-')).ToList();
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return [];
        }
    }

    /// <summary>Where a v3 feed keeps its packages, from its service index.</summary>
    private async Task<string?> BaseAddressAsync(string source)
    {
        // Credentials in a URL are left out of anything that is printed.
        var shown = Uri.TryCreate(source, UriKind.Absolute, out var uri) ? $"{uri.Scheme}://{uri.Authority}{uri.AbsolutePath}" : source;
        if (uri is null || uri.Scheme is not ("http" or "https"))
        {
            _problem = $"{shown} is neither a folder nor an http address";
            return null;
        }
        try
        {
            using var response = await _http.GetAsync(uri);
            if (!response.IsSuccessStatusCode)
            {
                _problem = $"{shown} answered {(int)response.StatusCode}";
                return null;
            }
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            foreach (var resource in document.RootElement.GetProperty("resources").EnumerateArray())
            {
                if (resource.GetProperty("@type").GetString() == "PackageBaseAddress/3.0.0" && resource.GetProperty("@id").GetString() is { } address)
                    return address.TrimEnd('/') + "/";
            }
            _problem = $"{shown} is not a v3 feed that lists PackageBaseAddress/3.0.0";
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            _problem = $"{shown} could not be read ({error.Message})";
        }
        return null;
    }

    private Task<string?> GetAsync(string url) => GetAsync(url, c => c.ReadAsStringAsync());

    private async Task<T?> GetAsync<T>(string url, Func<HttpContent, Task<T>> read) where T : class
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var response = await _http.GetAsync(url);
                if (!Passing(response.StatusCode))
                {
                    _down = false;
                    return response.StatusCode == HttpStatusCode.OK ? await read(response.Content) : null;
                }
            }
            catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
            {
            }
            // Without a network every request fails, so only the first ones are worth the wait.
            if (attempt == Attempts || _down)
            {
                _down = true;
                return null;
            }
            await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt));
        }
    }

    private static bool Passing(HttpStatusCode status) => status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || (int)status >= 500;

    public void Dispose() => _http.Dispose();
}
