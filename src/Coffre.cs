using System.Collections.Concurrent;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace HLExtracteur;

/// <summary>Memoire sur disque : un seul fichier, des enregistrements ajoutes a la suite. Relire coute une seule lecture.</summary>
public sealed class Coffre : IDisposable
{
    private readonly ConcurrentDictionary<string, (long Ou, int Taille)> _places = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _verrou = new();
    private readonly SafeFileHandle? _fichier;
    private readonly bool _lectureSeule;
    private long _fin;

    /// <summary>signature : si le jeu ou l'outil a change, on repart de zero.</summary>
    public Coffre(string chemin, string signature)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
            _fichier = File.OpenHandle(chemin, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, FileOptions.RandomAccess);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // L'editeur ou l'application s'en sert deja : on lit ce qu'il contient, sans y ecrire.
            try { _fichier = File.OpenHandle(chemin, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, FileOptions.RandomAccess); _lectureSeule = true; }
            catch (Exception f) when (f is IOException or UnauthorizedAccessException) { Serilog.Log.Warning("Cache indisponible : {Chemin} ({Cause})", chemin, e.Message); return; }
        }
        var entete = Encoding.UTF8.GetBytes($"HLCOFFRE1|{signature}\n");
        var lu = new byte[entete.Length];
        if (RandomAccess.Read(_fichier, lu, 0) == entete.Length && lu.AsSpan().SequenceEqual(entete)) { _fin = entete.Length; Parcourir(); return; }
        if (_lectureSeule) return;
        RandomAccess.SetLength(_fichier, 0);
        RandomAccess.Write(_fichier, entete, 0);
        _fin = entete.Length;
    }

    public int Nombre => _places.Count;
    public IEnumerable<string> Cles => _places.Keys;
    public bool Contient(string cle) => _places.ContainsKey(cle);

    private void Parcourir()
    {
        var taille = RandomAccess.GetLength(_fichier!);
        var t = new byte[1032];
        while (_fin + 8 <= taille)
        {
            var n = RandomAccess.Read(_fichier!, t, _fin);
            var (cle, donnees) = (BitConverter.ToInt32(t, 0), BitConverter.ToInt32(t, 4));
            if (cle is <= 0 or > 1024 || donnees < 0 || n < 8 + cle || _fin + 8 + cle + donnees > taille) break; // ecriture interrompue
            _places[Encoding.UTF8.GetString(t, 8, cle)] = (_fin + 8 + cle, donnees);
            _fin += 8 + cle + donnees;
        }
        if (_fin < taille && !_lectureSeule) RandomAccess.SetLength(_fichier!, _fin);
    }

    public byte[]? Lire(string cle)
    {
        if (_fichier is null || !_places.TryGetValue(cle, out var p)) return null;
        var d = new byte[p.Taille];
        for (var lu = 0; lu < d.Length;)
        {
            var n = RandomAccess.Read(_fichier, d.AsSpan(lu), p.Ou + lu);
            if (n <= 0) return null;
            lu += n;
        }
        return d;
    }

    public void Ecrire(string cle, byte[] donnees)
    {
        if (_fichier is null || _lectureSeule) return;
        var k = Encoding.UTF8.GetBytes(cle);
        if (k.Length is 0 or > 1024) return;
        var bloc = new byte[8 + k.Length + donnees.Length];
        BitConverter.TryWriteBytes(bloc.AsSpan(0), k.Length);
        BitConverter.TryWriteBytes(bloc.AsSpan(4), donnees.Length);
        k.CopyTo(bloc, 8);
        donnees.CopyTo(bloc, 8 + k.Length);
        lock (_verrou)
        {
            if (_places.ContainsKey(cle)) return;
            try { RandomAccess.Write(_fichier, bloc, _fin); }
            catch (IOException e) { Serilog.Log.Warning("Cache plein ou illisible : {Cause}", e.Message); return; } // disque plein : tant pis pour le cache
            _places[cle] = (_fin + 8 + k.Length, donnees.Length);
            _fin += bloc.Length;
        }
    }

    public void Dispose() => _fichier?.Dispose();
}
