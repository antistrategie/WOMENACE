using Il2CppInterop.Runtime;
using UnityEngine;

namespace WOMENACE.Code;

// Plays a GFL2 cutscene that BuildGfl2Cutscene built: GFL2's own skeleton and animation, the camera's
// among it. The caller keeps the time, so what it adds to the cutscene (lights, sounds, a skip) goes
// by the same clock, and nothing moves while the game holds still.
internal sealed class Gfl2Cutscene
{
    private const string CameraNode = "camera";
    private const string State = "play";

    private readonly Animator _animator;
    private readonly Transform _view;
    private readonly float _fieldOfView;

    internal Gfl2Cutscene(GameObject set)
    {
        _animator = set.GetComponent(Il2CppType.Of<Animator>())?.TryCast<Animator>()
            ?? throw new InvalidOperationException($"'{set.name}' has no animator");
        _view = set.transform.Find(CameraNode) ?? throw new InvalidOperationException($"'{set.name}' has no camera");
        _fieldOfView = _view.GetComponent(Il2CppType.Of<Camera>()).Cast<Camera>().fieldOfView;
        Length = _animator.runtimeAnimatorController.animationClips[0].length;
    }

    internal float Length { get; }

    // The set as it is at this time, in seconds, with the camera where GFL2's is. The set must be
    // switched on. The animator is stopped, as it would otherwise move on by a frame of its own
    // before the picture is drawn.
    internal void Show(float time, Camera camera)
    {
        _animator.speed = 0f;
        _animator.Play(State, 0, Math.Clamp(time / Length, 0f, 1f));
        _animator.Update(0f);
        camera.transform.SetPositionAndRotation(_view.position, _view.rotation);
        camera.fieldOfView = _fieldOfView;
    }
}
