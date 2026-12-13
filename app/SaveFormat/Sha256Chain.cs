using System.Buffers.Binary;

namespace LeonidaSaveEditor.Format;

/// <summary>
/// SHA-256 repris à partir d'un état intermédiaire : c'est ainsi que le jeu
/// calcule son HMAC, la clé étant déjà absorbée dans les états fournis.
/// .NET ne permet pas d'amorcer son SHA256 avec un état : on le refait ici.
/// </summary>
internal static class Sha256Chain
{
    private static readonly uint[] K =
    [
        0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
        0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
        0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
        0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
        0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
        0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
        0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
        0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2
    ];

    /// <summary>
    /// Poursuit le hachage d'un message dont un premier bloc de 64 octets a déjà
    /// été traité (l'état fourni), puis ajoute <paramref name="donnees"/>.
    /// </summary>
    public static byte[] Reprendre(uint[] etatInitial, ReadOnlySpan<byte> donnees)
    {
        // Remplissage standard, la longueur comptant le bloc déjà absorbé.
        int total = (donnees.Length + 9 + 63) / 64 * 64;
        var bloc = new byte[total];
        donnees.CopyTo(bloc);
        bloc[donnees.Length] = 0x80;
        ulong bits = (ulong)(64 + donnees.Length) * 8;
        BinaryPrimitives.WriteUInt64BigEndian(bloc.AsSpan(total - 8), bits);

        var etat = (uint[])etatInitial.Clone();
        var w = new uint[64];
        for (int pos = 0; pos < total; pos += 64)
        {
            for (int j = 0; j < 16; j++)
                w[j] = BinaryPrimitives.ReadUInt32BigEndian(bloc.AsSpan(pos + j * 4));
            for (int j = 16; j < 64; j++)
            {
                uint x = w[j - 15], y = w[j - 2];
                uint s0 = Rot(x, 7) ^ Rot(x, 18) ^ (x >> 3);
                uint s1 = Rot(y, 17) ^ Rot(y, 19) ^ (y >> 10);
                w[j] = w[j - 16] + s0 + w[j - 7] + s1;
            }
            uint a = etat[0], b = etat[1], c = etat[2], d = etat[3];
            uint e = etat[4], f = etat[5], g = etat[6], h = etat[7];
            for (int j = 0; j < 64; j++)
            {
                uint t1 = h + (Rot(e, 6) ^ Rot(e, 11) ^ Rot(e, 25)) + ((e & f) ^ (~e & g)) + K[j] + w[j];
                uint t2 = (Rot(a, 2) ^ Rot(a, 13) ^ Rot(a, 22)) + ((a & b) ^ (a & c) ^ (b & c));
                h = g; g = f; f = e; e = d + t1; d = c; c = b; b = a; a = t1 + t2;
            }
            etat[0] += a; etat[1] += b; etat[2] += c; etat[3] += d;
            etat[4] += e; etat[5] += f; etat[6] += g; etat[7] += h;
        }

        var sortie = new byte[32];
        for (int i = 0; i < 8; i++)
            BinaryPrimitives.WriteUInt32BigEndian(sortie.AsSpan(i * 4), etat[i]);
        return sortie;
    }

    /// <summary>Empreinte d'intégrité d'un fichier ASAV : HMAC (interne puis externe).</summary>
    public static byte[] EmpreinteAsav(ReadOnlySpan<byte> sansEmpreinte)
        => Reprendre(Constants.EtatExterne, Reprendre(Constants.EtatInterne, sansEmpreinte));

    private static uint Rot(uint x, int n) => (x >> n) | (x << (32 - n));
}
