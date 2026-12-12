using System.Collections;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

/// Simple NPC for Generic rig: idle lean -> walk -> shoot -> fade
/// Works with Generic rig - no Animator Controller needed (clips are played via the Playables API)
public class NpcExecutioner : MonoBehaviour
{
    [Header("Animation Clips (Generic rig)")]
    public AnimationClip idleClip;    // leaning on wall - LOOPS
    public AnimationClip walkClip;    // walking - LOOPS
    public AnimationClip shootClip;   // shooting - plays ONCE

    [Header("Walk")]
    public Transform walkTarget;      // where he stops to shoot
    public float walkSpeed = 1.5f;
    public float turnSpeed = 180f;

    [Header("Gun (tweak offsets live in Play mode)")]
    [Tooltip("Gun model: a prefab asset (spawned) or an object already in the scene (re-parented).")]
    public GameObject gunModel;

    public enum HandSide { Right, Left }

    [Tooltip("Which hand holds the gun.")]
    public HandSide gunHandSide = HandSide.Right;

    [Tooltip("Bone that holds the gun. Empty = auto-find based on Hand Side.")]
    public Transform gunHand;
    public Vector3 gunPositionOffset = Vector3.zero;
    public Vector3 gunRotationOffset = Vector3.zero;
    [Tooltip("Multiplies the gun's original size (bone scale is compensated, e.g. Mixamo 0.01 rigs).")]
    public Vector3 gunScale = Vector3.one;
    [Tooltip("Where the flash appears. Empty = auto-find a child named 'Muzzle' on the gun, else the gun origin.")]
    public Transform muzzlePoint;

    [Header("Shoot")]
    public float shotDelay = 1f;      // time into shoot clip when gun fires
    [Tooltip("Muzzle flash particle: a prefab asset (spawned) or a scene object. Attached to the muzzle point.")]
    public ParticleSystem muzzleFlash;
    public Vector3 flashPositionOffset = Vector3.zero;
    public Vector3 flashRotationOffset = Vector3.zero;
    [Tooltip("Flip the muzzle forward direction (fixes wrong aim direction on some rigs).")]
    public bool flipAim = false;
    [Tooltip("Additional rotation applied during shoot animation (fixes animation facing wrong way).")]
    public Vector3 shootRotationOffset = Vector3.zero;
    [Tooltip("Optional light that blinks on each shot (prefab or scene object).")]
    public Light muzzleLight;
    public float muzzleLightDuration = 0.06f;
    public AudioSource audioSource;
    public AudioClip gunshot;

    [Header("Voice Lines")]
    [Tooltip("Randomly chosen line played when shooting.")]
    public AudioClip[] shootVoiceLines;
    [Range(0f, 1f)] public float voiceVolume = 0.8f;
    [Tooltip("Delay after shot before voice line plays.")]
    public float voiceDelay = 0.1f;

    [Header("Fade")]
    [Tooltip("No longer used: game over uses the post-process filter instead of a black quad.")]
    public bool fadeToBlack = true;
    public float fadeDuration = 0.5f;

    /// <summary>Fired the instant the shot goes off (used to trigger the red filter + game-over UI).</summary>
    public System.Action onShot;

    [Header("Animator")]
    [Tooltip("The Animator to drive. It MUST be on the object whose direct child is the root bone (e.g. mixamorig:Hips). Empty = auto.")]
    public Animator animator;
    [Tooltip("If the Animator is on the wrong object, move it (at runtime) to the root bone's parent so the clips can find the bones.")]
    public bool autoFixAnimatorPlacement = true;
    [Tooltip("Name of the rig's root bone. Used to find where the Animator must sit.")]
    public string rootBoneName = "mixamorig:Hips";

    [Header("Animator Controller")]
    [Tooltip("Optional. Use the component menu (⋮) > 'Create Animator Controller From Clips' to generate one with Idle/Walk/Shoot states.")]
    public RuntimeAnimatorController animatorController;

