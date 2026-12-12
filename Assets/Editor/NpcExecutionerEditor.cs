using UnityEditor;
using UnityEngine;

/// Editor for NpcExecutioner: Edit-mode preview of the full execution sequence.
/// Scrub through Idle → Walk → Turn → Shoot to fix rotation/position offsets.
[CustomEditor(typeof(NpcExecutioner))]
public class NpcExecutionerEditor : Editor
{
    SerializedProperty idleClip, walkClip, shootClip;
    SerializedProperty walkTarget, walkSpeed, turnSpeed;
    SerializedProperty shotDelay, muzzleFlash, audioSource, gunshot;
    SerializedProperty fadeToBlack, fadeDuration;
    SerializedProperty gunModel, gunHand, gunHandSide, gunPositionOffset, gunRotationOffset, gunScale, muzzlePoint, flipAim, shootRotationOffset;
    SerializedProperty flashPositionOffset, flashRotationOffset, muzzleLight, muzzleLightDuration;
    SerializedProperty animator, autoFixAnimatorPlacement, rootBoneName, animatorController;
    SerializedProperty driveMode, idleTrigger, walkTrigger, shootTrigger, idleState, walkState, shootState;
    SerializedProperty previewAnimation;

    // Preview state (samples the REAL model in place, then restores it)
    struct SavedTRS { public Vector3 p; public Quaternion r; public Vector3 s; }

    bool _previewing = false;
    float _previewTime = 0f;
    Vector3 _origPos;
    Quaternion _origRot;
    Quaternion _baseRotNoOffset = Quaternion.identity;
    System.Collections.Generic.Dictionary<Transform, SavedTRS> _snapshot;

    void OnEnable()
    {
        // Guard: target can be null during undo/redo, domain reload, or when the
        // inspected object is being destroyed. Bail out early to avoid
        // SerializedObjectNotCreatableException.
        if (target == null) return;

        idleClip = serializedObject.FindProperty("idleClip");
        walkClip = serializedObject.FindProperty("walkClip");
        shootClip = serializedObject.FindProperty("shootClip");
        walkTarget = serializedObject.FindProperty("walkTarget");
        walkSpeed = serializedObject.FindProperty("walkSpeed");
        turnSpeed = serializedObject.FindProperty("turnSpeed");
        shotDelay = serializedObject.FindProperty("shotDelay");
        muzzleFlash = serializedObject.FindProperty("muzzleFlash");
        audioSource = serializedObject.FindProperty("audioSource");
        gunshot = serializedObject.FindProperty("gunshot");
        fadeToBlack = serializedObject.FindProperty("fadeToBlack");
        fadeDuration = serializedObject.FindProperty("fadeDuration");
        gunModel = serializedObject.FindProperty("gunModel");
        gunHand = serializedObject.FindProperty("gunHand");
        gunHandSide = serializedObject.FindProperty("gunHandSide");
        gunPositionOffset = serializedObject.FindProperty("gunPositionOffset");
        gunRotationOffset = serializedObject.FindProperty("gunRotationOffset");
        gunScale = serializedObject.FindProperty("gunScale");
        muzzlePoint = serializedObject.FindProperty("muzzlePoint");
        flipAim = serializedObject.FindProperty("flipAim");
        shootRotationOffset = serializedObject.FindProperty("shootRotationOffset");
        flashPositionOffset = serializedObject.FindProperty("flashPositionOffset");
        flashRotationOffset = serializedObject.FindProperty("flashRotationOffset");
        muzzleLight = serializedObject.FindProperty("muzzleLight");
        muzzleLightDuration = serializedObject.FindProperty("muzzleLightDuration");
        animator = serializedObject.FindProperty("animator");
        autoFixAnimatorPlacement = serializedObject.FindProperty("autoFixAnimatorPlacement");
        rootBoneName = serializedObject.FindProperty("rootBoneName");
        animatorController = serializedObject.FindProperty("animatorController");
        driveMode = serializedObject.FindProperty("driveMode");
        idleTrigger = serializedObject.FindProperty("idleTrigger");
        walkTrigger = serializedObject.FindProperty("walkTrigger");
        shootTrigger = serializedObject.FindProperty("shootTrigger");
        idleState = serializedObject.FindProperty("idleState");
        walkState = serializedObject.FindProperty("walkState");
        shootState = serializedObject.FindProperty("shootState");
        previewAnimation = serializedObject.FindProperty("previewAnimation");
    }

