using System.Threading.Tasks;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Jiangyu.Sdk;
using UnityEngine;

namespace WOMENACE.Code;

// The pictures of the player's own songs. One is kept whole at a time, for the song that is chosen, and the
// rest of the list has small copies, which are made one after another as they come into sight. Unpacking a
// picture holds up the frame, and all of them whole would fill the memory.
internal static class OsuPictures
{
    private const int SmallHeight = 128;
    // How wide a copy the colours are taken from, at the most.
    private const int LookWidth = 64;
    // A picture that went from the list may still be on the stage for a moment.
    private const int KeptWhole = 2;

    private static readonly List<(string Key, Texture2D Picture)> Wholes = new();
    // Null for one that cannot be shown.
    private static readonly Dictionary<string, RenderTexture> Smalls = new(StringComparer.Ordinal);
    private static readonly List<OsuMap> Wanted = new();
    private static Task<byte[]> _reading;
    private static OsuMap _read;

    // A file that was put in the place of another has pictures of its own.
    private static string KeyOf(OsuMap map) => $"{map.File.Path}|{map.File.Written.Ticks}|{map.File.Length}|{map.Cover}";

    // Whether a map's picture is there without being unpacked.
    internal static bool HasWhole(OsuMap map)
    {
        var key = KeyOf(map);
        return Wholes.Exists(kept => kept.Key == key);
    }

    // A map's picture as it is, or null.
    internal static Texture2D Whole(ModContext context, OsuMap map)
    {
        var key = KeyOf(map);
        var at = Wholes.FindIndex(kept => kept.Key == key);
        if (at >= 0)
        {
            // The one shown last is the last to go.
            var kept = Wholes[at];
            Wholes.RemoveAt(at);
            Wholes.Add(kept);
            map.Look ??= LookOf(kept.Picture);
            return kept.Picture;
        }
        Texture2D whole = null;
        try
        {
            whole = Make(OsuFile.Picture(map));
            map.Look = LookOf(whole);
        }
        catch (Exception ex)
        {
            context.Log.Warn($"rhythm: the picture of {map.File.Name} cannot be shown: {ex.GetType().Name}: {ex.Message}");
        }
        Wholes.Add((key, whole));
        // The list goes back to the small copy as soon as another song is chosen.
        if (whole != null && !Smalls.ContainsKey(key))
            Smalls[key] = Shrink(whole);
        if (Wholes.Count > KeptWhole)
        {
            Destroy(Wholes[0].Picture);
            Wholes.RemoveAt(0);
        }
        return whole;
    }

    // A small copy of a map's picture, or null while there is none, when it is asked for here.
    internal static RenderTexture Small(OsuMap map)
    {
        if (map.Cover == null)
            return null;
        if (Smalls.TryGetValue(KeyOf(map), out var small))
            return small;
        if (!Wanted.Contains(map))
            Wanted.Add(map);
        return null;
    }

    // For a row that went out of sight before its picture came, so those in sight do not wait for it.
    internal static void Forget(OsuMap map) => Wanted.Remove(map);

    // Gets on with the small copies, once a frame, and says whether there is another.
    internal static bool Tick(ModContext context)
    {
        if (_reading == null)
        {
            Wanted.RemoveAll(map => Smalls.ContainsKey(KeyOf(map)));
            if (Wanted.Count == 0)
                return false;
            _read = Wanted[0];
            Wanted.RemoveAt(0);
            var map = _read;
            _reading = Task.Run(() => OsuFile.Picture(map));
            return false;
        }
        if (!_reading.IsCompleted)
            return false;
        RenderTexture small = null;
        try
        {
            var whole = Make(_reading.GetAwaiter().GetResult());
            small = Shrink(whole);
            Destroy(whole);
        }
        catch (Exception ex)
        {
            context.Log.Warn($"rhythm: the picture of {_read.File.Name} cannot be shown: {ex.GetType().Name}: {ex.Message}");
        }
        var another = small != null;
        // Its song may have been chosen in the meantime, which made a copy that is already shown.
        if (!Smalls.TryAdd(KeyOf(_read), small))
            Destroy(small);
        (_reading, _read) = (null, null);
        return another;
    }

    // With smaller copies of itself in it, for one of them to be drawn small and another to take the colours from.
    private static Texture2D Make(byte[] bytes)
    {
        if (bytes == null)
            return null;
        var picture = new Texture2D(2, 2) { hideFlags = HideFlags.DontUnloadUnusedAsset, wrapMode = TextureWrapMode.Clamp };
        if (ImageConversion.LoadImage(picture, new Il2CppStructArray<byte>(bytes)))
            return picture;
        Destroy(picture);
        throw new FormatException("it is not a picture the game can read");
    }

    private static RenderTexture Shrink(Texture2D picture)
    {
        if (picture == null)
            return null;
        var width = Math.Clamp(SmallHeight * picture.width / picture.height, SmallHeight, SmallHeight * 3);
        var small = new RenderTexture(width, SmallHeight, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
        {
            name = "WOMENACE_SongPicture",
            hideFlags = HideFlags.DontUnloadUnusedAsset,
        };
        Graphics.Blit(picture, small);
        return small;
    }

    private static OsuLook LookOf(Texture2D picture)
    {
        if (picture == null)
            return OsuLook.Plain;
        var level = 0;
        while (level < picture.mipmapCount - 1 && picture.width >> level > LookWidth)
            level++;
        int width = Math.Max(1, picture.width >> level), height = Math.Max(1, picture.height >> level);
        var points = picture.GetPixels32(level);
        var colours = new System.Numerics.Vector3[width * height];
        // The game has the lowest row of a picture first.
        for (var row = 0; row < height; row++)
            for (var column = 0; column < width; column++)
            {
                var point = points[(height - 1 - row) * width + column];
                colours[row * width + column] = new System.Numerics.Vector3(point.r, point.g, point.b);
            }
        return OsuLook.Of(colours, width);
    }

    private static void Destroy(UnityEngine.Object made)
    {
        if (made != null)
            UnityEngine.Object.Destroy(made);
    }

    // Lets go of all of them, once nothing shows them.
    internal static void Clear()
    {
        foreach (var (_, picture) in Wholes)
            Destroy(picture);
        foreach (var small in Smalls.Values)
            Destroy(small);
        Wholes.Clear();
        Smalls.Clear();
        Wanted.Clear();
        // One that is still being read is let run out, and is not shown.
        (_reading, _read) = (null, null);
    }
}