    public enum AnimDriveMode { Triggers, StateNames }
    [Tooltip("Triggers: fires Animator trigger parameters (you wire the transitions). StateNames: crossfades straight to the named states.")]
    public AnimDriveMode driveMode = AnimDriveMode.Triggers;
    [Tooltip("Trigger parameter names in your Animator Controller.")]
    public string idleTrigger = "Idle";
    public string walkTrigger = "Walk";
    public string shootTrigger = "Shoot";
    [Tooltip("State names in your Animator Controller (used in StateNames mode and by the debug probe).")]
    public string idleState = "Idle";
    public string walkState = "Walk With Briefcase";
    public string shootState = "Shooting Gun";

    public enum NpcAnim { Idle, Walk, Shoot }
    [Header("Debug (Play mode)")]
    [Tooltip("Change this while playing to cycle through the animations.")]
    public NpcAnim previewAnimation = NpcAnim.Idle;
    NpcAnim _lastPreview = NpcAnim.Idle;

    string[] StateNames => new[] { idleState, walkState, shootState };
    bool _useController;

    Animator _animator;
    bool _isExecuting;
    Vector3 _homePos;
    Quaternion _homeRot;

    // Playables (replaces Animator Controller)
    const int IDLE = 0, WALK = 1, SHOOT = 2;
    PlayableGraph _graph;
    AnimationMixerPlayable _mixer;
    readonly AnimationClipPlayable[] _clips = new AnimationClipPlayable[3];
    int _current = -1;
    float _blendDuration;

    void Awake()
    {
        _animator = animator != null ? animator : GetComponentInChildren<Animator>();
        if (_animator == null) _animator = GetComponent<Animator>();
        if (autoFixAnimatorPlacement) _animator = FixAnimatorPlacement(_animator);

        if (_animator == null || (idleClip == null && animatorController == null && _animator.runtimeAnimatorController == null))
        {
            Debug.LogError("NpcExecutioner: needs an Animator plus an Animator Controller (or at least the Idle clip)");
            enabled = false;
            return;
        }

        // Use an Animator Controller if one exists (states "Idle", "Walk", "Shoot"),
        // otherwise drive the clips directly with Playables.
        if (animatorController != null) _animator.runtimeAnimatorController = animatorController;
        _animator.applyRootMotion = false;
        _animator.keepAnimatorStateOnDisable = true;
        _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        _useController = _animator.runtimeAnimatorController != null;
        if (!_useController) BuildGraph();

        _homePos = transform.position;
        _homeRot = transform.rotation;

        RunDiagnostics();
        SetupGun();
        PlayIdle();
    }

    void BuildGraph()
    {
        _graph = PlayableGraph.Create(name + "_NpcGraph");
        _graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);

        var output = AnimationPlayableOutput.Create(_graph, "Animation", _animator);
        _mixer = AnimationMixerPlayable.Create(_graph, 3);
        output.SetSourcePlayable(_mixer);

        var clips = new[] { idleClip, walkClip, shootClip };
        for (int i = 0; i < clips.Length; i++)
        {
            if (clips[i] == null) continue;
            var p = AnimationClipPlayable.Create(_graph, clips[i]);
            p.SetApplyFootIK(false);
            _graph.Connect(p, 0, _mixer, i);
            _mixer.SetInputWeight(i, 0f);
            _clips[i] = p;
        }

