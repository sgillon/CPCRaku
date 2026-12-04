using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using CPCRaku.Core;

namespace CPCRaku;

/// <summary>
/// A log of each run in a window, for bug reports: everything CPCRaku prints,
/// and any crash, goes to a file in the <c>logs</c> folder next to it, as
/// well as to the console. A run started from a launcher has no console, so
/// without this nobody would see what happened. The newest
/// <see cref="Kept"/> logs are kept.
/// </summary>
/// <remarks>
/// Each line in the file starts with the seconds since CPCRaku started, so a
/// report ("it hung about a minute in") can be matched to the log. Paths in
/// it are shortened (<see cref="LogPaths"/>), as the log goes with public
/// bug reports: CPCRaku's own folder is left out, and the user's home folder
/// is <c>~</c>. The console keeps them in full. If the
/// folder can't be written to, the log goes in the user's local application
/// data folder instead, and if that fails too, the run carries on without one.
/// </remarks>
internal static class RunLog
{
    /// <summary>How many logs to keep.</summary>
    public const int Kept = 10;

    private const string Prefix = "cpcraku-";

    /// <summary>The log being written, or null.</summary>
    public static string? Path { get; private set; }

    private static string Informational =>
        typeof(RunLog).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";

    /// <summary>The version alone, as the window title shows it.</summary>
    public static string Version => Informational.Split('+')[0];

    /// <summary>
    /// The version, with the commit it was built from when the build knows it,
    /// and whether the build had changes not yet committed (see Directory.Build.props).
    /// </summary>
    public static string FullVersion =>
        Informational.Split('+') is [var version, var build, ..]
            ? $"{version} (commit {build[..Math.Min(7, build.Length)]}" +
              $"{(build.EndsWith(".changes", StringComparison.Ordinal) ? ", with changes not yet committed" : "")})"
            : Informational;

    /// <summary>
    /// Starts the log. Call after <see cref="WindowsConsole.Attach"/>, which
    /// sets up the console streams this adds the file to.
    /// </summary>
    public static void Start(string[] args)
    {
        if (Path is not null) return;
        var started = DateTime.Now;
        StreamWriter? file = null;
        foreach (var folder in AppFolders.Candidates("logs"))
        {
            try
            {
                Directory.CreateDirectory(folder);
                string path = System.IO.Path.Combine(folder, $"{Prefix}{AppFolders.Stamp()}.txt");
                file = new StreamWriter(path, append: true, new UTF8Encoding(false)) { AutoFlush = true };
                Path = path;
                Tidy(folder);
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        if (file is null) return;

        var paths = new LogPaths(AppContext.BaseDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        var log = TextWriter.Synchronized(new TimedWriter(file, paths));
        log.WriteLine($"CPCRaku {FullVersion}");
        log.WriteLine($"Started {started:yyyy-MM-dd HH:mm:ss} on {RuntimeInformation.OSDescription} " +
                      $"({RuntimeInformation.OSArchitecture}), {RuntimeInformation.FrameworkDescription}.");
        log.WriteLine($"Command line: {string.Join(' ', args.Select(Quoted))}");
        Console.SetOut(new TeeWriter(Console.Out, log));
        Console.SetError(new TeeWriter(Console.Error, log));
        AppDomain.CurrentDomain.UnhandledException += (_, e) => log.WriteLine($"CPCRaku stopped with an error: {e.ExceptionObject}");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => log.WriteLine("Finished.");
    }

    /// <summary>Deletes all but the newest logs.</summary>
    private static void Tidy(string folder)
    {
        var old = Directory.GetFiles(folder, $"{Prefix}*.txt").OrderDescending(StringComparer.Ordinal).Skip(Kept);
        foreach (var path in old)
        {
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string Quoted(string arg) => arg.Contains(' ') ? $"\"{arg}\"" : arg;

    /// <summary>Starts each line with the seconds since the run started, and shortens its paths.</summary>
    private sealed class TimedWriter(TextWriter inner, LogPaths paths) : TextWriter
    {
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        private bool _lineStart = true;

        public override Encoding Encoding => inner.Encoding;

        public override void Write(char value) => Write(value.ToString());
        public override void Write(char[] buffer, int index, int count) => Write(new string(buffer, index, count));

        public override void Write(string? value)
        {
            if (string.IsNullOrEmpty(value)) return;
            var text = new StringBuilder();
            foreach (char c in paths.Shorten(value))
            {
                if (c == '\r') continue;
                if (_lineStart)
                {
                    text.Append($"[{_clock.Elapsed.TotalSeconds,8:F2}s] ");
                    _lineStart = false;
                }
                if (c == '\n')
                {
                    text.AppendLine();
                    _lineStart = true;
                }
                else text.Append(c);
            }
            inner.Write(text.ToString());
        }

        public override void Flush() => inner.Flush();
    }

    /// <summary>Writes to the console stream and the log.</summary>
    private sealed class TeeWriter(TextWriter console, TextWriter log) : TextWriter
    {
        public override Encoding Encoding => console.Encoding;

        public override void Write(char value) { console.Write(value); log.Write(value); }
        public override void Write(string? value) { console.Write(value); log.Write(value); }
        public override void Write(char[] buffer, int index, int count) { console.Write(buffer, index, count); log.Write(buffer, index, count); }
        public override void WriteLine() { console.WriteLine(); log.WriteLine(); }
        public override void WriteLine(string? value) { console.WriteLine(value); log.WriteLine(value); }
        public override void Flush() { console.Flush(); log.Flush(); }
    }
}
