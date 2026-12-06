using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using ColossalFramework.UI;
using RealLight.Lighting;
using RealLight.Zoom;
using UnityEngine;

namespace RealLight.Capture
{
    /// <summary>
    /// One per loaded city, on its own GameObject (the light knows nothing of it): Ctrl+F10 takes
    /// the DLSS 5 comparison set -- at every stop of <see cref="CapturePlan.Points"/> (the sun's
    /// heights rising and setting, and noon), the same frame without and with ReShade's effects
    /// (the DLSS 5 Feeder among them), twice. Into "RealLight capture\&lt;date time&gt;" next to
    /// LightAndShade.log, one folder a press, the camera's view written in its capture.tsv. Ctrl+F10
    /// again stops it. Ctrl+Shift+F10 puts the camera at an earlier capture's view (newest first,
    /// again for the next), so the next capture replays it.
    /// </summary>
    /// <remarks>
    /// ReShade's own screenshot key ([INPUT] KeyScreenshot, read from ReShade.ini) is pressed for it
    /// with keybd_event: ReShade reads the key from the game window's messages, as it reads the
    /// author's. With [SCREENSHOT] SaveBeforeShot=1 one press writes the back buffer before
    /// ReShade's effects ("Before") and after them, both of ONE frame: the Feeder copies the neural
    /// rendering's output back into the back buffer while ReShade renders its DLSS5_Feed technique,
    /// ahead of the screenshot's read (Feeder 1.19.0 source, FeedFrame11 / OnRenderTechnique). The
    /// DLSS 5 add-on's own before/after screenshot (F5) has no final-frame comparison on the route
    /// the Feeder uses (its strings: "the Direct3D 11 foreign/off route has no final-presentation
    /// comparison"; ReShade.log 2026-10-21: "DX11Source=auto resolved to the foreign route").
    ///
    /// While it runs: the simulation paused; the game's free camera (CameraController.m_freeCamera:
    /// UpdateFreeCamera hides the UI, notifications, district and road names, borders and markers,
    /// and draws the 3D view full screen -- IL 2026-10-21); the clock through ICities'
    /// IThreading.simulationDayTimeHour (it writes m_dayTimeOffsetFrames; SimulationManager.Update
    /// turns that into m_currentDayTimeHour and DayNightProperties.m_TimeOfDay every frame, paused
    /// or not). The three are given back after, the hour too. A key goes only to the game's own
    /// window: if another one comes to the front, or a dialog opens, the capture stops.
    ///
    /// The stops' clock hours come from the game's sun (<see cref="GameSun"/>: the clock's sunrise
    /// and sunset hours and the map's latitude, read live), then the drawn sun is read back and
    /// the hour corrected if a mod moved it. A height the sun never reaches here is skipped.
    /// </remarks>
    public class LookCapture : MonoBehaviour
    {
        private const KeyCode Key = KeyCode.F10;   // with Ctrl: F10 is the panel's, Shift+F10 the light's on/off
        private const float Settle = 5f;           // after a new hour: the light, DLSS 5's history and its exposure governor
        private const float Between = 1f;          // between the two shots of an hour
        private const float ShotTimeout = 20f;     // a 4K PNG pair takes ReShade about a second
        private const double SunTolerance = 0.02;  // degrees between the asked height and the drawn one

        private bool _keyWasDown;
        private bool _viewKeyWasDown;
        private bool _running;
        private bool _stop;
        private string _stopReason;

        private bool _taken;
        private bool _pausedWas;
        private bool _freeCameraWas;
        private float _hourWas;
        private CameraController _cameraController;
        private SurfaceShot _surface;
        private bool _surfaceTried;

        private sealed class SavedView
        {
            public string Folder;
            public CaptureView View;
        }

        private SavedView _chosen;   // the view Ctrl+Shift+F10 put the camera at

        private void Update()
        {
            if (UIView.HasInputFocus())
            {
                _keyWasDown = false;
                _viewKeyWasDown = false;
                return;
            }

            bool control = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            bool down = Input.GetKey(Key) && control && !shift && !alt;
            bool viewDown = Input.GetKey(Key) && control && shift && !alt;

            if (down && !_keyWasDown)
            {
                if (_running)
                    Stop("Ctrl+F10");
                else if (!UIView.HasModalInput())
                    StartCoroutine(Run());
            }

            if (viewDown && !_viewKeyWasDown && !_running && !UIView.HasModalInput())
                GoToNextView();

            _keyWasDown = down;
            _viewKeyWasDown = viewDown;
        }

