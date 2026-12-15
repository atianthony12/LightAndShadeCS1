using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// A sky cube's six faces drawn straight into its cube render texture, without a camera (2026-12-12): the
    /// sky light and reflection cubes were each a hidden camera's skybox through Camera.RenderToCubemap, and a camera
    /// render culls the scene even with a culling mask of 0 -- measured on the main thread at 0.3-0.6 ms a frame per cube
    /// at a light view and 1.0-1.3 ms over the city. Their shaders (RealLight/SkyReflection, RealLight/SkyLightCube) read
    /// only the direction (the vertex position) and globals, nothing of a camera, so a cube round the origin drawn into
    /// each face with that face's view gives the same pixels (tools\test-cube-faces.ps1, against RenderToCubemap).
    /// Only UnityEngine here: the editor test compiles this very file.
    /// </summary>
    public static class CubeFaces
    {
        // Each face's view as RenderToCubemap draws it (CubemapFace order: +X, -X, +Y, -Y, +Z, -Z): forward and up, the up as
        // read through GetGPUProjectionMatrix's render-into-texture flip (probed against RenderToCubemap, D3D11 and GLCore).
        private static readonly Vector3[] Forward =
        {
            Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back,
        };

        private static readonly Vector3[] Up =
        {
            Vector3.up, Vector3.up, Vector3.back, Vector3.forward, Vector3.up, Vector3.up,
        };

        // The unit cube's faces as quads (its corners are the directions the shader reads).
        private static readonly Vector3[] Quads =
        {
            new Vector3(1, -1, -1), new Vector3(1, 1, -1), new Vector3(1, 1, 1), new Vector3(1, -1, 1),
            new Vector3(-1, -1, 1), new Vector3(-1, 1, 1), new Vector3(-1, 1, -1), new Vector3(-1, -1, -1),
            new Vector3(-1, 1, -1), new Vector3(-1, 1, 1), new Vector3(1, 1, 1), new Vector3(1, 1, -1),
            new Vector3(-1, -1, 1), new Vector3(-1, -1, -1), new Vector3(1, -1, -1), new Vector3(1, -1, 1),
            new Vector3(-1, -1, 1), new Vector3(1, -1, 1), new Vector3(1, 1, 1), new Vector3(-1, 1, 1),
            new Vector3(1, -1, -1), new Vector3(-1, -1, -1), new Vector3(-1, 1, -1), new Vector3(1, 1, -1),
        };

        /// <summary>
        /// Drawn this way only on the graphics APIs the test compared with RenderToCubemap (Direct3D 11, OpenGL Core); elsewhere
        /// (Metal) the cubes keep their camera.
        /// </summary>
        public static bool Tested
        {
            get
            {
                UnityEngine.Rendering.GraphicsDeviceType t = SystemInfo.graphicsDeviceType;
                return t == UnityEngine.Rendering.GraphicsDeviceType.Direct3D11 || t == UnityEngine.Rendering.GraphicsDeviceType.OpenGLCore;
            }
        }

        /// <summary>
        /// Draws <paramref name="material"/>'s first pass into every face of <paramref name="cube"/> (a cube render texture
        /// with no depth buffer: the shaders' depth test then has nothing to test) and its mips. False when the pass could not
        /// be set (nothing drawn). The active render texture is put back.
        /// </summary>
        public static bool Draw(Material material, RenderTexture cube)
        {
            return Draw(material, cube, 0);
        }

        /// <summary>As <see cref="Draw(Material, RenderTexture)"/> with the material's pass <paramref name="pass"/>.</summary>
        public static bool Draw(Material material, RenderTexture cube, int pass)
        {
            if (material == null || cube == null)
                return false;
            if (!cube.IsCreated())
                cube.Create();

            RenderTexture was = RenderTexture.active;
            bool drawn = true;
            GL.PushMatrix();
            try
            {
                // GetGPUProjectionMatrix flips a render into a texture on Direct3D only; RenderToCubemap's faces are the same
                // way up on both, so on OpenGL the flip is ours (probed: without it every face came out upside down there).
                Matrix4x4 projection = GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(90f, 1f, 0.1f, 10f), true);
                if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.OpenGLCore)
                    projection = Matrix4x4.Scale(new Vector3(1f, -1f, 1f)) * projection;
                GL.LoadProjectionMatrix(projection);
                for (int f = 0; f < 6 && drawn; f++)
                {
                    Graphics.SetRenderTarget(cube, 0, (CubemapFace)f);
                    // World to the face's view, Unity's camera way (it looks down -z in view space).
                    Matrix4x4 world = Matrix4x4.TRS(Vector3.zero, Quaternion.LookRotation(Forward[f], Up[f]), Vector3.one);
                    GL.modelview = Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * world.inverse;
                    if (!material.SetPass(pass))
                    {
                        drawn = false;
                        break;
                    }

                    GL.Begin(GL.QUADS);
                    for (int i = 0; i < Quads.Length; i++)
                        GL.Vertex(Quads[i]);
                    GL.End();
                }
            }
            finally
            {
                GL.PopMatrix();
                RenderTexture.active = was;
            }

            return drawn;
        }

        /// <summary>A cube render texture as the sky cubes use: half floats, linear, trilinear mips made after each draw, no depth.</summary>
        public static RenderTexture Make(string name, int size)
        {
            var cube = new RenderTexture(size, size, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                name = name,
                hideFlags = HideFlags.HideAndDontSave,
                dimension = UnityEngine.Rendering.TextureDimension.Cube,
                useMipMap = true,
                autoGenerateMips = true,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
            };
            cube.Create();
            return cube;
        }
    }
}
