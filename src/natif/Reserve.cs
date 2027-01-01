namespace HLExtracteur.Natif;

/// <summary>Partage un grand tampon en morceaux : donne une place libre, reprend celles qu'on rend, et recolle les voisines.</summary>
public sealed class Reserve(int taille)
{
    private readonly SortedList<int, int> _libres = new() { { 0, taille } }; // debut -> longueur
    public int Taille { get; private set; } = taille;
    public int Pris { get; private set; }

    public int Prendre(int n)
    {
        for (var i = 0; i < _libres.Count; i++)
        {
            var (debut, libre) = (_libres.Keys[i], _libres.Values[i]);
            if (libre < n) continue;
            _libres.RemoveAt(i);
            if (libre > n) _libres.Add(debut + n, libre - n);
            Pris += n;
            return debut;
        }
        return -1;
    }

    public void Rendre(int debut, int n)
    {
        if (n <= 0) return;
        Pris -= n;
        Ajouter(debut, n);
    }

    public void Agrandir(int taille) { Ajouter(Taille, taille - Taille); Taille = taille; }

    private void Ajouter(int debut, int n)
    {
        // Recherche du voisin de gauche par dichotomie.
        var (a, b) = (0, _libres.Count);
        while (a < b) { var m = (a + b) / 2; if (_libres.Keys[m] < debut) a = m + 1; else b = m; }
        if (a < _libres.Count && debut + n == _libres.Keys[a]) { n += _libres.Values[a]; _libres.RemoveAt(a); }
        if (a > 0 && _libres.Keys[a - 1] + _libres.Values[a - 1] == debut) { debut = _libres.Keys[a - 1]; n += _libres.Values[a - 1]; _libres.RemoveAt(a - 1); }
        _libres.Add(debut, n);
    }
}