    void OnDisable()
    {
        if (target == null) return;
        CleanupPreview();
    }

    public override void OnInspectorGUI()
    {
        if (target == null) return;
        serializedObject.Update();
        var ne = (NpcExecutioner)target;

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Animation Clips", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(idleClip);
        EditorGUILayout.PropertyField(walkClip);
        EditorGUILayout.PropertyField(shootClip);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Walk", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(walkTarget);
        EditorGUILayout.PropertyField(walkSpeed);
        EditorGUILayout.PropertyField(turnSpeed);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Gun", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(gunModel);
        EditorGUILayout.PropertyField(gunHandSide);
        EditorGUILayout.PropertyField(gunHand);
        EditorGUILayout.PropertyField(gunPositionOffset);
        EditorGUILayout.PropertyField(gunRotationOffset);
        EditorGUILayout.PropertyField(gunScale);
        EditorGUILayout.PropertyField(muzzlePoint);
        EditorGUILayout.PropertyField(flipAim);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Shoot Rotation Fix", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("Your shoot animation is baked rotated 90°. Adjust this offset to face the player when shooting.", MessageType.Info);
        EditorGUILayout.PropertyField(shootRotationOffset);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Shoot / FX", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(shotDelay);
        EditorGUILayout.PropertyField(muzzleFlash);
        EditorGUILayout.PropertyField(flashPositionOffset);
        EditorGUILayout.PropertyField(flashRotationOffset);
        EditorGUILayout.PropertyField(muzzleLight);
        EditorGUILayout.PropertyField(muzzleLightDuration);
        EditorGUILayout.PropertyField(audioSource);
        EditorGUILayout.PropertyField(gunshot);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Fade", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(fadeToBlack);
        EditorGUILayout.PropertyField(fadeDuration);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Animator", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(animator);
        EditorGUILayout.PropertyField(autoFixAnimatorPlacement);
        EditorGUILayout.PropertyField(rootBoneName);
        EditorGUILayout.PropertyField(animatorController);
        EditorGUILayout.PropertyField(driveMode);
        if (driveMode.enumValueIndex == 0)
        {
            EditorGUILayout.PropertyField(idleTrigger);
            EditorGUILayout.PropertyField(walkTrigger);
            EditorGUILayout.PropertyField(shootTrigger);
        }
        else
        {
            EditorGUILayout.PropertyField(idleState);
            EditorGUILayout.PropertyField(walkState);
            EditorGUILayout.PropertyField(shootState);
        }

        // ─── PREVIEW SECTION ───
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Edit-Mode Preview (scrub the real model)", EditorStyles.boldLabel);

        float idleDur = ClipLength(ne.idleClip);
        float walkTime = WalkDuration(ne);
        float shootDur = ClipLength(ne.shootClip);
        float totalDur = idleDur + walkTime + shootDur;

        EditorGUILayout.LabelField($"Idle {idleDur:F2}s  |  Walk {walkTime:F2}s  |  Shoot {shootDur:F2}s");
        EditorGUILayout.HelpBox(
            "Start Preview, then drag the Timeline slider. The scene object is posed and everything is restored when you press Stop.\n" +
            "During the Shoot phase a yellow Rotation ring appears around the hitman in the Scene view — rotate it to fix the baked direction. " +
            "The value is written into Shoot Rotation Offset.", MessageType.Info);

        if (!_previewing)
        {
            if (GUILayout.Button("▶ Start Preview (Edit Mode)", GUILayout.Height(30)))
                StartPreview(ne);
        }
        else
        {
            if (GUILayout.Button("■ Stop Preview (Restore Pose)", GUILayout.Height(30)))
                CleanupPreview();

            EditorGUI.BeginChangeCheck();
            _previewTime = EditorGUILayout.Slider("Timeline", _previewTime, 0f, Mathf.Max(0.01f, totalDur));
            if (EditorGUI.EndChangeCheck())
                UpdatePreview(ne, _previewTime);

            EditorGUILayout.LabelField("Phases:", EditorStyles.miniBoldLabel);
            EditorGUILayout.LabelField($"  0.00 – {idleDur:F2}s : Idle", EditorStyles.miniLabel);
            EditorGUILayout.LabelField($"  {idleDur:F2} – {idleDur + walkTime:F2}s : Walk to shoot position", EditorStyles.miniLabel);
            EditorGUILayout.LabelField($"  {idleDur + walkTime:F2} – {totalDur:F2}s : Shoot  (rotation ring active)", EditorStyles.miniLabel);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Jump to Walk End"))
            {
                _previewTime = Mathf.Max(0f, idleDur + walkTime);
                UpdatePreview(ne, _previewTime);
            }
            if (GUILayout.Button("Jump to Fire Moment"))
            {
                _previewTime = Mathf.Min(totalDur, idleDur + walkTime + ne.shotDelay);
                UpdatePreview(ne, _previewTime);
            }
            if (GUILayout.Button("Refresh"))
                UpdatePreview(ne, _previewTime);
            EditorGUILayout.EndHorizontal();
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Tools", EditorStyles.boldLabel);

        if (GUILayout.Button($"Auto-Find {ne.gunHandSide} Hand Bone"))
            AutoFindHandBone(ne);

        if (GUILayout.Button("Create Muzzle at Hand"))
            CreateMuzzle(ne);

        if (GUILayout.Button("Flip Aim Direction (Fix Wrong Way)"))
            ne.FlipAimDirection();

        if (GUILayout.Button("Create Animator Controller From Clips"))
            CreateControllerFromClips(ne);

        if (GUILayout.Button("Diagnose Animation (Edit Mode)"))
            DiagnoseAnimation(ne);

        if (Application.isPlaying)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Play Mode Tests", EditorStyles.boldLabel);
            if (GUILayout.Button("Test Execute"))
                ne.TestExecute();
            if (GUILayout.Button("Reset NPC"))
                ne.ResetNPC();
        }

        serializedObject.ApplyModifiedProperties();
    }