        _graph.Play();
    }

    void Start()
    {
        // Make sure we're in idle state
        PlayIdle();
    }

    void Update()
    {
        // Debug: cycle animations from the Inspector dropdown
        if (previewAnimation != _lastPreview)
        {
            _lastPreview = previewAnimation;
            if (!_isExecuting) PlayClip((int)previewAnimation, 0.2f);
        }

        if (!_graph.IsValid()) return;

        // Crossfade weights toward the current clip
        float step = _blendDuration > 0f ? Time.deltaTime / _blendDuration : 1f;
        for (int i = 0; i < _clips.Length; i++)
        {
            if (!_clips[i].IsValid()) continue;
            float target = i == _current ? 1f : 0f;
            _mixer.SetInputWeight(i, Mathf.MoveTowards(_mixer.GetInputWeight(i), target, step));
        }

        // Non-looping clips (shoot) hold their last frame
        if (_current >= 0 && _clips[_current].IsValid())
        {
            var p = _clips[_current];
            var clip = p.GetAnimationClip();
            if (!clip.isLooping && p.GetTime() >= clip.length)
            {
                p.SetTime(clip.length);
                p.Pause();
            }
        }
    }

    void OnDestroy()
    {
        if (_graph.IsValid()) _graph.Destroy();
    }

    void PlayIdle()
    {
        PlayClip(IDLE, 0f);
        // Force update to show immediately
        if (_graph.IsValid()) _graph.Evaluate(0f);
        else if (_useController && _animator != null) _animator.Update(0f);
    }

    void PlayClip(int index, float blend)
    {
        if (_useController)
        {
            if (index == _current && index != SHOOT) return;
            _current = index;

            if (driveMode == AnimDriveMode.Triggers)
            {
                // Idle is the default state: don't leave a stale Idle trigger queued at startup
                if (index == IDLE && (!_animator.isInitialized || _animator.GetCurrentAnimatorStateInfo(0).IsName(idleState)))
                    return;

                string[] triggers = { idleTrigger, walkTrigger, shootTrigger };
                for (int i = 0; i < triggers.Length; i++)
                    if (i != index && HasParam(triggers[i], AnimatorControllerParameterType.Trigger))
                        _animator.ResetTrigger(triggers[i]);

                if (HasParam(triggers[index], AnimatorControllerParameterType.Trigger))
                    _animator.SetTrigger(triggers[index]);
                else
                    Debug.LogWarning($"NpcExecutioner: no Trigger parameter named '{triggers[index]}' in '{_animator.runtimeAnimatorController.name}'. Add it in the Animator window > Parameters (+ > Trigger).");
                return;
            }

            int hash = Animator.StringToHash(StateNames[index]);
            if (!_animator.HasState(0, hash))
            {
                Debug.LogWarning($"NpcExecutioner: Animator Controller has no state named '{StateNames[index]}'. Fix the state names in the Inspector.");
                return;
            }
            if (blend > 0f) _animator.CrossFadeInFixedTime(hash, blend, 0, 0f);
            else _animator.Play(hash, 0, 0f);
            return;
        }

        if (!_graph.IsValid()) return;
        if (!_clips[index].IsValid()) index = IDLE; // fallback if a clip isn't assigned
        if (!_clips[index].IsValid()) return;

        bool looping = _clips[index].GetAnimationClip().isLooping;
        if (index == _current && looping) return;

        _current = index;
        _blendDuration = blend;
        _clips[index].SetTime(0);
        _clips[index].Play();

        if (blend <= 0f)
            for (int i = 0; i < _clips.Length; i++)
                if (_clips[i].IsValid()) _mixer.SetInputWeight(i, i == index ? 1f : 0f);
    }

    /// Called by RoundManager when player fails
    public IEnumerator Execute(PlayerRef player)
    {
        if (_isExecuting) yield break;
        _isExecuting = true;

        // 1. Walk to position
        if (walkTarget != null)
        {
            PlayClip(WALK, 0.2f);
            yield return WalkTo(walkTarget.position);
        }

        // 2. Turn to player
        if (player != null && player.Head != null)
            yield return TurnTowards(player.Head.position);

        // 2b. Fix the animation's baked rotation (the clip faces 90° the wrong way)
        if (shootRotationOffset != Vector3.zero)
            transform.rotation = transform.rotation * Quaternion.Euler(shootRotationOffset);

        // 3. Shoot
        PlayClip(SHOOT, 0.2f);
        yield return new WaitForSeconds(shotDelay);

        Fire();

        if (player != null) player.Kill();

        // 4. Fade to black
        if (fadeToBlack)
            yield return FadeToBlack();

        yield return new WaitForSeconds(1f);
        _isExecuting = false;
    }

    IEnumerator WalkTo(Vector3 target)
    {
        while (true)
        {
            Vector3 dir = target - transform.position; dir.y = 0;
            if (dir.magnitude < 0.1f) break;

            Quaternion look = Quaternion.LookRotation(dir.normalized);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, look, turnSpeed * Time.deltaTime);
            transform.position = Vector3.MoveTowards(transform.position, new Vector3(target.x, transform.position.y, target.z), walkSpeed * Time.deltaTime);
            yield return null;
        }
    }

    IEnumerator TurnTowards(Vector3 target)
    {
        Vector3 dir = target - transform.position; dir.y = 0;
        if (dir.magnitude < 0.01f) yield break;
        Quaternion look = Quaternion.LookRotation(dir.normalized);
        while (Quaternion.Angle(transform.rotation, look) > 2f)
        {
            transform.rotation = Quaternion.RotateTowards(transform.rotation, look, turnSpeed * Time.deltaTime);
            yield return null;
        }
    }

    bool HasParam(string paramName, AnimatorControllerParameterType type)
    {
        if (string.IsNullOrEmpty(paramName) || _animator == null) return false;
        foreach (var p in _animator.parameters)
            if (p.type == type && p.name == paramName) return true;
        return false;
    }

    // ---------------- Animator placement ----------------

    public Transform FindRootBone()
    {
        var hips = FindDeepExact(transform, rootBoneName);
        if (hips == null) hips = FindDeep(transform, "hips");
        return hips;
    }

    // Generic clips bind bones by path relative to the Animator. If the Animator sits
    // above/beside the model root, every path misses: states run, bones never move.
    Animator FixAnimatorPlacement(Animator current)
    {
        var hips = FindRootBone();
        if (hips == null)
        {
            Debug.LogWarning($"NpcExecutioner: root bone '{rootBoneName}' not found under '{name}', can't verify Animator placement.");
            return current;
        }

        Transform host = hips.parent;
        if (current != null && current.transform == host) return current;

        var target = host.GetComponent<Animator>();
        if (target == null) target = host.gameObject.AddComponent<Animator>();

        if (current != null)
        {
            if (target.avatar == null) target.avatar = current.avatar;
            if (target.runtimeAnimatorController == null) target.runtimeAnimatorController = current.runtimeAnimatorController;
            current.enabled = false;
        }

        Debug.LogWarning($"NpcExecutioner: Animator was on '{(current != null ? current.gameObject.name : "nothing")}' but the bones live under '{host.name}'. " +
                         $"Moved it to '{host.name}' for this Play session. Permanent fix: remove the Animator from '{(current != null ? current.gameObject.name : "-")}', add one on '{host.name}' (same Avatar + Controller) and assign it to the 'Animator' slot.");
        return target;
    }

    // ---------------- Diagnostics / testing ----------------

    void RunDiagnostics()
    {
        Debug.Log($"NpcExecutioner: using Animator on '{_animator.gameObject.name}' ({(_useController ? "Animator Controller: " + _animator.runtimeAnimatorController.name : "Playables, no controller")}).");

        foreach (var c in new[] { idleClip, walkClip, shootClip })
            if (c != null && c.legacy)
                Debug.LogError($"NpcExecutioner: clip '{c.name}' is LEGACY - the Animator can't play it. Select its FBX > Rig tab > Animation Type: Generic > Apply, then re-assign the clip.");

        if (_animator.avatar == null)
            Debug.LogWarning("NpcExecutioner: Animator has no Avatar. Select the hitman model > Rig tab > Generic + 'Create From This Model' > Apply, then assign that avatar on the Animator.");
        else if (!_animator.avatar.isValid)
            Debug.LogWarning($"NpcExecutioner: Avatar '{_animator.avatar.name}' is invalid. Re-apply the model's Rig settings.");

        // A Timeline bound to this Animator overrides everything we play
        foreach (var director in FindObjectsByType<PlayableDirector>(FindObjectsSortMode.None))
        {
            if (director.playableAsset == null) continue;
            foreach (var output in director.playableAsset.outputs)
            {
                if (output.sourceObject == null) continue;
                var bound = director.GetGenericBinding(output.sourceObject);
                if (bound == _animator || (bound is GameObject go && go == _animator.gameObject))
                    Debug.LogWarning($"NpcExecutioner: Timeline on '{director.name}' (track '{output.streamName}') is bound to this Animator and will override these animations. Remove the binding or unbind the track.");
            }
        }

        var allAnimators = GetComponentsInChildren<Animator>(true);
        if (allAnimators.Length > 1)
            Debug.LogWarning($"NpcExecutioner: {allAnimators.Length} Animators found under '{name}': {string.Join(", ", System.Array.ConvertAll(allAnimators, a => a.gameObject.name))}. Only '{_animator.gameObject.name}' is driven. Remove the extras.");

        if (!_animator.hasTransformHierarchy)
            Debug.LogWarning("NpcExecutioner: model uses 'Optimize Game Objects' (bones hidden). Fine for animation, but the gun can't attach to a hand bone.");

        StartCoroutine(MotionProbe());
    }

    // Measures whether the bones actually move during the first second of Play
    IEnumerator MotionProbe()
    {
        var bones = _animator.GetComponentsInChildren<Transform>(true);
        var start = new Quaternion[bones.Length];
        yield return null;
        for (int i = 0; i < bones.Length; i++) start[i] = bones[i].localRotation;

        yield return new WaitForSeconds(1f);

        int moved = 0;
        for (int i = 0; i < bones.Length; i++)
            if (bones[i] != null && Quaternion.Angle(start[i], bones[i].localRotation) > 0.1f) moved++;

        var info = _animator.runtimeAnimatorController != null ? _animator.GetCurrentAnimatorStateInfo(0) : default;
        string state = "n/a";
        if (_animator.runtimeAnimatorController != null)
            for (int s = 0; s < StateNames.Length; s++)
                if (info.IsName(StateNames[s])) state = StateNames[s];

        if (moved == 0)
            Debug.LogError($"NpcExecutioner PROBE: 0 of {bones.Length} bones moved in 1s (state: {state}, speed: {_animator.speed}). " +
                           "The clip is playing but isn't reaching the bones -> run '⋮ > Diagnose Animation' (Edit mode) to check bone paths, and check for Timeline warnings above.");
        else
            Debug.Log($"NpcExecutioner PROBE: {moved} of {bones.Length} bones are animating (state: {state}). Animation works.");
    }

    [ContextMenu("Test: Execute (Play mode)")]
    public void TestExecute()
    {
        if (!Application.isPlaying) { Debug.LogWarning("Enter Play mode first."); return; }
        ResetNPC();
        StartCoroutine(Execute(FindFirstObjectByType<PlayerRef>()));
    }

