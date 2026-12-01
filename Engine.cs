using OpenTK.Graphics.OpenGL4;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;
using Dear_ImGui_Sample.Backends;
using ImGuiNET;
using System.Runtime.InteropServices;
using FileSignatures;
using System.Numerics;
using NativeFileDialogSharp;
using System.IO.Pipelines;
using System.IO;
using System.Net;
using System.Runtime.CompilerServices;

namespace ReferenceCS
{

    public class Game(int width, int height, string title) : GameWindow(
                GameWindowSettings.Default,
                new NativeWindowSettings() { ClientSize = (width, height), Title = title }
                )
    {

        int FBO, renderedTexture, depthrenderbuffer;
        int quadVAO, quadVBO;

        public static int CurView = 0;
        public static string WorkspaceDir = "/home/sh/Photos/Drawings/ReferencePhotos";
        public static string CanvasDir => Path.Combine(WorkspaceDir, "Canvases");

        public static Vector2 viewportSize;
        public static List<CanvasItem> CurCanvas = new();
        public static string? CurCanvasName;
        public static List<string> Canvases = new();
        bool openNewCanvasPopup;
        bool openImgURLPopup;
        bool openImgDiskPopup;
        bool openDeleteImgPopup;
        DialogResult result = null!;
        string newCanvasName = "";
        string url = "";
        string? canvasToDelete;
        string? imgToDelete;
        bool openDeletePopup;
        public static Dictionary<string, ImgData> imageCache = new();
        public static FileFormatInspector inspector = new();
        public static int collumns = 5;
        public static int FocusedId = -1;
        public static int dragID = -1;
        helperFunc hf = new();
        List<ImgData> sortedImages = new();
        public Shader? shader;
        Shader? screenShader;

        System.Numerics.Vector2 fboMouse;  
        System.Numerics.Vector2 LastfboMouse;  
        System.Numerics.Vector2 fboMouseGL;
        bool mouseInViewport;

        public const float MinScale = 0.1f;
        public const float MaxScale = 20f;

        static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(30) };
        volatile bool downloading;
        volatile string downloadStatus = "";
        volatile bool needsImageRefresh = false;

