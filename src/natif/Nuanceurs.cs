namespace HLExtracteur.Natif;

/// <summary>Programmes executes par la carte graphique.</summary>
public static class Nuanceurs
{
    private const string Commun = """
        #version 450 core
        #extension GL_ARB_shader_draw_parameters : enable
        struct Instance { vec4 p; vec4 q; vec4 e; };                                   // p.w : groupe, e.w : lot
        struct Groupe { vec4 boule; uint debut; uint total; uint carte; uint famille; }; // carte : bits 0-5 niveau de detail a employer, 6 visible, 7 hitbox, 8 dessiner le modele
        struct Commande { uint n; uint instances; uint premier; int base; uint debut; uint matiere; uint compteur; uint seau; };
        struct Matiere { vec4 teinte; uvec4 i; vec4 motif[4]; };                       // teinte.a : seuil ; i : couche couleur, couche opacite, drapeaux, inutilise
        vec3 tourner(vec4 q, vec3 v) { return v + 2.0 * cross(q.xyz, cross(q.xyz, v) + q.w * v); }

        """;

    /// <summary>Pour chaque objet : est-il a l'ecran, assez grand, et avec quel niveau de detail ?</summary>
    public const string Trier = Commun + """
        layout(local_size_x = 128) in;
        layout(std430, binding = 0) readonly buffer B0 { Instance objet[]; };
        layout(std430, binding = 1) readonly buffer B1 { Groupe groupe[]; };
        layout(std430, binding = 2) readonly buffer B2 { uint lot[]; };
        layout(std430, binding = 3) buffer B3 { uint compteur[]; };
        layout(std430, binding = 4) writeonly buffer B4 { uint visible[]; };
        uniform uint nb; uniform vec3 oeil; uniform vec4 plans[5]; uniform float echelle, seuil, fin, moyen;
        layout(binding = 3) uniform sampler2D couverture;
        uniform mat4 vuAvant; uniform vec3 oeilAvant; uniform vec2 tailleHiz, ecran; uniform int occlusion; uniform float pres;
        layout(binding = 4) uniform sampler2D hiz;

        void ranger(uint g, uint k) { uint n = atomicAdd(compteur[g * 4u + k], 1u); visible[groupe[g].debut + k * groupe[g].total + n] = gl_GlobalInvocationID.x; }

        bool cache(vec3 c, float r) { // derriere ce que l'image precedente montrait ?
            vec3 v = c + oeil - oeilAvant; float d = length(v); if (d < r * 1.2 + 1.0) return false;
            vec4 p = vuAvant * vec4(v, 1.0); if (p.w < pres + r) return false;
            vec2 m = p.xy / p.w * 0.5 + 0.5; float t = r / (p.w - r) * echelle / ecran.y * 1.1; vec2 e = vec2(t * ecran.y / ecran.x, t);
            vec2 a = m - e, b = m + e; if (a.x < 0.0 || a.y < 0.0 || b.x > 1.0 || b.y > 1.0) return false;
            float n = ceil(log2(max(max((b.x - a.x) * tailleHiz.x, (b.y - a.y) * tailleHiz.y), 1.0)));
            float z = min(min(textureLod(hiz, a, n).r, textureLod(hiz, vec2(b.x, a.y), n).r), min(textureLod(hiz, vec2(a.x, b.y), n).r, textureLod(hiz, b, n).r));
            return pres / (p.w - r) < z * 0.998; // profondeur inversee : plus petit veut dire plus loin
        }

        void main() {
            uint i = gl_GlobalInvocationID.x; if (i >= nb) return;
            Instance o = objet[i]; uint g = floatBitsToUint(o.p.w); if (g == 0xffffffffu) return;
            Groupe G = groupe[g]; if ((G.carte & 64u) == 0u) return;
            uint cle = floatBitsToUint(o.e.w), L = lot[cle & 0x3fffffffu]; if ((L & 1u) == 0u) return;
            vec3 m = o.p.xyz + tourner(o.q, o.e.xyz * G.boule.xyz), c = m - oeil, e = abs(o.e.xyz); float r = G.boule.w * max(e.x, max(e.y, e.z));
            for (int k = 0; k < 5; k++) if (dot(plans[k].xyz, c) + plans[k].w < -r) return;
            float d = max(length(c) - r * 0.5, 0.05), px = r * echelle / d;
            if (px < seuil) return;
            if ((L & 2u) != 0u && cle < 0x80000000u && r < 40.0 && texelFetch(couverture, ivec2(floor(m.xz / 50.0)) + 512, 0).r > 0.5) return; // copie lointaine d'un objet charge pour de bon
            if (occlusion != 0 && cache(c, r)) return;
            uint voulu = px > fin ? 0u : px > moyen ? 1u : 2u;
            if ((G.carte & 256u) != 0u) ranger(g, (G.carte >> (voulu * 2u)) & 3u);
            if ((G.carte & 128u) != 0u) ranger(g, 3u);
        }
        """;

