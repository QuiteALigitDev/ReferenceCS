using OpenTK.Graphics.OpenGL4;
using StbImageSharp;
using StbImageResizeSharp;
using System.Numerics;
using System.Text.Json;
using System.Collections.Concurrent;
using System.Diagnostics;

namespace ReferenceCS
{

    public class ImgData
    {
        public int width;
        public int height;
        public readonly int textureID;
        public int fullTextureID;
        public int fullWidth;
        public int fullHeight;
        public readonly string path;

        public ImgData(int w, int h, int t, string p)
        {
            width = w;
            height = h;
            textureID = t;
            path = p;
        }
    }

    public class CanvasItem
    {
        public Vector2 pos;
        public ImgData data;
        public float scale = 1.0f;

        public CanvasItem(Vector2 p, ImgData d)
        {
            pos = p;
            data = d;
        }
    }

    internal class helperFunc
    {
        // This was done by AI :( I was really struggling with it.
        public record PaletteColor(byte R, byte G, byte B, float Proportion)
        {
            public string Hex => $"#{R:X2}{G:X2}{B:X2}";
        }

        public static List<PaletteColor> ToPalette(long[] samples, int maxColors = 8)
        {
            long total = 0;
            for (int i = 3; i < samples.Length; i += 4)
                total += samples[i];

            var palette = new List<PaletteColor>();
            if (total == 0) return palette;

            for (int i = 0; i < samples.Length; i += 4)
            {
                long n = samples[i + 3];
                if (n == 0) continue;   // most of the 16384 slots are empty

                palette.Add(new PaletteColor(
                    (byte)(samples[i] / n),
                    (byte)(samples[i + 1] / n),
                    (byte)(samples[i + 2] / n),
                    (float)n / total));
            }

            return palette
                .OrderByDescending(c => c.Proportion)
                .Take(maxColors)
                .ToList();
        }

        // Translated from Colorgram.py https://github.com/obskyr/colorgram.py/blob/master/colorgram/colorgram.py
        // By me! I'm very proud of it :D
        public static long[] Sample(RawImage ri)
        {
            var top_two_bits = 0b11000000;
            var sides = 1 << 2;
            var cubes = Math.Pow(sides, 7);

            long[] samples = new long[(int)cubes];

            for (var x = 0; x < ri.Width; x++)
            {
                for (var y = 0; y < ri.Height; y++)
                {
                    int i = (y * ri.Width + x) * 4;

                    byte r = ri.Pixels[i];
                    byte g = ri.Pixels[i + 1];
                    byte b = ri.Pixels[i + 2];
                    byte a = ri.Pixels[i + 3];

                    var Y = (int)(r * 0.2126 + g * 0.7152 + b * 0.0722);

                    // To HSL, From https://stackoverflow.com/a/4794649// Posted by Chris Haas, modified by community. See post 'Timeline' for change history
                    // Retrieved 2026-11-27, License - CC BY-SA 2.5
                    float _R = (r / 255f);
                    float _G = (g / 255f);
                    float _B = (b / 255f);

                    float _Min = Math.Min(Math.Min(_R, _G), _B);
                    float _Max = Math.Max(Math.Max(_R, _G), _B);
                    float _Delta = _Max - _Min;

                    float H = 0;
                    float S = 0;
                    float L = (float)((_Max + _Min) / 2.0f);

                    if (_Delta != 0)
                    {
                        if (L < 0.5f)
                        {
                            S = (float)(_Delta / (_Max + _Min));
                        }
                        else
                        {
                            S = (float)(_Delta / (2.0f - _Max - _Min));
                        }


                        if (_R == _Max)
                        {
                            H = (_G - _B) / _Delta;
                        }
                        else if (_G == _Max)
                        {
                            H = 2f + (_B - _R) / _Delta;
                        }
                        else if (_B == _Max)
                        {
                            H = 4f + (_R - _G) / _Delta;
                        }
                    }

                    H /= 6f;
                    if (H < 0f) H += 1f; 

                    int h = (int)(H * 255f);
                    int s = (int)(S * 255f);
                    int l = (int)(L * 255f);


                    var packed = (Y & top_two_bits) << 4;
                    packed |= ((int)h & top_two_bits) << 2;
                    packed |= ((int)l & top_two_bits) << 0;

                    packed *= 4;
                    samples[packed] += r;
                    samples[packed + 1] += g;
                    samples[packed + 2] += b;
                    samples[packed + 3] += 1;
                }
            }
            return samples;
        }