#if UNITY_EDITOR
    [ContextMenu("Diagnose Animation")]
    void DiagnoseAnimation()
    {
        var anim = animator != null ? animator : GetComponentInChildren<Animator>(true);
        if (anim == null) { Debug.LogError("DIAG: no Animator under this object."); return; }

        var sb = new System.Text.StringBuilder();
        var rootBone = FindRootBone();
        if (rootBone != null && rootBone.parent != anim.transform)
            sb.AppendLine($"  !!! WRONG PLACEMENT: Animator is on '{anim.gameObject.name}' but '{rootBone.name}' is a child of '{rootBone.parent.name}'. Put the Animator on '{rootBone.parent.name}'.");
        sb.AppendLine($"DIAG Animator on '{anim.gameObject.name}' | enabled: {anim.enabled} | active: {anim.gameObject.activeInHierarchy}");
        sb.AppendLine($"  Controller: {(anim.runtimeAnimatorController ? anim.runtimeAnimatorController.name : "NONE")} | Avatar: {(anim.avatar ? anim.avatar.name + (anim.avatar.isValid ? "" : " (INVALID)") : "NONE")} | Humanoid: {anim.isHuman} | Culling: {anim.cullingMode}");

        var all = GetComponentsInChildren<Animator>(true);
        if (all.Length > 1) sb.AppendLine($"  !! {all.Length} Animators: {string.Join(", ", System.Array.ConvertAll(all, a => a.gameObject.name))}");

        // Controller states
        if (anim.runtimeAnimatorController is UnityEditor.Animations.AnimatorController ac)
            foreach (var cs in ac.layers[0].stateMachine.states)
                sb.AppendLine($"  State '{cs.state.name}' -> motion: {(cs.state.motion ? cs.state.motion.name : "NONE")} | speed: {cs.state.speed}");

        // Do the clips' curves point at bones that exist on this model?
        foreach (var clip in new[] { idleClip, walkClip, shootClip })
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

        // What the model's hierarchy actually looks like (first levels)
        sb.AppendLine("  Model hierarchy under the Animator:");
        foreach (Transform c in anim.transform)
        {
            sb.AppendLine($"     {c.name}");
            foreach (Transform cc in c) sb.AppendLine($"        {cc.name}");
        }

        Debug.Log(sb.ToString());
    }

    [ContextMenu("Fix Clips: Remap Bone Paths To This Model")]
    void RemapClipsToModel()
    {
        var anim = animator != null ? animator : GetComponentInChildren<Animator>(true);
        if (anim == null) { Debug.LogError("REMAP: no Animator found."); return; }
        var root = anim.transform;

        // Index the model's bones by normalized name (ignores prefixes like 'mixamorig1:' and spaces/underscores)
        var byName = new System.Collections.Generic.Dictionary<string, Transform>();
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            string k = NormBone(t.name);
            if (!byName.ContainsKey(k)) byName[k] = t;
        }

        const string folder = "Assets/NPC_RemappedClips";
        if (!UnityEditor.AssetDatabase.IsValidFolder(folder)) UnityEditor.AssetDatabase.CreateFolder("Assets", "NPC_RemappedClips");

        var log = new System.Text.StringBuilder("REMAP results:\n");
        var oldClips = new[] { idleClip, walkClip, shootClip };
        var newClips = new AnimationClip[3];
        for (int i = 0; i < 3; i++) newClips[i] = RemapClip(oldClips[i], root, byName, folder, log);

        UnityEditor.Undo.RecordObject(this, "Remap NPC clips");
        if (newClips[0] != null) idleClip = newClips[0];
        if (newClips[1] != null) walkClip = newClips[1];
        if (newClips[2] != null) shootClip = newClips[2];
        UnityEditor.EditorUtility.SetDirty(this);

        // Swap the clips inside the controller states too
        if (anim.runtimeAnimatorController is UnityEditor.Animations.AnimatorController ac)
        {
            foreach (var cs in ac.layers[0].stateMachine.states)
                for (int i = 0; i < 3; i++)
                    if (newClips[i] != null && cs.state.motion == oldClips[i])
                    {
                        cs.state.motion = newClips[i];
                        log.AppendLine($"  Controller state '{cs.state.name}' now uses '{newClips[i].name}'.");
                    }
            UnityEditor.EditorUtility.SetDirty(ac);
        }

        UnityEditor.AssetDatabase.SaveAssets();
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

        string path = UnityEditor.AssetDatabase.GenerateUniqueAssetPath($"{folder}/{dst.name}.anim");
        UnityEditor.AssetDatabase.CreateAsset(dst, path);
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

    [ContextMenu("Create Animator Controller From Clips")]
    void CreateControllerFromClips()
    {
        var anim = animator != null ? animator : GetComponentInChildren<Animator>();
        if (anim == null) anim = GetComponent<Animator>();
        if (anim == null || idleClip == null) { Debug.LogError("NpcExecutioner: needs an Animator and at least the Idle clip."); return; }

        string path = UnityEditor.EditorUtility.SaveFilePanelInProject(
            "Save NPC Animator Controller", name + "_NPC", "controller", "Choose where to save the Animator Controller");
        if (string.IsNullOrEmpty(path)) return;

        var ctrl = UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPath(path);
        var sm = ctrl.layers[0].stateMachine;

        var clips = new[] { idleClip, walkClip, shootClip };
        string[] triggers = { idleTrigger, walkTrigger, shootTrigger };
        for (int i = 0; i < clips.Length; i++)
        {
            if (clips[i] == null) continue;
            var state = sm.AddState(StateNames[i], new Vector3(300, 60 + i * 80, 0));
            state.motion = clips[i];
            if (i == IDLE) sm.defaultState = state;

            // Trigger + Any State transition
            ctrl.AddParameter(triggers[i], AnimatorControllerParameterType.Trigger);
            var tr = sm.AddAnyStateTransition(state);
            tr.AddCondition(UnityEditor.Animations.AnimatorConditionMode.If, 0f, triggers[i]);
            tr.hasExitTime = false;
            tr.duration = 0.2f;
            tr.canTransitionToSelf = false;
        }
        UnityEditor.AssetDatabase.SaveAssets();

        UnityEditor.Undo.RecordObject(anim, "Assign NPC Animator Controller");
        anim.runtimeAnimatorController = ctrl;
        UnityEditor.Undo.RecordObject(this, "Assign NPC Animator Controller");
        animatorController = ctrl;
        UnityEditor.EditorUtility.SetDirty(anim);
        UnityEditor.EditorUtility.SetDirty(this);

        Debug.Log($"NpcExecutioner: created '{path}' with Idle/Walk/Shoot and assigned it to '{anim.name}'.");
    }
