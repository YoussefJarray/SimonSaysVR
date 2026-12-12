// Place in an "Editor" folder. Open via Tools > Cutscene Builder.
// Drag animation clips (or a Mixamo FBX) and voice lines in; they get appended to the Timeline end-to-end.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Timeline;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

public class CutsceneBuilder : EditorWindow
{
    PlayableDirector director;
    Animator character;
    AudioSource voice;
    float gap = 0f;       // seconds of silence/hold between clips
    float blend = 0.25f;  // overlap (cross-fade) between consecutive animation clips
    Transform mover;      // what Move clips move: the NPC's parent, or a door hinge
    MoveRotation newMoveRotation = MoveRotation.FaceMovement;
    float moveDuration = 2f;
    Vector2 scroll;

    [MenuItem("Tools/Cutscene Builder")]
    static void Open() => GetWindow<CutsceneBuilder>("Cutscene Builder").minSize = new Vector2(380, 440);

    void OnSelectionChange()
    {
        var go = Selection.activeGameObject;
        if (go == null) return;
        var d = go.GetComponent<PlayableDirector>();
        if (d != null) director = d;
        var a = go.GetComponentInChildren<Animator>();
        if (a != null && d == null) character = a;
        Repaint();
    }

    void OnGUI()
    {
        EditorGUILayout.Space(4);
        director = (PlayableDirector)EditorGUILayout.ObjectField("Director", director, typeof(PlayableDirector), true);
        if (director == null)
        {
            EditorGUILayout.HelpBox("Assign (or select) the GameObject that holds your Playable Director.", MessageType.Info);
            return;
        }

        var timeline = director.playableAsset as TimelineAsset;
        if (timeline == null)
        {
            EditorGUILayout.HelpBox("This director has no Timeline asset yet.", MessageType.Warning);
            if (GUILayout.Button("Create Timeline Asset")) CreateTimeline();
            return;
        }

        character = (Animator)EditorGUILayout.ObjectField("Character (Animator)", character, typeof(Animator), true);
        voice = (AudioSource)EditorGUILayout.ObjectField("Voice (AudioSource)", voice, typeof(AudioSource), true);
        if (character != null && mover == null && character.transform.parent != null) mover = character.transform.parent;
        mover = (Transform)EditorGUILayout.ObjectField("Mover (Transform)", mover, typeof(Transform), true);
        if (character != null && mover == null)
        {
            EditorGUILayout.HelpBox("Timeline's animation track overrides the character's own position, so movement needs a parent object.", MessageType.Warning);
            if (GUILayout.Button("Wrap Character in a Mover parent")) WrapCharacter();
        }
        newMoveRotation = (MoveRotation)EditorGUILayout.EnumPopup("New Move Rotation", newMoveRotation);
        moveDuration = EditorGUILayout.FloatField("Default Move Duration", moveDuration);
        gap = EditorGUILayout.FloatField("Gap Between Clips", gap);
        blend = EditorGUILayout.Slider("Blend (overlap)", blend, 0f, 1f);

        DrawDropZone(timeline);

        scroll = EditorGUILayout.BeginScrollView(scroll);
        if (character != null) DrawTrack<AnimationTrack>(timeline, character, "Animation: " + character.name);
        if (mover != null) DrawTrack<MoveTrack>(timeline, mover, "Move: " + mover.name);
        if (voice != null) DrawTrack<AudioTrack>(timeline, voice, "Voice: " + voice.name);
        EditorGUILayout.EndScrollView();

        EditorGUILayout.LabelField($"Timeline length: {timeline.duration:0.00}s", EditorStyles.miniLabel);
        if (GUILayout.Button("Open in Timeline window"))
        {
            Selection.activeGameObject = director.gameObject;
            EditorApplication.ExecuteMenuItem("Window/Sequencing/Timeline");
        }
        EditorGUILayout.HelpBox("Tip: for walk -> door -> aim chains, right-click a clip in the Timeline and choose 'Match Offsets To Previous Clip' so the character doesn't snap.", MessageType.None);
    }