    // ─── PREVIEW IMPLEMENTATION ───

    static float ClipLength(AnimationClip c) => c != null ? c.length : 0f;

    // How long the walk phase lasts: the real script walks at walkSpeed, so estimate from distance.
    float WalkDuration(NpcExecutioner ne)
    {
        if (ne.walkTarget == null) return 0f;
        float dist = Vector3.Distance(
            new Vector3(ne.transform.position.x, 0f, ne.transform.position.z),
            new Vector3(ne.walkTarget.position.x, 0f, ne.walkTarget.position.z));
        return dist / Mathf.Max(0.05f, ne.walkSpeed);
    }

    Animator GetPreviewAnimator(NpcExecutioner ne)
    {
        return ne.animator != null ? ne.animator : ne.GetComponentInChildren<Animator>(true);
    }

    void StartPreview(NpcExecutioner ne)
    {
        var anim = GetPreviewAnimator(ne);
        if (anim == null) { Debug.LogError("Preview: no Animator found on the hitman."); return; }
        if (ne.idleClip == null) { Debug.LogWarning("Preview: assign the Idle clip first."); return; }

        CleanupPreview();

        _previewing = true;
        _previewTime = 0f;
        _origPos = ne.transform.position;
        _origRot = ne.transform.rotation;

        // Remember every bone so Stop restores the original pose.
        _snapshot = new System.Collections.Generic.Dictionary<Transform, SavedTRS>();
        foreach (var t in anim.transform.GetComponentsInChildren<Transform>(true))
            _snapshot[t] = new SavedTRS { p = t.localPosition, r = t.localRotation, s = t.localScale };

        UpdatePreview(ne, 0f);
        SceneView.RepaintAll();
    }

    void CleanupPreview()
    {
        if (_snapshot != null)
        {
            foreach (var kv in _snapshot)
                if (kv.Key != null)
                {
                    kv.Key.localPosition = kv.Value.p;
                    kv.Key.localRotation = kv.Value.r;
                    kv.Key.localScale = kv.Value.s;
                }
            _snapshot = null;
        }

        var ne = target as NpcExecutioner;
        if (_previewing && ne != null)
            ne.transform.SetPositionAndRotation(_origPos, _origRot);

        _previewing = false;
        _previewTime = 0f;
        SceneView.RepaintAll();
    }

