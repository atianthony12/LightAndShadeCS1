using UnityEngine;

/// <summary>
/// For Editor/JitterTimingProbe.cs (2026-12-09, the 0.1.2 release sweep): Light and Shade's TemporalAA jitters the
/// camera's projection in OnPreRender since 0.1.2 (in OnPreCull before, as PPv1 does). Unity's documentation says a
/// camera's viewing parameters changed in OnPreRender "only take effect the next frame". This sets the same jittered
/// projection (TemporalAA.Perspective, copied) in OnPreCull or OnPreRender and puts it back in OnPostRender, as the
/// mod does, so the probe can measure where the picture actually lands.
/// </summary>
[ExecuteInEditMode]
public sealed class JitterProbeJitter : MonoBehaviour
{
    /// <summary>0 none, 1 in OnPreCull, 2 in OnPreRender, 3 in OnPreRender and never put back.</summary>
    public int Mode;

    /// <summary>This render's jitter, in pixels.</summary>
    public Vector2 Pixels;

    public int PreCulls, PreRenders, PostRenders;

    private bool _set;

    private void OnPreCull()
    {
        PreCulls++;
        Camera cam = GetComponent<Camera>();
        cam.depthTextureMode |= DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
        if (Mode == 1)
            Apply(cam);
    }

    private void OnPreRender()
    {
        PreRenders++;
        if (Mode == 2 || Mode == 3)
            Apply(GetComponent<Camera>());
    }

    private void OnPostRender()
    {
        PostRenders++;
        if (_set && Mode != 3)
        {
            GetComponent<Camera>().ResetProjectionMatrix();
            _set = false;
        }
    }

    private void Apply(Camera cam)
    {
        if (Mode != 3)
            cam.ResetProjectionMatrix();
        cam.nonJitteredProjectionMatrix = cam.projectionMatrix;
        cam.projectionMatrix = Perspective(cam, Pixels);
        cam.useJitteredProjectionMatrixForTransparentRendering = false;
        _set = true;
    }

    /// <summary>RealLight/Lighting/TemporalAA.cs Perspective, as shipped.</summary>
    public static Matrix4x4 Perspective(Camera camera, Vector2 offset)
    {
        float vertical = Mathf.Tan(0.5f * Mathf.Deg2Rad * camera.fieldOfView);
        float horizontal = vertical * camera.aspect;
        float near = camera.nearClipPlane, far = camera.farClipPlane;

        offset.x *= horizontal / (0.5f * camera.pixelWidth);
        offset.y *= vertical / (0.5f * camera.pixelHeight);

        float left = (offset.x - horizontal) * near;
        float right = (offset.x + horizontal) * near;
        float top = (offset.y + vertical) * near;
        float bottom = (offset.y - vertical) * near;

        var m = new Matrix4x4();
        m[0, 0] = 2f * near / (right - left);
        m[0, 2] = (right + left) / (right - left);
        m[1, 1] = 2f * near / (top - bottom);
        m[1, 2] = (top + bottom) / (top - bottom);
        m[2, 2] = -(far + near) / (far - near);
        m[2, 3] = -(2f * far * near) / (far - near);
        m[3, 2] = -1f;
        return m;
    }
}
