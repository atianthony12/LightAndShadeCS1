using ColossalFramework.UI;
using UnityEngine;

namespace RealLight.Zoom
{
    /// <summary>
    /// One per loaded city, on its own GameObject (not the light's): the C key and the popup
    /// (<see cref="ZoomPanel"/>). The light's switches, panel and F10 key know nothing of it.
    /// </summary>
    public class ZoomController : MonoBehaviour
    {
        private const KeyCode Key = KeyCode.C;

        private ZoomPanel _panel;
        private CameraController _cameraController;
        private bool _keyWasDown;
        private bool _collisionWas;

        /// <summary>
        /// No camera collision while the Camera tab's "Zoom/FOV popup" is on (part of zooming in close;
        /// off, the game's own collision): the game's own switch (CameraController.m_disableCollision,
        /// public static; only its developer UI writes it, IL 2026-10-10). On, CalculateCameraHeightOffset
        /// skips buildings, roads, props and trees and only keeps the camera 1 m above the ground or the water.
        /// </summary>
        private void Start()
        {
            _instance = this;

            _collisionWas = CameraController.m_disableCollision;
            _popupWasOn = PopupOn;
            FollowCollision();

            ApplyFieldOfView();
        }

        /// <summary>"Zoom/FOV popup" on and the light on: no collision; else what the game had at the city's load.</summary>
        private void FollowCollision()
        {
            bool off = PopupOn || _collisionWas;
            if (_collisionLogged && CameraController.m_disableCollision == off)
                return;

            CameraController.m_disableCollision = off;
            _collisionLogged = true;
            Log.Msg("camera: collision with buildings, roads, props and trees " + (off ? "off" : "on") +
                    " (zoom popup " + (PopupOn ? "on" : "off") + "; at the load " + (_collisionWas ? "off" : "on") + ")" +
                    AcmeCollision());
        }

        private bool _collisionLogged;
        private bool _popupWasOn;

        /// <summary>The Camera tab's "Zoom/FOV popup" (Settings.ZoomPopup), with the light on (CameraZoom.LightOn).</summary>
        private static bool PopupOn
        {
            get { return Settings.ZoomPopup != null && Settings.ZoomPopup.value && CameraZoom.LightOn; }
        }

        /// <summary>
        /// The Camera tab's "Zoom/FOV popup" or the master switch changed: off, the popup closes (its zoom suspended,
        /// as the key would) and the game's collision is back; on, the C key opens it.
        /// </summary>
        public static void PopupSettingChanged()
        {
            if (_instance == null)
                return;

            if (!PopupOn && _instance._panel != null && _instance._panel.isVisible)
                _instance._panel.Hide();

            _instance.FollowCollision();
        }

        private static ZoomController _instance;
        private bool _fovApplied;

        /// <summary>The saved field of view, from the city's start (the popup need not be opened).</summary>
        private void ApplyFieldOfView()
        {
            Camera camera = MainCamera();
            if (camera == null)
                return;

            CameraZoom.Capture(camera);
            CameraZoom.FromSettings(camera, false);
            _fovApplied = true;
        }

        /// <summary>The saved field of view or zoom changed outside the popup (Reset all settings, the file).</summary>
        public static void FieldOfViewChanged()
        {
            if (_instance == null || !_instance._fovApplied)
                return;

            CameraZoom.FromSettings(_instance.MainCamera(), _instance._panel != null && _instance._panel.isVisible);
            if (_instance._panel != null)
                _instance._panel.Refresh();
        }

