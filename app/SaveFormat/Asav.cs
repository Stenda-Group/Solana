using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace LeonidaSaveEditor.Format;

/// <summary>
/// Un emplacement de sauvegarde ASAV (le blob « 0 » d'un conteneur SARC) :
/// en-tête de 368 octets, corps chiffré en AES-256-CTR (LZ4 + remplissage
/// PKCS#7), puis 32 octets d'empreinte HMAC-SHA256.
/// </summary>
internal sealed class Asav
{
    public byte[] Brut { get; }
    public byte[] Jsav { get; }
    public string Titre { get; }
    public DateTime EnregistreLe { get; }
    public uint Version { get; }

    private Asav(byte[] brut, byte[] jsav, string titre, DateTime enregistreLe, uint version)
    {
        Brut = brut; Jsav = jsav; Titre = titre; EnregistreLe = enregistreLe; Version = version;
    }

    /// <summary>Date de la sauvegarde (secondes Unix, 64 bits) dans l'en-tête.</summary>
    public const int PositionDate = 0x20;

    private static uint U32(byte[] a, int i) => BinaryPrimitives.ReadUInt32LittleEndian(a.AsSpan(i));

    /// <summary>Somme de contrôle de l'en-tête (Jenkins « one at a time », octets signés).</summary>
    public static uint SommeEntete(ReadOnlySpan<byte> a)
    {
        Span<byte> entete = stackalloc byte[Constants.TailleEntete];
        a[..Constants.TailleEntete].CopyTo(entete);
        entete.Slice(Constants.PositionSommeEntete, 4).Clear();
        return Joaat(entete, 0x4bf672ed);
    }

    /// <summary>Jenkins « one at a time » sur des octets signés, à partir de la graine donnée (comme le jeu).</summary>
    public static uint Joaat(ReadOnlySpan<byte> d, uint graine)
    {
        uint h = graine;
        foreach (byte b in d)
        {
            h = unchecked((h + (uint)(sbyte)b) * 1025);
            h ^= h >> 6;
        }
        h = unchecked(h * 9);
        h ^= h >> 11;
        return unchecked(h * 32769);
    }

    public static Asav Lire(byte[] a)
    {
        const int H = Constants.TailleEntete;
        if (a.Length > Constants.TailleMax) throw new FormatException("Fichier trop gros pour un emplacement.");
        if (a.Length < H + 32 || Encoding.ASCII.GetString(a, 0, 4) != "ASAV")
            throw new FormatException("Ce fichier n'est pas une sauvegarde ASAV (choisir le fichier « 0 » d'un dossier SARC).");

        uint version = U32(a, 4);
        if (version is not (1 or 2) || U32(a, 8) != 1 || U32(a, 12) != 3 || U32(a, 20) != H)
            throw new FormatException("SaveSlot non pris en charge : seules les sauvegardes d'histoire (SARC) le sont.");
        // Sur PS5, la sauvegarde automatique (memory.dat) est un fichier fixe de 2 Mio :
        // le conteneur s'arrête à la fin logique, le reste est d'anciens octets.
        uint fin = U32(a, Constants.PositionTailleFichier);
        if (U32(a, 16) != 384 || fin < H + 48 || fin > a.Length || (fin != a.Length && version != 1))
            throw new FormatException("Disposition de sauvegarde inconnue.");
        if (fin != a.Length) a = a[..(int)fin];
        if (U32(a, Constants.PositionSommeEntete) != SommeEntete(a))
            throw new FormatException("Somme de contrôle de l'en-tête incorrecte.");

        var empreinte = Sha256Chain.EmpreinteAsav(a.AsSpan(0, a.Length - 32));
        if (!empreinte.AsSpan().SequenceEqual(a.AsSpan(a.Length - 32)))
            throw new FormatException("Empreinte d'intégrité incorrecte : la sauvegarde est abîmée.");

        var clair = AesCtr(a.AsSpan(H, a.Length - H - 32));
        int remplissage = clair[^1];
        if (remplissage < 1 || remplissage > 16 || clair.Length - remplissage + H != U32(a, 24))
            throw new FormatException("Remplissage du corps invalide.");
        for (int i = clair.Length - remplissage; i < clair.Length; i++)
            if (clair[i] != remplissage) throw new FormatException("Remplissage du corps invalide.");

        var jsav = Lz4Block.Decompresser(clair.AsSpan(0, clair.Length - remplissage), (int)U32(a, 28) - H);
        string titre = Encoding.Unicode.GetString(a, 40, 256).Split('\0')[0];
        var date = DateTimeOffset.FromUnixTimeSeconds(U32(a, 32)).LocalDateTime;
        return new Asav(a, jsav, titre, date, version);
    }