        private IEnumerator Run()
        {
            _running = true;
            _stop = false;
            _stopReason = null;

            string gameFolder, screenshots, folder;
            ReShadeSettings reshade;
            if (!Prepare(out gameFolder, out reshade, out screenshots, out folder))
            {
                _running = false;
                yield break;
            }

            // ReShade wants the key alone (ForceShortcutModifiers): the author's Ctrl first.
            float until = Time.realtimeSinceStartup + 10f;
            while (ModifierHeld() && Time.realtimeSinceStartup < until)
                yield return null;

            string plan;
            List<Visit> visits = Visits(out plan);
            float minutes = visits.Count * (0.3f + Settle + CapturePlan.Shots.Length * 1.5f + (CapturePlan.Shots.Length - 1) * Between) / 60f;
            Log.Msg("capture: " + visits.Count + " stops x " + CapturePlan.Shots.Length + " shots into '" + folder + "' (" + plan +
                    "; ReShade's key " + reshade.Screenshot + ", screenshots in '" + screenshots + "'), about " +
                    minutes.ToString("F0", CultureInfo.InvariantCulture) + " min; Ctrl+F10 stops it");

            TakeOver();
            string replays = Replay();
            yield return StartCoroutine(Wait(1.5f));
            if (replays != null)
                CheckReplay();

            StringBuilder manifest = new StringBuilder(Header(gameFolder, screenshots, replays, plan));
            int done = 0;

            foreach (Visit visit in visits)
            {
                if (ShouldStop())
                    break;

                yield return StartCoroutine(SetHour(visit));
                yield return StartCoroutine(Wait(Settle));

                string label = visit.Point.Label;
                foreach (string shot in CapturePlan.Shots)
                {
                    if (ShouldStop())
                        break;

                    ShotResult result = new ShotResult();
                    yield return StartCoroutine(Shot(reshade, screenshots, folder, label + "-" + shot, shot == CapturePlan.Shots[0], result));
                    if (result.Error != null)
                    {
                        Stop(result.Error);
                        break;
                    }

                    manifest.Append(Row(label, visit.Hour, shot, result));
                    WriteManifest(folder, manifest);
                    done++;

                    if (shot != CapturePlan.Shots[CapturePlan.Shots.Length - 1])
                        yield return StartCoroutine(Wait(Between));
                }

                if (!_stop)
                    Log.Msg("capture: " + label + " done (sun " + SunElevation().ToString("F2", CultureInfo.InvariantCulture) + " deg at " +
                            Clock(visit.Hour) + ")");
            }

            GiveBack();

            int wanted = visits.Count * CapturePlan.Shots.Length;
            Log.Msg("capture: " + (done == wanted ? "finished" : "stopped (" + (_stopReason ?? "?") + ")") + ", " + done + " of " +
                    wanted + " pairs in '" + folder + "'");
            _running = false;
        }

        private sealed class Visit
        {
            public CapturePoint Point;
            public double Height;   // asked (noon: the day's highest here)
            public double Hour;     // the clock's, corrected by SetHour
        }

        private double _latitude;
        private double _sunrise;
        private double _sunset;

