using UnityEngine;

namespace WOMENACE.Code;

// Puts another AnimatorController on a humanoid body and gives the body its own back, with the
// parameters and layer weights it had, since a swap resets both. Each swap changes the pose at
// once, so the pose from before is faded out over the first moments after.
internal sealed class BodyControllerSwap
{
    private const float FadeTime = 0.15f;

    // The bones that carry the pose. The hips come first, and are held relative to the body's root.
    private static readonly HumanBodyBones[] Bones =
    {
        HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck, HumanBodyBones.Head,
        HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes,
        HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes,
        HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
        HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
    };

    private readonly Animator _body;
    private readonly RuntimeAnimatorController _own;
    private readonly List<(int Hash, AnimatorControllerParameterType Type, float Value)> _parameters = new();
    private readonly List<float> _weights = new();
    private readonly List<(Transform Bone, Quaternion Was)> _pose = new();
    private Vector3 _hips;
    private float _fadeFrom;

    public BodyControllerSwap(Animator body)
    {
        _body = body;
        _own = body.runtimeAnimatorController;
        foreach (var p in body.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Float)
                _parameters.Add((p.nameHash, p.type, body.GetFloat(p.nameHash)));
            else if (p.type == AnimatorControllerParameterType.Int)
                _parameters.Add((p.nameHash, p.type, body.GetInteger(p.nameHash)));
            else if (p.type == AnimatorControllerParameterType.Bool)
                _parameters.Add((p.nameHash, p.type, body.GetBool(p.nameHash) ? 1f : 0f));
        }
        for (var i = 0; i < body.layerCount; i++)
            _weights.Add(body.GetLayerWeight(i));
        foreach (var name in Bones)
        {
            var bone = body.GetBoneTransform(name);
            if (bone != null)
                _pose.Add((bone, Quaternion.identity));
        }
    }

    // The body stands where it will play the clip from before this is called with the place and
    // facing it is moved to, so the fade starts from where it was seen.
    public void Play(RuntimeAnimatorController controller, string state, Vector3 to, Quaternion facing)
    {
        Keep(to, facing);
        _body.runtimeAnimatorController = controller;
        _body.Play(state, 0, 0f);
        _body.Update(0f);
    }

    public void Restore()
    {
        if (_body == null || _own == null)
            return;
        Keep(_body.transform.position, _body.transform.rotation);
        _body.runtimeAnimatorController = _own;
        foreach (var (hash, type, value) in _parameters)
        {
            if (type == AnimatorControllerParameterType.Float)
                _body.SetFloat(hash, value);
            else if (type == AnimatorControllerParameterType.Int)
                _body.SetInteger(hash, (int)value);
            else
                _body.SetBool(hash, value > 0.5f);
        }
        for (var i = 1; i < _weights.Count; i++)
            _body.SetLayerWeight(i, _weights[i]);
        // A swapped-in controller shows the avatar's default pose until it is first updated.
        _body.Update(0f);
    }

    private void Keep(Vector3 root, Quaternion facing)
    {
        _fadeFrom = Time.time;
        for (var i = 0; i < _pose.Count; i++)
        {
            var bone = _pose[i].Bone;
            _pose[i] = (bone, i == 0 ? Quaternion.Inverse(facing) * bone.rotation : bone.localRotation);
        }
        if (_pose.Count > 0)
            _hips = Quaternion.Inverse(facing) * (_pose[0].Bone.position - root);
    }

    // Runs after the Animator has written the frame's pose. False once the fade is over.
    public bool Fade()
    {
        var share = 1f - (Time.time - _fadeFrom) / FadeTime;
        if (share <= 0f || _body == null)
            return false;
        var root = _body.transform;
        for (var i = 0; i < _pose.Count; i++)
        {
            var (bone, was) = _pose[i];
            if (i == 0)
            {
                bone.position = Vector3.Lerp(bone.position, root.position + root.rotation * _hips, share);
                bone.rotation = Quaternion.Slerp(bone.rotation, root.rotation * was, share);
            }
            else
                bone.localRotation = Quaternion.Slerp(bone.localRotation, was, share);
        }
        return true;
    }
}