    /// <summary>Vrai pour une sauvegarde déjà déchiffrée (PS5 par GarlicSaves) : le fichier est le JSAV lui-même.</summary>
    public bool Nu => Version == 0;

    /// <summary>
    /// GarlicSaves rend la sauvegarde PS5 déchiffrée : le fichier est le JSAV, et le conteneur d'origine
    /// est rangé à côté dans chives.dat (« SLAYER1 », nom, taille, ASAV) pour le rechiffrement.
    /// Titre et date viennent de ce conteneur quand il est là.
    /// </summary>
    public static Asav LireNu(byte[] jsav, byte[]? chives, DateTime dateFichier)
    {
        if (jsav.Length > Constants.TailleMax * 8) throw new FormatException("Fichier trop gros pour un emplacement.");
        string titre = ""; var date = dateFichier;
        if (chives is { Length: > 24 } && Encoding.ASCII.GetString(chives, 0, 8) == "SLAYER1\0")
        {
            int i = 16 + (int)U32(chives, 12) + 8;
            if (i + 300 <= chives.Length && Encoding.ASCII.GetString(chives, i, 4) == "ASAV")
            {
                titre = Encoding.Unicode.GetString(chives, i + 40, 256).Split('\0')[0];
                date = DateTimeOffset.FromUnixTimeSeconds(U32(chives, i + 32)).LocalDateTime;
            }
        }
        return new Asav(jsav, jsav, titre, date, 0);
    }

    /// <summary>
    /// Reconstruit le fichier à partir d'un nouveau JSAV, en gardant l'en-tête
    /// d'origine (titre, identifiants, date) et en recalculant tailles,
    /// somme de contrôle et empreinte. Le résultat est relu pour vérification.
    /// </summary>
    public byte[] Reconstruire(byte[] nouveauJsav)
    {
        const int H = Constants.TailleEntete;
        if (nouveauJsav.AsSpan().SequenceEqual(Jsav)) return (byte[])Brut.Clone();
        if (Nu) return nouveauJsav;   // GarlicSaves le rechiffre avec le conteneur de chives.dat

        var compresse = Lz4Block.Compresser(nouveauJsav);
        int remplissage = 16 - compresse.Length % 16;
        var complet = new byte[compresse.Length + remplissage];
        compresse.CopyTo(complet, 0);
        complet.AsSpan(compresse.Length).Fill((byte)remplissage);

        var sortie = new byte[H + complet.Length + 32];
        if (sortie.Length > Constants.TailleMax) throw new InvalidOperationException("Sauvegarde reconstruite trop grosse.");
        Brut.AsSpan(0, H).CopyTo(sortie);
        // « Continuer » charge la sauvegarde la plus récente d'après cette date :
        // on l'avance pour que le jeu reprenne bien la sauvegarde modifiée.
        ulong avant = BinaryPrimitives.ReadUInt64LittleEndian(Brut.AsSpan(PositionDate));
        ulong maintenant = (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        BinaryPrimitives.WriteUInt64LittleEndian(sortie.AsSpan(PositionDate), Math.Max(maintenant, avant + 1));
        BinaryPrimitives.WriteUInt32LittleEndian(sortie.AsSpan(24), (uint)(H + compresse.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(sortie.AsSpan(28), (uint)(H + nouveauJsav.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(sortie.AsSpan(Constants.PositionTailleFichier), (uint)sortie.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(sortie.AsSpan(Constants.PositionSommeEntete), SommeEntete(sortie));

        AesCtr(complet).CopyTo(sortie, H);
        Sha256Chain.EmpreinteAsav(sortie.AsSpan(0, sortie.Length - 32)).CopyTo(sortie, sortie.Length - 32);

        var relu = Lire(sortie);
        if (!relu.Jsav.AsSpan().SequenceEqual(nouveauJsav))
            throw new InvalidOperationException("La sauvegarde reconstruite ne se relit pas à l'identique.");
        return sortie;
    }

    /// <summary>AES-256-CTR, compteur de 128 bits incrémenté en gros-boutiste (comme WebCrypto).</summary>
    private static byte[] AesCtr(ReadOnlySpan<byte> entree)
    {
        using var aes = Aes.Create();
        aes.Key = Constants.Cle;
        var compteur = (byte[])Constants.Compteur.Clone();
        int blocs = (entree.Length + 15) / 16;
        var flux = new byte[blocs * 16];
        for (int b = 0; b < blocs; b++)
        {
            compteur.CopyTo(flux, b * 16);
            for (int i = 15; i >= 0 && ++compteur[i] == 0; i--) { }
        }
        var masque = aes.EncryptEcb(flux, PaddingMode.None);
        var sortie = new byte[entree.Length];
        for (int i = 0; i < entree.Length; i++) sortie[i] = (byte)(entree[i] ^ masque[i]);
        return sortie;
    }
}
