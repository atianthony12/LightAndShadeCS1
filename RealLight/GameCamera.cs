using UnityEngine;

namespace RealLight
{
    /// <summary>
    /// The game's own camera: the one its CameraController moves and the city is drawn with. Every pass,
    /// image effect and buffer of Light and Shade hangs on it.
    /// </summary>
    /// <remarks>
    /// Not Camera.main, which is the first ENABLED camera tagged MainCamera. Dynamic Resolution (Workshop
    /// 812713438, CameraHook) and Lumina's dynamic resolution / SSAA (2983036781, DynamicResolutionManager;
    /// both decompiled 2026-12-02) disable the game's camera (it stays tagged MainCamera), add an empty camera
    /// of their own (culling mask 0, depth -3, tagged MainCamera) and in its OnRenderImage give the game's
    /// camera a target of the screen x a factor (ARGBHalf, 24-bit depth) BEFORE calling its Render(). Camera.main
    /// is then the empty one, and anything on it draws nothing. The game's camera rendered by hand still runs
    /// its Camera.onPreCull, OnPreCull / OnPreRender / OnPostRender / OnRenderImage scripts and its command
    /// buffers, all at the target's size (the Unity 5.6 editor, Editor/DrCameraProbe.cs, 2026-12-02). Where
    /// there is no CameraController (the editor, the main menu), Camera.main as before.
    /// </remarks>
    public static class GameCamera
    {
        private static CameraController _controller;
        private static Camera _camera;
        private static float _nextSearch;

        private static Camera _loggedGame, _loggedMain;
        private static bool _logged;

        /// <summary>The game's camera controller, or null where there is none (looked up at most once a second).</summary>
        public static CameraController Controller
        {
            get
            {
                // FindObjectOfType walks every object: not every frame while there is none.
                if (_controller == null && Time.realtimeSinceStartup >= _nextSearch)
                {
                    _nextSearch = Time.realtimeSinceStartup + 1f;
                    _controller = Object.FindObjectOfType<CameraController>();
                    _camera = null;
                }

                return _controller;
            }
        }

        /// <summary>The game's camera, else Camera.main; null when there is neither.</summary>
        public static Camera Get()
        {
            if (_camera == null)
            {
                CameraController controller = Controller;
                if (controller != null)
                    _camera = controller.GetComponent<Camera>();
            }

            Camera main = Camera.main;
            Camera game = _camera != null ? _camera : main;
            if (!_logged || game != _loggedGame || main != _loggedMain)
            {
                // One line a change, and only when it says something: the two differ, or did.
                if (game != main || (_logged && _loggedGame != _loggedMain))
                {
                    Log.Msg(game == main
                        ? "camera: Camera.main is the game's camera '" + Name(game) + "' again"
                        : "camera: the city is drawn by the game's camera '" + Name(game) + "'" +
                          (game != null && !game.enabled ? " (disabled: another mod renders it itself, e.g. Dynamic Resolution or Lumina)" : "") +
                          ", while Camera.main is '" + Name(main) + "': Light and Shade follows the game's camera");
                }

                _logged = true;
                _loggedGame = game;
                _loggedMain = main;
            }

            return game;
        }

        /// <summary>The city is gone: forget its camera (the next city's is looked up again).</summary>
        public static void Forget()
        {
            _controller = null;
            _camera = null;
            _nextSearch = 0f;
        }

        private static string Name(Camera camera)
        {
            return camera != null ? camera.name : "none";
        }
    }
}