    /// <summary>Tasse les commandes utiles au debut de leur seau, sans changer leur ordre. Trois passages, selon etape.</summary>
    public const string Tasser = Commun + """
        layout(local_size_x = 256) in;
        layout(std430, binding = 3) readonly buffer B3 { uint compteur[]; };
        layout(std430, binding = 5) readonly buffer B5 { Commande source[]; };
        layout(std430, binding = 6) writeonly buffer B6 { Commande sortie[]; };
        layout(std430, binding = 7) buffer B7 { uint rang[]; };    // rang[i] : commandes utiles avant i
        layout(std430, binding = 8) buffer B8 { uint bloc[]; };
        layout(std430, binding = 9) writeonly buffer B9 { uint parSeau[]; };
        layout(std430, binding = 10) readonly buffer B10 { uvec2 seau[]; }; // debut, fin
        uniform uint nb, nbSeaux; uniform int etape;
        shared uint utile[256];
        bool sert(uint i) { return i < nb && compteur[source[i].compteur] > 0u; }
        void main() {
            uint i = gl_GlobalInvocationID.x, l = gl_LocalInvocationIndex, b = gl_WorkGroupID.x;
            if (etape == 0) {
                utile[l] = sert(i) ? 1u : 0u; barrier();
                if (l == 0u) { uint s = 0u; for (uint k = 0u; k < 256u; k++) { uint v = utile[k]; rang[b * 256u + k] = s; s += v; } bloc[b] = s; }
            } else if (etape == 1) {
                if (i == 0u) { uint s = 0u; uint n = (nb + 256u) / 256u; for (uint k = 0u; k < n; k++) { uint v = bloc[k]; bloc[k] = s; s += v; } }
            } else if (etape == 2) {
                if (i <= nb) rang[i] += bloc[i / 256u];
            } else if (etape == 3) {
                if (i < nb && sert(i)) { Commande c = source[i]; c.instances = compteur[c.compteur]; uint d = seau[c.seau].x; sortie[d + rang[i] - rang[d]] = c; }
                if (i < nbSeaux) parSeau[i] = rang[seau[i].y] - rang[seau[i].x];
            }
        }
        """;

    // Dernier mot d'un objet : son lot, puis deux drapeaux. 31 : plan d'eau qu'on ne perce pas. 30 : objet choisi, ou qu'on est en train de poser.
    /// <summary>choix : on ne dessine pas des couleurs mais le numero de chaque objet, pour savoir ce qui est sous la souris.</summary>
    public static string Sommets(bool choix) => Commun + (choix ? "#define CHOIX\n" : "") + """
        layout(location = 0) in vec3 p; layout(location = 1) in vec3 n; layout(location = 2) in vec2 uv;
        layout(std430, binding = 0) readonly buffer B0 { Instance objet[]; };
        layout(std430, binding = 2) readonly buffer B2 { uint lot[]; };
        layout(std430, binding = 4) readonly buffer B4 { uint visible[]; };
        layout(std430, binding = 6) readonly buffer B6 { Commande commande[]; };
        uniform mat4 vue; uniform vec3 oeil; uniform uint seau;
        layout(location = 0) out vec3 vPos; layout(location = 1) out vec3 vNormale; layout(location = 2) out vec2 vUv; layout(location = 3) flat out uint vMatiere; layout(location = 4) flat out uint vLoin;
        #ifdef CHOIX
        layout(location = 5) flat out uint vObjet; uniform int saute;
        #endif
        void main() {
            uint numero = visible[gl_BaseInstanceARB + gl_InstanceID]; Instance o = objet[numero];
            vPos = tourner(o.q, p * o.e.xyz) + (o.p.xyz - oeil);
            vNormale = tourner(o.q, n / max(abs(o.e.xyz), 1e-5) * sign(o.e.xyz + 1e-9)); vUv = uv;
            vMatiere = commande[seau + gl_DrawIDARB].matiere; uint cle = floatBitsToUint(o.e.w); vLoin = (lot[cle & 0x3fffffffu] & 2u) | (cle >> 31);
            gl_Position = vue * vec4(vPos, 1.0);
            if (vLoin != 0u) gl_Position.z *= 0.9985; // la copie lointaine reste derriere le vrai decor
        #ifdef CHOIX
            vObjet = vLoin != 0u ? 0u : numero + 1u;
            if (saute != 0 && (cle & 0x40000000u) != 0u) gl_Position = vec4(0.0, 0.0, -2.0, 1.0);
        #endif
        }
        """;

