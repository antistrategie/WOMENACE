using System.IO;
using System.Reflection;

namespace WOMENACE.Code;

// The dolls whose dances the mod ships, each a file under Dancers/ embedded in the mod's own assembly.
// Yoohee is on the stage for every song, and any one of the others may be beside her.
internal static class RhythmDancers
{
    internal const string Lead = "yoohee";
    private const string Prefix = "rhythm-dancer/";

    internal static readonly IReadOnlyList<string> Partners = Assembly.GetExecutingAssembly().GetManifestResourceNames()
        .Where(name => name.StartsWith(Prefix, StringComparison.Ordinal))
        .Select(name => name[Prefix.Length..])
        .Where(name => name != Lead)
        .OrderBy(name => name, StringComparer.Ordinal)
        .ToArray();

    internal static RhythmDance Load(string name)
    {
        using var file = Assembly.GetExecutingAssembly().GetManifestResourceStream(Prefix + name)
            ?? throw new FileNotFoundException($"no dancer {name}");
        return new RhythmDance(file);
    }

    // Someone at random, and never the one before.
    internal static string Next(string before, Random random)
    {
        var others = Partners.Where(name => name != before).ToArray();
        return others[random.Next(others.Length)];
    }
}