        /// <summary>The plan's stops with their clock hours here; the heights the sun never reaches left out (in the summary).</summary>
        private List<Visit> Visits(out string summary)
        {
            DayNightProperties game = DayNightProperties.instance;
            _latitude = game != null ? game.m_Latitude : 0.0;
            _sunrise = SimulationManager.SUNRISE_HOUR;
            _sunset = SimulationManager.SUNSET_HOUR;

            List<Visit> visits = new List<Visit>();
            List<string> skipped = new List<string>();
            double highest = GameSun.Height(12.0, _latitude);
            foreach (CapturePoint point in CapturePlan.Points())
            {
                double hour = point.Noon
                    ? GameSun.Noon(_sunrise, _sunset)
                    : GameSun.HourAt(point.Height, point.Rising, _sunrise, _sunset, _latitude);
                if (double.IsNaN(hour))
                    skipped.Add(point.Label);
                else
                    visits.Add(new Visit { Point = point, Height = point.Noon ? highest : point.Height, Hour = hour });
            }

            double[] h = CapturePlan.Heights;
            summary = "the sun at " + h[0].ToString(CultureInfo.InvariantCulture) + ".." + h[h.Length - 1].ToString(CultureInfo.InvariantCulture) +
                      " deg rising and setting, and noon at " + highest.ToString("F1", CultureInfo.InvariantCulture) + " deg; latitude " +
                      _latitude.ToString("F1", CultureInfo.InvariantCulture) + ", the clock's sunrise " + _sunrise.ToString(CultureInfo.InvariantCulture) +
                      " and sunset " + _sunset.ToString(CultureInfo.InvariantCulture) +
                      (skipped.Count > 0 ? "; never reached here: " + string.Join(" ", skipped.ToArray()) : "");
            return visits;
        }

        /// <summary>
        /// The clock at the stop's hour, then the drawn sun read back: off by more than
        /// <see cref="SunTolerance"/> (a mod moving the sun or the clock), the hour corrected along
        /// the game's curve, three times at most.
        /// </summary>
        private IEnumerator SetHour(Visit visit)
        {
            double hour = visit.Hour;
            for (int attempt = 0; ; attempt++)
            {
                SimulationManager.instance.m_ThreadingWrapper.simulationDayTimeHour = (float)hour;
                yield return StartCoroutine(Wait(0.3f));

                double off = SunElevation() - visit.Height;
                if (visit.Point.Noon || double.IsNaN(off) || Math.Abs(off) <= SunTolerance)
                    break;

                double slope = (ModelHeight(hour + 0.01) - ModelHeight(hour - 0.01)) / 0.02;   // degrees an hour
                if (attempt == 3 || Math.Abs(slope) < 1.0)
                {
                    Log.Warn("capture: " + visit.Point.Label + ": the sun stands at " + SunElevation().ToString("F2", CultureInfo.InvariantCulture) +
                             " deg, not " + visit.Height.ToString("F2", CultureInfo.InvariantCulture) + " (another mod moves it?); taken as it is");
                    break;
                }

                hour -= Math.Max(-0.5, Math.Min(0.5, off / slope));
            }

            visit.Hour = hour;
        }

        private double ModelHeight(double hour)
        {
            return GameSun.Height(GameSun.TimeOfDay(hour, _sunrise, _sunset), _latitude);
        }

        /// <summary>5.1583 -> "05:09:30".</summary>
        private static string Clock(double hour)
        {
            int seconds = (int)Math.Round(hour * 3600.0) % (24 * 3600);
            return (seconds / 3600).ToString("00", CultureInfo.InvariantCulture) + ":" + (seconds / 60 % 60).ToString("00", CultureInfo.InvariantCulture) +
                   ":" + (seconds % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        private static string CaptureRoot()
        {
            return Path.Combine(Path.GetDirectoryName(Log.Path), "RealLight capture");
        }

        /// <summary>Ctrl+Shift+F10: the camera at an earlier capture's view, newest first; again for the next.</summary>
        private void GoToNextView()
        {
            try
            {
                if (_cameraController == null)
                    _cameraController = FindObjectOfType<CameraController>();
                if (_cameraController == null)
                {
                    Log.Warn("capture: no CameraController; no view to go to");
                    return;
                }

                List<SavedView> saved = SavedViews();
                if (saved.Count == 0)
                {
                    Log.Msg("capture: no capture has its view written yet (captures from 2026-10-24 on write it); the camera stays");
                    return;
                }

                List<CaptureView> views = saved.ConvertAll(s => s.View);
                int at = _chosen != null && CurrentView().SameTarget(_chosen.View) ? CaptureView.IndexOf(views, _chosen.View) : -1;
                int next = CaptureView.Next(views.Count, at);
                _chosen = saved[next];
                Apply(_chosen.View);
                Log.Msg("capture: the camera at the view of '" + _chosen.Folder + "' (" + (next + 1) + " of " + views.Count +
                        "; Ctrl+Shift+F10 for the next, Ctrl+F10 captures it)");
            }
            catch (Exception e)
            {
                Log.Warn("capture: the view could not be put back: " + e.GetType().Name + ": " + e.Message);
            }
        }

        /// <summary>Every capture folder's view, newest first, each view once (a plain twin shares its Lush capture's).</summary>
        private static List<SavedView> SavedViews()
        {
            List<SavedView> saved = new List<SavedView>();
            string root = CaptureRoot();
            if (!Directory.Exists(root))
                return saved;

            string[] folders = Directory.GetDirectories(root);
            Array.Sort(folders, StringComparer.Ordinal);
            Array.Reverse(folders);

            List<CaptureView> seen = new List<CaptureView>();
            foreach (string dir in folders)
            {
                CaptureView view;
                if (!ReadView(Path.Combine(dir, "capture.tsv"), out view) || CaptureView.IndexOf(seen, view) >= 0)
                    continue;

                seen.Add(view);
                saved.Add(new SavedView { Folder = Path.GetFileName(dir), View = view });
            }

            return saved;
        }

        /// <summary>The "# view" line of a capture.tsv's header, if it has one.</summary>
        private static bool ReadView(string file, out CaptureView view)
        {
            view = new CaptureView();
            if (!File.Exists(file))
                return false;

            try
            {
                using (StreamReader reader = new StreamReader(file))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null && line.StartsWith("#", StringComparison.Ordinal))
                        if (CaptureView.TryParse(line, out view))
                            return true;
                }
            }
            catch (IOException)
            {
            }

            return false;
        }

