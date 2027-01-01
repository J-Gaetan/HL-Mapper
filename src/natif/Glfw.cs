using System.Runtime.InteropServices;

namespace HLExtracteur.Natif;

/// <summary>Fenetre, clavier et souris, par la bibliotheque GLFW.</summary>
public static unsafe partial class Glfw
{
    private const string B = "glfw3";

    [LibraryImport(B)] public static partial nint glfwGetWin32Window(nint f);
    [LibraryImport(B)] public static partial int glfwInit();
    [LibraryImport(B)] public static partial void glfwTerminate();
    [LibraryImport(B)] public static partial void glfwWindowHint(int quoi, int valeur);
    [LibraryImport(B, StringMarshalling = StringMarshalling.Utf8)] public static partial void glfwWindowHintString(int quoi, string valeur);
    [LibraryImport(B, StringMarshalling = StringMarshalling.Utf8)] public static partial nint glfwCreateWindow(int l, int h, string titre, nint ecran, nint partage);
    [LibraryImport(B)] public static partial void glfwDestroyWindow(nint f);
    [LibraryImport(B)] public static partial void glfwMakeContextCurrent(nint f);
    [LibraryImport(B, StringMarshalling = StringMarshalling.Utf8)] public static partial nint glfwGetProcAddress(string nom);
    [LibraryImport(B)] public static partial double glfwGetTime();
    [LibraryImport(B)] public static partial void glfwSwapInterval(int n);
    [LibraryImport(B)] public static partial void glfwSwapBuffers(nint f);
    [LibraryImport(B)] public static partial void glfwPollEvents();
    [LibraryImport(B)] public static partial void glfwWaitEventsTimeout(double s);
    [LibraryImport(B)] public static partial int glfwWindowShouldClose(nint f);
    [LibraryImport(B)] public static partial void glfwSetWindowShouldClose(nint f, int v);
    [LibraryImport(B)] public static partial void glfwGetFramebufferSize(nint f, int* l, int* h);
    [LibraryImport(B)] public static partial void glfwGetWindowSize(nint f, int* l, int* h);
    [LibraryImport(B)] public static partial void glfwGetWindowContentScale(nint f, float* x, float* y);
    [LibraryImport(B)] public static partial int glfwGetKey(nint f, int k);
    [LibraryImport(B)] public static partial int glfwGetMouseButton(nint f, int b);
    [LibraryImport(B)] public static partial void glfwGetCursorPos(nint f, double* x, double* y);
    [LibraryImport(B)] public static partial void glfwSetInputMode(nint f, int m, int v);
    [LibraryImport(B)] public static partial int glfwRawMouseMotionSupported();
    [LibraryImport(B)] public static partial nint glfwCreateStandardCursor(int s);
    [LibraryImport(B)] public static partial void glfwSetCursor(nint f, nint c);
    [LibraryImport(B)] public static partial int glfwGetWindowAttrib(nint f, int a);
    [LibraryImport(B)] public static partial byte* glfwGetClipboardString(nint f);
    [LibraryImport(B, StringMarshalling = StringMarshalling.Utf8)] public static partial void glfwSetClipboardString(nint f, string t);
    [LibraryImport(B, StringMarshalling = StringMarshalling.Utf8)] public static partial void glfwSetWindowTitle(nint f, string t);
    [LibraryImport(B)] public static partial void glfwSetWindowIcon(nint f, int n, void* images);
    [LibraryImport(B)] public static partial int glfwGetError(byte** t);
    [LibraryImport(B)] public static partial nint glfwGetKeyName(int k, int scan);

    [LibraryImport(B)] public static partial nint glfwSetScrollCallback(nint f, delegate* unmanaged[Cdecl]<nint, double, double, void> a);
    [LibraryImport(B)] public static partial nint glfwSetCharCallback(nint f, delegate* unmanaged[Cdecl]<nint, uint, void> a);
    [LibraryImport(B)] public static partial nint glfwSetKeyCallback(nint f, delegate* unmanaged[Cdecl]<nint, int, int, int, int, void> a);
    [LibraryImport(B)] public static partial nint glfwSetMouseButtonCallback(nint f, delegate* unmanaged[Cdecl]<nint, int, int, int, void> a);
    [LibraryImport(B)] public static partial nint glfwSetDropCallback(nint f, delegate* unmanaged[Cdecl]<nint, int, byte**, void> a);
    [LibraryImport(B)] public static partial nint glfwSetWindowFocusCallback(nint f, delegate* unmanaged[Cdecl]<nint, int, void> a);
}
