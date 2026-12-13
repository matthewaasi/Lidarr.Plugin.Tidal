using System.Net;
using System.Reflection;
using System.Text.Json;
using NzbDrone.Common.Http;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Indexers.Tidal;
using NzbDrone.Plugin.Tidal;
using TidalSharp.Exceptions;

public static class TidalCountryChecks
{
    public static async Task Run()
    {
        var dataDirectory = Directory.CreateTempSubdirectory("tidal-country-checks-");

        try
        {
            var client = DispatchProxy.Create<IHttpClient, TidalTestHttpClient>();
            var handler = (TidalTestHttpClient)(object)client;
            TidalAPI.Initialize(dataDirectory.FullName, client, NLog.LogManager.GetCurrentClassLogger());
            var tidal = TidalAPI.Instance;

            foreach (var (sessionCountry, loginCountry, expected) in new[]
                     {
                         ("CA", "GB", "CA"),
                         ("", "GB", "GB"),
                         ("", " ", "US")
                     })
            {
                handler.SessionCountry = sessionCountry;
                await File.WriteAllTextAsync(Path.Combine(dataDirectory.FullName, "lastUser.json"),
                    JsonSerializer.Serialize(new
                    {
                        Data = new { access_token = "test", token_type = "Bearer", user = new { countryCode = loginCountry } },
                        IsPkce = true
                    }));

                if (!await tidal.Client.Login())
                    throw new Exception("Failed to restore synthetic Tidal login.");

                var searchUrl = tidal.GetAPIUrl("search");
                await tidal.Client.API.GetAlbum("123");

                if (!searchUrl.Contains($"countryCode={expected}&") ||
                    !handler.LastQuery.Split('&').Contains($"countryCode={expected}"))
                {
                    throw new Exception($"Expected {expected} in search and album requests.");
                }

                Console.WriteLine($"PASS: search and album lookup use {expected}");
            }

            handler.RateLimited = true;
            var albumRequestsBeforeRetry = handler.AlbumRequests;
            try
            {
                await tidal.Client.API.GetAlbum("123");
                throw new Exception("Expected a Tidal rate limit failure.");
            }
            catch (RateLimitedException) when (handler.AlbumRequests - albumRequestsBeforeRetry == 4)
            {
                Console.WriteLine("PASS: Tidal rate limit stops after three retries");
            }

            var search = new IndexerRequest("https://api.tidal.com/v1/search", HttpAccept.Json);
            var response = new IndexerResponse(search, new HttpResponse(search.HttpRequest, new HttpHeader(), """
                {
                    "albums": { "items": [{ "id": 10, "title": "Direct match", "audioQuality": "LOSSLESS",
                        "mediaMetadata": { "tags": ["LOSSLESS"] }, "artists": [{ "name": "Artist" }] }] },
                    "tracks": { "items": [{ "album": { "id": 20 } }, { "album": { "id": 30 } }] }
                }
                """));
            var parser = new TidalParser();
            albumRequestsBeforeRetry = handler.AlbumRequests;
            var firstPage = parser.ParseResponse(response);
            var nextPage = parser.ParseResponse(response);
            if (firstPage.Count != 3 || nextPage.Count != 3 ||
                firstPage.Any(release => release.Album != "Direct match") ||
                handler.AlbumRequests - albumRequestsBeforeRetry != 1)
            {
                throw new Exception("Expected direct album matches to survive one rate-limited lookup with no retry.");
            }

            Console.WriteLine("PASS: Tidal search retains direct albums and skips optional lookups after a rate limit");
        }
        finally
        {
            dataDirectory.Delete(recursive: true);
        }
    }
}

public class TidalTestHttpClient : DispatchProxy
{
    public string SessionCountry { get; set; }
    public string LastQuery { get; private set; }
    public bool RateLimited { get; set; }
    public int AlbumRequests { get; private set; }

    protected override object Invoke(MethodInfo method, object[] arguments)
    {
        if (method.Name != nameof(IHttpClient.ExecuteAsync) || arguments[0] is not HttpRequest request)
            throw new NotSupportedException(method.Name);

        LastQuery = request.Url.Query;
        var isSession = request.Url.Path.EndsWith("/sessions", StringComparison.Ordinal);
        if (!isSession)
            AlbumRequests++;

        var content = isSession
            ? JsonSerializer.Serialize(new { countryCode = SessionCountry, sessionId = "test" })
            : "{}";
        var status = RateLimited ? HttpStatusCode.TooManyRequests : HttpStatusCode.OK;
        return Task.FromResult(new HttpResponse(request, new HttpHeader(), content, status));
    }
}