    void UpdatePreview(NpcExecutioner ne, float time)
    {
        if (!_previewing) return;

        var anim = GetPreviewAnimator(ne);
        if (anim == null) return;

        float idleDur = ClipLength(ne.idleClip);
        float walkTime = WalkDuration(ne);
        float shootDur = ClipLength(ne.shootClip);

        Transform root = ne.transform;
        Vector3 targetPos = ne.walkTarget != null ? ne.walkTarget.position : _origPos;
        targetPos = new Vector3(targetPos.x, _origPos.y, targetPos.z);

        if (time <= idleDur)
        {
            // ── IDLE ──
            SampleClip(anim, ne.idleClip, time, true);
            root.SetPositionAndRotation(_origPos, _origRot);
            _baseRotNoOffset = _origRot;
        }
        else if (time <= idleDur + walkTime)
        {
            // ── WALK ──
            float elapsed = time - idleDur;
            SampleClip(anim, ne.walkClip, elapsed, true);

            float f = walkTime > 0.0001f ? Mathf.Clamp01(elapsed / walkTime) : 1f;
            Vector3 pos = Vector3.Lerp(_origPos, targetPos, f);

            Vector3 dir = targetPos - _origPos; dir.y = 0f;
            Quaternion look = dir.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(dir.normalized) : _origRot;
            Quaternion rot = Quaternion.RotateTowards(_origRot, look, Mathf.Max(0f, ne.turnSpeed * elapsed));

            root.SetPositionAndRotation(pos, rot);
            _baseRotNoOffset = rot;
        }
        else
        {
            // ── SHOOT (with the baked-animation rotation fix) ──
            float st = shootDur > 0.0001f ? Mathf.Min(time - idleDur - walkTime, shootDur) : 0f;
            SampleClip(anim, ne.shootClip, st, false);

            Vector3 face = _origPos;
            var pr = UnityEngine.Object.FindFirstObjectByType<PlayerRef>();
            if (pr != null && pr.Head != null) face = pr.Head.position;

            Vector3 dir = face - targetPos; dir.y = 0f;
            Quaternion baseRot = dir.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(dir.normalized) : _origRot;

            _baseRotNoOffset = baseRot;
            root.SetPositionAndRotation(targetPos, baseRot * Quaternion.Euler(ne.shootRotationOffset));
        }

        SceneView.RepaintAll();
    }

    void SampleClip(Animator anim, AnimationClip clip, float time, bool loop)
    {
        if (anim == null || clip == null || clip.length <= 0.0001f) return;
        float t = loop ? Mathf.Repeat(time, clip.length) : Mathf.Clamp(time, 0f, clip.length);
        clip.SampleAnimation(anim.gameObject, t);
    }

    // ─── EXISTING TOOLS ───

    void AutoFindHandBone(NpcExecutioner ne)
    {
        var hand = ne.FindHandBone(ne.gunHandSide);
        if (hand != null)
        {
            ne.gunHand = hand;
            serializedObject.Update();
            Debug.Log($"Auto-found {ne.gunHandSide} hand: {hand.name}");
        }
        else
        {
            Debug.LogWarning($"Could not find {ne.gunHandSide} hand bone automatically");
        }
    }

    void CreateMuzzle(NpcExecutioner ne)
    {
        if (ne.gunHand == null) { Debug.LogWarning("Assign Gun Hand first"); return; }
        var muzzleGO = new GameObject("Muzzle");
        muzzleGO.transform.SetParent(ne.gunHand, false);
        muzzleGO.transform.localPosition = new Vector3(0, 0, 0.3f);
        muzzleGO.transform.localRotation = Quaternion.identity;
        ne.muzzlePoint = muzzleGO.transform;
        serializedObject.Update();
        Debug.Log("Created Muzzle at hand");
    }