        /// <summary>
        /// ACME (algernon's camera mod) replaces CalculateCameraHeightOffset with a prefix of its
        /// own (ACME.HeightOffset.Prefix, IL 2026-10-10) that never reads m_disableCollision: its
        /// options' building / network / prop / tree collision switches decide. Read here, for the
        /// log only -- another mod's settings are its own.
        /// </summary>
        private static string AcmeCollision()
        {
            try
            {
                foreach (System.Reflection.Assembly assembly in System.AppDomain.CurrentDomain.GetAssemblies())
                {
                    System.Type type = assembly.GetType("ACME.HeightOffset", false);
                    if (type == null)
                        continue;

                    string s = "";
                    foreach (string name in new[] { "BuildingCollision", "NetworkCollision", "PropCollision", "TreeCollision" })
                    {
                        System.Reflection.PropertyInfo p = type.GetProperty(name,
                            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                        s += (s.Length > 0 ? ", " : "") + name.Replace("Collision", "").ToLowerInvariant() + " " +
                             (p != null ? p.GetValue(null, null) : "?");
                    }

                    return "; ACME is loaded and decides instead (its collision: " + s + ")";
                }
            }
            catch (System.Exception e)
            {
                return "; ACME's collision not readable: " + e.Message;
            }

            return "";
        }

        private Camera MainCamera()
        {
            if (_cameraController == null)
                _cameraController = FindObjectOfType<CameraController>();

            return _cameraController != null ? _cameraController.m_camera : null;
        }

        private void Update()
        {
            if (!_fovApplied)
                ApplyFieldOfView();

            // The C key only with the Camera tab's "Zoom/FOV popup" on (off by default). Its row calls
            // PopupSettingChanged; the master switch (Shift+F10, the title bar) is caught here, on a change
            // only (never a fight with another writer of the collision switch).
            bool popupOn = PopupOn;
            if (popupOn != _popupWasOn)
            {
                _popupWasOn = popupOn;
                PopupSettingChanged();
            }

            if (!popupOn)
            {
                _keyWasDown = false;
                return;
            }

            // Not while typing (a name, a search) or with a dialog up.
            if (UIView.HasModalInput() || UIView.HasInputFocus())
            {
                _keyWasDown = false;
                return;
            }

            bool modifier = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)
                || Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            bool down = Input.GetKey(Key) && !modifier;

            if (down && !_keyWasDown)
                Toggle();

            _keyWasDown = down;
        }

        /// <summary>
        /// A new panel look (the options page): the popup built again where it stood, open again if
        /// it was. Closed first, so the zoom is suspended and taken up again as the key would.
        /// </summary>
        public static void RebuildPanel()
        {
            if (_instance == null || _instance._panel == null)
                return;

            ZoomPanel old = _instance._panel;
            bool wasVisible = old.isVisible;
            Vector3 position = old.relativePosition;
            if (wasVisible)
                old.Hide();

            _instance._panel = null;
            Destroy(old.gameObject);

            if (wasVisible)
                _instance.Toggle(position);
        }

        private void Toggle()
        {
            Toggle(null);
        }

        private void Toggle(Vector3? position)
        {
            if (_panel == null)
            {
                Camera camera = MainCamera();
                if (camera == null)
                {
                    Log.Warn("camera: no CameraController found; the zoom popup stays closed");
                    return;
                }

                CameraZoom.Capture(camera);

                _panel = UIView.GetAView().AddUIComponent(typeof(ZoomPanel)) as ZoomPanel;
                if (_panel == null)
                    return;

                _panel.CameraSource = MainCamera;
                _panel.InitialPosition = position;
                _panel.Show();
                _panel.BringToFront();

                // Made visible, it may never have seen a visibility change: the saved zoom now.
                CameraZoom.Resume(camera);
                _panel.Refresh();
                return;
            }

            if (_panel.isVisible)
            {
                _panel.Hide();
            }
            else
            {
                _panel.Show();
                _panel.BringToFront();
            }
        }

        private void OnDestroy()
        {
            CameraZoom.Forget(MainCamera());
            CameraController.m_disableCollision = _collisionWas;

            if (_instance == this)
                _instance = null;

            if (_panel != null)
            {
                Destroy(_panel.gameObject);
                _panel = null;
            }
        }
    }
}
