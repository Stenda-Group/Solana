using System.Text.RegularExpressions;
using LeonidaSaveEditor.Format;

namespace Solana;

// One story save, as the game's load menu shows it. Id: its folder, relative to the title's data folder.
// Story and Total are percentages (0-100) read from the save's statistics; null when the save cannot be read.
sealed record SaveInfo(string Id, string Slot, string Title, bool Auto, string Date, double? Story, double? Total,
    long? PlayedMs, bool Active, string? Error);

// The saves of one data folder (data\7952987A): the ones the game sees, under saves\, and the ones put aside,
// under saves-disabled\. Nothing is ever edited or deleted: a save is moved between the two, or copied in.
// Reading them (the ASAV container, its statistics) is Leonida Save Editor's code, compiled in from its sources.
static class Saves
{
    // shortcut: the user folder larp creates; used only when a data folder holds no save yet.
    const string DefaultHome = @"saves\0009000000000001\00000000-0000-0000-0000-00007952987a";
    const string Shelf = "saves-disabled", Session = "saves-session";
    static readonly Regex Container = new(@"\ASARC\d{4}~[0-9a-f]+\z", RegexOptions.IgnoreCase);
    const uint Story = 0x5b5eeffe, Completion = 0xd3526971, StoryPart = 0xae6e9c22, TimePlayed = 0xfcf37417;
    static readonly Dictionary<string, (DateTime stamp, SaveInfo info)> Cache = new(StringComparer.OrdinalIgnoreCase);

    // Where the game keeps its saves: beside the containers already there.
    internal static string Home(string titleDir)
    {
        try
        {
            string saves = Path.Combine(titleDir, "saves");
            if (Directory.Exists(saves))
                foreach (var pattern in new[] { "SARC*~*", "*~*" })
                    if (Directory.EnumerateDirectories(saves, pattern, SearchOption.AllDirectories).FirstOrDefault() is { } any)
                        return Path.GetDirectoryName(any)!;
        }
        catch (IOException) { }
        return Path.Combine(titleDir, DefaultHome);
    }

    public static List<SaveInfo> List(string titleDir)
    {
        var list = new List<SaveInfo>();
        foreach (var (root, active) in new[] { (Path.Combine(titleDir, "saves"), true), (Path.Combine(titleDir, Shelf), false) })
        {
            if (!Directory.Exists(root)) continue;
            foreach (var file in SaveSlot.Conteneurs(root))
            {
                string folder = Path.GetDirectoryName(Path.GetDirectoryName(file))!;
                if (Container.IsMatch(Path.GetFileName(folder))) list.Add(Read(file, Path.GetRelativePath(titleDir, folder), active));
            }
        }
        return list.OrderByDescending(s => s.Active).ThenBy(s => s.Slot, StringComparer.OrdinalIgnoreCase).ThenByDescending(s => s.Date).ToList();
    }