    void CreateControllerFromClips(NpcExecutioner ne)
    {
        if (ne.idleClip == null || ne.animator == null)
        {
            Debug.LogError("Need Animator and Idle clip");
            return;
        }

        string path = EditorUtility.SaveFilePanelInProject(
            "Save NPC Animator Controller", ne.name + "_NPC", "controller", "Choose where to save the Animator Controller");
        if (string.IsNullOrEmpty(path)) return;

        var ctrl = UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPath(path);
        var sm = ctrl.layers[0].stateMachine;

        var clips = new[] { ne.idleClip, ne.walkClip, ne.shootClip };
        string[] triggers = { ne.idleTrigger, ne.walkTrigger, ne.shootTrigger };
        for (int i = 0; i < clips.Length; i++)
        {
            if (clips[i] == null) continue;
            var state = sm.AddState(new[] { "Idle", "Walk", "Shoot" }[i], new Vector3(300, 60 + i * 80, 0));
            state.motion = clips[i];
            if (i == 0) sm.defaultState = state;

            ctrl.AddParameter(triggers[i], AnimatorControllerParameterType.Trigger);
            var tr = sm.AddAnyStateTransition(state);
            tr.AddCondition(UnityEditor.Animations.AnimatorConditionMode.If, 0f, triggers[i]);
            tr.hasExitTime = false;
            tr.duration = 0.2f;
            tr.canTransitionToSelf = false;
        }
        AssetDatabase.SaveAssets();

        Undo.RecordObject(ne.animator, "Assign NPC Animator Controller");
        ne.animator.runtimeAnimatorController = ctrl;
        Undo.RecordObject(ne, "Assign NPC Animator Controller");
        ne.animatorController = ctrl;
        EditorUtility.SetDirty(ne.animator);
        EditorUtility.SetDirty(ne);

        Debug.Log($"Created '{path}' with Idle/Walk/Shoot and assigned it to '{ne.animator.name}'.");
    }

    void DiagnoseAnimation(NpcExecutioner ne)
    {
        var anim = ne.animator != null ? ne.animator : ne.GetComponentInChildren<Animator>(true);
        if (anim == null) { Debug.LogError("DIAG: no Animator under this object."); return; }

        var sb = new System.Text.StringBuilder();
        var rootBone = ne.FindRootBone();
        if (rootBone != null && rootBone.parent != anim.transform)
            sb.AppendLine($"  !!! WRONG PLACEMENT: Animator is on '{anim.gameObject.name}' but '{rootBone.name}' is a child of '{rootBone.parent.name}'. Put the Animator on '{rootBone.parent.name}'.");
        sb.AppendLine($"DIAG Animator on '{anim.gameObject.name}' | enabled: {anim.enabled} | active: {anim.gameObject.activeInHierarchy}");
        sb.AppendLine($"  Controller: {(anim.runtimeAnimatorController ? anim.runtimeAnimatorController.name : "NONE")} | Avatar: {(anim.avatar ? anim.avatar.name + (anim.avatar.isValid ? "" : " (INVALID)") : "NONE")} | Humanoid: {anim.isHuman} | Culling: {anim.cullingMode}");

        var all = ne.GetComponentsInChildren<Animator>(true);
        if (all.Length > 1) sb.AppendLine($"  !! {all.Length} Animators: {string.Join(", ", System.Array.ConvertAll(all, a => a.gameObject.name))}");

        if (anim.runtimeAnimatorController is UnityEditor.Animations.AnimatorController ac)
            foreach (var cs in ac.layers[0].stateMachine.states)
                sb.AppendLine($"  State '{cs.state.name}' -> motion: {(cs.state.motion ? cs.state.motion.name : "NONE")} | speed: {cs.state.speed}");

        foreach (var clip in new[] { ne.idleClip, ne.walkClip, ne.shootClip })
        {
            if (clip == null) continue;
            var bindings = UnityEditor.AnimationUtility.GetCurveBindings(clip);
            int missing = 0, transformCurves = 0;
            var examples = new System.Collections.Generic.List<string>();
            foreach (var b in bindings)
            {
                if (b.type != typeof(Transform)) continue;
                transformCurves++;
                var t = string.IsNullOrEmpty(b.path) ? anim.transform : anim.transform.Find(b.path);
                if (t == null) { missing++; if (examples.Count < 3 && !examples.Contains(b.path)) examples.Add(b.path); }
            }
            sb.AppendLine($"  Clip '{clip.name}': legacy={clip.legacy}, loop={clip.isLooping}, length={clip.length:0.00}s, transform curves={transformCurves}, MISSING bones={missing}");
            if (examples.Count > 0) sb.AppendLine($"     e.g. clip expects: '{string.Join("', '", examples)}'");
            if (transformCurves == 0) sb.AppendLine("     !! clip has no transform curves (empty, or imported as Humanoid muscle curves)");
        }

        sb.AppendLine("  Model hierarchy under the Animator:");
        foreach (Transform c in anim.transform)
        {
            sb.AppendLine($"     {c.name}");
            foreach (Transform cc in c) sb.AppendLine($"        {cc.name}");
        }

        Debug.Log(sb.ToString());
    }