    // ───────────────────────── drop zone ─────────────────────────
    void DrawDropZone(TimelineAsset timeline)
    {
        Rect drop = GUILayoutUtility.GetRect(0, 70, GUILayout.ExpandWidth(true));
        GUI.Box(drop, "Drag animation clips / FBX / voice lines here\nScene objects (markers) = add a Move clip to the Mover", EditorStyles.helpBox);

        var e = Event.current;
        if ((e.type == EventType.DragUpdated || e.type == EventType.DragPerform) && drop.Contains(e.mousePosition))
        {
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            if (e.type == EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                Append(timeline, DragAndDrop.objectReferences);
                e.Use();
                GUIUtility.ExitGUI();
            }
            e.Use();
        }
    }

    void Append(TimelineAsset timeline, UnityEngine.Object[] objs)
    {
        var anims = new List<AnimationClip>();
        var audios = new List<AudioClip>();
        var markers = new List<Transform>();
        foreach (var o in objs)
        {
            if (o is AnimationClip a) { if (!anims.Contains(a)) anims.Add(a); }
            else if (o is AudioClip s) { if (!audios.Contains(s)) audios.Add(s); }
            else if (o is GameObject go && !EditorUtility.IsPersistent(go)) markers.Add(go.transform);
            else
            {
                // FBX / model asset: pull out its animation clips
                string path = AssetDatabase.GetAssetPath(o);
                if (string.IsNullOrEmpty(path)) continue;
                foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(path))
                    if (sub is AnimationClip c && !c.name.StartsWith("__preview__") && !anims.Contains(c)) anims.Add(c);
            }
        }

        if (anims.Count > 0 && character == null) { ShowNotification(new GUIContent("Assign a Character (Animator) first")); anims.Clear(); }
        if (audios.Count > 0 && voice == null) { ShowNotification(new GUIContent("Assign a Voice (AudioSource) first")); audios.Clear(); }