        /// <summary>The camera as it stands: CameraController's target, the zoom popup's field of view and zoom, the transform.</summary>
        private CaptureView CurrentView()
        {
            CameraController c = _cameraController;
            Camera camera = c.m_camera;
            Vector3 none = new Vector3(float.NaN, float.NaN, float.NaN);
            return new CaptureView
            {
                Target = c.m_targetPosition,
                Angle = c.m_targetAngle,
                Size = c.m_targetSize,
                FieldOfView = PositionFov(camera),
                Zoom = CameraZoom.Zoom,
                Camera = camera != null ? camera.transform.position : none,
                Rotation = camera != null ? camera.transform.eulerAngles : none
            };
        }

        /// <summary>The field of view the game positions the camera with (the zoom popup's, else the camera's own).</summary>
        private static float PositionFov(Camera camera)
        {
            float fov = CameraZoom.PositionFov;
            return float.IsNaN(fov) && camera != null ? camera.fieldOfView : fov;
        }

        private static readonly FieldInfo Velocity = typeof(CameraController).GetField("m_velocity", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo AngleVelocity = typeof(CameraController).GetField("m_angleVelocity", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ZoomVelocity = typeof(CameraController).GetField("m_zoomVelocity", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>
        /// CameraController's target at the view and its current state with it (no easing), no
        /// instance followed, the camera's inertia stopped; the zoom popup's field of view and zoom
        /// as written (the field of view is a saved setting: said in the log).
        /// </summary>
        private void Apply(CaptureView view)
        {
            CameraController c = _cameraController;
            Camera camera = c.m_camera;
            if (camera != null && !float.IsNaN(view.FieldOfView) &&
                (Mathf.Abs(PositionFov(camera) - view.FieldOfView) > 0.05f || Mathf.Abs(CameraZoom.Zoom - view.Zoom) > 0.01f))
            {
                Log.Msg("capture: the camera's field of view " + view.FieldOfView.ToString("F1", CultureInfo.InvariantCulture) + " deg and zoom x" +
                        view.Zoom.ToString("F2", CultureInfo.InvariantCulture) + " as the view's (were " +
                        PositionFov(camera).ToString("F1", CultureInfo.InvariantCulture) + " and x" + CameraZoom.Zoom.ToString("F2", CultureInfo.InvariantCulture) +
                        "; the field of view is saved, the zoom popup sets it back)");
                CameraZoom.Set(camera, view.Zoom, view.FieldOfView);
            }

            if (!c.GetTarget().IsEmpty)
                c.ClearTarget();

            c.m_targetPosition = c.m_currentPosition = view.Target;
            c.m_targetAngle = c.m_currentAngle = view.Angle;
            c.m_targetSize = c.m_currentSize = view.Size;

            if (Velocity != null)
                Velocity.SetValue(c, Vector3.zero);
            if (AngleVelocity != null)
                AngleVelocity.SetValue(c, Vector2.zero);
            if (ZoomVelocity != null)
                ZoomVelocity.SetValue(c, 0f);
        }

        /// <summary>
        /// At the capture's start (the free camera on, as when the view was written): the view
        /// Ctrl+Shift+F10 chose put back once more if the camera still stands at it. The folder
        /// replayed, else null.
        /// </summary>
        private string Replay()
        {
            if (_chosen == null)
                return null;

            if (!CurrentView().SameTarget(_chosen.View))
            {
                Log.Msg("capture: the camera moved since the view of '" + _chosen.Folder + "' was put back: a new view, not a replay");
                _chosen = null;
                return null;
            }

            Apply(_chosen.View);
            return _chosen.Folder;
        }

        /// <summary>The camera after the replay against where the replayed capture's stood.</summary>
        private void CheckReplay()
        {
            CaptureView now = CurrentView();
            CaptureView then = _chosen.View;
            if (float.IsNaN(then.Camera.x) || float.IsNaN(now.Camera.x))
            {
                Log.Msg("capture: replaying the view of '" + _chosen.Folder + "' (no camera position to check it against)");
                return;
            }

            float metres = Vector3.Distance(now.Camera, then.Camera);
            float degrees = CaptureView.AngleBetween(now.Rotation, then.Rotation);
            string line = "capture: replaying the view of '" + _chosen.Folder + "': the camera " + metres.ToString("F2", CultureInfo.InvariantCulture) +
                          " m and " + degrees.ToString("F3", CultureInfo.InvariantCulture) + " deg from where it stood";
            if (metres > 0.5f || degrees > 0.1f)
                Log.Warn(line + " -- not the same picture (another camera mod's own state? the terrain changed?)");
            else
                Log.Msg(line);
        }

        /// <summary>Everything a capture needs, or the reason it cannot run (logged).</summary>
        private bool Prepare(out string gameFolder, out ReShadeSettings reshade, out string screenshots, out string folder)
        {
            gameFolder = screenshots = folder = null;
            reshade = null;

            try
            {
                if (Application.platform != RuntimePlatform.WindowsPlayer)
                    return Refuse("Windows only (ReShade's key is pressed through user32)");

                gameFolder = Path.GetDirectoryName(Application.dataPath);
                string ini = Path.Combine(gameFolder, "ReShade.ini");
                if (!File.Exists(ini))
                    return Refuse("no ReShade.ini next to Cities.exe ('" + gameFolder + "')");

                reshade = ReShadeSettings.Parse(File.ReadAllText(ini));
                if (!reshade.Screenshot.IsSet)
                    return Refuse("ReShade.ini has no screenshot key ([INPUT] KeyScreenshot)");
                if (!reshade.SaveBeforeShot)
                    return Refuse("ReShade does not save the frame before its effects: set SaveBeforeShot=1 under [SCREENSHOT] in ReShade.ini (with the game closed)");

                bool feeder = Native.GetModuleHandle("dlss5-feed.addon64") != IntPtr.Zero;
                bool neural = Native.GetModuleHandle("renodx-dlss5.addon64") != IntPtr.Zero;
                Log.Msg("capture: ReShade add-ons loaded -- DLSS 5 Feeder " + (feeder ? "yes" : "NO") + ", DLSS 5 neural rendering " + (neural ? "yes" : "NO"));
                if (!feeder || !neural)
                    return Refuse("DLSS 5 is not running in this game (both add-ons are needed)");

                screenshots = reshade.ScreenshotFolder(gameFolder);
                if (!Directory.Exists(screenshots))
                    return Refuse("ReShade's screenshot folder '" + screenshots + "' does not exist");

                if (!SimulationManager.instance.m_enableDayNight)
                    return Refuse("the day and night cycle is off in the game's options: every hour would look the same");

                _cameraController = FindObjectOfType<CameraController>();
                if (_cameraController == null)
                    return Refuse("no CameraController");

                if (!GameHasFocus())
                    return Refuse("the game's window is not in front");

                if (!_surfaceTried)
                {
                    _surfaceTried = true;
                    _surface = SurfaceShot.Create();
                }
                if (_surface == null)
                    Log.Warn("capture: no surface pictures this time (RealLight/Surface is missing or unsupported); the pairs are taken as before");

                folder = Path.Combine(CaptureRoot(), DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture));
                Directory.CreateDirectory(folder);
                return true;
            }
            catch (Exception e)
            {
                return Refuse(e.GetType().Name + ": " + e.Message);
            }
        }

        private static bool Refuse(string why)
        {
            Log.Warn("capture: not started -- " + why);
            return false;
        }

        private void Stop(string why)
        {
            if (_stop)
                return;

            _stop = true;
            _stopReason = why;
            Log.Msg("capture: stopping -- " + why);
        }

        private bool ShouldStop()
        {
            if (!_stop)
            {
                if (UIView.HasModalInput())
                    Stop("a dialog opened");
                else if (!GameHasFocus())
                    Stop("another window came to the front (no key goes anywhere but the game)");
                else if (_cameraController == null)
                    Stop("the camera is gone");
            }

            return _stop;
        }

        /// <summary>The simulation paused, the free camera on, the hour remembered.</summary>
        private void TakeOver()
        {
            SimulationManager sim = SimulationManager.instance;
            _pausedWas = sim.SimulationPaused;
            _hourWas = sim.m_ThreadingWrapper.simulationDayTimeHour;
            _freeCameraWas = _cameraController.m_freeCamera;

            sim.SimulationPaused = true;
            _cameraController.m_freeCamera = true;
            _taken = true;

            Log.Msg("capture: simulation paused (was " + (_pausedWas ? "paused" : "running") + "), free camera on (was " +
                    (_freeCameraWas ? "on" : "off") + "), the hour was " + _hourWas.ToString("F2", CultureInfo.InvariantCulture));
        }

        private void GiveBack()
        {
            if (!_taken)
                return;

            _taken = false;
            try
            {
                SimulationManager sim = SimulationManager.instance;
                sim.m_ThreadingWrapper.simulationDayTimeHour = _hourWas;
                sim.SimulationPaused = _pausedWas;
                if (_cameraController != null)
                    _cameraController.m_freeCamera = _freeCameraWas;

                Log.Msg("capture: the hour (" + _hourWas.ToString("F2", CultureInfo.InvariantCulture) + "), the pause and the camera given back");
            }
            catch (Exception e)
            {
                Log.Warn("capture: giving back failed: " + e.Message);
            }
        }

        private sealed class ShotResult
        {
            public string Error;
            public string Before;
            public string After;
            public float DrawnHour;
            public double Sun;
            public float TimeOfDay;
            public Vector3 SunDir;
            public string Surface;
        }

        /// <summary>
        /// One press of ReShade's key; its files moved into the capture's folder as name-before /
        /// name-after. With <paramref name="surface"/>, first the surfaces of the same (paused) scene
        /// as name-surface (a failure there is logged, never stops the capture).
        /// </summary>
        private IEnumerator Shot(ReShadeSettings reshade, string screenshots, string folder, string name, bool surface, ShotResult result)
        {
            result.DrawnHour = SimulationManager.instance.m_currentDayTimeHour;
            result.Sun = SunElevation();
            result.TimeOfDay = DayNightProperties.instance != null ? DayNightProperties.instance.m_TimeOfDay : float.NaN;
            result.SunDir = DayNightProperties.instance != null ? DayNightProperties.instance.sunDir : Vector3.zero;

            Camera camera = _cameraController != null ? _cameraController.m_camera : null;
            if (surface && _surface != null && camera != null)
            {
                string target = name + "-surface.png";
                string surfaceError = null;
                yield return StartCoroutine(_surface.Take(camera, Path.Combine(folder, target), e => surfaceError = e));
                if (surfaceError == null)
                    result.Surface = target;
                else
                    Log.Warn("capture: " + target + " not written: " + surfaceError);
            }

            HashSet<string> old = Images(screenshots);
            yield return StartCoroutine(Press(reshade.Screenshot));

            Dictionary<string, long> sizes = new Dictionary<string, long>();
            List<string> fresh = new List<string>();
            float until = Time.realtimeSinceStartup + ShotTimeout;
            bool written = false;

            while (!written && Time.realtimeSinceStartup < until)
            {
                yield return StartCoroutine(Wait(0.25f));

                fresh.Clear();
                foreach (string f in Images(screenshots))
                    if (!old.Contains(f))
                        fresh.Add(f);

                written = fresh.Count >= 2 && Written(fresh, sizes);
            }

            if (!written)
            {
                result.Error = "ReShade wrote " + fresh.Count + " file(s) in " + ShotTimeout.ToString("F0", CultureInfo.InvariantCulture) +
                               " s, not the two of a press (the frame before its effects and after; are ReShade's effects on? Ctrl+F12)";
                yield break;
            }

            try
            {
                foreach (string f in fresh)
                {
                    string kind = CapturePlan.Kind(f);
                    string target = name + "-" + kind + Path.GetExtension(f).ToLowerInvariant();
                    File.Move(f, Path.Combine(folder, target));

                    if (kind == "before")
                        result.Before = target;
                    else if (kind == "after")
                        result.After = target;
                }
            }
            catch (Exception e)
            {
                result.Error = "moving ReShade's files failed: " + e.Message;
                yield break;
            }

            if (result.Before == null || result.After == null)
                result.Error = "ReShade's files were not one before and one after (" + string.Join(", ", fresh.ToArray()) + ")";
        }

        private static HashSet<string> Images(string folder)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in Directory.GetFiles(folder))
                if (CapturePlan.IsImage(f))
                    set.Add(f);
            return set;
        }