#endif

    // ---------------- Gun ----------------

    GameObject _gun;
    Vector3 _gunBaseScale = Vector3.one;
    ParticleSystem _flash;

    void SetupGun()
    {
        if (gunModel != null)
        {
            if (gunHand == null) gunHand = FindHandBone(gunHandSide);
            if (gunHand == null) Debug.LogWarning($"NpcExecutioner: {gunHandSide} hand bone not found - assign 'Gun Hand'. Gun attached to the NPC root.");
            Transform holder = gunHand != null ? gunHand : transform;

            bool inScene = gunModel.scene.IsValid();
            _gunBaseScale = inScene ? gunModel.transform.lossyScale : gunModel.transform.localScale;
            _gun = inScene ? gunModel : Instantiate(gunModel);
            _gun.name = gunModel.name + " (Held)";
            _gun.transform.SetParent(holder, false);
            foreach (var col in _gun.GetComponentsInChildren<Collider>()) col.enabled = false; // don't push the NPC around
            ApplyGunOffsets();

            // Muzzle: a point picked inside the prefab asset is remapped to the spawned copy by name
            if (muzzlePoint != null && !muzzlePoint.gameObject.scene.IsValid())
                muzzlePoint = FindDeep(_gun.transform, muzzlePoint.name);
            if (muzzlePoint == null) muzzlePoint = FindDeep(_gun.transform, "muzzle");
            if (muzzlePoint == null) muzzlePoint = _gun.transform;
        }

        // Muzzle flash
        if (muzzleFlash != null)
        {
            _flash = muzzleFlash.gameObject.scene.IsValid() ? muzzleFlash : Instantiate(muzzleFlash);
            if (muzzlePoint != null) _flash.transform.SetParent(muzzlePoint, false);
            var main = _flash.main;
            main.playOnAwake = false;
            _flash.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ApplyFlashOffsets();
        }

        // Muzzle light
        if (muzzleLight != null)
        {
            if (!muzzleLight.gameObject.scene.IsValid()) muzzleLight = Instantiate(muzzleLight);
            if (muzzlePoint != null) muzzleLight.transform.SetParent(muzzlePoint, false);
            muzzleLight.enabled = false;
        }
    }

    void LateUpdate()
    {
        // Live tweaking from the Inspector
        if (_gun != null) ApplyGunOffsets();
        if (_flash != null && muzzlePoint != null) ApplyFlashOffsets();
    }

    void ApplyGunOffsets()
    {
        var t = _gun.transform;
        t.localPosition = gunPositionOffset;
        t.localRotation = Quaternion.Euler(gunRotationOffset);

        Vector3 ps = t.parent != null ? t.parent.lossyScale : Vector3.one;
        t.localScale = new Vector3(
            _gunBaseScale.x * gunScale.x / Mathf.Max(1e-5f, Mathf.Abs(ps.x)),
            _gunBaseScale.y * gunScale.y / Mathf.Max(1e-5f, Mathf.Abs(ps.y)),
            _gunBaseScale.z * gunScale.z / Mathf.Max(1e-5f, Mathf.Abs(ps.z)));
    }

    void ApplyFlashOffsets()
    {
        if (_flash.transform.parent != muzzlePoint) return;
        _flash.transform.localPosition = flashPositionOffset;
        _flash.transform.localRotation = Quaternion.Euler(flashRotationOffset);
    }

    void Fire()
    {
        if (_flash != null) { _flash.Clear(true); _flash.Play(true); }
        if (muzzleLight != null) StartCoroutine(BlinkLight());
        if (audioSource != null && gunshot != null) audioSource.PlayOneShot(gunshot);

        // Red filter + game-over visuals: same frame as the gunshot, nothing earlier
        onShot?.Invoke();

        // Play random voice line
        if (audioSource != null && shootVoiceLines != null && shootVoiceLines.Length > 0)
        {
            var clip = shootVoiceLines[Random.Range(0, shootVoiceLines.Length)];
            if (clip != null)
            {
                StartCoroutine(PlayVoiceDelayed(clip));
            }
        }
    }

    IEnumerator PlayVoiceDelayed(AudioClip clip)
    {
        yield return new WaitForSeconds(voiceDelay);
        if (audioSource != null)
            audioSource.PlayOneShot(clip, voiceVolume);
    }

    /// Flips the muzzle point 180° on Y to reverse aim direction (call at runtime or from editor).
    [ContextMenu("Flip Aim Direction (Fix Wrong Way)")]
    public void FlipAimDirection()
    {
        flipAim = !flipAim;
        if (muzzlePoint != null)
        {
            muzzlePoint.localRotation *= Quaternion.Euler(0, 180, 0);
            Debug.Log($"Flipped muzzlePoint to {(flipAim ? "reversed" : "normal")} aim direction");
        }
        else
        {
            Debug.LogWarning("No muzzlePoint assigned - can't flip aim");
        }
    }

    IEnumerator BlinkLight()
    {
        muzzleLight.enabled = true;
        yield return new WaitForSeconds(muzzleLightDuration);
        muzzleLight.enabled = false;
    }

    public Transform FindHandBone(HandSide side = HandSide.Right)
    {
        string[] exact = side == HandSide.Right
            ? new[] { "mixamorig:RightHand", "RightHand", "Hand_R", "hand_r", "R_Hand", "Right_Hand", "hand.R", "Bip01 R Hand", "Bip001 R Hand" }
            : new[] { "mixamorig:LeftHand", "LeftHand", "Hand_L", "hand_l", "L_Hand", "Left_Hand", "hand.L", "Bip01 L Hand", "Bip001 L Hand" };

        foreach (var n in exact)
        {
            var found = FindDeepExact(transform, n);
            if (found != null) return found;
        }

        // Loose match, avoiding finger bones
        string sideStr = side == HandSide.Right ? "right" : "left";
        foreach (var t in GetComponentsInChildren<Transform>(true))
        {
            string n = t.name.ToLower();
            if ((n.Contains(sideStr + "hand") || n.Contains("hand_" + sideStr[0]) || n.Contains(sideStr[0] + "_hand") || n.Contains(sideStr + " hand")) &&
                !n.Contains("index") && !n.Contains("thumb") && !n.Contains("middle") && !n.Contains("ring") && !n.Contains("pinky"))
                return t;
        }
        return null;
    }

    static Transform FindDeepExact(Transform root, string name)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }

    static Transform FindDeep(Transform root, string nameContains)
    {
        string key = nameContains.ToLower();
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t != root && t.name.ToLower().Contains(key)) return t;
        return null;
    }

    IEnumerator FadeToBlack()
    {
        // DISABLED: this used to spawn a black quad in front of the XR camera, which hid
        // the whole room and the red post-process filter. Game over now uses the Global
        // Volume (red tint + vignette) applied by GestureRoundManager.ApplyBloodFilter().
        yield break;
    }

    public void ResetNPC()
    {
        StopAllCoroutines();
        _isExecuting = false;
        if (muzzleLight != null) muzzleLight.enabled = false;
        _current = -1;
        transform.SetPositionAndRotation(_homePos, _homeRot);
        PlayIdle();
    }
}
