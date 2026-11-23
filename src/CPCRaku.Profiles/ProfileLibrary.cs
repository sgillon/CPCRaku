using CPCRaku.Core.Files;

namespace CPCRaku.Profiles;

/// <summary>
/// The profiles CPCRaku knows: those that ship with it, in <c>profiles\</c>,
/// and the user's own, in <c>profiles\user\</c>. A user's file replaces a
/// shipped one of the same name, so edits survive updates. Files whose names
/// start with <c>_</c> (the template) are skipped.
/// </summary>
/// <remarks>See docs/developer/profiles.md.</remarks>
public sealed class ProfileLibrary
{
    private ProfileLibrary(IReadOnlyList<(GameProfile Profile, bool User)> profiles) => _profiles = profiles;

    private readonly IReadOnlyList<(GameProfile Profile, bool User)> _profiles;

    public IEnumerable<GameProfile> Profiles => _profiles.Select(p => p.Profile);

    /// <param name="shipped">The profiles that come with CPCRaku.</param>
    /// <param name="user">The user's own, which win.</param>
    /// <param name="warn">Told about files that can't be read, and lines in them that can't be understood.</param>
    public static ProfileLibrary Load(string shipped, string user, Action<string> warn)
    {
        var byFileName = new Dictionary<string, (string Path, bool User)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (folder, isUser) in new[] { (shipped, false), (user, true) })
        {
            if (!Directory.Exists(folder)) continue;
            foreach (string path in Directory.EnumerateFiles(folder, "*.ini").Order(StringComparer.OrdinalIgnoreCase))
            {
                string fileName = Path.GetFileName(path);
                if (!fileName.StartsWith('_')) byFileName[fileName] = (path, isUser);
            }
        }

        var profiles = new List<(GameProfile, bool)>();
        foreach (var (path, isUser) in byFileName.Values)
        {
            try
            {
                profiles.Add((GameProfile.Load(path, warn), isUser));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                warn($"Couldn't read the profile {path}: {ex.Message}");
            }
        }
        return new ProfileLibrary(profiles);
    }

    /// <summary>A library of the given profiles, as the user's own: for tests, and <c>--profile=</c>.</summary>
    public static ProfileLibrary Of(params GameProfile[] profiles) => new(profiles.Select(p => (p, true)).ToList());

    /// <summary>
    /// The profile for the game whose files these are: one whose <c>[Match]</c>
    /// files are all there. If several match, a user's own wins, then the one
    /// that names the most files.
    /// </summary>
    public GameProfile? Find(IEnumerable<StoredFile> files)
    {
        var list = files.ToList();
        return _profiles
            .Where(p => p.Profile.Matches(list))
            .OrderByDescending(p => p.User)
            .ThenByDescending(p => p.Profile.Match.Count)
            .Select(p => p.Profile)
            .FirstOrDefault();
    }
}
