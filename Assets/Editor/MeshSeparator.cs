// Place in an "Editor" folder.
// Open via: Tools > Mesh Separator  (or right-click a GameObject > Separate Mesh...)
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public class MeshSeparator : EditorWindow
{
    enum Mode { LooseParts, Submeshes }

    class Src
    {
        public Mesh mesh;
        public Vector3[] verts, normals;
        public Vector4[] tangents;
        public Vector2[] uv0, uv1;
        public Color[] cols;
        public int[][] subTris;
        public Material[] mats;
    }

    class Group
    {
        public Dictionary<int, List<int>> perSub = new Dictionary<int, List<int>>(); // submesh -> source triangle indices
        public Vector3 center;      // bounds center in source mesh space
        public int tris;
        public bool separate = true, visible = true;
        public string name;
        public Color color;
        public Mesh mesh;           // preview mesh (also the final mesh when separated)
        public Vector3 pivot;       // child local position
        public Material[] mats;     // original materials per submesh
        public Material colorMat;
    }

    // settings
    Mode mode = Mode.LooseParts;
    float weldDistance = 0.0001f;
    bool recenterPivot = true, hideOriginal = true, remapUV, flipU, flipV;
    string saveFolder = "Assets/SeparatedMeshes";

    // state
    GameObject target;
    Src src;
    List<Group> groups = new List<Group>();
    int selected = -1;
    bool groupsDirty = true, partsDirty, needFrame;
    Vector2 scroll;

    // viewer
    PreviewRenderUtility pru;
    Material hiMat, grayMat;
    float yaw = 30, pitch = 20, dist = 3, explode, dragDist;
    Vector3 pivotPoint;
    bool solo, labels = true, originalMats;
    Matrix4x4 xf = Matrix4x4.identity;
    const float Fov = 30f;

    [MenuItem("Tools/Mesh Separator")]
    [MenuItem("GameObject/Separate Mesh...", false, 20)]
    static void Open()
    {
        var w = GetWindow<MeshSeparator>("Mesh Separator");
        w.minSize = new Vector2(780, 500);
    }

    // ───────────────────────── lifecycle ─────────────────────────
    void OnEnable()
    {
        pru = new PreviewRenderUtility();
        pru.lights[0].intensity = 1.2f; pru.lights[0].transform.rotation = Quaternion.Euler(35, -35, 0);
        pru.lights[1].intensity = 0.7f; pru.lights[1].transform.rotation = Quaternion.Euler(-20, 150, 0);
        pru.ambientColor = new Color(0.35f, 0.35f, 0.38f);

        hiMat = MakeMat(new Color(1f, 0.6f, 0.1f));
        grayMat = MakeMat(new Color(0.45f, 0.45f, 0.45f));
        groupsDirty = true;
    }

    void OnDisable()
    {
        if (pru != null) pru.Cleanup();
        ClearGroups();
        if (hiMat) DestroyImmediate(hiMat);
        if (grayMat) DestroyImmediate(grayMat);
    }

    void OnSelectionChange() { groupsDirty = true; Repaint(); }

    static Material MakeMat(Color c)
    {
        Shader s = GraphicsSettings.currentRenderPipeline ? Shader.Find("Universal Render Pipeline/Lit") : null;
        if (!s) s = Shader.Find("Standard");
        return new Material(s) { color = c, hideFlags = HideFlags.HideAndDontSave };
    }

    void ClearGroups()
    {
        foreach (var g in groups)
        {
            if (g.mesh) DestroyImmediate(g.mesh);
            if (g.colorMat) DestroyImmediate(g.colorMat);
        }
        groups.Clear();
    }

    // ───────────────────────── analysis ─────────────────────────
    void Analyze()
    {
        groupsDirty = false;
        ClearGroups();
        selected = -1; src = null;
        target = Selection.activeGameObject;
        if (!target) return;
        var mf = target.GetComponent<MeshFilter>();
        var mr = target.GetComponent<MeshRenderer>();
        if (!mf || !mr || !mf.sharedMesh) { target = null; return; }

        var m = mf.sharedMesh;
        src = new Src
        {
            mesh = m, verts = m.vertices, normals = m.normals, tangents = m.tangents,
            uv0 = m.uv, uv1 = m.uv2, cols = m.colors, mats = mr.sharedMaterials,
            subTris = new int[m.subMeshCount][]
        };
        int vc = src.verts.Length;

        var weld = new int[vc];
        var map = new Dictionary<Vector3Int, int>();
        float w = Mathf.Max(weldDistance, 1e-7f);
        for (int i = 0; i < vc; i++)
        {
            var p = src.verts[i] / w;
            var key = new Vector3Int(Mathf.RoundToInt(p.x), Mathf.RoundToInt(p.y), Mathf.RoundToInt(p.z));
            if (!map.TryGetValue(key, out int id)) { id = map.Count; map[key] = id; }
            weld[i] = id;
        }
        var parent = Enumerable.Range(0, map.Count).ToArray();
        int Find(int a) { while (parent[a] != a) { parent[a] = parent[parent[a]]; a = parent[a]; } return a; }

        for (int s = 0; s < m.subMeshCount; s++)
        {
            var t = src.subTris[s] = m.GetTriangles(s);
            if (mode != Mode.LooseParts) continue;
            for (int i = 0; i < t.Length; i += 3)
            {
                int a = Find(weld[t[i]]), b = Find(weld[t[i + 1]]), c = Find(weld[t[i + 2]]);
                parent[b] = a; parent[Find(c)] = Find(a);
            }
        }

        var dict = new Dictionary<int, Group>();
        for (int s = 0; s < src.subTris.Length; s++)
        {
            var t = src.subTris[s];
            for (int i = 0; i < t.Length; i += 3)
            {
                int key = mode == Mode.LooseParts ? Find(weld[t[i]]) : s;
                if (!dict.TryGetValue(key, out var g)) dict[key] = g = new Group();
                if (!g.perSub.TryGetValue(s, out var list)) g.perSub[s] = list = new List<int>();
                list.Add(t[i]); list.Add(t[i + 1]); list.Add(t[i + 2]);
            }
        }

        groups = dict.Values.ToList();
        foreach (var g in groups)
        {
            bool first = true; var b = new Bounds();
            foreach (var kv in g.perSub)
            {
                g.tris += kv.Value.Count / 3;
                foreach (int idx in kv.Value)
                {
                    var v = src.verts[idx];
                    if (first) { b = new Bounds(v, Vector3.zero); first = false; } else b.Encapsulate(v);
                }
            }
            g.center = b.center;
        }
        groups = groups.OrderBy(g => g.center.x).ThenBy(g => g.center.y).ThenBy(g => g.center.z).ToList();
        for (int i = 0; i < groups.Count; i++)
        {
            groups[i].name = $"{target.name}_Part_{i:00}";
            groups[i].color = Color.HSVToRGB((i * 0.618034f) % 1f, 0.55f, 0.95f);
        }
        partsDirty = true; needFrame = true;
    }

    void BuildPreviewMeshes()
    {
        partsDirty = false;
        foreach (var g in groups)
        {
            if (g.mesh) DestroyImmediate(g.mesh);
            g.mesh = MakeMesh(new[] { g.perSub }, g.name, out g.pivot, out g.mats);
            g.mesh.hideFlags = HideFlags.HideAndDontSave;
            if (!g.colorMat) g.colorMat = MakeMat(g.color);
        }
        if (needFrame) { needFrame = false; Frame(); }
    }

    Mesh MakeMesh(IEnumerable<Dictionary<int, List<int>>> perSubs, string meshName, out Vector3 pivot, out Material[] partMats)
    {
        var merged = new SortedDictionary<int, List<int>>();
        foreach (var ps in perSubs)
            foreach (var kv in ps)
            {
                if (!merged.TryGetValue(kv.Key, out var l)) merged[kv.Key] = l = new List<int>();
                l.AddRange(kv.Value);
            }

        int vc = src.verts.Length;
        var remap = new int[vc]; for (int i = 0; i < vc; i++) remap[i] = -1;
        var pv = new List<Vector3>(); var pn = new List<Vector3>(); var pt = new List<Vector4>();
        var pu0 = new List<Vector2>(); var pu1 = new List<Vector2>(); var pc = new List<Color>();

        int Map(int old)
        {
            if (remap[old] >= 0) return remap[old];
            remap[old] = pv.Count;
            pv.Add(src.verts[old]);
            if (src.normals.Length == vc) pn.Add(src.normals[old]);
            if (src.tangents.Length == vc) pt.Add(src.tangents[old]);
            if (src.uv0.Length == vc) pu0.Add(src.uv0[old]);
            if (src.uv1.Length == vc) pu1.Add(src.uv1[old]);
            if (src.cols.Length == vc) pc.Add(src.cols[old]);
            return remap[old];
        }

        var tris = new List<int[]>(); var mlist = new List<Material>();
        foreach (var kv in merged)
        {
            tris.Add(kv.Value.Select(Map).ToArray());
            mlist.Add(kv.Key < src.mats.Length ? src.mats[kv.Key] : null);
        }
        partMats = mlist.ToArray();

        var b = new Bounds(pv[0], Vector3.zero);
        foreach (var v in pv) b.Encapsulate(v);
        pivot = recenterPivot ? b.center : Vector3.zero;
        if (recenterPivot) for (int i = 0; i < pv.Count; i++) pv[i] -= b.center;

        if (remapUV)
        {
            var size = b.size;
            int n = size.x <= size.y && size.x <= size.z ? 0 : (size.y <= size.z ? 1 : 2); // thinnest axis = projection normal
            int ua = n == 0 ? 1 : 0, va = n == 2 ? 1 : 2;
            pu0.Clear();
            foreach (var v in pv)
            {
                var wv = recenterPivot ? v + b.extents : v - b.min;
                float u = size[ua] > 1e-6f ? wv[ua] / size[ua] : 0, vv = size[va] > 1e-6f ? wv[va] / size[va] : 0;
                pu0.Add(new Vector2(flipU ? 1 - u : u, flipV ? 1 - vv : vv));
            }
        }

        var m = new Mesh { name = meshName, indexFormat = pv.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        m.SetVertices(pv);
        if (pn.Count == pv.Count) m.SetNormals(pn);
        if (pt.Count == pv.Count) m.SetTangents(pt);
        if (pu0.Count == pv.Count) m.SetUVs(0, pu0);
        if (pu1.Count == pv.Count) m.SetUVs(1, pu1);
        if (pc.Count == pv.Count) m.SetColors(pc);
        m.subMeshCount = tris.Count;
        for (int i = 0; i < tris.Count; i++) m.SetTriangles(tris[i], i);
        if (pn.Count != pv.Count) m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    // ───────────────────────── commit ─────────────────────────
    void Commit()
    {
        var go = target;
        var mr = go.GetComponent<MeshRenderer>();
        EnsureFolder(saveFolder);
        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName("Separate Mesh");

        var created = new List<Object>();
        foreach (var g in groups.Where(g => g.separate))
        {
            created.Add(Spawn(go, mr, g.mesh, g.pivot, g.mats, g.name));
            g.mesh = null; // ownership moved to the asset database
        }
        var rest = groups.Where(g => !g.separate).ToList();
        if (rest.Count > 0)
        {
            var m = MakeMesh(rest.Select(g => g.perSub), go.name + "_Rest", out var pv, out var pm);
            created.Add(Spawn(go, mr, m, pv, pm, go.name + "_Rest"));
        }

        if (hideOriginal) { Undo.RecordObject(mr, "Hide Original"); mr.enabled = false; }
        AssetDatabase.SaveAssets();
        Debug.Log($"[MeshSeparator] '{go.name}' -> {created.Count} part(s) in {saveFolder}");

        ClearGroups();
        Selection.objects = created.ToArray();
        groupsDirty = true;
    }

    GameObject Spawn(GameObject go, MeshRenderer mr, Mesh mesh, Vector3 pivot, Material[] mats, string name)
    {
        mesh.hideFlags = HideFlags.None;
        mesh.name = name;
        AssetDatabase.CreateAsset(mesh, AssetDatabase.GenerateUniqueAssetPath($"{saveFolder}/{name}.asset"));

        var child = new GameObject(name);
        Undo.RegisterCreatedObjectUndo(child, "Separate Mesh");
        child.layer = go.layer;
        child.transform.SetParent(go.transform, false);
        child.transform.localPosition = pivot;
        child.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = child.AddComponent<MeshRenderer>();
        r.sharedMaterials = mats;
        r.shadowCastingMode = mr.shadowCastingMode;
        r.receiveShadows = mr.receiveShadows;
        return child;
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        var parentPath = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parentPath);
        AssetDatabase.CreateFolder(parentPath, Path.GetFileName(path));
    }

    // ───────────────────────── GUI ─────────────────────────
    void OnGUI()
    {
        if (groupsDirty) Analyze();
        if (partsDirty && groups.Count > 0) BuildPreviewMeshes();
        xf = target ? Matrix4x4.TRS(Vector3.zero, target.transform.rotation, target.transform.lossyScale) : Matrix4x4.identity;

        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.BeginVertical(GUILayout.Width(340));
        DrawSettings();
        DrawList();
        DrawButtons();
        EditorGUILayout.EndVertical();
        DrawViewer();
        EditorGUILayout.EndHorizontal();
    }

    void DrawSettings()
    {
        EditorGUILayout.Space(4);
        EditorGUI.BeginChangeCheck();
        mode = (Mode)EditorGUILayout.EnumPopup("Separate By", mode);
        if (mode == Mode.LooseParts) weldDistance = EditorGUILayout.FloatField("Weld Distance", weldDistance);
        if (EditorGUI.EndChangeCheck()) { groupsDirty = true; Repaint(); }

        EditorGUI.BeginChangeCheck();
        recenterPivot = EditorGUILayout.Toggle("Recenter Pivots", recenterPivot);
        remapUV = EditorGUILayout.Toggle("Planar UV Remap", remapUV);
        if (remapUV)
        {
            EditorGUI.indentLevel++;
            flipU = EditorGUILayout.Toggle("Flip U", flipU);
            flipV = EditorGUILayout.Toggle("Flip V", flipV);
            EditorGUI.indentLevel--;
        }
        if (EditorGUI.EndChangeCheck()) { partsDirty = true; Repaint(); }

        hideOriginal = EditorGUILayout.Toggle("Hide Original Renderer", hideOriginal);
        saveFolder = EditorGUILayout.TextField("Save Folder", saveFolder);
        EditorGUILayout.Space(4);
    }

    void DrawList()
    {
        if (!target || groups.Count == 0)
        {
            EditorGUILayout.HelpBox("Select a GameObject with MeshFilter + MeshRenderer.", MessageType.Info);
            GUILayout.FlexibleSpace();
            return;
        }

        EditorGUILayout.BeginHorizontal();
        GUILayout.Label($"Parts ({groups.Count})", EditorStyles.boldLabel);
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("All", EditorStyles.miniButtonLeft, GUILayout.Width(36))) foreach (var g in groups) g.separate = true;
        if (GUILayout.Button("None", EditorStyles.miniButtonRight, GUILayout.Width(40))) foreach (var g in groups) g.separate = false;
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.BeginHorizontal();
        GUILayout.Label("Show", EditorStyles.miniLabel, GUILayout.Width(34));
        GUILayout.Label("Sep", EditorStyles.miniLabel, GUILayout.Width(30));
        GUILayout.Label("Name", EditorStyles.miniLabel);
        EditorGUILayout.EndHorizontal();

        scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.ExpandHeight(true));
        var e = Event.current;
        for (int i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            Rect row = EditorGUILayout.BeginHorizontal();
            if (i == selected && e.type == EventType.Repaint) EditorGUI.DrawRect(row, new Color(0.24f, 0.48f, 0.9f, 0.35f));
            g.visible = GUILayout.Toggle(g.visible, GUIContent.none, GUILayout.Width(26));
            g.separate = GUILayout.Toggle(g.separate, GUIContent.none, GUILayout.Width(22));
            EditorGUI.DrawRect(GUILayoutUtility.GetRect(12, 16, GUILayout.Width(12)), g.separate ? g.color : new Color(0.45f, 0.45f, 0.45f));
            g.name = EditorGUILayout.TextField(g.name);
            GUILayout.Label($"{g.tris} tris", EditorStyles.miniLabel, GUILayout.Width(62));
            EditorGUILayout.EndHorizontal();

            if (e.type == EventType.MouseDown && row.Contains(e.mousePosition)) { selected = i; e.Use(); Repaint(); }
        }
        EditorGUILayout.EndScrollView();
    }

    void DrawButtons()
    {
        if (!target || groups.Count == 0) return;
        int n = groups.Count(g => g.separate);
        int rest = groups.Count - n;
        EditorGUILayout.HelpBox(rest > 0 ? $"{n} part(s) separated, {rest} merged into one '_Rest' object." : $"{n} part(s) will be created.", MessageType.None);
        GUI.enabled = n > 0;
        if (GUILayout.Button($"Separate ({n})", GUILayout.Height(28))) { Commit(); GUIUtility.ExitGUI(); }
        GUI.enabled = true;
        EditorGUILayout.Space(4);
    }

    // ───────────────────────── viewer ─────────────────────────
    Quaternion CamRot => Quaternion.Euler(pitch, yaw, 0);
    Vector3 CamPos => pivotPoint + CamRot * new Vector3(0, 0, -dist);

    Vector3 Offset(Group g) => g.pivot + (g.center - src.mesh.bounds.center) * explode;

    Bounds GetBounds(Group g)
    {
        var lb = g.mesh.bounds; var o = Offset(g);
        Bounds b = default; bool first = true;
        for (int i = 0; i < 8; i++)
        {
            var c = lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            var p = xf.MultiplyPoint3x4(o + c);
            if (first) { b = new Bounds(p, Vector3.zero); first = false; } else b.Encapsulate(p);
        }
        return b;
    }

    void Frame()
    {
        Bounds total = default; bool first = true;
        foreach (var g in groups)
        {
            if (!g.mesh) continue;
            var b = GetBounds(g);
            if (first) { total = b; first = false; } else total.Encapsulate(b);
        }
        if (first) return;
        pivotPoint = total.center;
        dist = Mathf.Max(total.extents.magnitude / Mathf.Sin(Fov * 0.5f * Mathf.Deg2Rad), 0.01f);
    }

    bool IsDrawn(int i) => groups[i].visible && groups[i].mesh && (!solo || selected < 0 || i == selected);

    void DrawViewer()
    {
        Rect r = GUILayoutUtility.GetRect(10, 10, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
        var e = Event.current;
        int id = GUIUtility.GetControlID(FocusType.Passive);
        bool ready = target && groups.Count > 0 && groups.All(g => g.mesh);

        if (!ready)
        {
            if (e.type == EventType.Repaint) EditorGUI.DrawRect(r, new Color(0.16f, 0.16f, 0.18f));
            return;
        }

        // input
        var inputRect = new Rect(r.x, r.y + 30, r.width, r.height - 30);
        switch (e.GetTypeForControl(id))
        {
            case EventType.MouseDown:
                if (inputRect.Contains(e.mousePosition) && e.button <= 2) { GUIUtility.hotControl = id; dragDist = 0; e.Use(); }
                break;
            case EventType.MouseDrag:
                if (GUIUtility.hotControl == id)
                {
                    dragDist += e.delta.magnitude;
                    if (e.button == 0) { yaw += e.delta.x * 0.5f; pitch = Mathf.Clamp(pitch + e.delta.y * 0.5f, -89f, 89f); }
                    else pivotPoint += (-(CamRot * Vector3.right) * e.delta.x + (CamRot * Vector3.up) * e.delta.y) * dist * 0.0015f;
                    e.Use(); Repaint();
                }
                break;
            case EventType.MouseUp:
                if (GUIUtility.hotControl == id)
                {
                    GUIUtility.hotControl = 0;
                    if (e.button == 0 && dragDist < 4f) Pick(e.mousePosition, r);
                    e.Use();
                }
                break;
            case EventType.ScrollWheel:
                if (inputRect.Contains(e.mousePosition)) { dist = Mathf.Max(dist * (1f + e.delta.y * 0.05f), 0.001f); e.Use(); Repaint(); }
                break;
        }

        // render
        if (e.type == EventType.Repaint && r.width > 10 && r.height > 10)
        {
            pru.BeginPreview(r, GUIStyle.none);
            var cam = pru.camera;
            cam.transform.SetPositionAndRotation(CamPos, CamRot);
            cam.fieldOfView = Fov;
            cam.nearClipPlane = Mathf.Max(dist * 0.02f, 0.0005f);
            cam.farClipPlane = dist * 50f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.16f, 0.16f, 0.18f);

            for (int i = 0; i < groups.Count; i++)
            {
                if (!IsDrawn(i)) continue;
                var g = groups[i];
                var matrix = xf * Matrix4x4.Translate(Offset(g));
                for (int s = 0; s < g.mesh.subMeshCount; s++)
                {
                    Material m;
                    if (i == selected) m = hiMat;
                    else if (originalMats && g.mats != null && s < g.mats.Length && g.mats[s]) m = g.mats[s];
                    else m = g.separate ? g.colorMat : grayMat;
                    pru.DrawMesh(g.mesh, matrix, m, s);
                }
            }
            pru.Render(true, false);
            GUI.DrawTexture(r, pru.EndPreview(), ScaleMode.StretchToFill, false);

            if (labels)
                for (int i = 0; i < groups.Count; i++)
                {
                    if (!IsDrawn(i)) continue;
                    var g = groups[i];
                    var vp = cam.WorldToViewportPoint(xf.MultiplyPoint3x4(Offset(g) + g.mesh.bounds.center));
                    if (vp.z <= 0) continue;
                    var p = new Vector2(r.x + vp.x * r.width, r.y + (1 - vp.y) * r.height);
                    GUI.Label(new Rect(p.x - 14, p.y - 9, 28, 18), i.ToString(), EditorStyles.helpBox);
                }

            GUI.Label(new Rect(r.x + 8, r.yMax - 20, r.width - 16, 16),
                "LMB orbit  |  RMB/MMB pan  |  Wheel zoom  |  Click to select", EditorStyles.miniLabel);
        }

        // toolbar overlay
        GUILayout.BeginArea(new Rect(r.x + 6, r.y + 6, r.width - 12, 20));
        GUILayout.BeginHorizontal();
        solo = GUILayout.Toggle(solo, "Solo", EditorStyles.miniButton, GUILayout.Width(44));
        labels = GUILayout.Toggle(labels, "Labels", EditorStyles.miniButton, GUILayout.Width(50));
        originalMats = GUILayout.Toggle(originalMats, "Materials", EditorStyles.miniButton, GUILayout.Width(62));
        GUILayout.Space(8);
        GUILayout.Label("Explode", EditorStyles.miniLabel, GUILayout.Width(46));
        explode = GUILayout.HorizontalSlider(explode, 0f, 2f, GUILayout.Width(120));
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("Frame", EditorStyles.miniButton, GUILayout.Width(48))) Frame();
        GUILayout.EndHorizontal();
        GUILayout.EndArea();

        if (e.type == EventType.MouseDrag || e.type == EventType.MouseMove) Repaint();
        else if (GUI.changed) Repaint();
    }

    void Pick(Vector2 mouse, Rect r)
    {
        float nx = (mouse.x - r.x) / r.width * 2f - 1f;
        float ny = 1f - (mouse.y - r.y) / r.height * 2f;
        float t = Mathf.Tan(Fov * 0.5f * Mathf.Deg2Rad), aspect = r.width / r.height;
        var rot = CamRot;
        var ray = new Ray(CamPos, (rot * Vector3.forward + rot * Vector3.right * nx * t * aspect + rot * Vector3.up * ny * t).normalized);

        int best = -1; float bestD = float.MaxValue;
        for (int i = 0; i < groups.Count; i++)
        {
            if (!IsDrawn(i)) continue;
            if (GetBounds(groups[i]).IntersectRay(ray, out float d) && d < bestD) { bestD = d; best = i; }
        }
        selected = best;
        Repaint();
    }
}
