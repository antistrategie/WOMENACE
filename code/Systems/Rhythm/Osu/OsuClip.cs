using System.IO;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Networking;

namespace WOMENACE.Code;

// A sound read from a file on the player's own disk. Unity's class for this is stripped from the game, and the
// engine's calls behind it are not, so they are made here by hand: the engine's part of the loader hangs on
// the class it comes from, and text and samples are handed over as the spans the engine takes them in.
//
// The engine empties a sound it was given like this when its audio is started again, and never fills it again,
// so nothing is loaded before RhythmBuffer has done that.
internal sealed unsafe class OsuClip : IDisposable
{
    // UnityEngine.AudioType.
    private const int Mpeg = 13, OggVorbis = 14, Wav = 20;

    [StructLayout(LayoutKind.Sequential)]
    private struct Span
    {
        internal void* Begin;
        internal int Length;
    }

    private delegate IntPtr CreateHandler(IntPtr self, Span* url, int type);
    private delegate IntPtr GetClip(IntPtr handler);
    private delegate void SetPacked(IntPtr handler, byte packed);
    private delegate byte GetData(IntPtr clip, Span* data, int offset);

    private UnityWebRequest _request;
    private DownloadHandler _handler;

    // Null until it is loaded, and for good when it could not be.
    internal AudioClip Clip { get; private set; }
    internal bool Failed { get; private set; }

    private static T Call<T>(string name) where T : Delegate => IL2CPP.ResolveICall<T>("UnityEngine." + name);

    // Packed keeps it as it is in the file, which costs an MP3 no time, and leaves no samples to be read. A song
    // that is not packed stops the picture for as long as it takes to unpack.
    internal OsuClip(string path, bool packed)
    {
        var type = Path.GetExtension(path) switch { ".ogg" => OggVorbis, ".wav" => Wav, _ => Mpeg };
        var url = new Uri(path).AbsoluteUri;
        _handler = new DownloadHandler(IL2CPP.il2cpp_object_new(Il2CppClassPointerStore<DownloadHandler>.NativeClassPtr));
        fixed (char* begin = url)
        {
            var text = new Span { Begin = begin, Length = url.Length };
            _handler.m_Ptr = Call<CreateHandler>("Networking.DownloadHandlerAudioClip::Create_Injected")(_handler.Pointer, &text, type);
        }
        if (_handler.m_Ptr == IntPtr.Zero)
        {
            Failed = true;
            return;
        }
        Call<SetPacked>("Networking.DownloadHandlerAudioClip::set_compressed_Injected")(_handler.m_Ptr, packed ? (byte)1 : (byte)0);
        _request = new UnityWebRequest(url, "GET") { downloadHandler = _handler };
        _request.SendWebRequest();
    }

    // Whether it is there, or never will be.
    internal bool Done()
    {
        if (Clip != null || Failed)
            return true;
        if (_request.result == UnityWebRequest.Result.InProgress)
            return false;
        if (_request.result == UnityWebRequest.Result.Success)
        {
            var held = Call<GetClip>("Networking.DownloadHandlerAudioClip::get_audioClip_Injected")(_handler.m_Ptr);
            var clip = held == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_gchandle_get_target(held);
            if (clip != IntPtr.Zero)
                Clip = new AudioClip(clip) { hideFlags = HideFlags.DontUnloadUnusedAsset };
        }
        Release();
        // A file that is no sound at all comes back as a clip with nothing in it.
        if (Clip != null && Clip.samples == 0)
            Destroy();
        Failed = Clip == null;
        return true;
    }

    // Reads as many samples as there is room for, from a place in it that is counted for each channel.
    internal bool Read(float[] into, int from)
    {
        fixed (float* begin = into)
        {
            var span = new Span { Begin = begin, Length = into.Length };
            return Call<GetData>("AudioClip::GetData_Injected")(Clip.m_CachedPtr, &span, from) != 0;
        }
    }

    private void Release()
    {
        _request?.Dispose();
        (_request, _handler) = (null, null);
    }

    private void Destroy()
    {
        if (Clip != null)
            UnityEngine.Object.Destroy(Clip);
        Clip = null;
    }

    public void Dispose()
    {
        Release();
        Destroy();
        Failed = true;
    }
}