        /// <summary>Every file the same size as at the last look, and no longer open (ReShade writes on a thread).</summary>
        private static bool Written(List<string> files, Dictionary<string, long> sizes)
        {
            bool all = true;
            foreach (string f in files)
            {
                long size;
                try
                {
                    size = new FileInfo(f).Length;
                }
                catch (Exception)
                {
                    return false;
                }

                long last;
                if (size == 0 || !sizes.TryGetValue(f, out last) || last != size)
                    all = false;
                sizes[f] = size;
            }

            if (!all)
                return false;

            foreach (string f in files)
            {
                try
                {
                    using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None))
                    {
                    }
                }
                catch (IOException)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Down, a few frames (ReShade reads its keys once a frame), up; the key's modifiers around it.</summary>
        private static IEnumerator Press(ReShadeKey key)
        {
            if (key.Control) Native.Key(Native.VK_CONTROL, true);
            if (key.Shift) Native.Key(Native.VK_SHIFT, true);
            if (key.Alt) Native.Key(Native.VK_MENU, true);
            Native.Key(key.Code, true);

            float until = Time.realtimeSinceStartup + 0.1f;
            for (int frames = 0; frames < 3 || Time.realtimeSinceStartup < until; frames++)
                yield return null;

            Native.Key(key.Code, false);
            if (key.Alt) Native.Key(Native.VK_MENU, false);
            if (key.Shift) Native.Key(Native.VK_SHIFT, false);
            if (key.Control) Native.Key(Native.VK_CONTROL, false);
        }

