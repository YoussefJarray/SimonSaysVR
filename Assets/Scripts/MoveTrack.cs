using UnityEngine;
using UnityEngine.Timeline;

/// Timeline track that moves/rotates a Transform. Bind it to the NPC's *parent* (the "Mover"), or to a door hinge.
[TrackColor(0.25f, 0.6f, 1f)]
[TrackClipType(typeof(MoveClip))]
[TrackBindingType(typeof(Transform))]
public class MoveTrack : TrackAsset { }
