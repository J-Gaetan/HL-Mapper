// Ouvre l'application Atelier de carte sans fenetre noire, et demande la carte graphique la plus puissante sur un portable.
// Le programme lui-meme est programme\AtelierDeCarte.dll : ce fichier ne fait que le lancer avec le .NET installe sur le PC.
#define WIN32_LEAN_AND_MEAN
#ifndef UNICODE
#define UNICODE
#endif
#include <windows.h>
#include <shellapi.h>
#include <stdio.h>
#include <wchar.h>

#ifndef RRF_SUBKEY_WOW6432KEY
#define RRF_SUBKEY_WOW6432KEY 0x00020000 // l'installeur de .NET ecrit dans la vue 32 bits
#endif

__declspec(dllexport) DWORD NvOptimusEnablement = 1;
__declspec(dllexport) int AmdPowerXpressRequestHighPerformance = 1;

typedef int (__cdecl *demarrer)(const int argc, const wchar_t **argv, const wchar_t *hote, const wchar_t *dotnet, const wchar_t *appli);

static int message(const wchar_t *texte, UINT genre) { return MessageBoxW(NULL, texte, L"Atelier de carte", genre); }

static int existe(const wchar_t *f) { return GetFileAttributesW(f) != INVALID_FILE_ATTRIBUTES; }

// Dossier de .NET : celui que l'installeur note dans le registre, sinon l'endroit habituel.
static int dossier(wchar_t *d, DWORD n)
{
    DWORD t = n * sizeof(wchar_t);
    if (RegGetValueW(HKEY_LOCAL_MACHINE, L"SOFTWARE\\dotnet\\Setup\\InstalledVersions\\x64", L"InstallLocation", RRF_RT_REG_SZ | RRF_SUBKEY_WOW6432KEY, NULL, d, &t) == ERROR_SUCCESS && existe(d)) return 1;
    if (GetEnvironmentVariableW(L"ProgramW6432", d, n - 8) || GetEnvironmentVariableW(L"ProgramFiles", d, n - 8)) { wcscat(d, L"\\dotnet"); return existe(d); }
    return 0;
}

// La version la plus recente d'un sous-dossier "10.0.1", "10.0.12", ... Majeure imposee si > 0.
static int version(const wchar_t *d, int majeure, wchar_t *mieux)
{
    wchar_t motif[MAX_PATH * 2]; int m[3] = { -1, -1, -1 };
    swprintf(motif, MAX_PATH * 2, L"%ls\\*", d);
    WIN32_FIND_DATAW f; HANDLE h = FindFirstFileW(motif, &f);
    if (h == INVALID_HANDLE_VALUE) return 0;
    do {
        int a = 0, b = 0, c = 0;
        if (swscanf(f.cFileName, L"%d.%d.%d", &a, &b, &c) < 2 || (majeure && a != majeure)) continue;
        if (a > m[0] || (a == m[0] && (b > m[1] || (b == m[1] && c > m[2])))) { m[0] = a; m[1] = b; m[2] = c; wcscpy(mieux, f.cFileName); }
    } while (FindNextFileW(h, &f));
    FindClose(h);
    return m[0] >= 0;
}

int WINAPI wWinMain(HINSTANCE moi, HINSTANCE avant, LPWSTR ligne, int montrer)
{
    (void) moi; (void) avant; (void) ligne; (void) montrer;
    static wchar_t ici[MAX_PATH * 2], exe[MAX_PATH * 2], appli[MAX_PATH * 2], neuve[MAX_PATH * 2], net[MAX_PATH * 2], chemin[MAX_PATH * 2], v[MAX_PATH];
    GetModuleFileNameW(NULL, exe, MAX_PATH * 2);
    wcscpy(ici, exe); *wcsrchr(ici, L'\\') = 0;
    SetCurrentDirectoryW(ici);
    swprintf(appli, MAX_PATH * 2, L"%ls\\programme\\AtelierDeCarte.dll", ici);
    swprintf(neuve, MAX_PATH * 2, L"%ls\\programme\\AtelierDeCarte-nouveau.dll", ici);
    // Mise a jour deposee pendant que l'Atelier etait ouvert.
    if (existe(neuve) && !MoveFileExW(neuve, appli, MOVEFILE_REPLACE_EXISTING)) { message(L"Une mise \u00e0 jour attend. Ferme d'abord l'Atelier d\u00e9j\u00e0 ouvert, puis relance l'application.", MB_ICONINFORMATION); return 1; }
    if (!existe(appli)) { message(L"Le dossier \u00ab programme \u00bb doit rester \u00e0 c\u00f4t\u00e9 de ce fichier. D\u00e9compresse le zip en entier.", MB_ICONERROR); return 1; }

    int ok = dossier(net, MAX_PATH * 2);
    if (ok) { swprintf(chemin, MAX_PATH * 2, L"%ls\\shared\\Microsoft.NETCore.App", net); ok = version(chemin, 10, v); }
    if (ok) { swprintf(chemin, MAX_PATH * 2, L"%ls\\host\\fxr", net); ok = version(chemin, 0, v); }
    if (!ok)
    {
        if (message(L"Il manque .NET 10 Runtime, version Windows x64 (gratuit, de Microsoft).\n\nOuvrir la page de t\u00e9l\u00e9chargement ?", MB_ICONINFORMATION | MB_YESNO) == IDYES)
            ShellExecuteW(NULL, L"open", L"https://dotnet.microsoft.com/download/dotnet/10.0", NULL, NULL, SW_SHOWNORMAL);
        return 1;
    }
    swprintf(chemin, MAX_PATH * 2, L"%ls\\host\\fxr\\%ls\\hostfxr.dll", net, v);
    HMODULE h = LoadLibraryExW(chemin, NULL, LOAD_WITH_ALTERED_SEARCH_PATH);
    demarrer f = h ? (demarrer) (void *) GetProcAddress(h, "hostfxr_main_startupinfo") : NULL;
    if (!f) { message(L".NET est install\u00e9 mais ne d\u00e9marre pas. R\u00e9installe .NET 10 Runtime x64.", MB_ICONERROR); return 1; }

    // Sans argument, on ouvre l'application ; sinon on transmet la commande telle quelle.
    int n; wchar_t **a = CommandLineToArgvW(GetCommandLineW(), &n);
    const wchar_t *args[64]; int k = 0;
    args[k++] = exe;
    if (n < 2) args[k++] = L"application"; else for (int i = 1; i < n && k < 64; i++) args[k++] = a[i];
    return f(k, args, exe, net, appli);
}
