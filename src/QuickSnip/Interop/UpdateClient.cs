using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using QuickSnip.Core;

namespace QuickSnip.Interop;

/// <summary>
/// The app's only network call: one GET to GitHub's "latest release" endpoint. Never throws;
/// a failure is logged and reported as null so the tray app carries on.
/// </summary>
public static class UpdateClient
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 3,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(15),
            MaxResponseContentBufferSize = UpdateCheck.MaxResponseBytes,
        };
        // GitHub rejects API calls without a User-Agent.
        client.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("QuickSnip", UpdateCheck.Display(UpdateCheck.CurrentVersion).TrimStart('v')));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    /// <summary>The latest published release version, or null if it could not be found.</summary>
    public static async Task<Version?> FetchLatestAsync()
    {
        try
        {
            using var response = await Http.GetAsync(UpdateCheck.LatestReleaseApi).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                // 404 also covers a repo that is private or has no releases yet.
                Logger.Log($"Update check: GitHub answered {(int)response.StatusCode}.");
                return null;
            }
            string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            var latest = UpdateCheck.ParseLatestRelease(body);
            if (latest is null)
                Logger.Log("Update check: no usable release tag in GitHub's answer.");
            return latest;
        }
        catch (Exception ex)
        {
            Logger.Log($"Update check failed: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }
}
