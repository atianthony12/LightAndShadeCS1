using HarmonyLib;
using UnityEngine;

namespace RealLight.Zoom
{
    /// <summary>
    /// The camera's zoom and field of view, apart from the light (its own key, C, its own popup,
    /// both only with the Camera tab's "Zoom/FOV popup" on; the F10 panel's Camera tab also has
    /// "Realistic camera": off, the game's own field of view. Both values saved, hidden lines in
    /// LightAndShade.xml; the field of view holds with the popup closed, the zoom only while it is
    /// open). What Cinematic Camera Extended's FOV slider was used for, without its sequencer.
    /// </summary>
    /// <remarks>
    /// The game places its camera at size x max(0, 1 - height / maxDistance) / tan(fov in degrees
    /// as radians) behind the target (CameraController.UpdateTransform, IL 2026-10-10): narrow the
    /// field of view alone and the camera backs off, so the framing hardly changes (a telephoto's
    /// flattening, not a magnification). Hence two values:
    ///   FieldOfView -- what the game positions the camera with (its own behaviour: narrower =
    ///                  farther back, flatter perspective, the framing kept);
    ///   Zoom        -- a magnification on top, the camera left where it stands: the picture is
    ///                  drawn with tan(fov/2) / Zoom.
    /// The patch hands the game the FieldOfView for UpdateTransform and puts the drawn one back
    /// after it, so every other reader of Camera.fieldOfView (culling, the underground view's
    /// copy) sees the picture's. Nobody else in the game writes the main camera's field of view
    /// but its own CinematicCameraController: while that runs, this stands aside.
    /// </remarks>
    public static class CameraZoom
    {
        public const float MaxZoom = 100f;
        public const float MinFieldOfView = 10f;
        public const float MaxFieldOfView = 75f;

        /// <summary>The magnification, 1..<see cref="MaxZoom"/>.</summary>
        public static float Zoom = 1f;

        /// <summary>The field of view the game positions the camera with; NaN = the game's own.</summary>
        public static float FieldOfView = float.NaN;

        /// <summary>The game's own field of view, read the first time the camera is touched.</summary>
        public static float Original = float.NaN;

        private static CinematicCameraController _cinematic;
        private static bool _cinematicLooked;
        private static bool _engagedLogged;

        /// <summary>Something to do: a zoom, or a field of view other than the game's.</summary>
        public static bool Engaged
        {
            get
            {
                return Zoom > 1.0001f
                    || (!float.IsNaN(FieldOfView) && !float.IsNaN(Original) && Mathf.Abs(FieldOfView - Original) > 0.06f);
            }
        }

        /// <summary>The field of view the game positions with.</summary>
        public static float PositionFov
        {
            get { return float.IsNaN(FieldOfView) ? Original : FieldOfView; }
        }

        /// <summary>The field of view the picture is drawn with: <see cref="PositionFov"/> magnified by <see cref="Zoom"/>.</summary>
        public static float DrawnFov
        {
            get { return Drawn(PositionFov, Zoom); }
        }

        /// <summary>PURE: a field of view magnified (vertical angles in degrees).</summary>
        public static float Drawn(float fov, float zoom)
        {
            float half = Mathf.Tan(0.5f * fov * Mathf.Deg2Rad) / Mathf.Max(1f, zoom);
            return 2f * Mathf.Atan(half) * Mathf.Rad2Deg;
        }

        /// <summary>The game's own field of view: its Main Camera's in every scene (read in game, 2026-12-07: 45.0).</summary>
        public const float GameFieldOfView = 45f;

        /// <summary>
        /// Reads the game's own field of view once a city, before anything is changed. NOT one Light and Shade drew
        /// itself (2026-12-07, the author: "when the user turns [Realistic camera] off nothing happens"): ACME writes the
        /// camera's field of view into every save (CameraPositions.Serialize, FOV = MainCamera.fieldOfView: ours, 30,
        /// while Realistic camera is on) and puts it back at the next load (CameraUtils.ApplySettings, from its
        /// OnLevelLoaded, before this runs). Taken as the game's, it was what "off" put back: nothing changed. A field of
        /// view equal to the one Light and Shade would draw from its saved settings is taken as ours: the game's 45 instead.
        /// </summary>
        public static void Capture(Camera camera)
        {
            if (!float.IsNaN(Original) || camera == null)
                return;

            float fov = camera.fieldOfView;
            if (LooksLikeOurs(fov))
            {
                Original = GameFieldOfView;
                Log.Msg("camera: the camera holds " + fov.ToString("0.0") + "°, Light and Shade's own field of view (put back by another" +
                        " mod from a save, as ACME does): the game's own taken as " + Original.ToString("0.0") + "°");
                return;
            }

            Original = fov;
            Log.Msg("camera: the game's field of view is " + Original.ToString("0.0") + "°");
        }

