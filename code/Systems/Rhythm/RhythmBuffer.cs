using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppMenace.PlayerSettings;
using UnityEngine;

namespace WOMENACE.Code;

// The queue of sound the game mixes ahead, which is how long anything it plays waits to be heard.
// MENACE keeps four buffers of 1024 samples, 85 ms, where a press is heard so late that it sounds like
// a mistake. The rhythm game keeps them short while it is open.
//
// Changing it starts the engine's audio again. Every sound stops, the mixer forgets its levels, and a clip
// that is not kept loaded, as the mod's own are not, loses its data. All of it is put back here, and at
// once: the game lets go of a sound that is not playing the next time it looks. Unity's own method for this is stripped from the game, and the engine's call
// behind it is not.
internal static unsafe class RhythmBuffer
{
    private const int Short = 256;

    [StructLayout(LayoutKind.Sequential)]
    private struct Configuration
    {
        internal int Speakers, Samples, Rate, RealVoices, VirtualVoices;
    }

    private delegate void GetConfiguration(Configuration* into);
    private delegate byte SetConfiguration(Configuration* from);

    private static GetConfiguration _get;
    private static SetConfiguration _set;
    // The game's own size while ours stands, or 0.
    private static int _own;

    internal static bool Shorten()
    {
        if (_own != 0)
            return true;
        var own = Size();
        if (own <= Short || !Change(Short))
            return false;
        _own = own;
        return true;
    }

    internal static void Restore()
    {
        if (_own != 0 && Change(_own))
            _own = 0;
    }

    private static int Size()
    {
        AudioSettings.GetDSPBufferSize(out var length, out _);
        return length;
    }

    private static bool Change(int samples)
    {
        _get ??= IL2CPP.ResolveICall<GetConfiguration>("UnityEngine.AudioSettings::GetConfiguration_Injected");
        _set ??= IL2CPP.ResolveICall<SetConfiguration>("UnityEngine.AudioSettings::SetConfiguration_Injected");
        var playing = new List<(AudioSource Source, int At)>();
        foreach (var source in UnityEngine.Object.FindObjectsOfType<AudioSource>())
            if (source.isPlaying && source.clip != null)
                playing.Add((source, source.timeSamples));
        Configuration configuration;
        _get(&configuration);
        configuration.Samples = samples;
        if (_set(&configuration) == 0)
            return false;
        foreach (var setting in Resources.FindObjectsOfTypeAll<IntPlayerSettingTemplate>())
            if (setting.Type is IntPlayerSetting.AudioMasterVolume or IntPlayerSetting.AudioMusicVolume or IntPlayerSetting.AudioEffectsVolume
                or IntPlayerSetting.AudioVoiceVolume or IntPlayerSetting.AudioAmbienceVolume or IntPlayerSetting.AudioUIVolume)
                setting.ApplyValue();
        foreach (var (source, at) in playing)
        {
            if (source.isPlaying)
                continue;
            if (source.clip.loadState != AudioDataLoadState.Loaded)
                source.clip.LoadAudioData();
            source.timeSamples = at;
            source.Play();
        }
        return true;
    }
}