        List<helperFunc.PaletteColor> curPallete;
        string PalletePath;
        async Task DownloadImageAsync(Uri uri)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, uri);
                req.Headers.UserAgent.ParseAdd("Mozilla/5.0");   // some sites block requests without one

                using var response = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
                response.EnsureSuccessStatusCode();

                // File name from the URL path (ignores ?query=stuff)
                string fileName = Uri.UnescapeDataString(Path.GetFileName(uri.AbsolutePath));
                fileName = string.Concat(fileName.Split(Path.GetInvalidFileNameChars()));

                // No extension? Guess one from the content type
                if (string.IsNullOrEmpty(Path.GetExtension(fileName)))
                {
                    string ext = response.Content.Headers.ContentType?.MediaType switch
                    {
                        "image/png" => ".png",
                        "image/jpeg" => ".jpg",
                        "image/gif" => ".gif",
                        "image/bmp" => ".bmp",
                        _ => ""
                    };
                    fileName = (fileName == "" ? "download" : fileName) + ext;
                }

                Directory.CreateDirectory(WorkspaceDir);
                string dest = Path.Combine(WorkspaceDir, fileName);

                await using (var fs = new FileStream(dest, FileMode.Create, FileAccess.Write))
                {
                    await response.Content.CopyToAsync(fs);
                }

                downloadStatus = $"Saved {fileName}";
                needsImageRefresh = true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Download failed: {ex}");
                downloadStatus = $"Failed: {ex.Message}";
            }
            finally
            {
                downloading = false;
            }
        }

        protected override void OnUpdateFrame(FrameEventArgs e)
        {
            base.OnUpdateFrame(e);
        }

        // This function runs once when the winodw opens.
        // Init Code Should Go Here!
        protected override void OnLoad()
        {
            base.OnLoad();

            // Background Color when we run GL.Clear() in OnRenderFrame.
            GL.ClearColor(0.1059f, 0.1059f, 0.1059f, 0.0f);

            //Frame Buffer Code from https://www.opengl-tutorial.org/intermediate-tutorials/tutorial-14-render-to-texture/
            // Set up Frame Buffer
            FBO = GL.GenFramebuffer();
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, FBO);

            shader = new("vert.vert", "frag.frag");

            helperFunc.SetUpRenderVP();

            renderedTexture = GL.GenTexture(); // create a texture we're going to render to
            GL.BindTexture(TextureTarget.Texture2D, renderedTexture); // bind a texture to renderedTexture
            GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba, FramebufferSize.X, FramebufferSize.Y, 0, PixelFormat.Rgba, PixelType.UnsignedByte, 0); // give an empty image to opengl ( the last "0" )

            // poor filtering needed
            GL.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, new int[] { (int)TextureMagFilter.Nearest });
            GL.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, new int[] { (int)TextureMagFilter.Nearest });
            GL.FramebufferTexture(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, renderedTexture, 0);

            // GL depth buffer
            depthrenderbuffer = GL.GenRenderbuffer();
            GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, depthrenderbuffer);
            GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, RenderbufferStorage.DepthComponent24, FramebufferSize.X, FramebufferSize.Y);
            GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, depthrenderbuffer);

            var Drawbuffers = new DrawBuffersEnum[] { DrawBuffersEnum.ColorAttachment0 };
            GL.DrawBuffers(1, Drawbuffers);

            var status = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
            if (status != FramebufferErrorCode.FramebufferComplete)
                Console.WriteLine($"FBO incomplete: {status}");
    
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0); // back to screen

            float[] g_quad_vertex_buffer_data = {
                -1.0f, -1.0f, 0.0f,
                1.0f, -1.0f, 0.0f,
                -1.0f,  1.0f, 0.0f,
                -1.0f,  1.0f, 0.0f,
                1.0f, -1.0f, 0.0f,
                1.0f,  1.0f, 0.0f,
            };

            quadVAO = GL.GenVertexArray();
            GL.BindVertexArray(quadVAO);
            quadVBO = GL.GenBuffer();
            GL.BindBuffer(BufferTarget.ArrayBuffer, quadVBO);
            GL.BufferData(BufferTarget.ArrayBuffer, g_quad_vertex_buffer_data.Length * sizeof(float), g_quad_vertex_buffer_data, BufferUsageHint.StaticDraw);
            GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 3 * sizeof(float), 0);
            GL.EnableVertexAttribArray(0);
            GL.BindVertexArray(0);

            screenShader = new Shader("screen.vert", "screen.frag");

            GL.Enable(EnableCap.DepthTest);

            // ImGUI set up, backend for openTK provided by NogginBops https://github.com/NogginBops/ImGui.NET_OpenTK_Sample/blob/opentk4.0/Dear%20ImGui%20Sample/Window.cs 36-50
            ImGui.CreateContext();
            ImGuiIOPtr io = ImGui.GetIO();
            io.ConfigFlags |= ImGuiConfigFlags.NavEnableKeyboard;
            //io.ConfigFlags |= ImGuiConfigFlags.
            io.ConfigFlags |= ImGuiConfigFlags.NavEnableGamepad;
            io.ConfigFlags |= ImGuiConfigFlags.DockingEnable;
            //io.ConfigFlags |= ImGuiConfigFlags.;

            unsafe{
                ImFontConfigPtr cfg = ImGuiNative.ImFontConfig_ImFontConfig();
                ImFontConfigPtr glyphCfg = ImGuiNative.ImFontConfig_ImFontConfig();
                cfg.OversampleH = 2;
                cfg.OversampleV = 2;
                cfg.PixelSnapH = true;
                glyphCfg.PixelSnapH = true;
                glyphCfg.MergeMode = true;
                ushort[] iconRanges = [0xEA60, 0xEC84, 0xF000, 0xF2FF, 0];
                var _iconRangeHandle = GCHandle.Alloc(iconRanges, GCHandleType.Pinned);
                nint rangePtr = _iconRangeHandle.AddrOfPinnedObject();   //icons_ranges[] = { 0xea60, 0xec84, 0 };
                io.Fonts.AddFontFromFileTTF("fonts/0xProtoNerdFont-Regular.ttf", 25.0f, cfg);
                io.Fonts.AddFontFromFileTTF("fonts/0xProtoNerdFont-Regular.ttf", 25.0f, glyphCfg, rangePtr);

                cfg.Destroy();
            }

            SetupImGuiCatppuccinMochaStyle();

            ImGuiStylePtr style = ImGui.GetStyle();

            ImguiImplOpenTK4.Init(this);
            ImguiImplOpenGL3.Init();

            hf.RefreshCanvases();
        }

        bool IsPointInSquare(float px, float py, float sqX, float sqY, float sizeX, float sizeY)
        {
            return px >= sqX && px <= sqX + sizeX &&
                py >= sqY && py <= sqY + sizeY;
        }

        void SetupImGuiCatppuccinMochaStyle()
        {
            var style = ImGui.GetStyle();
            var colors = style.Colors;

            // --- 1. Sizing and Spacing (Soft & Modern) ---
            style.WindowPadding = new Vector2(12.0f, 12.0f);
            style.FramePadding = new Vector2(6.0f, 4.0f);
            style.ItemSpacing = new Vector2(8.0f, 6.0f);
            style.ScrollbarSize = 14.0f;
            style.GrabMinSize = 12.0f;

            // --- 2. Borders & Rounding ---
            style.WindowRounding = 8.0f;
            style.FrameRounding = 5.0f;
            style.PopupRounding = 5.0f;
            style.ScrollbarRounding = 12.0f;
            style.GrabRounding = 5.0f;
            style.TabRounding = 5.0f;

            style.WindowBorderSize = 1.0f;
            style.FrameBorderSize = 0.0f; // Minimalist look
            style.PopupBorderSize = 1.0f;

            // --- 3. The Catppuccin Mocha Palette ---
            // Base: #1e1e2e | Mantle: #181825 | Crust: #11111b
            // Text: #cdd6f4 | Subtext0: #a6adc8 | Surface0: #313244
            // Lavender: #b4befe | Sapphire: #74c7ec | Mauve: #cba6f7

            // Text
            colors[(int)ImGuiCol.Text] = new Vector4(0.80f, 0.84f, 0.96f, 1.00f); // Text
            colors[(int)ImGuiCol.TextDisabled] = new Vector4(0.42f, 0.45f, 0.55f, 1.00f); // Surface1

            // Backgrounds
            colors[(int)ImGuiCol.WindowBg] = new Vector4(0.12f, 0.12f, 0.18f, 1.00f); // Base
            colors[(int)ImGuiCol.ChildBg] = new Vector4(0.09f, 0.09f, 0.15f, 1.00f); // Mantle
            colors[(int)ImGuiCol.PopupBg] = new Vector4(0.07f, 0.07f, 0.11f, 0.96f); // Crust

            // Borders
            colors[(int)ImGuiCol.Border] = new Vector4(0.19f, 0.20f, 0.27f, 1.00f); // Surface0
            colors[(int)ImGuiCol.BorderShadow] = new Vector4(0.00f, 0.00f, 0.00f, 0.00f);

            // Frames (Inputs, etc.)
            colors[(int)ImGuiCol.FrameBg] = new Vector4(0.19f, 0.20f, 0.27f, 1.00f); // Surface0
            colors[(int)ImGuiCol.FrameBgHovered] = new Vector4(0.25f, 0.26f, 0.35f, 1.00f); // Surface1
            colors[(int)ImGuiCol.FrameBgActive] = new Vector4(0.31f, 0.32f, 0.42f, 1.00f); // Surface2

            // Title Bars
            colors[(int)ImGuiCol.TitleBg] = new Vector4(0.09f, 0.09f, 0.15f, 1.00f); // Mantle
            colors[(int)ImGuiCol.TitleBgActive] = new Vector4(0.12f, 0.12f, 0.18f, 1.00f); // Base
            colors[(int)ImGuiCol.TitleBgCollapsed] = new Vector4(0.07f, 0.07f, 0.11f, 1.00f); // Crust

            // Menus
            colors[(int)ImGuiCol.MenuBarBg] = new Vector4(0.09f, 0.09f, 0.15f, 1.00f);

            // Scrollbars
            colors[(int)ImGuiCol.ScrollbarBg] = new Vector4(0.09f, 0.09f, 0.15f, 1.00f);
            colors[(int)ImGuiCol.ScrollbarGrab] = new Vector4(0.31f, 0.32f, 0.42f, 1.00f); // Surface2
            colors[(int)ImGuiCol.ScrollbarGrabHovered] = new Vector4(0.37f, 0.38f, 0.51f, 1.00f);
            colors[(int)ImGuiCol.ScrollbarGrabActive] = new Vector4(0.42f, 0.45f, 0.55f, 1.00f);

            // Interactables
            colors[(int)ImGuiCol.CheckMark] = new Vector4(0.71f, 0.75f, 1.00f, 1.00f); // Lavender
            colors[(int)ImGuiCol.SliderGrab] = new Vector4(0.45f, 0.78f, 0.93f, 1.00f); // Sapphire
            colors[(int)ImGuiCol.SliderGrabActive] = new Vector4(0.45f, 0.78f, 0.93f, 1.00f);
            colors[(int)ImGuiCol.Button] = new Vector4(0.19f, 0.20f, 0.27f, 1.00f);
            colors[(int)ImGuiCol.ButtonHovered] = new Vector4(0.80f, 0.65f, 0.97f, 1.00f); // Mauve
            colors[(int)ImGuiCol.ButtonActive] = new Vector4(0.70f, 0.55f, 0.87f, 1.00f);
            colors[(int)ImGuiCol.Header] = new Vector4(0.19f, 0.20f, 0.27f, 1.00f);
            colors[(int)ImGuiCol.HeaderHovered] = new Vector4(0.25f, 0.26f, 0.35f, 1.00f);
            colors[(int)ImGuiCol.HeaderActive] = new Vector4(0.31f, 0.32f, 0.42f, 1.00f);

            // Tabs
            colors[(int)ImGuiCol.Tab] = new Vector4(0.12f, 0.12f, 0.18f, 1.00f);
            colors[(int)ImGuiCol.TabHovered] = new Vector4(0.31f, 0.32f, 0.42f, 1.00f);
            colors[(int)ImGuiCol.TabSelected] = new Vector4(0.19f, 0.20f, 0.27f, 1.00f);
            colors[(int)ImGuiCol.TabDimmed] = new Vector4(0.09f, 0.09f, 0.15f, 1.00f);
            colors[(int)ImGuiCol.TabDimmedSelected] = new Vector4(0.12f, 0.12f, 0.18f, 1.00f);

            // Misc
            colors[(int)ImGuiCol.PlotLines] = new Vector4(0.94f, 0.72f, 0.42f, 1.00f); // Marigold
            colors[(int)ImGuiCol.TextSelectedBg] = new Vector4(0.31f, 0.32f, 0.42f, 1.00f);
            colors[(int)ImGuiCol.NavWindowingHighlight] = new Vector4(0.71f, 0.75f, 1.00f, 1.00f); // Lavender
            colors[(int)ImGuiCol.DockingPreview] = new Vector4(0.71f, 0.75f, 1.00f, 0.50f);
            colors[(int)ImGuiCol.DockingEmptyBg] = new Vector4(0.12f, 0.12f, 0.18f, 1.00f);

        }

        // This runs everytime we render a frame.
        protected override void OnRenderFrame(FrameEventArgs e)
        {
            if (needsImageRefresh){
                needsImageRefresh = false;
                helperFunc.syncCache();
            }
            hf.PumpUploads();

            // Rendering ImGUI from https://github.com/NogginBops/ImGui.NET_OpenTK_Sample/blob/opentk4.0/Dear%20ImGui%20Sample/Window.cs 60 - 80
            ImguiImplOpenGL3.NewFrame();
            ImguiImplOpenTK4.NewFrame();
            ImGui.NewFrame();

            ImGui.DockSpaceOverViewport(0, ImGui.GetMainViewport(), ImGuiDockNodeFlags.PassthruCentralNode);

            // This is where our UI lives. 
            ImGuiWindowFlags flags = ImGuiWindowFlags.None;

            BaseUI(flags);
        
            ImGui.Begin("Viewport", flags);

            viewportSize = ImGui.GetContentRegionAvail();
            
            var io = ImGui.GetIO();
            
            if (CurView == 3)
            {
                // Sample
                if ( curPallete != null)
                {
                    var padding = ImGui.GetStyle().WindowPadding;
                    var img = hf.GetImage(PalletePath);

                    // fixes null reference exception
                    if (img != null){
                        var pos = (ImGui.GetWindowSize().X - img.width - ImGui.GetFrameHeight()) / 2;

                        ImGui.SetCursorPosX(pos);
                        ImGui.Image(img.textureID, new Vector2(img.width, img.height));

                        int cnt = 1;
                        foreach (var p in curPallete)
                        {
                            ImGui.SetCursorPosX(pos + (float)img.width + padding.Y);
                            ImGui.SetCursorPosY((cnt * ImGui.GetFrameHeight()) + padding.Y);
                            ImGui.ColorButton(p.Hex, new Vector4(p.R / 255f, p.G / 255f, p.B / 255f, 1));
                            cnt++;
                        }
                    }
                }
            }
            if (CurView == 2){

                ImGui.Image((IntPtr)renderedTexture, new System.Numerics.Vector2(viewportSize.X, viewportSize.Y), new System.Numerics.Vector2(0, 1), new System.Numerics.Vector2(1, 0));


                var imgMin  = ImGui.GetItemRectMin(); 
                var imgSize = ImGui.GetItemRectSize();
                var local   = ImGui.GetMousePos() - imgMin;  

                mouseInViewport = local.X >= 0 && local.Y >= 0 && local.X < imgSize.X && local.Y < imgSize.Y
                                && ImGui.IsWindowHovered();

                fboMouse = new System.Numerics.Vector2(
                    local.X / imgSize.X * FramebufferSize.X,
                    local.Y / imgSize.Y * FramebufferSize.Y);

                fboMouseGL = new System.Numerics.Vector2(fboMouse.X, FramebufferSize.Y - fboMouse.Y);
            }
            else if (CurView == 1)
            {
                if (imageCache.Count != sortedImages.Count)
                    sortedImages = imageCache.Values.OrderBy(i => i.path).ToList();

                float gapY = ImGui.GetStyle().ItemSpacing.Y;
                float gapX = ImGui.GetStyle().ItemSpacing.X;
                float[] colY = new float[collumns];
                Vector2 origin = ImGui.GetCursorPos();

                float usable = viewportSize.X - ImGui.GetStyle().ScrollbarSize - gapX * (collumns - 1);
                float cellW  = usable / collumns;
                float pitch  = cellW + gapX;  



                for (int n = 0; n < sortedImages.Count; n++)
                {
                    var img = sortedImages[n];
                    int col = n % collumns;

                    var size = new Vector2(cellW, img.height * (cellW / img.width));

                    ImGui.SetCursorPos(new Vector2(origin.X + col * pitch, origin.Y + colY[col]));
                    ImGui.Image(img.textureID, size);
                    if (ImGui.BeginDragDropSource(ImGuiDragDropFlags.SourceAllowNullID))
                    {
                        unsafe{
                            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(img.path);
                            fixed (byte* p = bytes)
                            {
                                ImGui.SetDragDropPayload("IMG_PATH", (IntPtr)p, (uint)bytes.Length);
                            }
                        }
                        ImGui.Image(img.textureID, size);
                        ImGui.EndDragDropSource();
                    }
                    if (ImGui.BeginPopupContextItem($"##ctx{n}"))
                    {
                        if (ImGui.Selectable("Delete"))
                        {
                            imgToDelete = img.path;
                            openDeleteImgPopup = true;
                        }
                        ImGui.EndPopup();
                    }

                    colY[col] += size.Y + gapY;
                } 
            }

            if (openDeleteImgPopup){ ImGui.OpenPopup("Delete Image"); openDeleteImgPopup = false;}

            if (ImGui.BeginPopupModal("Delete Image", ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.Text($"Delete \"{Path.GetFileName(imgToDelete)}\"?");
                ImGui.TextDisabled("This can't be undone.");

                if (ImGui.Button("Delete") && imgToDelete != null)
                {
                    try{
                        File.Delete(imgToDelete);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine(ex);
                    }
                    needsImageRefresh = true;
                    ImGui.CloseCurrentPopup();
                }

                ImGui.SameLine();
                if (ImGui.Button("Cancel"))
                {
                    canvasToDelete = null;
                    ImGui.CloseCurrentPopup();
                }

                ImGui.EndPopup();
            }


            ImGui.End();


            GL.BindFramebuffer(FramebufferTarget.Framebuffer, FBO);
            GL.Viewport(0, 0, FramebufferSize.X, FramebufferSize.Y);
            GL.Enable(EnableCap.DepthTest);
            // Clears the screen and set the base color to be the one set in OnLoad().
            GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit); 

            if (CurView == 2)
            {

                List<CanvasItem> toDel = [];

                bool AlreadyHovering = false;
                var LocalPos = fboMouse;
                var mouseDelta = fboMouse - LastfboMouse;

                int hoveredID = -1;

                if (mouseInViewport)
                {
                    for (int id = 0; id < CurCanvas.Count; id++)
                    {
                        var item = CurCanvas[id];

                        if (item.scale > 1f) hf.EnsureFullTexture(item.data);
                        int tex = item.scale > 1f ? item.data.fullTextureID : item.data.textureID;

                        var Imgsize = new OpenTK.Mathematics.Vector2(item.data.width * item.scale, item.data.height * item.scale);

                        if (IsPointInSquare(LocalPos.X, LocalPos.Y, item.pos.X - Imgsize.X / 2, item.pos.Y - Imgsize.Y / 2, Imgsize.X, Imgsize.Y) && !AlreadyHovering) {hoveredID = id; break;}
                    }
                }

                if (mouseInViewport && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                {
                    FocusedId = hoveredID;
                    dragID = hoveredID;
                }

                if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
                    dragID = -1;
                else if (dragID >= 0 && dragID < CurCanvas.Count)
                    CurCanvas[dragID].pos += mouseDelta;

                if(ImGui.IsMouseDown(ImGuiMouseButton.Right))
                {
                    foreach (var item in CurCanvas)
                    {
                        item.pos += mouseDelta;
                    }
                }  
                

                if (hoveredID > -1 && io.MouseWheel != 0f && ImGui.IsKeyDown(ImGuiKey.LeftShift))
                {
                    var item = CurCanvas[hoveredID];
                    float oldScale = item.scale;
                    float newScale = Math.Clamp(oldScale * (1f + io.MouseWheel * 0.1f), MinScale, MaxScale);

                    float ratio = newScale / oldScale;
                    item.pos = LocalPos - (LocalPos - item.pos) * ratio;
                    item.scale = newScale;
                } 

                if (io.MouseWheel != 0f && !ImGui.IsKeyDown(ImGuiKey.LeftShift))
                {
                    float ratio = 1f + io.MouseWheel * 0.1f;

                    float minRatio = 0f;
                    float maxRatio = float.MaxValue;
                    foreach (var item in CurCanvas)
                    {
                        minRatio = Math.Max(minRatio, MinScale / item.scale);
                        maxRatio = Math.Min(maxRatio, MaxScale / item.scale);
                    }
                    ratio = Math.Clamp(ratio, minRatio, maxRatio);

                    foreach (var item in CurCanvas)
                    {  
                        item.pos = LocalPos - (LocalPos - item.pos) * ratio;
                        item.scale *= ratio;
                    }
                } 

                if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                {
                    FocusedId = hoveredID;
                }

                if (!io.WantTextInput && FocusedId >= 0 && FocusedId < CurCanvas.Count && ImGui.IsKeyPressed(ImGuiKey.Delete, false))
                {
                    toDel.Add(CurCanvas[FocusedId]);
                }


                shader?.Use();
                GL.ActiveTexture(TextureUnit.Texture0);
                shader?.SetVec2("uView", new OpenTK.Mathematics.Vector2(FramebufferSize.X, FramebufferSize.Y));


                foreach (var item in CurCanvas){

                    if (item.scale > 1f) hf.EnsureFullTexture(item.data);
                    int tex = item.scale > 1f ? item.data.fullTextureID : item.data.textureID;

                    var Imgsize = new OpenTK.Mathematics.Vector2(item.data.width * item.scale, item.data.height * item.scale);

                    shader?.SetVec2("uCenter", new OpenTK.Mathematics.Vector2(item.pos.X, item.pos.Y));
                    shader?.SetVec2("uSize", Imgsize);

                    bool focused = FocusedId >= 0 && FocusedId < CurCanvas.Count && CurCanvas[FocusedId] == item;
                    shader?.SetFloat("border", focused ? 5 * item.scale : 0f);


                    GL.BindTexture(TextureTarget.Texture2D, tex);
                    helperFunc.RenderImageVP();
                }       

                LastfboMouse = LocalPos;

                if (toDel.Count > 0)
                {
                    foreach (var i in toDel)
                    {
                        CurCanvas.Remove(i);
                    }
                    FocusedId = -1;   // ids are list indexes, so they shift after a delete
                }
            }

            ImGui.Render();

            GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            GL.Viewport(0, 0, FramebufferSize.X, FramebufferSize.Y);
            GL.Disable(EnableCap.DepthTest);
            GL.Clear(ClearBufferMask.ColorBufferBit);

            screenShader?.Use();
            screenShader?.SetInt("screenTexture", 0);
            screenShader?.SetFloat("time", (float)e.Time);
            screenShader?.SetVec2("iResolution", FramebufferSize);
            GL.ActiveTexture(TextureUnit.Texture0);
            GL.BindTexture(TextureTarget.Texture2D, renderedTexture);
            // GL.BindVertexArray(quadVAO);
            // GL.DrawArrays(PrimitiveType.Triangles, 0, 6);
            
            // ImGUI part 2 
            ImguiImplOpenGL3.RenderDrawData(ImGui.GetDrawData());

            if (ImGui.GetIO().ConfigFlags.HasFlag(ImGuiConfigFlags.ViewportsEnable))
            {
                ImGui.UpdatePlatformWindows();
                ImGui.RenderPlatformWindowsDefault();
                Context.MakeCurrent();
            }

            // pushes these edits to the screen and gives us a new canvas for new edits.
            // "Buffers" Contain these edits, were swaping them.

            SwapBuffers();

            base.OnRenderFrame(e);
        }

        // runs when the framebuffers resized. makes the NDC (Normalized Device Coordinance) be correctly scaled to the screen.
        protected override void OnResize(ResizeEventArgs e)
        {
            base.OnResize(e);

            if (renderedTexture != 0)
            {
                GL.BindTexture(TextureTarget.Texture2D, renderedTexture);
                GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, FramebufferSize.X, FramebufferSize.Y, 0,
                            PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
                GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, depthrenderbuffer);
                GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, RenderbufferStorage.DepthComponent24,
                                    FramebufferSize.X, FramebufferSize.Y);
            }
            GL.Viewport(0, 0, FramebufferSize.X, FramebufferSize.Y);
        }

        protected override void OnUnload()
        {
            base.OnUnload();

            ImguiImplOpenGL3.Shutdown();
            ImguiImplOpenTK4.Shutdown();
            shader?.Dispose();
            screenShader?.Dispose();

            hf.SaveCanvasFile(CurCanvas, CurCanvasName);
        }
        public void BaseUI(ImGuiWindowFlags flags)
        {
            ImGui.ShowDemoWindow();
            ImGui.Begin("SideBar", flags);
            
            if (ImGui.Selectable("Settings")){ ImGui.OpenPopup("Settings");};
            if (ImGui.Selectable("Create")){ ImGui.OpenPopup("CreatePopUp");};
            if (ImGui.Selectable("All"))
            {
                needsImageRefresh = true;
                CurView = 1;
            }
            if (ImGui.Selectable("Color Palletes"))
            {
                CurView = 3;
            }
            if (ImGui.BeginDragDropTarget())
            {
                unsafe
                {
                    var payload = ImGui.AcceptDragDropPayload("IMG_PATH");
                    if (payload.NativePtr != null)
                    {
                        string path = System.Text.Encoding.UTF8.GetString(
                            new ReadOnlySpan<byte>((void*)payload.Data, payload.DataSize));

                        var dropped = helperFunc.LoadPixels(path);
                        if (dropped != null)
                        {
                            curPallete = helperFunc.ToPalette(helperFunc.Sample(dropped));
                            PalletePath = path;
                            CurView = 3;
                        }
                    }
                }
                ImGui.EndDragDropTarget();
            }
            ImGui.Separator();

            foreach(var cnvas in Canvases){
                if(ImGui.Selectable(cnvas))
                {
                    hf.OpenCanvas(cnvas);
                    CurView = 2;
                }
                if (ImGui.BeginDragDropTarget())
                {
                    unsafe
                    {
                        var payload = ImGui.AcceptDragDropPayload("IMG_PATH");
                        if (payload.NativePtr != null)
                        {
                            string path = System.Text.Encoding.UTF8.GetString(
                                new ReadOnlySpan<byte>((void*)payload.Data, payload.DataSize));

                            var dropped = hf.GetImage(path);   // cache hit, so it's instant
                            if (dropped != null)
                            {
                                hf.OpenCanvas(cnvas);          // make sure the canvas we dropped on is the open one
                                CurCanvas.Add(new CanvasItem(new Vector2(20, 20), dropped));
                            }
                        }
                    }
                    ImGui.EndDragDropTarget();
                }

                // right-click a canvas name to delete it
                if (ImGui.BeginPopupContextItem($"##ctx{cnvas}"))
                {
                    if (ImGui.Selectable("Delete"))
                    {
                        canvasToDelete = cnvas;
                        openDeletePopup = true;
                    }
                    ImGui.EndPopup();
                }
            }

            if(ImGui.BeginPopup("CreatePopUp")){;
                if(ImGui.Selectable("New Canvas"))
                {
                    newCanvasName = "";
                    openNewCanvasPopup = true;
                }
                if(ImGui.Selectable("Add Image From URL"))
                {
                    url = "";
                    openImgURLPopup = true;
                }
                if(ImGui.Selectable("Add Images From Disk"))
                {
                    openImgDiskPopup = true;
                }
                

                ImGui.EndPopup();
            }

            // Opened here (not inside CreatePopUp) so the popup IDs match BeginPopupModal below
            if (openNewCanvasPopup)
            {
                ImGui.OpenPopup("Create New Canvas");
                openNewCanvasPopup = false;
            }
            if (openImgDiskPopup)
            {
                ImGui.OpenPopup("Import Images From Disk");
                openImgDiskPopup = false;
            }
            if (openImgURLPopup)
            {
                ImGui.OpenPopup("Import Image From URL");
                openImgURLPopup = false;
            }

            if (ImGui.BeginPopupModal("Settings", ImGuiWindowFlags.AlwaysAutoResize))
            {
                if (ImGui.Button("Choose Folder For Workspace...")){
                    result = Dialog.FolderPicker();
                }

                WorkspaceDir = result?.Path ?? WorkspaceDir;
                ImGui.Text($"Current Workspace: {WorkspaceDir}");

                if (ImGui.Button("Close"))
                {
                    ImGui.CloseCurrentPopup();
                }

                ImGui.EndPopup();
            }

            if (ImGui.BeginPopupModal("Create New Canvas", ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.SeparatorText("Canvas Name");
                ImGui.InputTextWithHint("##canvasName", "Canvas name", ref newCanvasName, 256);

                string name = newCanvasName.Trim();
                bool valid = name.Length > 0
                    && name != "." && name != ".."
                    && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
                    && !Canvases.Contains(name);

                ImGui.BeginDisabled(!valid);
                if (ImGui.Button("Create"))
                {
                    hf.SaveCanvasFile(CurCanvas, CurCanvasName);

                    CurCanvas = new();
                    FocusedId = -1;
                    CurCanvasName = name;
                    hf.SaveCanvasFile(CurCanvas, CurCanvasName);   // writes the empty file so it shows up next launch

                    Canvases.Add(name);
                    Canvases.Sort();

                    CurView = 2;
                    ImGui.CloseCurrentPopup();
                }
                ImGui.EndDisabled();

                ImGui.SameLine();
                if (ImGui.Button("Cancel"))
                {
                    ImGui.CloseCurrentPopup();
                }

                ImGui.EndPopup();
            }
            if (ImGui.BeginPopupModal("Import Images From Disk", ImGuiWindowFlags.AlwaysAutoResize))
            {
                if (ImGui.Button("Open File Dialog")){
                    result = Dialog.FileOpenMultiple("png,jpg,jpeg");
                }

                bool valid = result != null;

                ImGui.BeginDisabled(!valid);
                if (ImGui.Button("Add"))
                {
                    foreach (var path in result.Paths)
                    {
                        try
                        {
                            File.Copy(path, Path.Combine(WorkspaceDir, Path.GetFileName(path)));   
                            needsImageRefresh = true;
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine(ex);
                        }
                    }
                    ImGui.CloseCurrentPopup();
                }
                ImGui.EndDisabled();

                ImGui.SameLine();
                if (ImGui.Button("Cancel"))
                {
                    ImGui.CloseCurrentPopup();
                }

                ImGui.EndPopup();
            }
            if (ImGui.BeginPopupModal("Import Image From URL", ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.SeparatorText("URL");
                ImGui.InputTextWithHint("##url", "ex. www.website.com/image.png", ref url, 1028);

                string name = url.Trim();

                bool valid = Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
                     && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

                ImGui.BeginDisabled(!valid || downloading);
                if (ImGui.Button("Add") && uri != null)
                {
                    downloading = true;
                    downloadStatus = "";
                    _ = Task.Run(() => DownloadImageAsync(uri));
                }
                ImGui.EndDisabled();

                if (downloading) ImGui.TextDisabled("Downloading...");
                    else if (downloadStatus != "") ImGui.TextWrapped(downloadStatus);

                ImGui.SameLine();
                if (ImGui.Button("Close"))
                {
                    ImGui.CloseCurrentPopup();
                }

                ImGui.EndPopup();
            }

            if (openDeletePopup)
            {
                ImGui.OpenPopup("deleteCanvas");
                openDeletePopup = false;
            }

            if (ImGui.BeginPopupModal("deleteCanvas", ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.Text($"Delete \"{canvasToDelete}\"?");
                ImGui.TextDisabled("This can't be undone. Your pictures aren't touched.");

                if (ImGui.Button("Delete") && canvasToDelete != null)
                {
                    hf.DeleteCanvas(canvasToDelete);
                    canvasToDelete = null;
                    ImGui.CloseCurrentPopup();
                }

                ImGui.SameLine();
                if (ImGui.Button("Cancel"))
                {
                    canvasToDelete = null;
                    ImGui.CloseCurrentPopup();
                }

                ImGui.EndPopup();
            }


            ImGui.End();
        }

        public void AlignIMGUI(float width, float alignment)
        {
            float avail = ImGui.GetContentRegionAvail().X;
            float off = (avail - width) * alignment;
            if (off > 0.0f){ ImGui.SetCursorPosX(ImGui.GetCursorPosX() + off); }
        
        }

        public readonly static DebugProc DebugProcCallback = Window_DebugProc;
        private static void Window_DebugProc(DebugSource source, DebugType type, int id, DebugSeverity severity, int length, IntPtr messagePtr, IntPtr userParam)
        {
            string message = Marshal.PtrToStringAnsi(messagePtr, length);

            bool showMessage = true;

            switch (source)
            {
                case DebugSource.DebugSourceApplication:
                    showMessage = false;
                    break;
                case DebugSource.DontCare:
                case DebugSource.DebugSourceApi:
                case DebugSource.DebugSourceWindowSystem:
                case DebugSource.DebugSourceShaderCompiler:
                case DebugSource.DebugSourceThirdParty:
                case DebugSource.DebugSourceOther:
                default:
                    showMessage = true;
                    break;
            }

            if (showMessage)
            {
                switch (severity)
                {
                    case DebugSeverity.DontCare:
                        Console.WriteLine($"[DontCare] [{source}] {message}");
                        break;
                    case DebugSeverity.DebugSeverityNotification:
                        //Logger?.LogDebug($"[{source}] {message}");
                        break;
                    case DebugSeverity.DebugSeverityHigh:
                        Console.Error.WriteLine($"Error: [{source}] {message}");
                        break;
                    case DebugSeverity.DebugSeverityMedium:
                        Console.WriteLine($"Warning: [{source}] {message}");
                        break;
                    case DebugSeverity.DebugSeverityLow:
                        Console.WriteLine($"Info: [{source}] {message}");
                        break;
                    default:
                        Console.WriteLine($"[default] [{source}] {message}");
                        break;
                }
            }
        }
    }
}