using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Solana;

// Solana's own server (accounts, friends, the list of hosted games, what the home page shows).
// One address, one JSON question, one JSON answer: { ok: true, ... } or { ok: false, code, field }.
static class Api
{
    public const string Site = "https://stenda.fr/apps/solana/";
    // SOLANA_API: another server, for trials.
    static string Endpoint => Environment.GetEnvironmentVariable("SOLANA_API") is { Length: > 0 } other ? other : Site + "api/api.php";
    static readonly HttpClient Http = Client();

    static HttpClient Client()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Solana/" + Bridge.Version);
        http.DefaultRequestHeaders.Add("X-Solana", "1");
        return http;
    }

    // The answer, or an AppError: "offline" when the server cannot be reached, else "api_<code>" with the field at fault.
    public static JsonObject Call(string action, JsonObject? body = null, string? token = null)
    {
        body ??= new JsonObject();
        body["action"] = action;
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        if (!string.IsNullOrEmpty(token))
        {
            request.Headers.Authorization = new("Bearer", token);
            request.Headers.Add("X-Solana-Token", token);  // some hosts drop Authorization on the way to PHP
        }
        JsonObject? answer;
        try
        {
            using var response = Http.Send(request);
            using var reader = new StreamReader(response.Content.ReadAsStream(), Encoding.UTF8);
            answer = JsonNode.Parse(reader.ReadToEnd()) as JsonObject;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or JsonException) { throw new AppError("offline"); }
        if (answer == null) throw new AppError("offline");
        if (answer["ok"]?.GetValue<bool>() != true)
            throw new AppError("api_" + (answer["code"]?.GetValue<string>() ?? "server"), answer["field"]?.GetValue<string>() ?? "");
        return answer;
    }

    // One file sent as a form (a lent save): the one call that is not JSON.
    public static void Upload(string action, string field, byte[] file, string token)
    {
        using var form = new MultipartFormDataContent { { new StringContent(action), "action" } };
        var part = new ByteArrayContent(file);
        part.Headers.ContentType = new("application/zip");
        form.Add(part, field, field + ".zip");
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = form };
        request.Headers.Authorization = new("Bearer", token);
        request.Headers.Add("X-Solana-Token", token);
        try
        {
            using var response = Http.Send(request);
            using var reader = new StreamReader(response.Content.ReadAsStream(), Encoding.UTF8);
            var answer = JsonNode.Parse(reader.ReadToEnd()) as JsonObject;
            if (answer?["ok"]?.GetValue<bool>() != true) throw new AppError("api_" + (answer?["code"]?.GetValue<string>() ?? "server"));
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or JsonException) { throw new AppError("offline"); }
    }

    // The session's token is kept in the settings file, readable by this Windows user only (DPAPI).
    public static string Protect(string token) =>
        token.Length == 0 ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser));

    public static string Unprotect(string kept)
    {
        try { return kept.Length == 0 ? "" : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(kept), null, DataProtectionScope.CurrentUser)); }
        catch (Exception ex) when (ex is CryptographicException or FormatException) { return ""; }
    }
}
