using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;

namespace Solana;

// Discord Rich Presence: while a game Solana started runs, the player's Discord card reads
//   Grand Theft Auto VI
//   Chapitre III - Joue avec Jason
//   VODKA 0.7.1 - Launcher Solana
// and in a multiplayer game "Multijoueur - 2 joueurs" over "Launcher Solana".
// on Discord's own "Grand Theft Auto VI" entry (its list of detectable games), through the local pipe the Discord
// desktop app opens (discord-ipc-N): no account, no network. Off in the main settings (AppSettings.DiscordPresence).
// The hero comes from SolanaPresence.asi, in the game; the chapter from the title of the last save (a mission's name).
// After VI Presence (git.gtahub.st/Fried/VI-Presence), which reads the same two things the same way.
sealed class Presence
{
    const string ClientId = "1445160676522856458";  // Discord's "Grand Theft Auto VI"

    public sealed record Card(string Details, string State, long Start);

    NamedPipeClientStream? _pipe;
    Card? _shown;
    int _nonce;

    // Called every few seconds: shows the card, or clears it (null). True when Discord took a new card.
    public bool Show(Card? card)
    {
        if (card == _shown) return false;
        try
        {
            if (card == null) { if (_pipe != null) Send(1, Activity(null)); }
            else
            {
                if (_pipe == null && !Connect()) return false;
                Send(1, Activity(card));
            }
            _shown = card;
            return card != null;
        }
        catch (Exception e) when (e is IOException or TimeoutException or ObjectDisposedException or InvalidOperationException)
        {
            Close();  // Discord closed or restarted: the next call connects again and sends it again
            return false;
        }
    }

    public void Close()
    {
        try { _pipe?.Dispose(); } catch (IOException) { }
        _pipe = null;
        _shown = null;
    }

