using UnityEngine;

// Put on the object holding the screen renderers (or assign them manually).
// Renders the Canvas into a RenderTexture and shows it on the screens.
public class CanvasOnScreen : MonoBehaviour
{
    public Canvas canvas;
    public RenderTexture renderTexture;              // optional - created from 'resolution' if empty
    public Vector2Int resolution = new Vector2Int(512, 384);
    public Renderer[] screens;                       // empty = all renderers on this object + children
    public Material screenMaterial;                  // optional template; default is URP Unlit
    public Color clearColor = Color.black;

    Camera cam;
    bool createdRT;

    void Awake()
    {
        if (!canvas) { Debug.LogError("CanvasOnScreen: no canvas assigned", this); enabled = false; return; }

        if (!renderTexture)
        {
            renderTexture = new RenderTexture(resolution.x, resolution.y, 16) { name = "CanvasRT" };
            createdRT = true;
        }

        // Dedicated camera far from the scene so only the RT sees the canvas
        var camGO = new GameObject("CanvasCamera");
        camGO.transform.position = new Vector3(0, -5000f, 0);
        cam = camGO.AddComponent<Camera>();
        cam.orthographic = true;
        cam.orthographicSize = 1;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = clearColor;
        cam.cullingMask = 1 << canvas.gameObject.layer;
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 10f;
        cam.depth = -100;
        cam.targetTexture = renderTexture;

        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = cam;
        canvas.planeDistance = 1f;

        if (screens == null || screens.Length == 0) screens = GetComponentsInChildren<Renderer>();

        Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (!sh) sh = Shader.Find("Unlit/Texture");

        foreach (var r in screens)
        {
            var mat = screenMaterial ? new Material(screenMaterial) : new Material(sh);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", renderTexture);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", renderTexture);
            var arr = new Material[r.sharedMaterials.Length];
            for (int i = 0; i < arr.Length; i++) arr[i] = mat;
            r.materials = arr;
        }
    }

    void OnDestroy()
    {
        if (cam) Destroy(cam.gameObject);
        if (createdRT && renderTexture) renderTexture.Release();
    }
}
