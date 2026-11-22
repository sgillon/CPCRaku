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
    }

    public SDL_Window* Window => _window;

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
        SDL_RenderPresent(_renderer);
    }

    public void Dispose()
    {
        if (_texture != null) { SDL_DestroyTexture(_texture); _texture = null; }
        if (_renderer != null) { SDL_DestroyRenderer(_renderer); _renderer = null; }
        if (_window != null) { SDL_DestroyWindow(_window); _window = null; }
    }
}