        /// <summary>The field of view Light and Shade draws from its saved settings (with or without the saved zoom), within 0.05°.</summary>
        private static bool LooksLikeOurs(float fov)
        {
            float saved = Mathf.Clamp(Settings.CameraFieldOfView != null ? Settings.CameraFieldOfView.value : Settings.Defaults.CameraFieldOfView,
                MinFieldOfView, MaxFieldOfView);
            float zoom = Mathf.Clamp(Settings.CameraZoom != null ? Settings.CameraZoom.value : Settings.Defaults.CameraZoom, 1f, MaxZoom);
            return Mathf.Abs(fov - saved) < 0.05f || Mathf.Abs(fov - Drawn(saved, zoom)) < 0.05f;
        }

        /// <summary>"Realistic camera" (Camera tab): on, the saved field of view; off, the game's own.</summary>
        public static bool Realistic
        {
            get { return Settings.RealisticCamera == null || Settings.RealisticCamera.value; }
        }

        /// <summary>
        /// The popup's sliders (and its Reset, the look capture). The field of view is saved
        /// (Settings.CameraFieldOfView) and holds with the popup closed too; the zoom only while it is
        /// open. A field of view PICKED (<paramref name="fieldOfViewPicked"/>: its slider moved, a reset)
        /// turns "Realistic camera" on, the one way the game's own is left; the zoom slider alone leaves
        /// the field of view as it is. Back at the game's own values the patch stops writing, so the
        /// game's own field of view is put back here (the last frame left the drawn one).
        /// </summary>
        public static void Set(Camera camera, float zoom, float fieldOfView, bool fieldOfViewPicked = true)
        {
            Zoom = Mathf.Clamp(zoom, 1f, MaxZoom);
            if (Settings.CameraZoom != null)
                Settings.CameraZoom.value = Zoom;

            if (fieldOfViewPicked && !Realistic && Settings.RealisticCamera != null)
            {
                Settings.RealisticCamera.value = true;
                Log.Msg("camera: a field of view picked in the popup: realistic camera on");
                UI.LightPanel.RefreshOpenPanel();
            }

            if (fieldOfViewPicked)
            {
                FieldOfView = fieldOfView;
                if (Settings.CameraFieldOfView != null)
                    Settings.CameraFieldOfView.value = fieldOfView;
            }

            PutBackIfIdle(camera);
        }

        /// <summary>
        /// The saved field of view and zoom, from the file (a city's start, a reset, a hand edit, the
        /// Camera tab's rows). "Realistic camera" off = the game's own field of view (NaN). The zoom waits
        /// for the popup (<see cref="Resume"/>) unless it is open now.
        /// </summary>
        public static void FromSettings(Camera camera, bool popupOpen)
        {
            float fov = Settings.CameraFieldOfView != null
                ? Settings.CameraFieldOfView.value
                : Settings.Defaults.CameraFieldOfView;
            FieldOfView = Realistic ? Mathf.Clamp(fov, MinFieldOfView, MaxFieldOfView) : float.NaN;

            float zoom = Settings.CameraZoom != null
                ? Settings.CameraZoom.value
                : Settings.Defaults.CameraZoom;
            _keptZoom = Mathf.Clamp(zoom, 1f, MaxZoom);
            if (popupOpen)
                Zoom = _keptZoom;

            PutBackIfIdle(camera);
        }

        private static void PutBackIfIdle(Camera camera)
        {
            if (!Engaged && camera != null && !float.IsNaN(Original))
                camera.fieldOfView = Original;
        }

        private static float _keptZoom = 1f;

        /// <summary>
        /// The popup closed: no zoom until it opens again (the zoom is only for while it is open;
        /// the field of view stays). The zoom is kept for <see cref="Resume"/>.
        /// </summary>
        public static void Suspend(Camera camera)
        {
            _keptZoom = Zoom;
            Zoom = 1f;
            PutBackIfIdle(camera);
            _engagedLogged = false;
        }

        /// <summary>The popup opened again: the zoom set before it closed.</summary>
        public static void Resume(Camera camera)
        {
            Zoom = Mathf.Clamp(_keptZoom, 1f, MaxZoom);
            PutBackIfIdle(camera);
        }

