using System.IO.Compression;
using Avalonia.Media;

namespace Temoto.Client.Deck;

/// <summary>One of Google's Material Icons.</summary>
public sealed class MaterialIcon(string name, string tags, string path)
{
    private Geometry? _shape;

    public string Name { get; } = name;
    public string Tags { get; } = tags;
    /// <summary>On a 24 by 24 grid. Made when it's first asked for, as most never are.</summary>
    public Geometry Shape => _shape ??= Geometry.Parse(path);
}

/// <summary>
/// All of Google's filled Material Icons (Apache 2.0, see Assets), the most used first. In the file each is a line: its
/// name, words to find it by, and path.
/// </summary>
public static class MaterialIcons
{
    private static readonly Lazy<IReadOnlyList<MaterialIcon>> Read = new(() =>
    {
        using var packed = typeof(MaterialIcons).Assembly.GetManifestResourceStream("material-icons.tsv.gz")!;
        using var reader = new StreamReader(new GZipStream(packed, CompressionMode.Decompress));
        List<MaterialIcon> icons = [];
        while (reader.ReadLine() is { } line)
        {
            var parts = line.Split('\t');
            icons.Add(new(parts[0], parts[1], parts[2]));
        }
        return icons;
    });
    private static readonly Lazy<Dictionary<string, MaterialIcon>> ByName = new(() => All.ToDictionary(i => i.Name));

    public static IReadOnlyList<MaterialIcon> All => Read.Value;

    public static MaterialIcon? Find(string? name) => name is null ? null : ByName.Value.GetValueOrDefault(name);

    /// <summary>Those with each of the words in their name or tags, by name first; all for none.</summary>
    public static IEnumerable<MaterialIcon> Search(string? words)
    {
        var wanted = (words ?? "").ToLowerInvariant().Split([' ', '_', ','], StringSplitOptions.RemoveEmptyEntries);
        return All.Where(i => wanted.All(w => i.Name.Contains(w) || i.Tags.Contains(w))).OrderByDescending(i => wanted.All(w => i.Name.Contains(w)));
    }
}
