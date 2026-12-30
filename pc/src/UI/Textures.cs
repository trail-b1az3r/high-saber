// Turns the core's pictures into Unity sprites, and loads the pictures the mod ships in its assembly. Game side.
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HighSaber.PC.Server;
using HMUI;
using UnityEngine;

namespace HighSaber.PC.UI {
    internal static class Textures {
        /// Puts a sprite into a picture of a layout. BSML's own `source` takes the name of a file, not a sprite.
        /// `image` is null until the layout is built, so views call this again in their "#post-parse".
        public static void Put(ImageView image, Sprite sprite) {
            if (image != null && sprite != null) image.sprite = sprite;
        }

        private static readonly Dictionary<string, Sprite> embedded = new Dictionary<string, Sprite>();

        /// A sprite from RGBA rows (see Canvas). Unity wants the rows from the bottom up.
        public static Sprite FromCanvas(HighSaber.PC.Server.Canvas canvas) {
            var texture = new Texture2D(canvas.Width, canvas.Height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            texture.LoadRawTextureData(canvas.BottomUpPixels());
            texture.Apply();
            return Sprite.Create(texture, new Rect(0, 0, canvas.Width, canvas.Height), new Vector2(0.5f, 0.5f));
        }

        /// A sprite from a PNG, JPEG or the first frame of a GIF that the server sent. Null when it can't be shown.
        public static Sprite FromBytes(byte[] bytes) {
            if (bytes == null || bytes.Length == 0) return null;
            var picture = Draw.StillOfGif(bytes);
            if (picture != null) return FromCanvas(picture);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            if (!texture.LoadImage(bytes)) return null;
            return Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f));
        }

        /// One of the pictures in the assets folder, by its name without the ".png", such as "type_bombs" or "logo". Null when there is none.
        public static Sprite Asset(string name) {
            if (embedded.TryGetValue(name, out var known)) return known;
            Sprite sprite = null;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("HighSaber.PC.Assets." + name + ".png")) {
                if (stream != null) {
                    var bytes = new byte[stream.Length];
                    stream.Read(bytes, 0, bytes.Length);
                    sprite = FromBytes(bytes);
                }
            }
            embedded[name] = sprite;
            return sprite;
        }

        /// A picture drawn by the core, by its glyph name (clan, runs, link, ask, done, lock, chains, disc, rim)
        private static readonly Dictionary<string, Sprite> glyphs = new Dictionary<string, Sprite>();
        public static Sprite Glyph(string name) {
            if (!glyphs.TryGetValue(name, out var sprite)) glyphs[name] = sprite = FromCanvas(Draw.Glyph(name));
            return sprite;
        }
    }
}
