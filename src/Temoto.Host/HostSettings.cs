using System.Text.Json;
using System.Text.Json.Serialization;

namespace Temoto.Host;

public sealed record PairedPhone(string Fingerprint, string Name, DateTimeOffset PairedAt);

/// <summary>What the PC remembers: the phones that may control it. Safe to use from any thread.</summary>
public sealed class HostSettings
{
    private sealed record Saved(List<PairedPhone> Phones, bool AllowNewPhones, bool AllowView = true, bool AllowApps = true, bool AllowClips = true);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    private readonly Lock _lock = new();
    private readonly string _path;
    private List<PairedPhone> _phones = [];
    private bool _allowNewPhones = true, _allowView = true, _allowApps = true, _allowClips = true;

    public HostSettings(string folder)
    {
        Directory.CreateDirectory(folder);
        _path = Path.Combine(folder, "host.json");
        if (!File.Exists(_path))
            return;
        try
        {
            if (JsonSerializer.Deserialize<Saved>(File.ReadAllText(_path), Json) is { } saved)
                (_phones, _allowNewPhones, _allowView, _allowApps, _allowClips) = (saved.Phones ?? [], saved.AllowNewPhones, saved.AllowView, saved.AllowApps, saved.AllowClips);
        }
        catch (JsonException)
        {
            // Unreadable: start over, and the phones pair again.
        }
    }

    public event Action? Changed;

    public IReadOnlyList<PairedPhone> Phones
    {
        get { lock (_lock) return [.. _phones]; }
    }

    public bool AllowNewPhones
    {
        get { lock (_lock) return _allowNewPhones; }
        set => Change(() => _allowNewPhones = value);
    }

    /// <summary>Paired phones may see the screen around the mouse.</summary>
    public bool AllowView
    {
        get { lock (_lock) return _allowView; }
        set => Change(() => _allowView = value);
    }

    /// <summary>Paired phones may see which apps are open, and switch to them.</summary>
    public bool AllowApps
    {
        get { lock (_lock) return _allowApps; }
        set => Change(() => _allowApps = value);
    }

    /// <summary>Paired phones may see the clipboard's history, and paste from it.</summary>
    public bool AllowClips
    {
        get { lock (_lock) return _allowClips; }
        set => Change(() => _allowClips = value);
    }

    public bool IsPaired(string fingerprint) => Phones.Any(p => p.Fingerprint == fingerprint);

    public void Add(PairedPhone phone) => Change(() => _phones = [.. _phones.Where(p => p.Fingerprint != phone.Fingerprint), phone]);

    public void Remove(string fingerprint) => Change(() => _phones = [.. _phones.Where(p => p.Fingerprint != fingerprint)]);

    private void Change(Action change)
    {
        lock (_lock)
        {
            change();
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new Saved(_phones, _allowNewPhones, _allowView, _allowApps, _allowClips), Json));
            File.Move(temp, _path, overwrite: true);
        }
        Changed?.Invoke();
    }
}
