using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ImGuiNET;

namespace HLExtracteur.Natif;

/// <summary>Panneaux dessines par-dessus la vue, avec Dear ImGui : textes, boutons, listes.</summary>
public sealed unsafe class Panneaux
{
    private static Panneaux _seul = null!;
    private readonly nint _f;
    private readonly uint _prog, _vao, _police;
    private uint _sommets, _indices; private int _nbS, _nbI;
    private readonly nint[] _curseurs = new nint[9];
    private double _avant;
    public readonly float Echelle;
    public ImFontPtr Gras, Petit;
    public bool SourisPrise; // la camera tient la souris : les panneaux l'ignorent

    public Panneaux(nint fenetre)
    {
        (_seul, _f) = (this, fenetre);
        ImGui.CreateContext();
        var io = ImGui.GetIO();
        io.NativePtr->IniFilename = null;
        io.BackendFlags |= ImGuiBackendFlags.RendererHasVtxOffset | ImGuiBackendFlags.HasMouseCursors;
        float ex, ey; Glfw.glfwGetWindowContentScale(fenetre, &ex, &ey);
        Echelle = Math.Clamp(ex, 1, 3);
        Style();

        var police = Trouver("segoeui.ttf", "DejaVuSans.ttf"); var grasse = Trouver("seguisb.ttf", "DejaVuSans-Bold.ttf") ?? police;
        // Lettres accentuees, guillemets, tirets, fleches.
        ushort[] plages = [0x20, 0xFF, 0x152, 0x153, 0x2010, 0x2027, 0x20AC, 0x20AC, 0x2190, 0x2193, 0];
        var h = GCHandle.Alloc(plages, GCHandleType.Pinned);
        ImFontPtr Police(string? f, float t) => f is null ? io.Fonts.AddFontDefault() : io.Fonts.AddFontFromFileTTF(f, MathF.Round(t * Echelle), null, h.AddrOfPinnedObject());
        Police(police, 16); Gras = Police(grasse, 16); Petit = Police(police, 13.5f);
        io.Fonts.GetTexDataAsRGBA32(out byte* points, out var l, out var haut, out _);
        _police = Gl.Texture(0x0DE1);
        Gl.TextureStorage2D(_police, 1, 0x8058, l, haut);
        Gl.TextureSubImage2D(_police, 0, 0, 0, l, haut, 0x1908, 0x1401, points);
        Gl.TextureParameteri(_police, 0x2801, 0x2601); Gl.TextureParameteri(_police, 0x2800, 0x2601);
        io.Fonts.SetTexID((nint) _police); io.Fonts.ClearTexData();
        h.Free();

        _prog = Gl.Programme("panneaux", (Gl.VERTEX, Nuanceurs.PanneauSommets), (Gl.FRAGMENT, Nuanceurs.PanneauPixels));
        uint v; Gl.CreateVertexArrays(1, &v); _vao = v;
        for (uint a = 0; a < 3; a++) { Gl.EnableVertexArrayAttrib(v, a); Gl.VertexArrayAttribBinding(v, a, 0); }
        Gl.VertexArrayAttribFormat(v, 0, 2, 0x1406, 0, 0); Gl.VertexArrayAttribFormat(v, 1, 2, 0x1406, 0, 8); Gl.VertexArrayAttribFormat(v, 2, 4, 0x1401, 1, 16);

        int[] formes = [0x36001, 0x36002, 0x36009, 0x36006, 0x36005, 0x36008, 0x36007, 0x36004, 0x3600A]; // fleche, texte, tout, haut-bas, gauche-droite, diagonales, main, interdit
        for (var i = 0; i < formes.Length; i++) _curseurs[i] = Glfw.glfwCreateStandardCursor(formes[i]);
        Glfw.glfwGetError(null);

        Glfw.glfwSetScrollCallback(fenetre, &Molette); Glfw.glfwSetCharCallback(fenetre, &Lettre); Glfw.glfwSetKeyCallback(fenetre, &Touche); Glfw.glfwSetMouseButtonCallback(fenetre, &Bouton); Glfw.glfwSetWindowFocusCallback(fenetre, &Devant);
        var pf = ImGui.GetPlatformIO();
        pf.Platform_SetClipboardTextFn = (nint) (delegate* unmanaged[Cdecl]<nint, byte*, void>) &Copier;
        pf.Platform_GetClipboardTextFn = (nint) (delegate* unmanaged[Cdecl]<nint, byte*>) &Coller;
    }