        if (anims.Count > 0)
        {
            var track = GetTrack<AnimationTrack>(timeline, character);
            foreach (var c in anims) AppendClip(track, c, c.name, c.length);
        }
        if (audios.Count > 0)
        {
            var track = GetTrack<AudioTrack>(timeline, voice);
            foreach (var c in audios) AppendClip(track, c, c.name, c.length);
        }
        if (markers.Count > 0 && mover == null) { ShowNotification(new GUIContent("Assign a Mover first")); markers.Clear(); }
        foreach (var m in markers) AddMove(timeline, m);
        Commit(timeline);
    }

    void AddMove(TimelineAsset timeline, Transform marker)
    {
        var track = GetTrack<MoveTrack>(timeline, mover);
        var animTrack = character != null ? timeline.GetOutputTracks().OfType<AnimationTrack>().FirstOrDefault(t => director.GetGenericBinding(t) == character) : null;
        var lastAnim = animTrack != null ? animTrack.GetClips().OrderBy(c => c.start).LastOrDefault() : null;
        var lastMove = track.GetClips().OrderBy(c => c.start).LastOrDefault();

        // Align with the last animation clip (e.g. Walking), but never overlap the previous move.
        double start = lastAnim != null ? lastAnim.start : 0;
        if (lastMove != null) start = Math.Max(start, lastMove.end);
        double dur = (lastAnim != null && Math.Abs(lastAnim.start - start) < 0.001) ? lastAnim.duration : moveDuration;

        var tc = track.CreateClip<MoveClip>();
        var mc = (MoveClip)tc.asset;
        mc.to.exposedName = GUID.Generate().ToString();
        director.SetReferenceValue(mc.to.exposedName, marker);
        mc.rotation = newMoveRotation;
        tc.displayName = "Move > " + marker.name;
        tc.duration = dur;
        tc.start = start;
        EditorUtility.SetDirty(director);
        EditorSceneManager.MarkSceneDirty(director.gameObject.scene);
    }

    void WrapCharacter()
    {
        var wrapper = new GameObject(character.name + "_Mover");
        Undo.RegisterCreatedObjectUndo(wrapper, "Wrap Character");
        wrapper.transform.SetParent(character.transform.parent, false);
        wrapper.transform.SetPositionAndRotation(character.transform.position, character.transform.rotation);
        Undo.SetTransformParent(character.transform, wrapper.transform, "Wrap Character");
        mover = wrapper.transform;
    }

    // ───────────────────────── timeline helpers ─────────────────────────
    T GetTrack<T>(TimelineAsset timeline, UnityEngine.Object bound) where T : TrackAsset, new()
    {
        var track = timeline.GetOutputTracks().OfType<T>().FirstOrDefault(t => director.GetGenericBinding(t) == bound);
        if (track == null)
        {
            track = timeline.CreateTrack<T>(bound.name);
            director.SetGenericBinding(track, bound);
            EditorUtility.SetDirty(director);
        }
        return track;
    }

    void AppendClip(TrackAsset track, UnityEngine.Object asset, string clipName, double length)
    {
        var existing = track.GetClips().OrderBy(c => c.start).ToList();
        double start = 0;
        if (existing.Count > 0)
        {
            var last = existing[existing.Count - 1];
            double overlap = track is AnimationTrack ? Math.Min(blend, Math.Min(last.duration, length) * 0.5) : 0;
            start = last.end + gap - overlap;
        }

        TimelineClip tc;
        if (track is AnimationTrack)
        {
            tc = track.CreateClip<AnimationPlayableAsset>();
            ((AnimationPlayableAsset)tc.asset).clip = (AnimationClip)asset;
        }
        else
        {
            tc = track.CreateClip<AudioPlayableAsset>();
            ((AudioPlayableAsset)tc.asset).clip = (AudioClip)asset;
        }
        tc.displayName = clipName;
        tc.duration = length;
        tc.start = start;
    }

    void Repack(TrackAsset track, List<TimelineClip> order)
    {
        TimelineClip prev = null;
        foreach (var c in order)
        {
            if (prev == null) c.start = 0;
            else
            {
                double overlap = track is AnimationTrack ? Math.Min(blend, Math.Min(prev.duration, c.duration) * 0.5) : 0;
                c.start = prev.end + gap - overlap;
            }
            prev = c;
        }
    }

    void Commit(TimelineAsset timeline)
    {
        EditorUtility.SetDirty(timeline);
        AssetDatabase.SaveAssets();
        TimelineEditor.Refresh(RefreshReason.ContentsAddedOrRemoved);
        Repaint();
    }

    void CreateTimeline()
    {
        const string folder = "Assets/Cutscenes";
        if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets", "Cutscenes");
        var tl = CreateInstance<TimelineAsset>();
        AssetDatabase.CreateAsset(tl, AssetDatabase.GenerateUniqueAssetPath($"{folder}/{director.gameObject.name}_Timeline.playable"));
        director.playableAsset = tl;
        director.playOnAwake = false;
        director.extrapolationMode = DirectorWrapMode.Hold;
        EditorUtility.SetDirty(director);
        AssetDatabase.SaveAssets();
    }

    // ───────────────────────── clip list ─────────────────────────
    void DrawTrack<T>(TimelineAsset timeline, UnityEngine.Object bound, string title) where T : TrackAsset, new()
    {
        var track = timeline.GetOutputTracks().OfType<T>().FirstOrDefault(t => director.GetGenericBinding(t) == bound);
        EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
        if (track == null) { EditorGUILayout.LabelField("(no track yet - drop a clip)", EditorStyles.miniLabel); return; }

        var clips = track.GetClips().OrderBy(c => c.start).ToList();
        for (int i = 0; i < clips.Count; i++)
        {
            var c = clips[i];
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label($"{i + 1}. {c.displayName}", GUILayout.MinWidth(120));
            GUILayout.FlexibleSpace();
            GUILayout.Label($"{c.start:0.0}s - {c.end:0.0}s", EditorStyles.miniLabel, GUILayout.Width(90));
            GUI.enabled = i > 0;
            if (GUILayout.Button("▲", EditorStyles.miniButtonLeft, GUILayout.Width(24)))
            { clips.RemoveAt(i); clips.Insert(i - 1, c); Repack(track, clips); Commit(timeline); GUIUtility.ExitGUI(); }
            GUI.enabled = i < clips.Count - 1;
            if (GUILayout.Button("▼", EditorStyles.miniButtonMid, GUILayout.Width(24)))
            { clips.RemoveAt(i); clips.Insert(i + 1, c); Repack(track, clips); Commit(timeline); GUIUtility.ExitGUI(); }
            GUI.enabled = true;
            if (GUILayout.Button("✕", EditorStyles.miniButtonRight, GUILayout.Width(24)))
            { timeline.DeleteClip(c); Repack(track, track.GetClips().OrderBy(x => x.start).ToList()); Commit(timeline); GUIUtility.ExitGUI(); }
            EditorGUILayout.EndHorizontal();
        }
        EditorGUILayout.Space(6);
    }
}