    void RemapClipsToModel(NpcExecutioner ne)
    {
        var anim = ne.animator != null ? ne.animator : ne.GetComponentInChildren<Animator>(true);
        if (anim == null) { Debug.LogError("REMAP: no Animator found."); return; }
        var root = anim.transform;

        var byName = new System.Collections.Generic.Dictionary<string, Transform>();
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            string k = NormBone(t.name);
            if (!byName.ContainsKey(k)) byName[k] = t;
        }

        const string folder = "Assets/NPC_RemappedClips";
        if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets", "NPC_RemappedClips");

        var log = new System.Text.StringBuilder("REMAP results:\n");
        var oldClips = new[] { ne.idleClip, ne.walkClip, ne.shootClip };
        var newClips = new AnimationClip[3];
        for (int i = 0; i < 3; i++) newClips[i] = RemapClip(oldClips[i], root, byName, folder, log);

        Undo.RecordObject(ne, "Remap NPC clips");
        if (newClips[0] != null) ne.idleClip = newClips[0];
        if (newClips[1] != null) ne.walkClip = newClips[1];
        if (newClips[2] != null) ne.shootClip = newClips[2];
        EditorUtility.SetDirty(ne);

        if (anim.runtimeAnimatorController is UnityEditor.Animations.AnimatorController ac)
        {
            foreach (var cs in ac.layers[0].stateMachine.states)
                for (int i = 0; i < 3; i++)
                    if (newClips[i] != null && cs.state.motion == oldClips[i])
                    {
                        cs.state.motion = newClips[i];
                        log.AppendLine($"  Controller state '{cs.state.name}' now uses '{newClips[i].name}'.");
                    }
            EditorUtility.SetDirty(ac);
        }