        public record RawImage(byte[] Pixels, int Width, int Height);
        public static RawImage LoadPixels(string path)
        {
            using var stream = File.OpenRead(path);
            var img = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
            return new RawImage(img.Data, img.Width, img.Height);
        }

        public static RawImage ResizeImage(RawImage img, int maxWidth, int maxHeight)
        {
            if (img.Width <= maxWidth && img.Height <= maxHeight)
                return img;

            double ratio = Math.Max((double)img.Width / maxWidth, (double)img.Height / maxHeight);
            int newWidth = Math.Max(1, (int)(img.Width / ratio));
            int newHeight = Math.Max(1, (int)(img.Height / ratio));

            var output = new byte[newWidth * newHeight * 4];
            StbImageResize.stbir_resize_uint8(img.Pixels, img.Width, img.Height, img.Width * 4,
                                            output, newWidth, newHeight, newWidth * 4, 4);

            return new RawImage(output, newWidth, newHeight);
        }

        // Copied from the OpenTK example 

        static float[] vertices = {
            //Position           Texture coordinates
            1.0f,  1.0f, 0.0f,  1.0f, 1.0f, // top right
            1.0f, -1.0f, 0.0f,  1.0f, 0.0f, // bottom right
            -1.0f, -1.0f, 0.0f,  0.0f, 0.0f, // bottom left
            -1.0f,  1.0f, 0.0f,  0.0f, 1.0f  // top left
        };
        static uint[] indices =
        {
            0, 1, 3, // First triangle
            1, 2, 3  // Second triangle
        };

        public static int _vao;
        public static int _vbo;
        public static int _ebo;

        public static void SetUpRenderVP()
        {
             _vao = GL.GenVertexArray();
            GL.BindVertexArray(_vao);

            _vbo = GL.GenBuffer();
            GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            GL.BufferData(BufferTarget.ArrayBuffer, vertices.Length * sizeof(float), vertices, BufferUsageHint.StaticDraw);

            _ebo = GL.GenBuffer();
            GL.BindBuffer(BufferTarget.ElementArrayBuffer, _ebo);
            GL.BufferData(BufferTarget.ElementArrayBuffer, indices.Length * sizeof(uint), indices, BufferUsageHint.StaticDraw);

            GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 5 * sizeof(float), 0);
            GL.EnableVertexAttribArray(0);