    private static string? Trouver(params string[] noms) => noms.SelectMany(n => new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts) is { Length: > 0 } d ? d : @"C:\Windows\Fonts", n), $"/usr/share/fonts/truetype/dejavu/{n}" }).FirstOrDefault(File.Exists);

    private void Style()
    {
        var s = ImGui.GetStyle();
        s.WindowRounding = 6; s.ChildRounding = 5; s.FrameRounding = 4; s.PopupRounding = 5; s.GrabRounding = 4; s.ScrollbarRounding = 6; s.ScrollbarSize = 11;
        s.WindowPadding = new(12, 10); s.FramePadding = new(8, 5); s.ItemSpacing = new(8, 6); s.ItemInnerSpacing = new(6, 4);
        s.WindowBorderSize = 1; s.FrameBorderSize = 0; s.WindowTitleAlign = new(0, .5f);
        s.ScaleAllSizes(Echelle);
        void C(ImGuiCol k, uint c, float a = 1) => s.Colors[(int) k] = new((c >> 16 & 255) / 255f, (c >> 8 & 255) / 255f, (c & 255) / 255f, a);
        const uint papier = 0x16191c, carte = 0x1c2023, leve = 0x272c31, champ = 0x121517, trait = 0x31373d, vif = 0xdd9a45, vif2 = 0x3a2f20;
        C(ImGuiCol.Text, 0xe4e7e9); C(ImGuiCol.TextDisabled, 0x98a1a8); C(ImGuiCol.WindowBg, papier, .96f); C(ImGuiCol.ChildBg, carte); C(ImGuiCol.PopupBg, carte, .98f);
        C(ImGuiCol.Border, trait); C(ImGuiCol.FrameBg, champ); C(ImGuiCol.FrameBgHovered, leve); C(ImGuiCol.FrameBgActive, leve);
        ImGui.GetStyle().Colors[(int) ImGuiCol.ModalWindowDimBg] = new(0, 0, 0, .45f);
        C(ImGuiCol.TitleBg, carte); C(ImGuiCol.TitleBgActive, carte); C(ImGuiCol.TitleBgCollapsed, carte); C(ImGuiCol.ScrollbarBg, champ, 0); C(ImGuiCol.ScrollbarGrab, trait); C(ImGuiCol.ScrollbarGrabHovered, 0x4a525a); C(ImGuiCol.ScrollbarGrabActive, 0x4a525a);
        C(ImGuiCol.CheckMark, vif); C(ImGuiCol.SliderGrab, vif); C(ImGuiCol.SliderGrabActive, 0xf0b060); C(ImGuiCol.Button, leve); C(ImGuiCol.ButtonHovered, 0x343b42); C(ImGuiCol.ButtonActive, vif2);
        C(ImGuiCol.Header, vif2); C(ImGuiCol.HeaderHovered, leve); C(ImGuiCol.HeaderActive, vif2); C(ImGuiCol.Separator, trait); C(ImGuiCol.PlotHistogram, vif); C(ImGuiCol.NavCursor, vif); C(ImGuiCol.Tab, papier, 0); C(ImGuiCol.TabHovered, leve); C(ImGuiCol.TabSelected, vif2); C(ImGuiCol.TabSelectedOverline, vif); C(ImGuiCol.TabDimmed, papier, 0); C(ImGuiCol.TabDimmedSelected, vif2); C(ImGuiCol.TabDimmedSelectedOverline, vif); C(ImGuiCol.TextSelectedBg, vif, .35f);
    }

    private static ImGuiIOPtr Io => ImGui.GetIO();
    private static void Modifs(nint f)
    {
        bool K(int a) => Glfw.glfwGetKey(f, a) != 0;
        Io.AddKeyEvent(ImGuiKey.ModCtrl, K(341) || K(345)); Io.AddKeyEvent(ImGuiKey.ModShift, K(340) || K(344)); Io.AddKeyEvent(ImGuiKey.ModAlt, K(342) || K(346));
    }
    public static event Action<double>? SurMolette;
    /// <summary>Touche du clavier : sa place, la lettre ecrite dessus, Ctrl, Maj.</summary>
    public static event Action<int, char, bool, bool>? SurTouche;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static void Molette(nint f, double x, double y) { if (_seul.SourisPrise || !Io.WantCaptureMouse) SurMolette?.Invoke(y); else Io.AddMouseWheelEvent((float) x, (float) y); }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static void Lettre(nint f, uint c) { if (!_seul.SourisPrise) Io.AddInputCharacter(c); }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static void Bouton(nint f, int b, int a, int m) { Modifs(f); if (b is >= 0 and < 5) Io.AddMouseButtonEvent(b, a == 1); }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static void Devant(nint f, int a) => Io.AddFocusEvent(a != 0);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static void Touche(nint f, int k, int scan, int a, int m)
    {
        if (a == 2) return;
        Modifs(f);
        // Sur un clavier francais, la touche marquee A n'est pas a la place du A americain : on suit ce qui est ecrit dessus.
        var lettre = k is >= 48 and <= 57 ? (char) k : ' ';
        if (k is >= 39 and <= 96 and not (>= 48 and <= 57) && Marshal.PtrToStringUTF8(Glfw.glfwGetKeyName(k, scan)) is { Length: 1 } n && char.ToUpperInvariant(n[0]) is >= 'A' and <= 'Z' and var l) { lettre = l; Io.AddKeyEvent(ImGuiKey.A + (l - 'A'), a == 1); }
        else if (Code(k) is var c && c != ImGuiKey.None) Io.AddKeyEvent(c, a == 1);
        if (a == 1 && !Io.WantTextInput) SurTouche?.Invoke(k, lettre, (m & 2) != 0, (m & 1) != 0);
    }
    private static ImGuiKey Code(int k) => k switch
    {
        32 => ImGuiKey.Space, 256 => ImGuiKey.Escape, 257 => ImGuiKey.Enter, 335 => ImGuiKey.KeypadEnter, 258 => ImGuiKey.Tab, 259 => ImGuiKey.Backspace, 260 => ImGuiKey.Insert, 261 => ImGuiKey.Delete,
        262 => ImGuiKey.RightArrow, 263 => ImGuiKey.LeftArrow, 264 => ImGuiKey.DownArrow, 265 => ImGuiKey.UpArrow, 266 => ImGuiKey.PageUp, 267 => ImGuiKey.PageDown, 268 => ImGuiKey.Home, 269 => ImGuiKey.End,
        >= 48 and <= 57 => ImGuiKey._0 + (k - 48), >= 290 and <= 301 => ImGuiKey.F1 + (k - 290), 340 => ImGuiKey.LeftShift, 341 => ImGuiKey.LeftCtrl, 342 => ImGuiKey.LeftAlt, 344 => ImGuiKey.RightShift, 345 => ImGuiKey.RightCtrl, _ => ImGuiKey.None,
    };
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static void Copier(nint c, byte* t) => Glfw.glfwSetClipboardString(_seul._f, Marshal.PtrToStringUTF8((nint) t) ?? "");
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static byte* Coller(nint c) => Glfw.glfwGetClipboardString(_seul._f);

    public void Commencer(double temps, Vector2? souris = null)
    {
        int l, h, fl, fh; Glfw.glfwGetWindowSize(_f, &l, &h); Glfw.glfwGetFramebufferSize(_f, &fl, &fh);
        var io = Io;
        io.DisplaySize = new(l, h);
        io.DisplayFramebufferScale = l > 0 && h > 0 ? new((float) fl / l, (float) fh / h) : Vector2.One;
        io.DeltaTime = (float) Math.Clamp(temps - _avant, 1e-5, .25);
        _avant = temps;
        double x, y; Glfw.glfwGetCursorPos(_f, &x, &y);
        if (souris is { } impose) (x, y) = (impose.X, impose.Y);
        if (SourisPrise) io.AddMousePosEvent(-float.MaxValue, -float.MaxValue); else io.AddMousePosEvent((float) x, (float) y);
        ImGui.NewFrame();
    }

    public void Dessiner()
    {
        ImGui.Render();
        if (!SourisPrise && ImGui.GetMouseCursor() is >= 0 and var c) Glfw.glfwSetCursor(_f, _curseurs[(int) c]);
        var d = ImGui.GetDrawData();
        var (fl, fh) = ((int) (d.DisplaySize.X * d.FramebufferScale.X), (int) (d.DisplaySize.Y * d.FramebufferScale.Y));
        if (fl <= 0 || fh <= 0 || d.TotalVtxCount == 0) return;
        if (_nbS < d.TotalVtxCount) { if (_sommets != 0) Gl.Jeter(_sommets); _nbS = d.TotalVtxCount * 2; _sommets = Gl.Tampon(); Gl.NamedBufferStorage(_sommets, _nbS * 20, null, 0x100); Gl.VertexArrayVertexBuffer(_vao, 0, _sommets, 0, 20); }
        if (_nbI < d.TotalIdxCount) { if (_indices != 0) Gl.Jeter(_indices); _nbI = d.TotalIdxCount * 2; _indices = Gl.Tampon(); Gl.NamedBufferStorage(_indices, _nbI * 2, null, 0x100); Gl.VertexArrayElementBuffer(_vao, _indices); }

        Gl.BindFramebuffer(0x8D40, 0); Gl.Viewport(0, 0, fl, fh);
        Gl.Disable(0x0B71); Gl.Disable(0x0B44); Gl.Enable(0x0BE2); Gl.BlendFunc(0x0302, 0x0303); Gl.Enable(0x0C11); Gl.Disable(0x8DB9);
        Gl.UseProgram(_prog); Gl.BindVertexArray(_vao);
        Gl.Uniform4f(Gl.Uniforme(_prog, "cadre"), d.DisplayPos.X, d.DisplayPos.Y, d.DisplaySize.X, d.DisplaySize.Y);
        var (bs, bi) = (0, 0);
        for (var n = 0; n < d.CmdListsCount; n++)
        {
            var l = d.CmdLists[n];
            Gl.NamedBufferSubData(_sommets, bs * 20, l.VtxBuffer.Size * 20, (void*) l.VtxBuffer.Data);
            Gl.NamedBufferSubData(_indices, bi * 2, l.IdxBuffer.Size * 2, (void*) l.IdxBuffer.Data);
            for (var k = 0; k < l.CmdBuffer.Size; k++)
            {
                var q = l.CmdBuffer[k];
                var (x0, y0, x1, y1) = ((q.ClipRect.X - d.DisplayPos.X) * d.FramebufferScale.X, (q.ClipRect.Y - d.DisplayPos.Y) * d.FramebufferScale.Y, (q.ClipRect.Z - d.DisplayPos.X) * d.FramebufferScale.X, (q.ClipRect.W - d.DisplayPos.Y) * d.FramebufferScale.Y);
                if (x1 <= x0 || y1 <= y0) continue;
                Gl.Scissor((int) x0, (int) (fh - y1), (int) (x1 - x0), (int) (y1 - y0));
                Gl.BindTextureUnit(0, (uint) q.TextureId);
                Gl.DrawElementsBaseVertex(4, (int) q.ElemCount, 0x1403, (bi + (nint) q.IdxOffset) * 2, bs + (int) q.VtxOffset);
            }
            bs += l.VtxBuffer.Size; bi += l.IdxBuffer.Size;
        }
        Gl.Disable(0x0C11); Gl.Disable(0x0BE2); Gl.Enable(0x8DB9);
    }
}
