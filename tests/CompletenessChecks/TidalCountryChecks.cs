using System.Net;
using System.Reflection;
using System.Text.Json;
using NzbDrone.Common.Http;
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
            catch (APIException) when (handler.AlbumRequests - albumRequestsBeforeRetry == 4)
            {
                Console.WriteLine("PASS: Tidal rate limit stops after three retries");
            }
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
