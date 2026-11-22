using static SDL.SDL3;

namespace CPCRaku.Sdl;

internal static class SdlError
{
    /// <summary>An exception carrying SDL's own description of what went wrong.</summary>
    public static InvalidOperationException From(string call) => new($"{call} failed: {SDL_GetError()}");
}
