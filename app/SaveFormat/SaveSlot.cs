using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace LeonidaSaveEditor.Format;

/// <summary>
/// Une sauvegarde d'histoire ouverte. Sur Xbox (et sur PC, qui a le même
/// format), elle vit dans un conteneur « SARCnnnn~… » : un dossier de version
/// (« v268 ») qui contient le blob « 0 » (Save Game Data), le blob « 1 »
/// (Save Game Header, 296 octets) et un « manifest ». Le blob « 1 » répète la
/// taille du « 0 » et ses deux tailles internes : on les tient à jour quand la
/// sauvegarde change de longueur.
/// </summary>
internal sealed partial class SaveSlot
{
    public string Fichier0 { get; }
    public string Dossier => Path.GetDirectoryName(Fichier0)!;
    public string Fichier1 => Path.Combine(Dossier, "1");
    /// <summary>« SARC0015 » quand le fichier est dans son conteneur, sinon le nom du fichier.</summary>
    public string NomConteneur { get; }
    /// <summary>Vrai quand le « 0 » est dans un vrai dossier de conteneur (avec son « 1 »).</summary>
    public bool DansConteneur => Path.GetFileName(Fichier0) == "0" && File.Exists(Fichier1);

    public Asav Asav { get; private set; }
    public Jsav Jsav { get; private set; }

    /// <summary>Remarque si le blob « 1 » ne correspond pas au « 0 » (sans être bloquant).</summary>
    public string? AvertissementEntete { get; private set; }

    private SaveSlot(string fichier0, Asav asav, Jsav jsav)
    {
        Fichier0 = fichier0;
        Asav = asav;
        Jsav = jsav;
        var conteneur = Path.GetFileName(Path.GetDirectoryName(Dossier)) ?? "";
        NomConteneur = conteneur.StartsWith("SARC", StringComparison.OrdinalIgnoreCase)
            ? conteneur.Split('~')[0]
            : Path.GetFileName(fichier0);
    }

    /// <summary>Ouvre une sauvegarde à partir du fichier « 0 » ou de son dossier de version.</summary>
    public static SaveSlot Ouvrir(string chemin)
    {
        string f0 = Directory.Exists(chemin) ? Path.Combine(chemin, "0") : chemin;
        var asav = LireFichier(f0);
        var jsav = Jsav.Lire(asav.Jsav);
        var e = new SaveSlot(Path.GetFullPath(f0), asav, jsav);
        e.VerifierEntete();
        return e;
    }

