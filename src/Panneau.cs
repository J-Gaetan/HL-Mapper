using System.Text;
using System.Text.Json.Nodes;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace HLExtracteur;

/// <summary>Une image a toi devient un petit modele : un panneau d'un metre de haut qui la porte. Elle suit alors le meme chemin que tes autres modeles, jusqu'a sa conversion pour le jeu.</summary>
public static class Panneau
{
    private const int Cote = 4096; // le jeu n'emploie rien de plus grand

    public static (byte[] Glb, int Largeur, int Hauteur) Faire(byte[] octets)
    {
        var format = ""; Image<Rgba32> i;
        try { format = Image.DetectFormat(octets).Name; i = Image.Load<Rgba32>(octets); }
        catch (Exception e) when (e is UnknownImageFormatException or InvalidImageContentException or NotSupportedException or InvalidOperationException or ArgumentException) { throw new Probleme("L'Atelier ne sait pas lire cette image. Enregistre-la en PNG ou en JPG, puis recommence."); }
        using (i)
        {
            var tournee = i.Metadata.ExifProfile?.TryGetValue(SixLabors.ImageSharp.Metadata.Profiles.Exif.ExifTag.Orientation, out var o) == true && o!.Value > 1; if (tournee) i.Mutate(x => x.AutoOrient());
            var grande = Math.Max(i.Width, i.Height) > Cote; if (grande) i.Mutate(x => x.Resize(new ResizeOptions { Size = new Size(Cote, Cote), Mode = ResizeMode.Max, PremultiplyAlpha = false }));
            // Trouee : pleine ou vide. Transparente : beaucoup de points entre les deux, comme du verre.
            var (vides, demis) = (0L, 0L); i.ProcessPixelRows(l => { for (var y = 0; y < l.Height; y++) foreach (ref var p in l.GetRowSpan(y)) if (p.A < 16) vides++; else if (p.A < 240) demis++; });
            var tout = (long) i.Width * i.Height; var fond = vides + demis < tout / 2000 + 1 ? "OPAQUE" : demis > tout / 5 ? "BLEND" : "MASK";
            string type; if (!tournee && !grande && format is ("PNG" or "JPEG")) type = format == "PNG" ? "image/png" : "image/jpeg";
            else { using var s = new MemoryStream(); if (fond == "OPAQUE") i.Save(s, new JpegEncoder { Quality = 95 }); else i.Save(s, new PngEncoder()); octets = s.ToArray(); type = fond == "OPAQUE" ? "image/jpeg" : "image/png"; }
            return (Ranger(octets, type, fond, (float) i.Width / i.Height), i.Width, i.Height);
        }
    }

    /// <summary>Deux faces dos a dos : l'image se lit a l'endroit des deux cotes.</summary>
    private static byte[] Ranger(byte[] image, string type, string fond, float large)
    {
        var x = large / 2; const float e = .005f; // un centimetre d'epaisseur, pour que les deux faces ne se melangent pas
        float[] points = [-x, 0, e, x, 0, e, x, 1, e, -x, 1, e, x, 0, -e, -x, 0, -e, -x, 1, -e, x, 1, -e], sens = [0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, -1, 0, 0, -1, 0, 0, -1, 0, 0, -1], uv = [0, 1, 1, 1, 1, 0, 0, 0, 0, 1, 1, 1, 1, 0, 0, 0]; ushort[] coins = [0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7];
        using var b = new MemoryStream(); using var w = new BinaryWriter(b); var vues = new JsonArray();
        void Vue(Action f) { var d = b.Position; f(); vues.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = d, ["byteLength"] = b.Position - d }); while (b.Position % 4 != 0) w.Write((byte) 0); }
        Vue(() => { foreach (var v in points) w.Write(v); }); Vue(() => { foreach (var v in sens) w.Write(v); }); Vue(() => { foreach (var v in uv) w.Write(v); }); Vue(() => { foreach (var v in coins) w.Write(v); }); Vue(() => w.Write(image)); w.Flush();
        var matiere = new JsonObject { ["name"] = "Image", ["pbrMetallicRoughness"] = new JsonObject { ["baseColorTexture"] = new JsonObject { ["index"] = 0 }, ["metallicFactor"] = 0, ["roughnessFactor"] = .8 }, ["alphaMode"] = fond }; if (fond == "MASK") matiere["alphaCutoff"] = .5;
        var json = Encoding.UTF8.GetBytes(new JsonObject
        {
            ["asset"] = new JsonObject { ["version"] = "2.0", ["generator"] = "Atelier de carte" }, ["scene"] = 0, ["scenes"] = new JsonArray(new JsonObject { ["nodes"] = new JsonArray(0) }), ["nodes"] = new JsonArray(new JsonObject { ["mesh"] = 0 }),
            ["meshes"] = new JsonArray(new JsonObject { ["primitives"] = new JsonArray(new JsonObject { ["attributes"] = new JsonObject { ["POSITION"] = 0, ["NORMAL"] = 1, ["TEXCOORD_0"] = 2 }, ["indices"] = 3, ["material"] = 0 }) }),
            ["materials"] = new JsonArray(matiere), ["textures"] = new JsonArray(new JsonObject { ["source"] = 0, ["sampler"] = 0 }), ["samplers"] = new JsonArray(new JsonObject { ["wrapS"] = 10497, ["wrapT"] = 10497 }), ["images"] = new JsonArray(new JsonObject { ["bufferView"] = 4, ["mimeType"] = type }),
            ["accessors"] = new JsonArray(
                new JsonObject { ["bufferView"] = 0, ["componentType"] = 5126, ["count"] = 8, ["type"] = "VEC3", ["min"] = new JsonArray(-x, 0, -e), ["max"] = new JsonArray(x, 1, e) }, new JsonObject { ["bufferView"] = 1, ["componentType"] = 5126, ["count"] = 8, ["type"] = "VEC3" },
                new JsonObject { ["bufferView"] = 2, ["componentType"] = 5126, ["count"] = 8, ["type"] = "VEC2" }, new JsonObject { ["bufferView"] = 3, ["componentType"] = 5123, ["count"] = 12, ["type"] = "SCALAR" }),
            ["bufferViews"] = vues, ["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = b.Length }),
        }.ToJsonString());
        var vide = (4 - json.Length % 4) % 4; using var r = new MemoryStream(); using var t = new BinaryWriter(r);
        t.Write("glTF"u8); t.Write(2); t.Write(12 + 8 + json.Length + vide + 8 + (int) b.Length); t.Write(json.Length + vide); t.Write("JSON"u8); t.Write(json); for (var k = 0; k < vide; k++) t.Write((byte) ' ');
        t.Write((int) b.Length); t.Write("BIN\0"u8); t.Write(b.ToArray()); t.Flush(); return r.ToArray();
    }
}