    bool Connect()
    {
        for (int i = 0; i < 10; ++i)
        {
            var pipe = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);
            try { pipe.Connect(200); }
            catch (Exception e) when (e is TimeoutException or IOException) { pipe.Dispose(); continue; }
            _pipe = pipe;
            Send(0, new JsonObject { ["v"] = 1, ["client_id"] = ClientId });
            return true;
        }
        return false;
    }

    JsonObject Activity(Card? card) => new()
    {
        ["cmd"] = "SET_ACTIVITY",
        ["nonce"] = (++_nonce).ToString(),
        ["args"] = new JsonObject
        {
            ["pid"] = Environment.ProcessId,  // Discord clears the card by itself if Solana closes
            ["activity"] = card == null ? null : new JsonObject
            {
                ["type"] = 0,
                ["details"] = card.Details,
                ["state"] = card.State,
                ["timestamps"] = new JsonObject { ["start"] = card.Start },
            },
        },
    };

    // A frame: opcode, length, JSON. Discord answers each one; the answer is read so its pipe never fills up.
    void Send(int op, JsonObject body)
    {
        var json = Encoding.UTF8.GetBytes(body.ToJsonString());
        var frame = new byte[8 + json.Length];
        BitConverter.GetBytes(op).CopyTo(frame, 0);
        BitConverter.GetBytes(json.Length).CopyTo(frame, 4);
        json.CopyTo(frame, 8);
        _pipe!.Write(frame);
        _pipe.Flush();
        using var wait = new CancellationTokenSource(3000);
        var head = new byte[8];
        _pipe.ReadExactlyAsync(head, wait.Token).AsTask().GetAwaiter().GetResult();
        int answerOp = BitConverter.ToInt32(head, 0), length = BitConverter.ToInt32(head, 4);
        if (length is < 0 or > 1 << 20) throw new IOException("discord frame");
        var answer = new byte[length];
        _pipe.ReadExactlyAsync(answer, wait.Token).AsTask().GetAwaiter().GetResult();
        if (answerOp == 2) throw new IOException("discord closed: " + Encoding.UTF8.GetString(answer));
    }

    // ------------------------------------------------------------------ what the card says

    public static string Details(string language, string? chapter, string? hero)
    {
        string name = hero == "lucia" ? "Lucia" : hero == "jason" ? "Jason" : "";
        var (ch, playing, story) = language switch
        {
            "en" => ("Chapter", "Playing as", "Story Mode"),
            "es" => ("Capítulo", "Juega con", "Modo historia"),
            "it" => ("Capitolo", "Gioca con", "Modalità storia"),
            "ru" => ("Глава", "Играет за", "Сюжетный режим"),
            _ => ("Chapitre", "Joue avec", "Mode histoire"),
        };
        string who = name.Length > 0 ? $"{playing} {name}" : "";
        return chapter != null && who.Length > 0 ? $"{ch} {chapter} - {who}"
            : chapter != null ? $"{ch} {chapter}"
            : who.Length > 0 ? who : story;
    }

    public static string Multiplayer(string language, int players) => language switch
    {
        "en" => $"Multiplayer - {players} player{(players > 1 ? "s" : "")}",
        "es" => $"Multijugador - {players} jugador{(players > 1 ? "es" : "")}",
        "it" => $"Multigiocatore - {players} giocator{(players > 1 ? "i" : "e")}",
        "ru" => $"Мультиплеер - {players} {(players > 1 ? "игрока" : "игрок")}",  // 2 to 4: игрока
        _ => $"Multijoueur - {players} joueur{(players > 1 ? "s" : "")}",
    };

    public const string Launcher = "Launcher Solana";

    public static string State(PortInfo port) => $"{port.Kind} {port.Version}".Trim() + " - Launcher Solana";

    // The hero SolanaPresence.asi saw in this game: nothing from an earlier game (the file is older than it).
    public static string? Hero(PortInfo port, DateTime gameStartUtc)
    {
        string file = Path.Combine(Ports.ModsDir(port), "SolanaPresence.txt");
        try
        {
            if (!File.Exists(file) || File.GetLastWriteTimeUtc(file) < gameStartUtc.AddSeconds(-5)) return null;
            string who = File.ReadAllText(file).Trim();
            return who is "jason" or "lucia" ? who : null;
        }
        catch (IOException) { return null; }
    }

    // The chapter of the most recent save the game sees: its title is the mission it was made at.
    public static string? Chapter(string? titleDir)
    {
        if (titleDir == null) return null;
        string root = Path.Combine(titleDir, "saves");
        if (!Directory.Exists(root)) return null;
        (string Titre, DateTime Date)? last = null;
        foreach (var file in LeonidaSaveEditor.Format.SaveSlot.Conteneurs(root))
            if (LeonidaSaveEditor.Format.SaveSlot.LireEntete(file) is { } head && !NotStory.Contains(head.Titre) && (last == null || head.Date > last.Value.Date)) last = head;
        return last == null ? null : ChapterOf(last.Value.Titre);
    }

    // The game's own containers, which sit beside the saves and are written as often: not a place in the story.
    static readonly HashSet<string> NotStory = new(StringComparer.OrdinalIgnoreCase) { "Profile Settings", "Player" };

    public static string? ChapterOf(string title)
    {
        if (title.StartsWith("(Auto)", StringComparison.OrdinalIgnoreCase)) title = title[6..].Trim();
        return Missions.TryGetValue(title.Trim(), out int n) ? new[] { "I", "II", "III", "IV", "V" }[n - 1] : null;
    }

    // The story missions by chapter, as the game names them in English (gamebrief.net and gmtreks.com mission lists,
    // 14/12/2026). shortcut: English titles only, a game in another language shows the hero without the chapter;
    // add the titles of other languages here when they are known.
    static readonly Dictionary<string, int> Missions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Prologue"] = 1, ["Gone Fishing"] = 1, ["Gear Up"] = 1, ["Just a Scratch"] = 1, ["Lab Fees"] = 1,
        ["Unwanted Attention"] = 1, ["Pipework"] = 1, ["Hey Arnold!"] = 1, ["Island Dreams"] = 1, ["Feng Shui"] = 1,
        ["Coming Home"] = 1, ["Buck Me"] = 1, ["Clean Up After Donnie"] = 1, ["Donnie's Drop"] = 1, ["Down to Earth"] = 1,
        ["Clear Skies"] = 1, ["Day Release"] = 1, ["Swamped"] = 1, ["Don Gone"] = 1, ["Recalibration"] = 1,
        ["Tourist Trap"] = 1, ["Home Sweet Home"] = 1, ["Discharge Time"] = 1, ["Building a Life"] = 1,
        ["Jason's House Repairs"] = 1, ["Clock Out"] = 1, ["Get Lucia's Clothes"] = 1, ["Get The Chop"] = 1,
        ["Buy Lucia a Necklace"] = 1, ["Buy Flowers"] = 1, ["Pick Up Groceries"] = 1, ["Donnie's Lost Drugs"] = 1,
        ["Save for the Future"] = 1, ["Deposit Cash Into BuckMe"] = 1, ["Kill or Spare Arnold"] = 1,

        ["What's in the Bag?"] = 2, ["Ambulance Chaser"] = 2, ["Just Moved In"] = 2, ["Girls' Trip"] = 2, ["Moses"] = 2,
        ["Daily Driver"] = 2, ["Slam Dunk"] = 2, ["Breakfast Run"] = 2, ["Coffee Break"] = 2, ["Afternoon Delight"] = 2,
        ["Checking Out"] = 2, ["Overnight Charges"] = 2, ["Thrillbillies"] = 2, ["Twist Wrist, Smash, Grab"] = 2,
        ["New Look"] = 2, ["How Do I Look?"] = 2, ["Behind on Payments"] = 2, ["Hit Kingpin Bowling"] = 2,
        ["Veteran Hunted"] = 2, ["Hit Avery Pawn"] = 2, ["Pick Up A Gun"] = 2, ["Take Care of Jason"] = 2,

        ["Welcome to Vice City"] = 3, ["Dealer's Choice"] = 3, ["Meet the Heders"] = 3, ["Dubious Provenance"] = 3,
        ["Mami Knows Best"] = 3, ["South Leonida Real Estate"] = 3, ["Tyrone"] = 3, ["Here, Kitty Kitty"] = 3,
        ["Car Service"] = 3, ["Top Billing"] = 3, ["Boobie Time"] = 3, ["First Impressions"] = 3, ["Caught Slipping"] = 3,
        ["Crosstown Traffic"] = 3, ["Credit Check"] = 3, ["Steal the Zorrusso for Randy"] = 3,
        ["Sinfrontera National Bank"] = 3, ["Security Expert"] = 3, ["Ride or Die"] = 3, ["Company Property"] = 3,
        ["The Missing Link"] = 3, ["Safe Word"] = 3, ["Cooties"] = 3, ["Bricked Up"] = 3, ["Hidden Charges"] = 3,
        ["The Cartel Heist"] = 3, ["Kitty Litter Labs"] = 3, ["Spin on This"] = 3, ["Yasmani's Jewelry Jobs"] = 3,
        ["Buddy?"] = 3,

        ["Ocean Beach"] = 4, ["Another Life"] = 4, ["Company Cars"] = 4, ["Lawyer Up"] = 4, ["Party Hard"] = 4,
        ["Heavy Lifting"] = 4, ["Photo/Shoot"] = 4, ["Making Gainz"] = 4, ["Watch It"] = 4, ["Cash Injections"] = 4,
        ["Amateur Hour"] = 4, ["Dirty Work"] = 4, ["Too Much Baggage"] = 4, ["Adventures in Babysitting"] = 4,
        ["Fresh Evidence"] = 4, ["Power Play"] = 4, ["Child's Play"] = 4, ["Headliners"] = 4, ["Close Surveillance"] = 4,
        ["Delivery Method"] = 4, ["Team Building"] = 4, ["Fully Catered"] = 4, ["VCIA Takedown"] = 4, ["Sunset"] = 4,
        ["Starting From Zero"] = 4, ["Pool Day"] = 4,

        ["Bird in the Hand"] = 5, ["Taking Liberties"] = 5, ["VC Baby"] = 5, ["Doggie Bag"] = 5,
        ["Operation Savage Glory"] = 5, ["Protective Custody"] = 5, ["The End of the Road"] = 5, ["End of the Road"] = 5,
        ["Конец пути"] = 5,  // the Russian game's "The End of the Road" (Solana's reference save)
    };
}