        /// <summary>The popup's Reset: no zoom, the default field of view.</summary>
        public static void Reset(Camera camera)
        {
            Set(camera, 1f, Settings.Defaults.CameraFieldOfView);
            _engagedLogged = false;
        }

        /// <summary>The game's own field of view back and the city's camera forgotten (on unload).</summary>
        public static void Forget(Camera camera)
        {
            if (camera != null && !float.IsNaN(Original))
                camera.fieldOfView = Original;

            Zoom = 1f;
            FieldOfView = float.NaN;
            Original = float.NaN;
            _cinematic = null;
            _cinematicLooked = false;
            _engagedLogged = false;
            Guard.Reset();
        }

        /// <summary>
        /// Light and Shade's master switch: off, the camera is the game's as well (the author, 2026-10-29:
        /// "when it's toggled off, EVERYTHING OUR MOD DOES is also off") -- the saved field of view
        /// and zoom wait for it to come on again.
        /// </summary>
        internal static bool LightOn
        {
            get { return Settings.LightEnabled == null || Settings.LightEnabled.value; }
        }

        /// <summary>The last frame was placed and drawn by the patch.</summary>
        private static bool _drawing;

        internal static void Drawing()
        {
            _drawing = true;
            Guard.Reset();
        }

        /// <summary>The patch stood down (back at the game's values, or Light and Shade off): the game's own field of view once.</summary>
        internal static void Release(Camera camera)
        {
            if (!_drawing)
                return;

            _drawing = false;
            _engagedLogged = false;
            if (camera != null && !float.IsNaN(Original))
                camera.fieldOfView = Original;
            Log.Msg("camera: the game's own field of view again (" + Original.ToString("0.0") + "°" + (LightOn ? ")" : ", Light and Shade off)"));
        }

        internal static bool StandAside(CameraController controller)
        {
            if (!_cinematicLooked)
            {
                _cinematicLooked = true;
                _cinematic = controller.GetComponent<CinematicCameraController>();
            }

            return _cinematic != null && _cinematic.enabled;
        }

        private static readonly FovGuard Guard = new FovGuard();

        /// <summary>The mod is off: our own field of view brought back by something that kept it goes (<see cref="FovGuard"/>).</summary>
        internal static void KeepOff(Camera camera)
        {
            float fov = camera.fieldOfView;
            if (!Guard.PutBack(fov, Original, LooksLikeOurs(fov)))
                return;

            camera.fieldOfView = Original;
            if (Guard.First)
                Log.Msg("camera: Light and Shade is off but its field of view came back (" + fov.ToString("0.0") +
                        "°, kept by the game or another mod): the game's own again (" + Original.ToString("0.0") + "°)");
        }

        /// <summary>One line for the first frame taken over (a city), and one when the popup closes.</summary>
        internal static void LogEngaged()
        {
            if (_engagedLogged)
                return;

            _engagedLogged = true;
            LogSettings();
        }

        public static void LogSettings()
        {
            Log.Msg("camera: zoom x" + Zoom.ToString("0.0") + ", field of view " + PositionFov.ToString("0.0") +
                    "° -> drawn at " + DrawnFov.ToString("0.00") + "°" + (Engaged ? "" : " (the game's own)"));
        }
    }

    /// <summary>
    /// Brackets the game's camera placement: the position from <see cref="CameraZoom.PositionFov"/>,
    /// the picture at <see cref="CameraZoom.DrawnFov"/>. UpdateTransform, not LateUpdate (FPS
    /// Booster renames the game's Update/LateUpdate methods).
    /// </summary>
    [HarmonyPatch(typeof(CameraController), "UpdateTransform")]
    internal static class UpdateTransformPatch
    {
        private static void Prefix(CameraController __instance, out bool __state)
        {
            __state = false;

            Camera camera = __instance.m_camera;
            if (camera == null || CameraZoom.StandAside(__instance))
                return;

            if (!CameraZoom.Engaged || !CameraZoom.LightOn)
            {
                CameraZoom.Release(camera);
                if (!CameraZoom.LightOn)
                    CameraZoom.KeepOff(camera);
                return;
            }

            camera.fieldOfView = CameraZoom.PositionFov;
            __state = true;
        }

        private static void Postfix(CameraController __instance, bool __state)
        {
            if (!__state)
                return;

            __instance.m_camera.fieldOfView = CameraZoom.DrawnFov;
            CameraZoom.Drawing();
            CameraZoom.LogEngaged();
        }
    }
}