    /// <summary>Un conteneur ASAV, ou un JSAV déjà déchiffré (PS5, GarlicSaves) avec son chives.dat à côté.</summary>
    private static Asav LireFichier(string f0)
    {
        var octets = File.ReadAllBytes(f0);
        if (!octets.AsSpan().StartsWith("JSAV"u8)) return Asav.Lire(octets);
        string chives = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(f0))!, "chives.dat");
        return Asav.LireNu(octets, File.Exists(chives) ? File.ReadAllBytes(chives) : null, File.GetLastWriteTime(f0));
    }

    /// <summary>Des modifications attendent d'être écrites (dans le document ou déjà recomposées).</summary>
    public bool ADesModifications =>
        Jsav.Document.NombreModifs > 0 || !Jsav.Octets.AsSpan().SequenceEqual(Asav.Jsav);

    /// <summary>
    /// Recompose le JSAV avec les modifications en attente et repart de lui,
    /// en mémoire seulement (sert quand on doit agrandir des tableaux).
    /// </summary>
    public void Recomposer()
    {
        if (Jsav.Document.NombreModifs == 0) return;
        Jsav = Jsav.Lire(Jsav.Reconstruire());
    }

    /// <summary>Oublie tout ce qui n'a pas été écrit.</summary>
    public void ToutAnnuler()
    {
        Jsav = Jsav.Lire(Asav.Jsav);
    }

    private void VerifierEntete()
    {
        AvertissementEntete = null;
        if (!DansConteneur) return;
        var b = File.ReadAllBytes(Fichier1);
        if (b.Length != TailleEnteteConteneur || !b.AsSpan().SequenceEqual(EnteteConteneur(Asav.Brut, b)))
            AvertissementEntete = "entete_decale";
    }

    private const int TailleEnteteConteneur = 296;

    /// <summary>
    /// Le blob « 1 » (Save Game Header) tel que le jeu le déduit du « 0 » : taille
    /// et somme Jenkins du « 0 » entier, date, valeur de liste, tailles internes
    /// et titre recopiés de l'en-tête ASAV, puis une somme Jenkins enchaînée sur
    /// ces champs. Sans ces deux sommes à jour, le jeu ignore la sauvegarde.
    /// </summary>
    internal static byte[] EnteteConteneur(byte[] donnees, byte[] ancien)
    {
        var b = new byte[TailleEnteteConteneur];
        BinaryPrimitives.WriteUInt32LittleEndian(b, U32(ancien, 0));
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), (uint)donnees.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8), Asav.Joaat(donnees, 0));
        donnees.AsSpan(0x20, 8).CopyTo(b.AsSpan(0x10));
        donnees.AsSpan(0x154, 4).CopyTo(b.AsSpan(0x18));
        donnees.AsSpan(0x18, 8).CopyTo(b.AsSpan(0x1c));
        donnees.AsSpan(0x28, 0x100).CopyTo(b.AsSpan(0x24));
        uint h = 0;
        foreach (var (debut, fin) in new[] { (0x10, 0x18), (0x24, 0x124), (0x18, 0x1c), (0x1c, 0x20), (0x20, 0x24), (0x08, 0x0c) })
            h = Asav.Joaat(b.AsSpan(debut, fin - debut), h);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(0x0c), h);
        return b;
    }

    private static uint U32(byte[] a, int i) => BinaryPrimitives.ReadUInt32LittleEndian(a.AsSpan(i));

    /// <summary>
    /// Écrit les modifications : copie de sécurité d'abord (tout le dossier de
    /// version quand on est dans un conteneur), puis nouveau « 0 » et « 1 »
    /// recalé. Rend le dossier de la copie de sécurité.
    /// </summary>
    public string Enregistrer(string dossierCopies)
    {
        var jsav = Jsav.Reconstruire();
        var nouveau = Asav.Reconstruire(jsav);

        // 1. Copie de sécurité avant toute écriture.
        string copie = CopieDeSecurite(dossierCopies);

        // 2. En-tête du conteneur : taille du fichier et tailles internes.
        if (DansConteneur)
        {
            var b = File.ReadAllBytes(Fichier1);
            if (b.Length == TailleEnteteConteneur)
                EcrireSur(Fichier1, EnteteConteneur(nouveau, b));
        }

        // 3. La sauvegarde elle-même, écrite à côté puis substituée. Un fichier plus long
        //    que son conteneur (memory.dat de la PS5, 2 Mio) garde sa taille et ses octets de fin.
        var surDisque = File.ReadAllBytes(Fichier0);
        if (surDisque.Length > Asav.Brut.Length)
        {
            if (nouveau.Length > surDisque.Length) throw new InvalidOperationException("trop_gros_ps5");
            nouveau.CopyTo(surDisque, 0);
            nouveau = surDisque;
        }
        EcrireSur(Fichier0, nouveau);

        // 4. Relecture depuis le disque : l'état affiché est celui du fichier.
        Asav = LireFichier(Fichier0);
        Jsav = Jsav.Lire(Asav.Jsav);
        VerifierEntete();
        return copie;
    }

    /// <summary>Copie le fichier (ou tout le dossier de version) dans un dossier horodaté.</summary>
    public string CopieDeSecurite(string dossierCopies)
    {
        string nom = DansConteneur ? $"{NomConteneur}_{Path.GetFileName(Dossier)}" : NomConteneur;
        string copie = Path.Combine(dossierCopies, $"{DateTime.Now:yyyy-MM-dd_HH-mm-ss}_{Nettoyer(nom)}");
        Directory.CreateDirectory(copie);
        var fichiers = DansConteneur ? Directory.GetFiles(Dossier) : [Fichier0];
        foreach (var f in fichiers)
            File.Copy(f, Path.Combine(copie, Path.GetFileName(f)), overwrite: false);
        File.WriteAllText(Path.Combine(copie, "origine.txt"), Fichier0);
        return copie;
    }

    private static string Nettoyer(string s) =>
        string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    /// <summary>Exporte le JSON tel qu'il serait enregistré.</summary>
    public void ExporterJson(string chemin) => File.WriteAllBytes(chemin, Jsav.Document.Appliquer());

    private static void EcrireSur(string chemin, byte[] octets)
    {
        string tmp = chemin + ".ecriture";
        File.WriteAllBytes(tmp, octets);
        File.Move(tmp, chemin, overwrite: true);
    }

    // ---- Recherche des conteneurs sous un dossier ----

    /// <summary>Tous les conteneurs SARC sous un dossier « saves » : leur version la plus récente.</summary>
    public static List<string> Conteneurs(string racine)
    {
        var liste = new List<string>();
        IEnumerable<string> conteneurs;
        try { conteneurs = Directory.EnumerateDirectories(racine, "SARC*~*", SearchOption.AllDirectories).ToList(); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return liste; }

        foreach (var c in conteneurs)
        {
            var version = Directory.GetDirectories(c)
                .Select(d => (d, m: VersionRegex().Match(Path.GetFileName(d))))
                .Where(x => x.m.Success && File.Exists(Path.Combine(x.d, "0")))
                .OrderByDescending(x => int.Parse(x.m.Groups[1].Value))
                .Select(x => x.d).FirstOrDefault();
            if (version != null) liste.Add(Path.Combine(version, "0"));
        }
        return liste;
    }

    /// <summary>SaveReader rapide de l'en-tête seul (titre et date), sans déchiffrer.</summary>
    public static (string Titre, DateTime Date)? LireEntete(string fichier0)
    {
        try
        {
            using var f = File.OpenRead(fichier0);
            var a = new byte[300];
            if (f.Read(a, 0, a.Length) < a.Length || Encoding.ASCII.GetString(a, 0, 4) != "ASAV") return null;
            return (Encoding.Unicode.GetString(a, 40, 256).Split('\0')[0],
                DateTimeOffset.FromUnixTimeSeconds(U32(a, 32)).LocalDateTime);
        }
        catch (IOException) { return null; }
    }

    [GeneratedRegex(@"^v(\d+)$")]
    private static partial Regex VersionRegex();
}
