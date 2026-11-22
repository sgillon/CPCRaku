using System.Runtime.InteropServices;
using System.Text;

namespace CPCRaku;

/// <summary>
/// On Windows, CPCRaku is built as a windowed program, so a launcher or a
/// double-click never opens a console window for it. When it is started from
/// a console, it attaches to that console so its output still appears there.
/// Output already redirected to a file or a pipe (a script, Git Bash, CI) is
/// left as it is. Elsewhere this does nothing.
/// </summary>
internal static partial class WindowsConsole
{
    /// <summary>
    /// False when nothing will see the console output: on Windows, started by a
    /// launcher or a double-click with nothing redirected.
    /// </summary>
    public static bool HasOutput { get; private set; } = true;

    /// <summary>Call first, before anything touches <see cref="Console"/>.</summary>
    public static void Attach()
    {
        if (!OperatingSystem.IsWindows()) return;

        bool outKept = IsRedirected(StdOutput), errorKept = IsRedirected(StdError);
        if (outKept && errorKept) return;
        if (!AttachConsole(AttachParentProcess))
        {
            HasOutput = outKept;
            return;
        }

        // Point the unredirected streams at the console, then let Console build
        // its writers from them, which write Unicode to the console properly.
        if (!outKept) SetStdHandle(StdOutput, OpenConsoleOutput());
        if (!errorKept) SetStdHandle(StdError, OpenConsoleOutput());

        // The shell doesn't wait for a windowed program, so its prompt is
        // already back: start the first output on a line of its own.
        var first = new FirstWrite();
        if (!outKept) Console.SetOut(new OwnLineWriter(Console.Out, first));
        if (!errorKept) Console.SetError(new OwnLineWriter(Console.Error, first));
    }

    /// <summary>True for a file, a pipe or NUL; false for a console or no handle at all.</summary>
    private static bool IsRedirected(int stdHandle)
    {
        nint handle = GetStdHandle(stdHandle);
        if (handle == 0 || handle == -1) return false;
        return GetFileType(handle) switch
        {
            FileTypeDisk or FileTypePipe => true,
            FileTypeChar => !GetConsoleMode(handle, out _),   // NUL is a character device but not a console
            _ => false,
        };
    }

    private static nint OpenConsoleOutput() =>
        CreateFileW("CONOUT$", GenericRead | GenericWrite, FileShareRead | FileShareWrite, 0, OpenExisting, 0, 0);

    private sealed class FirstWrite
    {
        public bool Done;
    }

    /// <summary>Writes a line break before the first character written to either stream.</summary>
    private sealed class OwnLineWriter(TextWriter inner, FirstWrite first) : TextWriter
    {
        public override Encoding Encoding => inner.Encoding;

        private void Start()
        {
            if (first.Done) return;
            first.Done = true;
            inner.WriteLine();
        }

        public override void Write(char value) { Start(); inner.Write(value); }
        public override void Write(string? value) { if (string.IsNullOrEmpty(value)) return; Start(); inner.Write(value); }
        public override void Write(char[] buffer, int index, int count) { if (count == 0) return; Start(); inner.Write(buffer, index, count); }
        public override void Write(ReadOnlySpan<char> buffer) { if (buffer.IsEmpty) return; Start(); inner.Write(buffer); }
        public override void WriteLine() { Start(); inner.WriteLine(); }
        public override void WriteLine(string? value) { Start(); inner.WriteLine(value); }
        public override void Flush() => inner.Flush();
    }

    private const int AttachParentProcess = -1;
    private const int StdOutput = -11, StdError = -12;
    private const uint FileTypeDisk = 1, FileTypeChar = 2, FileTypePipe = 3;
    private const uint GenericRead = 0x80000000, GenericWrite = 0x40000000;
    private const uint FileShareRead = 1, FileShareWrite = 2, OpenExisting = 3;

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int processId);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int stdHandle);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetStdHandle(int stdHandle, nint handle);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetFileType(nint handle);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleMode(nint handle, out uint mode);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateFileW(string fileName, uint access, uint share, nint security,
        uint creation, uint flags, nint template);
}
