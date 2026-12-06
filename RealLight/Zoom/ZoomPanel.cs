using System;
using ColossalFramework.UI;
using ModsLibCS1.UI;
using RealLight.UI;
using UnityEngine;

namespace RealLight.Zoom
{
    /// <summary>
    /// The small popup the C key opens: the zoom and the field of view (<see cref="CameraZoom"/>).
    /// Not part of the light's panel or its settings: the values last for the city, not the file.
    /// Drawn with ModsLibCS1 in the panels' look (<see cref="PanelLook"/>), like the F10 panel.
    /// </summary>
    public class ZoomPanel : UIPanel
    {
        private const float PanelWidth = 380f;
        private const float ButtonRowHeight = 32f;
        private const float ButtonWidth = 90f;

        /// <summary>The slider's 0..1 is the zoom's exponent: x1 to x100 evenly by ratio.</summary>
        private static float ZoomOf(float t)
        {
            return Mathf.Pow(CameraZoom.MaxZoom, t);
        }

        private static float SliderOf(float zoom)
        {
            return Mathf.Log(Mathf.Max(1f, zoom)) / Mathf.Log(CameraZoom.MaxZoom);
        }

        /// <summary>The camera the sliders change (the game's CameraController's).</summary>
        public Func<Camera> CameraSource;

        /// <summary>Where to open, when replacing a popup that was on screen (a new look). Null = top right.</summary>
        public Vector3? InitialPosition;

        private SliderRow _zoom;
        private SliderRow _fov;
        private bool _refreshing;

        public override void Start()
        {
            base.Start();

            Builder ui = PanelLook.NewBuilder();
            float margin = ui.Theme.Margin;
            float top = ui.Theme.TitleHeight + 4f;

            size = new Vector2(PanelWidth, top + 2f * ui.RowHeight + ButtonRowHeight + 2f * margin);
            canFocus = true;
            isInteractive = true;

            ui.AddFrame(this, Localization.Get("Camera.Title"), Hide);

            UIPanel page = AddUIComponent<UIPanel>();
            page.size = new Vector2(PanelWidth - 2f * margin, height - top - margin);
            page.relativePosition = new Vector3(margin, top);

            string zoomName = Localization.Get("Camera.Zoom");
            string fovName = Localization.Get("Camera.FieldOfView");
            ui.LabelWidth = Mathf.Ceil(Mathf.Max(ui.NameWidth(zoomName), ui.NameWidth(fovName))) + 8f;
            ui.ValueWidth = Mathf.Max(ui.ReadoutWidth("x100"), ui.ReadoutWidth("75.0°  (75.0°)")) + 8f;

            _zoom = ui.AddSlider(page, 0f, zoomName, 0f, 1f, 0.001f, SliderOf(CameraZoom.Zoom),
                v => ZoomText(), v => OnChanged(false));
            _zoom.Slider.scrollWheelAmount = 0.02f;

            _fov = ui.AddSlider(page, ui.RowHeight, fovName, CameraZoom.MinFieldOfView, CameraZoom.MaxFieldOfView, 0.1f,
                FovNow(), v => FovText(), v => OnChanged(true));
            _fov.Slider.scrollWheelAmount = 1f;

            float bottom = 2f * ui.RowHeight + 4f;
            UIButton reset = ui.AddButton(page, Localization.Get("Camera.Reset"),
                new Vector2(ButtonWidth, 26f), new Vector3(page.width - ButtonWidth, bottom + 3f));
            reset.eventClick += (component, e) =>
            {
                CameraZoom.Reset(CameraSource != null ? CameraSource() : null);
                Refresh();
            };

            // Top right, below the game's info bar: out of the way of the city.
            relativePosition = InitialPosition ?? new Vector3(GetUIView().fixedWidth - PanelWidth - 40f, 120f);
            Builder.KeepOnScreen(this);

            eventVisibilityChanged += (component, visible) =>
            {
                // The zoom only while the popup is open: closed, the game's own view; opened
                // again, what was set.
                Camera camera = CameraSource != null ? CameraSource() : null;
                if (visible)
                {
                    CameraZoom.Resume(camera);
                    Refresh();
                }
                else
                {
                    CameraZoom.LogSettings();
                    CameraZoom.Suspend(camera);
                }
            };

            Refresh();
        }

        private static float FovNow()
        {
            return float.IsNaN(CameraZoom.PositionFov)
                ? CameraZoom.MinFieldOfView
                : Mathf.Clamp(CameraZoom.PositionFov, CameraZoom.MinFieldOfView, CameraZoom.MaxFieldOfView);
        }

        /// <param name="fieldOfView">The field of view's slider moved (not the zoom's): with "Realistic camera" off, that
        /// turns it on (<see cref="CameraZoom.Set"/>); the zoom's alone keeps the game's own field of view.</param>
        private void OnChanged(bool fieldOfView)
        {
            if (_refreshing)
                return;

            CameraZoom.Set(CameraSource != null ? CameraSource() : null, ZoomOf(_zoom.Slider.value), _fov.Slider.value, fieldOfView);

            // Both readouts: the drawn field of view follows the zoom.
            _zoom.SetValue(_zoom.Slider.value);
            _fov.SetValue(_fov.Slider.value);
        }

        /// <summary>The sliders from <see cref="CameraZoom"/> (opened, reset).</summary>
        public void Refresh()
        {
            if (_zoom == null)
                return;

            _refreshing = true;
            try
            {
                _zoom.SetValue(SliderOf(CameraZoom.Zoom));
                if (!float.IsNaN(CameraZoom.PositionFov))
                    _fov.SetValue(FovNow());
                else
                    _fov.SetValue(_fov.Slider.value);
            }
            finally
            {
                _refreshing = false;
            }
        }

        private static string ZoomText()
        {
            return "x" + CameraZoom.Zoom.ToString(CameraZoom.Zoom < 10f ? "0.0" : "0");
        }

        private static string FovText()
        {
            return float.IsNaN(CameraZoom.PositionFov)
                ? "-"
                : CameraZoom.PositionFov.ToString("0.#") + "°  (" + CameraZoom.DrawnFov.ToString(CameraZoom.DrawnFov < 10f ? "0.0#" : "0.#") + "°)";
        }
    }
}
