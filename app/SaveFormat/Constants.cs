namespace LeonidaSaveEditor.Format;

/// <summary>
/// Constants d'interopérabilité du format ASAV de GTA VI, reprises de
/// alfizari/GTA-6-Save-decrypt (et du lecteur Leonida qui les cite).
/// </summary>
internal static class Constants
{
    /// <summary>Taille de l'en-tête ASAV (0x170).</summary>
    public const int TailleEntete = 368;

    /// <summary>Taille de l'empreinte d'intégrité en fin de fichier.</summary>
    public const int TailleEmpreinte = 32;

    /// <summary>Position de la somme de contrôle de l'en-tête (0x160).</summary>
    public const int PositionSommeEntete = 352;

    /// <summary>Position de la taille totale du fichier (0x168).</summary>
    public const int PositionTailleFichier = 360;

    /// <summary>Taille maximale acceptée pour un emplacement décodé.</summary>
    public const int TailleMax = 32 * 1024 * 1024;

    /// <summary>Clé AES-256 du corps (mode CTR).</summary>
    public static readonly byte[] Cle =
    [
        118, 161, 80, 116, 209, 218, 238, 168, 122, 29, 25, 239, 172, 97, 232, 186,
        179, 204, 229, 161, 150, 88, 197, 245, 203, 153, 141, 34, 97, 145, 158, 178
    ];

    /// <summary>Compteur initial du mode CTR (128 bits, gros-boutiste).</summary>
    public static readonly byte[] Compteur =
    [
        99, 112, 237, 195, 197, 138, 165, 110, 170, 196, 85, 11, 104, 85, 110, 6
    ];

    /// <summary>État SHA-256 après le bloc « ipad » du HMAC (clé déjà absorbée).</summary>
    public static readonly uint[] EtatInterne =
    [
        1192290986, 58510380, 1862881764, 4101921963,
        1127658634, 3557215421, 4289749314, 984689513
    ];

    /// <summary>État SHA-256 après le bloc « opad » du HMAC.</summary>
    public static readonly uint[] EtatExterne =
    [
        614407538, 951025588, 4218755723, 416061812,
        428067464, 2516588874, 524432997, 2175891281
    ];
}
