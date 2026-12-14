namespace Solana;

// Solana's reference save for multiplayer: a 100 % game (Julien's, chosen on 14/12/2026), the same for every player.
// Taken from Solana's site at each multiplayer game; the last one taken is kept beside the settings for when the site
// does not answer. Saves.Unpack checks what arrives, as for any save that comes from elsewhere.
// The zip on the site: the container's folder and its files, as Saves.Pack writes them (tools\coop-save.ps1).
static class CoopSave
{
    public const string Url = Api.Site + "download/coop-save.zip";
    static string Kept => Path.Combine(AppSettings.AppFolder, "coop-save.zip");

    public static byte[]? Get(Action<string> log)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            byte[] zip = http.GetByteArrayAsync(Url).GetAwaiter().GetResult();
            Directory.CreateDirectory(AppSettings.AppFolder);
            File.WriteAllBytes(Kept, zip);
            return zip;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            log("reference save not downloaded: " + ex.Message);
            return File.Exists(Kept) ? File.ReadAllBytes(Kept) : null;
        }
    }
}