        AssetDatabase.SaveAssets();
        Debug.Log(log.ToString());
    }

    AnimationClip RemapClip(AnimationClip src, Transform root,
        System.Collections.Generic.Dictionary<string, Transform> byName, string folder, System.Text.StringBuilder log)
    {
        if (src == null) return null;

        var bindings = UnityEditor.AnimationUtility.GetCurveBindings(src);
        int transformCurves = 0, muscleCurves = 0, ok = 0, fixedPaths = 0, lost = 0;
        var lostExamples = new System.Collections.Generic.List<string>();

        foreach (var b in bindings)
        {
            if (b.type == typeof(Transform)) transformCurves++;
            else if (b.type == typeof(Animator)) muscleCurves++;
        }

        if (transformCurves == 0)
        {
            log.AppendLine($"  '{src.name}': NO bone curves ({muscleCurves} Humanoid muscle curves). " +
                           "-> Select this clip's FBX > Rig tab > Animation Type: GENERIC, Avatar Definition: Copy From Other Avatar = hitman's avatar > Apply. Then re-assign the clip.");
            return null;
        }

        var dst = new AnimationClip { frameRate = src.frameRate, name = src.name + "_remapped" };
        foreach (var b in bindings)
        {
            var curve = UnityEditor.AnimationUtility.GetEditorCurve(src, b);
            if (curve == null) continue;
            var nb = b;

            if (b.type == typeof(Transform))
            {
                Transform target = string.IsNullOrEmpty(b.path) ? root : root.Find(b.path);
                if (target != null) ok++;
                else
                {
                    string last = b.path.Substring(b.path.LastIndexOf('/') + 1);
                    if (byName.TryGetValue(NormBone(last), out var match))
                    {
                        nb.path = UnityEditor.AnimationUtility.CalculateTransformPath(match, root);
                        fixedPaths++;
                    }
                    else
                    {
                        lost++;
                        if (lostExamples.Count < 3 && !lostExamples.Contains(b.path)) lostExamples.Add(b.path);
                        continue;
                    }
                }
            }
            UnityEditor.AnimationUtility.SetEditorCurve(dst, nb, curve);
        }

        if (fixedPaths == 0 && lost == 0)
        {
            log.AppendLine($"  '{src.name}': all {ok} bone curves already match this model. Paths are NOT the problem for this clip.");
            Object.DestroyImmediate(dst);
            return null;
        }

        dst.EnsureQuaternionContinuity();
        UnityEditor.AnimationUtility.SetAnimationClipSettings(dst, UnityEditor.AnimationUtility.GetAnimationClipSettings(src));

        string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{dst.name}.anim");
        AssetDatabase.CreateAsset(dst, path);
        log.AppendLine($"  '{src.name}': matched {ok}, REMAPPED {fixedPaths}, unmatched {lost} -> saved '{path}'." +
                       (lostExamples.Count > 0 ? $" Unmatched e.g. '{string.Join("', '", lostExamples)}'." : ""));
        return dst;
    }

    static string NormBone(string n)
    {
        int i = n.LastIndexOf(':');
        if (i >= 0) n = n.Substring(i + 1);
        return n.Replace(" ", "").Replace("_", "").Replace(".", "").ToLowerInvariant();
    }

    void OnSceneGUI()
    {
        if (target == null) return;
        var ne = (NpcExecutioner)target;

        // Draw walk target handle
        if (ne.walkTarget != null)
        {
            Handles.color = Color.red;
            var newPos = Handles.PositionHandle(ne.walkTarget.position, ne.walkTarget.rotation);
            if (newPos != ne.walkTarget.position)
            {
                Undo.RecordObject(ne.walkTarget, "Move Walk Target");
                ne.walkTarget.position = newPos;
            }
            Handles.Label(ne.walkTarget.position + Vector3.up * 0.5f, "SHOOT POSITION");
        }

        // Draw muzzle aim direction
        if (ne.muzzlePoint != null)
        {
            Handles.color = Color.cyan;
            Handles.DrawLine(ne.muzzlePoint.position, ne.muzzlePoint.position + ne.muzzlePoint.forward * 2f);
            Handles.ConeHandleCap(0, ne.muzzlePoint.position + ne.muzzlePoint.forward * 2f, Quaternion.LookRotation(ne.muzzlePoint.forward), 0.1f, EventType.Repaint);
        }

        // Draw gun hand
        if (ne.gunHand != null)
        {
            Handles.color = Color.green;
            Handles.SphereHandleCap(0, ne.gunHand.position, Quaternion.identity, 0.05f, EventType.Repaint);
            Handles.Label(ne.gunHand.position + Vector3.up * 0.2f, "GUN HAND");
        }

        // Shoot-rotation ring — only while previewing the shoot phase
        if (_previewing)
        {
            float idleDur = ClipLength(ne.idleClip);
            float walkTime = WalkDuration(ne);
            bool inShoot = _previewTime > idleDur + walkTime;

            Handles.color = inShoot ? Color.yellow : new Color(1f, 1f, 0f, 0.25f);
            var curRot = ne.transform.rotation;
            var newRot = Handles.RotationHandle(curRot, ne.transform.position);
            if (newRot != curRot)
            {
                Undo.RecordObject(ne, "Adjust Shoot Rotation Offset");
                ne.shootRotationOffset = (Quaternion.Inverse(_baseRotNoOffset) * newRot).eulerAngles;
                EditorUtility.SetDirty(ne);
                serializedObject.Update();
                UpdatePreview(ne, _previewTime);
            }

            if (inShoot)
                Handles.Label(ne.transform.position + Vector3.up * 2.2f,
                    $"Shoot Rotation Offset: {ne.shootRotationOffset}\n(rotate this ring to face the player)");
        }
    }
}