    /// <summary>genre : 0 opaque, 1 decoupe, 2 marque posee, 3 transparent, 4 hitbox.</summary>
    public static string Pixels(int genre, bool loin, bool choix = false) => Commun + $"#define GENRE {genre}\n{(loin ? "#define LOIN\n" : "")}{(choix ? "#define CHOIX\n" : "")}" + """
        layout(location = 0) in vec3 vPos; layout(location = 1) in vec3 vNormale; layout(location = 2) in vec2 vUv; layout(location = 3) flat in uint vMatiere; layout(location = 4) flat in uint vLoin;
        layout(std430, binding = 11) readonly buffer B11 { Matiere matiere[]; };
        layout(binding = 0) uniform sampler2DArray couleur; layout(binding = 1) uniform sampler2DArray opacite; layout(binding = 3) uniform sampler2D couverture;
        uniform vec3 oeil, soleil, ciel, brume; uniform vec2 porteeBrume; uniform int sansTexture;
        #ifdef CHOIX
        layout(location = 5) flat in uint vObjet; layout(location = 0) out uint numero;
        #else
        layout(location = 0) out vec4 image;
        #endif
        void main() {
            Matiere M = matiere[vMatiere]; uint f = M.i.z; vec4 c = vec4(M.teinte.rgb, 1.0);
            vec2 dx = dFdx(vUv), dy = dFdy(vUv);
        #ifdef LOIN
            if (vLoin == 2u && texelFetch(couverture, ivec2(floor((vPos.xz + oeil.xz) / 50.0)) + 512, 0).r > 0.5) discard; // le vrai decor est la
        #endif
            if ((f & 1u) != 0u) {
                vec4 t = textureGrad(couleur, vec3(vUv, float(M.i.x)), dx, dy);
                if ((f & 4u) != 0u) c.rgb = mix(mix(mix(M.motif[0].rgb, M.motif[1].rgb, t.r), M.motif[2].rgb, t.g), M.motif[3].rgb, t.b);
                else if ((f & 8u) != 0u) c.rgb *= t.r * 2.0;
                else if (sansTexture == 0) c.rgb *= t.rgb;
                if ((f & 16u) != 0u) { float r = length(vUv - 0.5); c.rgb = mix(M.motif[0].rgb, c.rgb, smoothstep(0.13, 0.15, r)) * smoothstep(0.045, 0.06, r); }
                if ((f & 32u) != 0u) c.a = t.a;
            }
            if ((f & 2u) != 0u) c.a = textureGrad(opacite, vec3(vUv, float(M.i.y)), dx, dy)[(f >> 8) & 3u];
            if ((f & 64u) != 0u) c.a = 1.0 - c.a; // masque des arbres lointains : blanc autour
        #if GENRE == 1
            if (c.a < M.teinte.a) discard;
            c.a = 1.0;
        #elif GENRE >= 2
            c.a *= M.motif[3].a;
            if (c.a < 0.004) discard;
        #endif
        #ifdef CHOIX
            numero = vObjet; if (GENRE >= 2 && GENRE < 4 && c.a < 0.12) discard;
        #else
            vec3 n = normalize(vNormale); if (dot(n, vPos) > 0.0) n = -n;
            vec3 lumiere = soleil * max(dot(n, normalize(vec3(60.0, 100.0, 35.0))), 0.0) + mix(vec3(0.205, 0.168, 0.120), vec3(0.807, 0.880, 0.913), n.y * 0.5 + 0.5) * ciel;
            c.rgb *= lumiere * 0.31831;
            c.rgb = mix(c.rgb, brume, clamp((length(vPos) - porteeBrume.x) / (porteeBrume.y - porteeBrume.x), 0.0, 1.0));
            image = c;
        #endif
        }
        """;

    public const string PleinEcran = """
        #version 450 core
        layout(location = 0) out vec2 uv;
        void main() { uv = vec2(gl_VertexID & 1, gl_VertexID >> 1) * 2.0; gl_Position = vec4(uv * 2.0 - 1.0, 0.0, 1.0); }
        """;

    public const string Ciel = """
        #version 450 core
        layout(location = 0) in vec2 uv; layout(location = 0) out vec4 image;
        uniform vec3 droite, haut, devant, brume, zenith;
        void main() { float h = normalize(devant + (uv.x * 2.0 - 1.0) * droite + (uv.y * 2.0 - 1.0) * haut).y; image = vec4(mix(brume, zenith, pow(clamp(h, 0.0, 1.0), 0.55)), 1.0); }
        """;

    /// <summary>Pyramide des profondeurs : chaque niveau garde le point le plus eloigne de ses quatre points.</summary>
    public const string Pyramide = """
        #version 450 core
        layout(local_size_x = 8, local_size_y = 8) in;
        layout(binding = 4) uniform sampler2D avant; layout(r32f, binding = 0) writeonly uniform image2D apres; uniform int niveau;
        void main() {
            ivec2 p = ivec2(gl_GlobalInvocationID.xy), t = imageSize(apres); if (p.x >= t.x || p.y >= t.y) return;
            ivec2 s = textureSize(avant, niveau), a = ivec2(vec2(p) * vec2(s) / vec2(t)), b = min(ivec2(ceil(vec2(p + 1) * vec2(s) / vec2(t))) - 1, s - 1); float z = 1.0;
            for (int y = a.y; y <= b.y; y++) for (int x = a.x; x <= b.x; x++) z = min(z, texelFetch(avant, ivec2(x, y), niveau).r);
            imageStore(apres, p, vec4(z));
        }
        """;

    /// <summary>Derniere etape : l'image calculee, aux couleurs de l'ecran.</summary>
    public const string Fin = """
        #version 450 core
        layout(location = 0) in vec2 uv; layout(binding = 0) uniform sampler2D t; layout(location = 0) out vec4 image;
        void main() { vec3 c = clamp(texture(t, uv).rgb, 0.0, 1.0); image = vec4(mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(0.0031308, c)), 1.0); }
        """;

    /// <summary>Silhouette des objets choisis.</summary>
    public const string SilhouetteSommets = Commun + """
        layout(location = 0) in vec3 p; layout(std430, binding = 0) readonly buffer B0 { Instance objet[]; };
        uniform mat4 vue; uniform vec3 oeil; uniform uint debut;
        void main() { Instance o = objet[debut + gl_InstanceID]; gl_Position = vue * vec4(tourner(o.q, p * o.e.xyz) + (o.p.xyz - oeil), 1.0); }
        """;
    public const string SilhouettePixels = "#version 450 core\nlayout(location = 0) out float image; void main() { image = 1.0; }";

    /// <summary>Contour orange : le bord de la silhouette, visible aussi derriere un mur.</summary>
    public const string Contour = """
        #version 450 core
        layout(location = 0) in vec2 uv; layout(binding = 0) uniform sampler2D masque; uniform vec2 pas; layout(location = 0) out vec4 image;
        void main() {
            float ici = texture(masque, uv).r, loin = 0.0, pres = 0.0;
            for (int i = 0; i < 12; i++) { float a = float(i) * 0.5235988; vec2 d = vec2(cos(a), sin(a)) * pas; loin = max(loin, texture(masque, uv + d * 2.2).r); pres = max(pres, texture(masque, uv + d * 1.2).r); }
            float bord = max(pres, loin * 0.55) * (1.0 - ici);
            image = vec4(1.0, 0.604, 0.180, max(bord, ici * 0.16)); if (image.a < 0.01) discard;
        }
        """;

    public const string PanneauSommets = """
        #version 450 core
        layout(location = 0) in vec2 p; layout(location = 1) in vec2 u; layout(location = 2) in vec4 c; uniform vec4 cadre; out vec2 vu; out vec4 vc;
        void main() { vu = u; vc = c; gl_Position = vec4((p - cadre.xy) / cadre.zw * vec2(2.0, -2.0) + vec2(-1.0, 1.0), 0.0, 1.0); }
        """;
    public const string PanneauPixels = """
        #version 450 core
        in vec2 vu; in vec4 vc; layout(binding = 0) uniform sampler2D t; out vec4 image;
        void main() { image = vc * texture(t, vu); }
        """;
}
