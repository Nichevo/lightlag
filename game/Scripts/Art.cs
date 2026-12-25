using Godot;

namespace Lightlag.Game;

/// <summary>
/// The approved drawings (game/Art, SVG), built into the game and turned into textures on first use.
/// Ships: Art/Ships/{drawing}[-cutaway].svg (the names are in ShipArt), nose right.
/// Idea cards: Art/Ideas/{idea id}.webp, 1120 x 384 (painted by tools/idea-art/paint_ideas.py); else the older
/// line drawing Art/Ideas/{idea id}.svg (make_ideas.py); else the shared Art/Ideas/{picture}.svg named in economy.json.
/// </summary>
public static class Art
{
    private static readonly Dictionary<string, Texture2D?> _cache = new();

    /// <summary>A drawing as a texture, e.g. Texture("Ideas", "escort"); null if there is no such drawing.</summary>
    public static Texture2D? Texture(string folder, string name, float scale = 1f)
    {
        var key = $"{folder}/{name}@{scale}";
        if (_cache.TryGetValue(key, out var t)) return t;
        var asm = typeof(Art).Assembly;
        using var stream = asm.GetManifestResourceStream($"Lightlag.Game.Art.{folder}.{name}.svg");
        Texture2D? tex = null;
        if (stream != null)
        {
            using var reader = new StreamReader(stream);
            var img = new Image();
            if (img.LoadSvgFromString(reader.ReadToEnd(), scale) == Error.Ok)
            {
                // Ships are drawn from a few dozen pixels long to the width of the screen: mipmaps keep the small ones clean.
                if (folder == "Ships")
                {
                    img.FixAlphaEdges();
                    img.GenerateMipmaps();
                }
                tex = ImageTexture.CreateFromImage(img);
            }
            else Main.Instance.Log.Warn("ui", "Drawing did not load", new { folder, name });
        }
        _cache[key] = tex;
        return tex;
    }

    /// <summary>
    /// A ship drawing's silhouette in plain white, without the plume (hullShare: how much of the drawing is hull),
    /// to colour and lay behind the drawing as a rim. Same proportions as the drawing; null if there is none.
    /// </summary>
    public static Texture2D? ShipShadow(string name, float hullShare)
    {
        var key = $"shadow/{name}";
        if (_cache.TryGetValue(key, out var t)) return t;
        Texture2D? tex = null;
        if (Texture("Ships", name, 0.5f)?.GetImage() is Image img)
        {
            img.ClearMipmaps();
            img.Convert(Image.Format.Rgba8);
            var (w, h) = (img.GetWidth(), img.GetHeight());
            var data = img.GetData();
            var stern = (int)(w * (1 - hullShare));
            for (var i = 0; i < w * h; i++)
            {
                data[i * 4] = data[i * 4 + 1] = data[i * 4 + 2] = 255;
                if (i % w < stern) data[i * 4 + 3] = 0;
            }
            var white = Image.CreateFromData(w, h, false, Image.Format.Rgba8, data);
            white.GenerateMipmaps();
            tex = ImageTexture.CreateFromImage(white);
        }
        _cache[key] = tex;
        return tex;
    }

    /// <summary>A painted picture (WebP) as a texture with mipmaps, so it stays smooth when drawn smaller; null if none.</summary>
    public static Texture2D? Painting(string folder, string name)
    {
        var key = $"{folder}/{name}.webp";
        if (_cache.TryGetValue(key, out var t)) return t;
        var asm = typeof(Art).Assembly;
        using var stream = asm.GetManifestResourceStream($"Lightlag.Game.Art.{folder}.{name}.webp");
        Texture2D? tex = null;
        if (stream != null)
        {
            using var mem = new MemoryStream();
            stream.CopyTo(mem);
            var img = new Image();
            if (img.LoadWebpFromBuffer(mem.ToArray()) == Error.Ok)
            {
                img.GenerateMipmaps();
                tex = ImageTexture.CreateFromImage(img);
            }
            else Main.Instance.Log.Warn("ui", "Picture did not load", new { folder, name });
        }
        _cache[key] = tex;
        return tex;
    }

    /// <summary>An idea card's picture: its painting, else its older drawing, else the shared one its data names, else the engine.</summary>
    public static Texture2D? IdeaPicture(string id, string? picture) =>
        Painting("Ideas", id) ?? Texture("Ideas", id) ?? Texture("Ideas", string.IsNullOrEmpty(picture) ? "engine" : picture);
}
