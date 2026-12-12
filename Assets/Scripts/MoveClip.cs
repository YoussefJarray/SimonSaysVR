using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

public enum MoveRotation
{
    Keep,           // don't touch rotation
    FaceMovement,   // turn toward where it's walking
    MatchTarget,    // end up with the same rotation as 'to' (use for doors / "stand facing the player")
    LookAtTarget    // turn to look at 'lookAt' (e.g. the player's camera)
}

/// Moves the bound Transform from where it is (or 'from') to 'to' over the clip's length.
public class MoveClip : PlayableAsset, ITimelineClipAsset
{
    [Tooltip("Optional start pose. Empty = wherever the object is when the clip starts.")]
    public ExposedReference<Transform> from;
    [Tooltip("Destination marker (position + rotation). Empty = no movement.")]
    public ExposedReference<Transform> to;
    [Tooltip("Only for LookAtTarget, e.g. the player's camera.")]
    public ExposedReference<Transform> lookAt;
    public MoveRotation rotation = MoveRotation.FaceMovement;
    public AnimationCurve ease = AnimationCurve.EaseInOut(0, 0, 1, 1);

    public ClipCaps clipCaps => ClipCaps.None;

    public override Playable CreatePlayable(PlayableGraph graph, GameObject owner)
    {
        var playable = ScriptPlayable<MoveBehaviour>.Create(graph);
        var b = playable.GetBehaviour();
        var r = graph.GetResolver();
        b.from = from.Resolve(r);
        b.to = to.Resolve(r);
        b.lookAt = lookAt.Resolve(r);
        b.rotation = rotation;
        b.ease = ease;
        return playable;
    }
}

public class MoveBehaviour : PlayableBehaviour
{
    public Transform from, to, lookAt;
    public MoveRotation rotation;
    public AnimationCurve ease;

    Vector3 startPos;
    Quaternion startRot;
    bool captured;

    public override void OnBehaviourPlay(Playable playable, FrameData info) { captured = false; }

    public override void ProcessFrame(Playable playable, FrameData info, object playerData)
    {
        var t = playerData as Transform;
        if (t == null) return;

        if (!captured)
        {
            startPos = from != null ? from.position : t.position;
            startRot = from != null ? from.rotation : t.rotation;
            captured = true;
        }

        double dur = playable.GetDuration();
        float k = dur > 0 ? Mathf.Clamp01((float)(playable.GetTime() / dur)) : 1f;
        k = ease != null ? ease.Evaluate(k) : k;

        Vector3 endPos = to != null ? to.position : startPos;
        t.position = Vector3.Lerp(startPos, endPos, k);

        switch (rotation)
        {
            case MoveRotation.FaceMovement:
            {
                Vector3 d = endPos - startPos; d.y = 0f;
                if (d.sqrMagnitude > 1e-4f)
                    t.rotation = Quaternion.Slerp(startRot, Quaternion.LookRotation(d), Mathf.Clamp01(k * 4f)); // turn in the first quarter
                break;
            }
            case MoveRotation.MatchTarget:
                if (to != null) t.rotation = Quaternion.Slerp(startRot, to.rotation, k);
                break;
            case MoveRotation.LookAtTarget:
            {
                if (lookAt == null) break;
                Vector3 d = lookAt.position - t.position; d.y = 0f;
                if (d.sqrMagnitude > 1e-4f) t.rotation = Quaternion.Slerp(startRot, Quaternion.LookRotation(d), k);
                break;
            }
        }
    }
}