            GL.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, 5 * sizeof(float), 3 * sizeof(float));
            GL.EnableVertexAttribArray(1);
        }

        public static void RenderImageVP()
        {
            GL.BindVertexArray(_vao);
            GL.DrawElements(PrimitiveType.Triangles, indices.Length, DrawElementsType.UnsignedInt, 0);
        }

        record Decoded(string Path, RawImage? Image);

        static readonly ConcurrentQueue<Decoded> ready = new();
        static readonly SemaphoreSlim gate = new(4);  
        static readonly HashSet<string> seen = new();      

        // HelperFunctions.cs
        public static string UniquePath(string dir, string fileName)
        {
            string name = Path.GetFileNameWithoutExtension(fileName), ext = Path.GetExtension(fileName);
            string p = Path.Combine(dir, fileName);
            for (int i = 1; File.Exists(p); i++) p = Path.Combine(dir, $"{name} ({i}){ext}");
            return p;
        }
        static readonly HashSet<string> Exts = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tga", ".webp"];

        public static void QueueImage(string path)
        {
            if (!Exts.Contains(Path.GetExtension(path).ToLowerInvariant())) return;
            if (Game.imageCache.ContainsKey(path) || !seen.Add(path)) return;

            _ = Task.Run(async () =>
            {
                await gate.WaitAsync();
                try
                {
                    var image = ResizeImage(LoadPixels(path), ThumbWidth, 1000000);
                    ready.Enqueue(new Decoded(path, image));
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Skipping Path {path}, {ex.Message}");
                }
                finally { gate.Release(); }
            });
        }

        // Call once per frame on the main thread, before any ImGui calls
        public void PumpUploads(double budgetMs = 8)
        {
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalMilliseconds < budgetMs && ready.TryDequeue(out var d))
            {
                if (d.Image == null || Game.imageCache.ContainsKey(d.Path)) continue;

                var (tex, w, h) = LoadTexture(d.Image, loadmipmaps: true);
                Game.imageCache[d.Path] = new ImgData(w, h, tex, d.Path);
            }
        }

        public static void syncCache()
        {
            var gone = Game.imageCache.Keys.Where(p => !File.Exists(p)).ToHashSet();

            foreach (var path in gone)
            {
                var d = Game.imageCache[path];
                GL.DeleteTexture(d.textureID);
                if (d.fullTextureID != 0 && d.fullTextureID != d.textureID)
                    GL.DeleteTexture(d.fullTextureID);
                Game.imageCache.Remove(path);
                seen.Remove(path);
            }

            if (gone.Count > 0)
            {
                Game.CurCanvas.RemoveAll(item => gone.Contains(item.data.path));
                Game.FocusedId = -1;
                Game.dragID = -1;
            }

            if (Directory.Exists(Game.WorkspaceDir))
            {
                foreach (var path in Directory.EnumerateFiles(Game.WorkspaceDir))
                    QueueImage(path);
            }
        }

        public static (int TextureId, int Width, int Height) LoadTexture(RawImage image, bool loadmipmaps = false)
        {
            int texId = GL.GenTexture();
            GL.BindTexture(TextureTarget.Texture2D, texId);

            // Required texture parameters (without MinFilter, OpenGL renders a white/black box)
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, loadmipmaps ? (int)TextureMinFilter.LinearMipmapLinear : (int)TextureMinFilter.Linear);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

            GL.TexImage2D(
                TextureTarget.Texture2D,
                level: 0,
                PixelInternalFormat.Rgba,
                image.Width,
                image.Height,
                border: 0,
                PixelFormat.Rgba,
                PixelType.UnsignedByte,
                image.Pixels
            );

            if (loadmipmaps) GL.GenerateMipmap(GenerateMipmapTarget.Texture2D);

            GL.BindTexture(TextureTarget.Texture2D, 0);
            return (texId, image.Width, image.Height);
        }

        const int MaxFullSize = 4096;

        public void EnsureFullTexture(ImgData d)
        {
            if (d.fullTextureID != 0) return;

            d.fullTextureID = d.textureID;   // fallback, so a failed load isn't retried every frame

            try
            {
                var image = ResizeImage(LoadPixels(d.path), MaxFullSize, MaxFullSize);
                var (tex, _, _) = LoadTexture(image, loadmipmaps: true);
                d.fullTextureID = tex; 
                d.fullWidth = image.Width;
                d.fullHeight = image.Height;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Full-res load failed {d.path}, {ex}");
            }
        }

        public void SetWorkspace(string dir)
        {
            SaveCanvasFile(Game.CurCanvas, Game.CurCanvasName);        
            foreach (var d in Game.imageCache.Values) {
                GL.DeleteTexture(d.textureID);
                if (d.fullTextureID != 0 && d.fullTextureID != d.textureID) GL.DeleteTexture(d.fullTextureID);
            }
            Game.imageCache.Clear(); seen.Clear();
            Game.CurCanvas = new(); Game.CurCanvasName = null; Game.FocusedId = -1;
            if (Game.CurView == 2) Game.CurView = 0;
            Game.WorkspaceDir = dir; Game.SaveSettings();
            RefreshCanvases(); syncCache();
        }
        public void RefreshCanvases()
        {
            Game.Canvases.Clear();

            if (!Directory.Exists(Game.CanvasDir)) return;

            foreach (var file in Directory.EnumerateFiles(Game.CanvasDir))
                Game.Canvases.Add(Path.GetFileName(file));

            Game.Canvases.Sort();
        }

        public void DeleteCanvas(string name)
        {
            try
            {
                var path = Path.Combine(Game.CanvasDir, name);
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to delete {name}, {ex}");
                return;
            }

            Game.Canvases.Remove(name);

            if (Game.CurCanvasName == name)
            {
                Game.CurCanvas = new();
                Game.CurCanvasName = null;
                Game.FocusedId = -1;
                if (Game.CurView == 2) Game.CurView = 0;
            }
        }
        public Dictionary<string, (Vector2 pos, float width)> LoadCanvasFile(string fileName)
        {
            var result = new Dictionary<string, (Vector2 pos, float width)>();
            var canvasPath = Path.Combine(Game.CanvasDir, fileName);

            if (!File.Exists(canvasPath))
            {
                Console.WriteLine($"Canvas file not found: {canvasPath}");
                return result;
            }

            try
            {
                var raw = JsonSerializer.Deserialize<Dictionary<string, float[]>>(File.ReadAllText(canvasPath));
                foreach (var (path, v) in raw ?? [])
                {
                    if (v.Length >= 2)
                        result[path] = (new Vector2(v[0], v[1]), v.Length >= 3 ? v[2] : 0f);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to read canvas file {fileName}, {ex}");
            }

            return result;
        }

        public void SaveCanvasFile(List<CanvasItem>? c, string? name)
        {
            if (c == null || name == null){return;}

            var canvas = new Dictionary<string, float[]>();

            foreach(var k in c)
            {
                // Saved as on-screen width in pixels instead of the raw scale: the thumbnail size depends on
                // the window width when the image was loaded, so a bare scale would come back a different size.
                canvas[k.data.path] = [k.pos.X, k.pos.Y, k.data.width * k.scale];
            }

            var canvasPath = Path.Combine(Game.CanvasDir, name);

            try
            {
                var serialized = JsonSerializer.Serialize(canvas, new JsonSerializerOptions {WriteIndented = true});
                Directory.CreateDirectory(Game.CanvasDir);
                File.WriteAllText(canvasPath, serialized);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed Save {name}, {ex}");
            }
        }

        public void OpenCanvas(string name)
        {
            if (Game.CurCanvasName == name) return;

            SaveCanvasFile(Game.CurCanvas, Game.CurCanvasName);

            Game.CurCanvas = new();
            Game.FocusedId = -1;

            foreach (var file in LoadCanvasFile(name))
            {
                var img = GetImage(file.Key);
                if (img == null) continue;

                var item = new CanvasItem(file.Value.pos, img);
                if (file.Value.width > 0 && img.width > 0)
                    item.scale = Math.Clamp(file.Value.width / img.width, Game.MinScale, Game.MaxScale);

                Game.CurCanvas.Add(item);
            }

           Game.CurCanvasName = name;
        }

        public const int ThumbWidth = 800;
        public ImgData? GetImage(string path)
        {
            if (Game.imageCache.TryGetValue(path, out var cached)) return cached;

            try {
                using (var stream = File.OpenRead(path))
                {
                    if (Game.inspector.DetermineFileFormat(stream) is not FileSignatures.Formats.Image)
                        return null;
                }

                var image = ResizeImage(LoadPixels(path), ThumbWidth, 1000000);
                var (pnterImg, width, height) = LoadTexture(image);
                var data = new ImgData(width, height, pnterImg, path);
                Game.imageCache[path] = data;
                return data;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Skipping Path {path}, {ex}");
                return null;
            }
        }

    }
}