    static SaveInfo Read(string file, string id, bool active)
    {
        var stamp = File.GetLastWriteTimeUtc(file);
        lock (Cache)
            if (Cache.TryGetValue(file, out var known) && known.stamp == stamp) return known.info with { Id = id, Active = active };
        string slot = Path.GetFileName(id).Split('~')[0];
        SaveInfo info;
        try
        {
            var save = SaveSlot.Ouvrir(file);
            string title = save.Asav.Titre;
            bool auto = title.StartsWith("(Auto)", StringComparison.OrdinalIgnoreCase);
            var (story, total, played) = Stats(save.Jsav.Document);
            info = new SaveInfo(id, slot, auto ? title[6..].Trim() : title, auto, save.Asav.EnregistreLe.ToString("o"), story, total, played, active, null);
        }
        catch (Exception ex) when (ex is FormatException or IOException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
        {
            // Still listed, so it can be put aside: with what the plain header says, when it says something.
            var head = SaveSlot.LireEntete(file);
            info = new SaveInfo(id, slot, head?.Titre ?? "", false, (head?.Date ?? File.GetLastWriteTime(file)).ToString("o"), null, null, null, active, ex.Message);
        }
        lock (Cache) Cache[file] = (stamp, info);
        return info;
    }

    // The three figures of the load menu, in the statistics block: (base, qualifier, owner) -> value.
    static (double? story, double? total, long? played) Stats(JsonTree doc)
    {
        double? story = null, total = null;
        long? played = null;
        JsonTreeNode? section = null;
        foreach (var block in doc.Racine["CodeSaveBlocks"]?.Enfants ?? [])
            foreach (var child in block.Enfants?.FirstOrDefault()?.Enfants ?? [])
                if (child.Cle == "$0x0635cbd9") section = child;
        var bases = section?["$0x50983a95"]?.Colonne;
        var qualifiers = section?["$0x592f1d24"]?.Colonne;
        var owners = section?["$0xe93457ea"]?.Colonne;
        if (section?.Enfants == null || bases == null || qualifiers == null || owners == null) return (null, null, null);
        uint? At(JsonTreeNode table, JsonTreeNode indices, int i) =>
            doc.Entier(indices[i]) is >= 0 and < int.MaxValue and var index && doc.Entier(table[(int)index]) is >= 0 and <= uint.MaxValue and var v ? (uint)v : null;
        foreach (var table in section.Enfants)
        {
            var values = table["$0x450ce2f0"]?.Colonne;
            var ib = table["$0x92f37a48"]?.Colonne;
            var iq = table["$0x4d20ff5b"]?.Colonne;
            var io = table["$0x46be9d78"]?.Colonne;
            if (values?.Enfants == null || ib == null || iq == null || io == null) continue;
            for (int i = 0; i < values.Enfants.Count; i++)
            {
                if (At(owners, io, i) != Story) continue;
                uint? b = At(bases, ib, i), q = At(qualifiers, iq, i);
                if (b == TimePlayed && q == 0) played ??= doc.Entier(values.Enfants[i]);
                if (b == Completion && q == StoryPart) story ??= doc.Reel(values.Enfants[i]);
                if (b == Completion && q == 0) total ??= doc.Reel(values.Enfants[i]);
            }
        }
        return (story, total, played);
    }

    static string Resolve(string titleDir, string id)
    {
        var parts = id.Split('\\');
        if ((parts[0] != "saves" && parts[0] != Shelf) || !Container.IsMatch(parts[^1])) throw new AppError("bad_path", id);
        string folder = Files.Guarded(titleDir, id);
        if (!Directory.Exists(folder)) throw new AppError("not_found", id);
        return folder;
    }

    static string ShelfSpot(string titleDir, string name) =>
        Path.Combine(Directory.CreateDirectory(Path.Combine(titleDir, Shelf, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}")).FullName, name);

    // Puts a save aside: the game no longer sees it, nothing is lost.
    public static void Disable(string titleDir, string id)
    {
        string folder = Resolve(titleDir, id);
        if (!id.StartsWith(@"saves\")) return;
        Directory.Move(folder, ShelfSpot(titleDir, Path.GetFileName(folder)));
    }

    // Gives a save back to the game. A slot holds one save: the one in place is put aside first.
    public static void Enable(string titleDir, string id)
    {
        string folder = Resolve(titleDir, id);
        if (id.StartsWith(@"saves\")) return;
        string home = Home(titleDir), target = Path.Combine(home, Path.GetFileName(folder));
        if (Directory.Exists(target)) Directory.Move(target, ShelfSpot(titleDir, Path.GetFileName(folder)));
        Directory.CreateDirectory(home);
        Directory.Move(folder, target);
        string shelf = Path.GetDirectoryName(folder)!;
        if (!Directory.EnumerateFileSystemEntries(shelf).Any()) Directory.Delete(shelf);
    }

    // For one game on a chosen save: every other save the game sees steps aside, in saves-session\, until Rejoin.
    // Returns how many stepped aside.
    public static int Only(string titleDir, string id)
    {
        string keep = Resolve(titleDir, id);
        if (!id.StartsWith(@"saves\")) throw new AppError("bad_path", id);
        int moved = 0;
        foreach (var other in List(titleDir).Where(s => s.Active).Select(s => Resolve(titleDir, s.Id)).Where(f => !f.Equals(keep, StringComparison.OrdinalIgnoreCase)))
        {
            string spot = Path.Combine(Directory.CreateDirectory(Path.Combine(titleDir, Session)).FullName, Path.GetFileName(other));
            if (Directory.Exists(spot)) continue;  // what an earlier game left there comes back first (Rejoin)
            Directory.Move(other, spot);
            moved++;
        }
        return moved;
    }

    // After that game: each save comes back to its slot. What the game wrote there meanwhile is put aside, as when
    // a save is given back by hand. Returns how many came back.
    public static int Rejoin(string titleDir)
    {
        string session = Path.Combine(titleDir, Session);
        if (!Directory.Exists(session)) return 0;
        string home = Home(titleDir);
        int back = 0;
        foreach (var folder in Directory.GetDirectories(session))
        {
            string target = Path.Combine(home, Path.GetFileName(folder));
            if (Directory.Exists(target)) Directory.Move(target, ShelfSpot(titleDir, Path.GetFileName(folder)));
            Directory.CreateDirectory(home);
            Directory.Move(folder, target);
            back++;
        }
        if (!Directory.EnumerateFileSystemEntries(session).Any()) Directory.Delete(session);
        return back;
    }

    // One save as a zip, to lend it: the container's folder and what it holds.
    public static byte[] Pack(string titleDir, string id)
    {
        string folder = Resolve(titleDir, id);
        using var memory = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(memory, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Take(MaxLentFiles + 1))
            {
                using var from = File.OpenRead(file);
                using var to = zip.CreateEntry(Path.GetFileName(folder) + "/" + Path.GetRelativePath(folder, file).Replace('\\', '/')).Open();
                from.CopyTo(to);
            }
        return memory.ToArray();
    }

    const int MaxLentFiles = 64;
    const long MaxLentBytes = 16 << 20;

    // A lent save, written under "into": it came from another player, so nothing is taken on trust. One container,
    // its files inside it, a few megabytes at most. Returns the container's folder.
    public static string Unpack(byte[] zip, string into)
    {
        try
        {
            using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(zip), System.IO.Compression.ZipArchiveMode.Read);
            var files = archive.Entries.Where(e => !e.FullName.EndsWith('/')).ToList();
            string name = files.FirstOrDefault()?.FullName.Split('/')[0] ?? "";
            if (files.Count is 0 or > MaxLentFiles || !Container.IsMatch(name) || files.Sum(e => e.Length) > MaxLentBytes
                || files.Any(e => !e.FullName.StartsWith(name + "/", StringComparison.Ordinal) || e.FullName.Contains('\\'))) throw new AppError("bad_save");
            Directory.CreateDirectory(into);
            foreach (var entry in files)
            {
                string target = Files.Guarded(into, entry.FullName.Replace('/', '\\'));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var from = entry.Open();
                using var to = File.Create(target);
                // The size an entry declares is not trusted either.
                var buffer = new byte[81920];
                long written = 0;
                for (int n; (n = from.Read(buffer, 0, buffer.Length)) > 0;)
                {
                    if ((written += n) > MaxLentBytes) throw new AppError("bad_save");
                    to.Write(buffer, 0, n);
                }
            }
            return Path.Combine(into, name);
        }
        catch (InvalidDataException) { throw new AppError("bad_save"); }
    }

    // A guest's own picture settings and in-game options, copied beside a lent save: only the progress is the host's.
    public static void BringSettings(string fromTitle, string toTitle)
    {
        foreach (var file in new[] { "settings.ini", "menu_style.ini" })
            if (File.Exists(Path.Combine(fromTitle, file))) File.Copy(Path.Combine(fromTitle, file), Path.Combine(toTitle, file), overwrite: true);
        string from = Home(fromTitle), to = Home(toTitle);
        if (!Directory.Exists(from)) return;
        foreach (var folder in Directory.EnumerateDirectories(from, "*~*").Where(f => !Container.IsMatch(Path.GetFileName(f))))
            if (!Directory.Exists(Path.Combine(to, Path.GetFileName(folder)))) CopyTree(folder, Path.Combine(to, Path.GetFileName(folder)));
    }

    // Sends a save to the Recycle Bin, never straight to nothing. False when it was given up.
    public static bool Delete(string titleDir, string id, Func<string, bool> recycle)
    {
        string folder = Resolve(titleDir, id);
        if (!recycle(folder)) return false;
        string shelf = Path.GetDirectoryName(folder)!;
        if (!id.StartsWith(@"saves\") && Directory.Exists(shelf) && !Directory.EnumerateFileSystemEntries(shelf).Any()) Directory.Delete(shelf);
        return true;
    }

    // Copies in every save found under a folder (a port's data folder, a downloaded "saves" folder...).
    // A save whose slot is free becomes active; the others arrive put aside. Returns how many were copied.
    public static int Import(string titleDir, string source)
    {
        string full = Path.GetFullPath(titleDir).TrimEnd('\\') + "\\";
        var found = SaveSlot.Conteneurs(Container.IsMatch(Path.GetFileName(source)) ? Path.GetDirectoryName(source)! : source)
            .Select(f => Path.GetDirectoryName(Path.GetDirectoryName(f))!)
            .Where(f => Container.IsMatch(Path.GetFileName(f)) && !Path.GetFullPath(f).StartsWith(full, StringComparison.OrdinalIgnoreCase))
            .Where(f => !Container.IsMatch(Path.GetFileName(source)) || Path.GetFullPath(f).Equals(Path.GetFullPath(source), StringComparison.OrdinalIgnoreCase))
            .Take(64).ToList();
        if (found.Count == 0) throw new AppError("no_saves", source);
        string home = Home(titleDir);
        foreach (var folder in found)
        {
            string name = Path.GetFileName(folder), target = Path.Combine(home, name);
            if (Directory.Exists(target)) target = ShelfSpot(titleDir, name);
            CopyTree(folder, target);
        }
        return found.Count;
    }

    // The date written in a save decides, not the files' times: a copy has the date of its original.
    public static bool Newer(string date, string than) =>
        DateTime.TryParse(date, null, System.Globalization.DateTimeStyles.RoundtripKind, out var a)
        && DateTime.TryParse(than, null, System.Globalization.DateTimeStyles.RoundtripKind, out var b) && a > b;

    // Brings one data folder up to date with another: each save the game sees in "from" that "to" lacks, or holds
    // with an older date, is copied over. The one replaced is kept, in saves-replaced\ (the game does not look there).
    // Returns how many were copied. shortcut: saves-replaced only grows (about 0.3 MB a save), prune it if it ever matters.
    public static int Sync(string fromTitle, string toTitle)
    {
        var theirs = List(toTitle).Where(s => s.Active).GroupBy(s => Path.GetFileName(s.Id), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        string stamp = $"{DateTime.Now:yyyyMMdd-HHmmss-fff}";
        int copied = 0;
        foreach (var save in List(fromTitle).Where(s => s.Active && s.Error == null))
        {
            string name = Path.GetFileName(save.Id);
            if (theirs.TryGetValue(name, out var held) && !Newer(save.Date, held.Date)) continue;
            string target = held == null ? Path.Combine(Home(toTitle), name) : Resolve(toTitle, held.Id);
            if (held != null) Directory.Move(target, Path.Combine(Directory.CreateDirectory(Path.Combine(toTitle, "saves-replaced", stamp)).FullName, name));
            CopyTree(Resolve(fromTitle, save.Id), target);
            copied++;
        }
        return copied;
    }

    internal static void CopyTree(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: false);
        foreach (var dir in Directory.EnumerateDirectories(source))
            if (!new DirectoryInfo(dir).Attributes.HasFlag(FileAttributes.ReparsePoint)) CopyTree(dir, Path.Combine(target, Path.GetFileName(dir)));
    }
}
