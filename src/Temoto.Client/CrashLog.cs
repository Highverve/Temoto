namespace Temoto.Client;

/// <summary>Keeps the last crash in a file on this device, for the About page.</summary>
public static class CrashLog
{
    private static string? _path;

    public static void Install(string folder)
    {
        if (_path is null)
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Write(e.ExceptionObject);
        _path = Path.Combine(folder, "crash.txt");
    }

    public static void Write(object error)
    {
        try
        {
            if (_path is not null)
                File.WriteAllText(_path, $"{DateTime.Now:g}\n{error}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Crashing already.
        }
    }

    public static string? Read()
    {
        try
        {
            return File.Exists(_path) ? File.ReadAllText(_path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void Clear()
    {
        if (File.Exists(_path))
            File.Delete(_path);
    }
}
