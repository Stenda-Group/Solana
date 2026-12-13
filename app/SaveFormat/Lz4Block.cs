using System.Buffers.Binary;

namespace LeonidaSaveEditor.Format;

/// <summary>Compression LZ4 « bloc » brute (sans cadre), comme le jeu l'écrit.</summary>
internal static class Lz4Block
{
    public static byte[] Decompresser(ReadOnlySpan<byte> src, int taille)
    {
        if (taille <= 0 || taille > Constants.TailleMax)
            throw new FormatException("Taille décompressée non prise en charge.");
        var sortie = new byte[taille];
        int p = 0, q = 0;

        int Longueur(int n, ReadOnlySpan<byte> s)
        {
            if (n != 15) return n;
            byte v;
            do
            {
                if (p >= s.Length) throw new FormatException("Longueur LZ4 incomplète.");
                v = s[p++];
                n += v;
            } while (v == 255);
            return n;
        }

        while (p < src.Length)
        {
            byte jeton = src[p++];
            int n = Longueur(jeton >> 4, src);
            if (p + n > src.Length || q + n > taille) throw new FormatException("Littéraux LZ4 invalides.");
            src.Slice(p, n).CopyTo(sortie.AsSpan(q));
            p += n; q += n;
            if (p == src.Length) break;

            if (p + 2 > src.Length) throw new FormatException("Distance LZ4 manquante.");
            int d = src[p] | src[p + 1] << 8;
            p += 2;
            int m = Longueur(jeton & 15, src) + 4;
            if (d <= 0 || d > q || q + m > taille) throw new FormatException("Correspondance LZ4 invalide.");
            for (int i = 0; i < m; i++, q++) sortie[q] = sortie[q - d];
        }
        if (q != taille) throw new FormatException("Taille décompressée incohérente.");
        return sortie;
    }

    /// <summary>
    /// Compresseur glouton à table de hachage. Respecte les règles du format :
    /// pas de correspondance commençant dans les 12 derniers octets, et les
    /// 5 derniers octets toujours en littéraux.
    /// </summary>
    public static byte[] Compresser(ReadOnlySpan<byte> entree)
    {
        var sortie = new byte[entree.Length + entree.Length / 255 + 16];
        var precedent = new int[65536];
        Array.Fill(precedent, -1);
        int pos = 0, ancre = 0, ecrit = 0;

        void Longueur(Span<byte> o, int reste)
        {
            while (reste >= 255) { o[ecrit++] = 255; reste -= 255; }
            o[ecrit++] = (byte)reste;
        }

        void Litteraux(Span<byte> o, ReadOnlySpan<byte> e, int fin, int longueurCorrespondance)
        {
            int nombre = fin - ancre;
            o[ecrit++] = (byte)((Math.Min(nombre, 15) << 4) | Math.Min(longueurCorrespondance, 15));
            if (nombre >= 15) Longueur(o, nombre - 15);
            e.Slice(ancre, nombre).CopyTo(o.Slice(ecrit));
            ecrit += nombre;
        }

        int Retenir(ReadOnlySpan<byte> e, int a)
        {
            uint mot = BinaryPrimitives.ReadUInt32LittleEndian(e.Slice(a));
            int cle = (int)((mot * 0x9e3779b1u) >> 16);
            int trouve = precedent[cle];
            precedent[cle] = a;
            return trouve;
        }

        while (pos <= entree.Length - 12)
        {
            int corr = Retenir(entree, pos);
            if (corr < 0 || pos - corr > 65535 ||
                BinaryPrimitives.ReadUInt32LittleEndian(entree.Slice(corr)) != BinaryPrimitives.ReadUInt32LittleEndian(entree.Slice(pos)))
            {
                pos++;
                continue;
            }
            int fin = pos + 4;
            while (fin < entree.Length - 5 && entree[fin] == entree[corr + fin - pos]) fin++;
            int extra = fin - pos - 4, distance = pos - corr;
            Litteraux(sortie, entree, pos, extra);
            sortie[ecrit++] = (byte)(distance & 255);
            sortie[ecrit++] = (byte)(distance >> 8);
            if (extra >= 15) Longueur(sortie, extra - 15);
            pos = fin; ancre = fin;
            Retenir(entree, fin - 2);
        }
        Litteraux(sortie, entree, entree.Length, 0);
        return sortie.AsSpan(0, ecrit).ToArray();
    }
}
