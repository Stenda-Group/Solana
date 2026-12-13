using System.Buffers.Binary;
using System.Text;

namespace LeonidaSaveEditor.Format;

/// <summary>
/// Le contenu déchiffré : « JSAV », version 3, nombre de blocs « code » et
/// « script », un index de 20 octets par bloc (hachage, 2 mots, position,
/// taille), puis un document JSON { CodeSaveBlocks, ScriptSaveBlocks }.
/// Chaque entrée de l'index désigne un morceau du JSON : quand une valeur
/// change de longueur, les positions et tailles se recalculent.
/// </summary>
internal sealed class Jsav
{
    public byte[] Octets { get; }
    public int NombreCode { get; }
    public int NombreScript { get; }
    public int DebutCorps { get; }
    public JsonTree Document { get; }

    private const int TailleEntree = 20;

    private Jsav(byte[] octets, int nc, int ns, int debutCorps, JsonTree doc)
    {
        Octets = octets; NombreCode = nc; NombreScript = ns; DebutCorps = debutCorps; Document = doc;
    }

    private static uint U32(byte[] a, int i) => BinaryPrimitives.ReadUInt32LittleEndian(a.AsSpan(i));

    public static Jsav Lire(byte[] j)
    {
        if (j.Length < 16 || Encoding.ASCII.GetString(j, 0, 4) != "JSAV" || U32(j, 4) != 3)
            throw new FormatException("Format JSAV non pris en charge.");
        int nc = (int)U32(j, 8), ns = (int)U32(j, 12);
        int finIndex = 16 + TailleEntree * (nc + ns);
        if (finIndex >= j.Length) throw new FormatException("Index JSAV invalide.");

        int debut = finIndex;
        while (debut < j.Length && j[debut] != '{') debut++;
        int fin = j.Length;
        while (fin > debut && j[fin - 1] == 0) fin--;
        var doc = new JsonTree(j[debut..fin]);

        var code = doc.Racine["CodeSaveBlocks"];
        var script = doc.Racine["ScriptSaveBlocks"];
        if (code?.Genre != JsonKind.Tableau || script?.Genre != JsonKind.Tableau)
            throw new FormatException("Blocs de jeu de GTA VI attendus.");
        if (code.Enfants!.Count != nc || script.Enfants!.Count != ns)
            throw new FormatException("Le nombre de blocs ne correspond pas à l'index.");

        // Chaque entrée doit tomber sur un bloc dont la première clé interne est son hachage.
        for (int i = 0; i < nc + ns; i++)
        {
            int e = 16 + TailleEntree * i;
            int pos = (int)U32(j, e + 12), taille = (int)U32(j, e + 16);
            if (pos < finIndex || taille <= 0 || pos + taille > j.Length)
                throw new FormatException("Position de bloc invalide dans l'index.");
            var bloc = (i < nc ? code.Enfants[i] : script.Enfants[i - nc]);
            if (bloc.Debut + debut != pos || bloc.Fin + debut != pos + taille)
                throw new FormatException("L'index ne correspond pas aux blocs du document.");
            string attendu = "$0x" + U32(j, e).ToString("x8");
            if (bloc.Enfants?.FirstOrDefault()?.Enfants?.FirstOrDefault()?.Cle != attendu)
                throw new FormatException("Hachage de bloc incohérent.");
        }
        return new Jsav(j, nc, ns, debut, doc);
    }

    /// <summary>Hachage (clé « $0x… ») du bloc n° i de l'index.</summary>
    public uint HachageBloc(int i) => U32(Octets, 16 + TailleEntree * i);

    /// <summary>Recompose un JSAV avec les modifications en attente du document.</summary>
    public byte[] Reconstruire()
    {
        var remplacements = Document.Remplacements();
        var corps = Document.Appliquer();
        int longueur = DebutCorps + corps.Length;
        // Remplissage de zéros jusqu'au multiple de 16 suivant, comme le jeu.
        var sortie = new byte[longueur + 16 - longueur % 16];
        Octets.AsSpan(0, DebutCorps).CopyTo(sortie);
        corps.CopyTo(sortie, DebutCorps);

        int nombre = NombreCode + NombreScript;
        var places = new int[remplacements.Count];
        for (int i = 0; i < nombre; i++)
        {
            int e = 16 + TailleEntree * i + 12;
            int pos = (int)U32(Octets, e), taille = (int)U32(Octets, e + 4);
            int avant = 0, dedans = 0;
            for (int r = 0; r < remplacements.Count; r++)
            {
                var (debut, fin, octets) = remplacements[r];
                int ecart = octets.Length - (fin - debut);
                if (DebutCorps + fin <= pos) avant += ecart;
                else if (DebutCorps + debut >= pos && DebutCorps + fin <= pos + taille) { dedans += ecart; places[r]++; }
            }
            BinaryPrimitives.WriteUInt32LittleEndian(sortie.AsSpan(e), (uint)(pos + avant));
            BinaryPrimitives.WriteUInt32LittleEndian(sortie.AsSpan(e + 4), (uint)(taille + dedans));
        }
        if (places.Any(n => n != 1))
            throw new InvalidOperationException("Une modification tombe hors d'un bloc de la sauvegarde.");

        // Relecture complète : index, blocs et JSON doivent rester valides.
        Lire(sortie);
        return sortie;
    }
}
