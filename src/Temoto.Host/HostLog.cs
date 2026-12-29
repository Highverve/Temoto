using System.Globalization;

namespace Temoto.Host;

/// <summary>What happened to the connections, in a text file, for finding out why a phone couldn't reach the PC. Safe to use from any thread.</summary>
public sealed class HostLog(string folder)
{
    /// <summary>Once this big, the file becomes the earlier one and a new one starts.</summary>
    internal const long Largest = 256 * 1024;

    private readonly Lock _lock = new();
    private readonly string _earlier = System.IO.Path.Combine(folder, "connections.old.log");

    public string Path { get; } = System.IO.Path.Combine(folder, "connections.log");

    public void Write(string what)
    {
        // A phone chooses its own name: it gets no lines of its own.
        var line = string.Concat(what.Select(c => char.IsControl(c) ? ' ' : c));
        lock (_lock)
        {
            try
            {
                if (new FileInfo(Path) is { Exists: true, Length: > Largest })
                    File.Move(Path, _earlier, overwrite: true);
                File.AppendAllText(Path, $"{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}  {line}{Environment.NewLine}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The connections matter more than notes on them.
            }
        }
    }
}