        private static IEnumerator Wait(float seconds)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < until)
                yield return null;
        }

        private static bool ModifierHeld()
        {
            return Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)
                || Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
        }

        private static bool GameHasFocus()
        {
            try
            {
                uint pid;
                Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out pid);
                return pid == Native.GetCurrentProcessId();
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static double SunElevation()
        {
            DayNightProperties game = DayNightProperties.instance;
            if (game == null)
                return double.NaN;

            return Math.Asin(Mathf.Clamp(game.sunDir.y, -1f, 1f)) * 180.0 / Math.PI;
        }

        private string Header(string gameFolder, string screenshots, string replays, string plan)
        {
            Camera camera = _cameraController != null ? _cameraController.m_camera : null;
            string view = camera == null ? "?" :
                "position " + camera.transform.position.ToString("F1") + " rotation " + camera.transform.eulerAngles.ToString("F1") +
                " fov " + camera.fieldOfView.ToString("F1", CultureInfo.InvariantCulture);
            bool light = Settings.LightEnabled != null && Settings.LightEnabled.value;
            string axes = "?";
            if (camera != null)
            {
                Vector3 forward, right, up;
                SurfaceShot.Axes(camera, out forward, out right, out up);
                axes = "forward " + V(forward) + " right " + V(right) + " up " + V(up);
            }

            return "# Light and Shade's DLSS 5 capture, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "\n" +
                   "# screen " + Screen.width + "x" + Screen.height + " | camera " + view + "\n" +
                   (_cameraController != null ? CurrentView().Format() + "\n" : "") +
                   (replays != null ? "# replays\t" + replays + "\n" : "") +
                   "# plan: " + plan + ". label = the sun's height asked, rising (am) or setting (pm), or noon; sunElevation = the drawn sun's\n" +
                   "# Light and Shade " + (light ? "on: " + (LightController.Status ?? "") : "off") + "\n" +
                   "# before = the game without ReShade's effects, after = with them (DLSS 5), the same frame; ReShade's screenshots from '" +
                   screenshots + "'\n" +
                   "# surface = world normal (rgb x 2 - 1) and log2(distance m) / 15 (alpha), 1/4 size; sky = no normal. Camera axes " + axes +
                   " (ray = forward + right (2u - 1) + up (2v - 1), v up; position = camera + ray x eye depth)\n" +
                   "label\thour\tdrawnHour\tsunElevation\ttimeOfDay\tshot\tbefore\tafter\tsunX\tsunY\tsunZ\tsurface\n";
        }

        private static string V(Vector3 v)
        {
            return v.x.ToString("F5", CultureInfo.InvariantCulture) + " " + v.y.ToString("F5", CultureInfo.InvariantCulture) + " " +
                   v.z.ToString("F5", CultureInfo.InvariantCulture);
        }

        private static string Row(string label, double hour, string shot, ShotResult r)
        {
            return label + "\t" + hour.ToString("F2", CultureInfo.InvariantCulture) + "\t" +
                   r.DrawnHour.ToString("F2", CultureInfo.InvariantCulture) + "\t" + r.Sun.ToString("F2", CultureInfo.InvariantCulture) + "\t" +
                   r.TimeOfDay.ToString("F2", CultureInfo.InvariantCulture) + "\t" + shot + "\t" + r.Before + "\t" + r.After + "\t" +
                   r.SunDir.x.ToString("F5", CultureInfo.InvariantCulture) + "\t" + r.SunDir.y.ToString("F5", CultureInfo.InvariantCulture) + "\t" +
                   r.SunDir.z.ToString("F5", CultureInfo.InvariantCulture) + "\t" + (r.Surface ?? "") + "\n";
        }

        private static void WriteManifest(string folder, StringBuilder manifest)
        {
            try
            {
                File.WriteAllText(Path.Combine(folder, "capture.tsv"), manifest.ToString());
            }
            catch (Exception e)
            {
                Log.Warn("capture: capture.tsv not written: " + e.Message);
            }
        }

        private void OnDestroy()
        {
            if (_running)
            {
                Log.Msg("capture: the city is closing; stopping");
                GiveBack();
            }

            if (_surface != null)
            {
                _surface.Destroy();
                _surface = null;
            }
        }

        private static class Native
        {
            public const int VK_SHIFT = 0x10;
            public const int VK_CONTROL = 0x11;
            public const int VK_MENU = 0x12;
            private const uint KEYEVENTF_KEYUP = 0x0002;

            [DllImport("user32.dll")]
            private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

            [DllImport("user32.dll")]
            private static extern uint MapVirtualKey(uint uCode, uint uMapType);

            [DllImport("user32.dll")]
            public static extern IntPtr GetForegroundWindow();

            [DllImport("user32.dll")]
            public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

            [DllImport("kernel32.dll")]
            public static extern uint GetCurrentProcessId();

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
            public static extern IntPtr GetModuleHandle(string moduleName);

            public static void Key(int vk, bool down)
            {
                byte scan = (byte)MapVirtualKey((uint)vk, 0);
                keybd_event((byte)vk, scan, down ? 0u : KEYEVENTF_KEYUP, UIntPtr.Zero);
            }
        }
    }
}
