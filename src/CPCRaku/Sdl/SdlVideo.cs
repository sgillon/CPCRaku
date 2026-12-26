using CPCRaku.Core.Video;
using SDL;
using static SDL.SDL3;

namespace CPCRaku.Sdl;

/// <summary>
/// The emulator window: a streaming texture the size of the machine's frame,
/// stretched to its display size (a CPC frame's rows are doubled), then scaled
/// up to the window in whole-number steps with black borders.
/// </summary>
internal sealed unsafe class SdlVideo : IDisposable
{
    private SDL_Window* _window;
    private SDL_Renderer* _renderer;
    private SDL_Texture* _texture;
    private bool _fullscreen;

    public SdlVideo(string title, int frameWidth, int frameHeight, int scale)
        : this(title, frameWidth, frameHeight, frameWidth, frameHeight, scale) { }

    /// <param name="displayWidth">The frame's size as shown, before the window scale.</param>
    public SdlVideo(string title, int frameWidth, int frameHeight, int displayWidth, int displayHeight, int scale)
    {
        _window = SDL_CreateWindow(title, displayWidth * scale, displayHeight * scale, SDL_WindowFlags.SDL_WINDOW_RESIZABLE);
        if (_window == null) throw SdlError.From(nameof(SDL_CreateWindow));
        SetIcon();

        _renderer = SDL_CreateRenderer(_window, (byte*)null);
        if (_renderer == null) throw SdlError.From(nameof(SDL_CreateRenderer));

        // Keep the display resolution and scale it up in whole steps, so
        // pixels stay square-edged whatever size the window is dragged to.
        SDL_SetRenderLogicalPresentation(_renderer, displayWidth, displayHeight,
            SDL_RendererLogicalPresentation.SDL_LOGICAL_PRESENTATION_INTEGER_SCALE);

        _texture = SDL_CreateTexture(_renderer, SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888,
            SDL_TextureAccess.SDL_TEXTUREACCESS_STREAMING, frameWidth, frameHeight);
        if (_texture == null) throw SdlError.From(nameof(SDL_CreateTexture));
        SDL_SetTextureScaleMode(_texture, SDL_ScaleMode.SDL_SCALEMODE_NEAREST);

        _scanlines = CreateScanlines(displayHeight);
    }

    public SDL_Window* Window => _window;

    /// <summary>
    /// True to darken every second row of the picture as shown, as the gaps
    /// between a monitor's lines would. The picture's rows are already
    /// doubled, so the CPC's lines keep their own brightness.
    /// </summary>
    public bool Scanlines { get; set; }

    /// <summary>How much a scanline row is darkened: 0 leaves it, 255 makes it black.</summary>
    private const byte ScanlineAlpha = 100;

    private SDL_Texture* _scanlines;

    /// <summary>
    /// A one-pixel-wide strip, as tall as the picture as shown: clear on even
    /// rows, part-see-through black on odd ones. Stretched over the picture,
    /// it darkens every second row; screenshots come from the frame buffer,
    /// so they never have it.
    /// </summary>
    private SDL_Texture* CreateScanlines(int displayHeight)
    {
        var texture = SDL_CreateTexture(_renderer, SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888,
            SDL_TextureAccess.SDL_TEXTUREACCESS_STATIC, 1, displayHeight);
        if (texture == null) throw SdlError.From(nameof(SDL_CreateTexture));
        var rows = new uint[displayHeight];
        for (int y = 1; y < displayHeight; y += 2) rows[y] = (uint)ScanlineAlpha << 24;
        fixed (uint* p = rows)
            SDL_UpdateTexture(texture, null, (IntPtr)p, sizeof(uint));
        SDL_SetTextureBlendMode(texture, SDL_BlendMode.SDL_BLENDMODE_BLEND);
        SDL_SetTextureScaleMode(texture, SDL_ScaleMode.SDL_SCALEMODE_NEAREST);
        return texture;
    }

    /// <summary>The window icon's size: assets/window-icon.raw is 128 x 128.</summary>
    private const int IconSize = 128;

    /// <summary>
    /// Gives the window CPCRaku's icon, made by assets/build-icon.ps1. On
    /// Windows SDL already takes the program's own icon, which has every
    /// size, so this is for Linux. A missing icon is no reason to stop.
    /// </summary>
    private void SetIcon()
    {
        if (OperatingSystem.IsWindows()) return;
        using var stream = typeof(SdlVideo).Assembly.GetManifestResourceStream("window-icon.raw");
        if (stream is null || stream.Length != IconSize * IconSize * 4) return;
        byte[] pixels = new byte[stream.Length];
        stream.ReadExactly(pixels);
        fixed (byte* p = pixels)
        {
            // B, G, R, A in memory: ARGB8888 on a little-endian machine.
            SDL_Surface* surface = SDL_CreateSurfaceFrom(IconSize, IconSize,
                SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888, (IntPtr)p, IconSize * 4);
            if (surface == null) return;
            SDL_SetWindowIcon(_window, surface);   // SDL copies it
            SDL_DestroySurface(surface);
        }
    }

    public void SetTitle(string title) => SDL_SetWindowTitle(_window, title);

    public void ToggleFullscreen()
    {
        _fullscreen = !_fullscreen;
        SDL_SetWindowFullscreen(_window, _fullscreen);
    }

    public void Present(FrameBuffer frame)
    {
        fixed (uint* pixels = frame.Pixels)
            SDL_UpdateTexture(_texture, null, (IntPtr)pixels, frame.Pitch);

        SDL_SetRenderDrawColor(_renderer, 0, 0, 0, 255);
        SDL_RenderClear(_renderer);
        SDL_RenderTexture(_renderer, _texture, null, null);
        if (Scanlines) SDL_RenderTexture(_renderer, _scanlines, null, null);
        SDL_RenderPresent(_renderer);
    }

    public void Dispose()
    {
        if (_scanlines != null) { SDL_DestroyTexture(_scanlines); _scanlines = null; }
        if (_texture != null) { SDL_DestroyTexture(_texture); _texture = null; }
        if (_renderer != null) { SDL_DestroyRenderer(_renderer); _renderer = null; }
        if (_window != null) { SDL_DestroyWindow(_window); _window = null; }
    }
}
