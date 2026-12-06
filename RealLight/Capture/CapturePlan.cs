using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace RealLight.Capture
{
    /// <summary>A key as ReShade.ini writes one: "keycode,ctrl,shift,alt", the keycode a Windows virtual-key code. PURE.</summary>
    public struct ReShadeKey
    {
        public int Code;
        public bool Control;
        public bool Shift;
        public bool Alt;

        public bool IsSet
        {
            get { return Code > 0 && Code < 256; }
        }

        /// <summary>"220,0,0,0" -> \ alone; anything unreadable -> not set.</summary>
        public static ReShadeKey Parse(string value)
        {
            ReShadeKey key = new ReShadeKey();
            if (string.IsNullOrEmpty(value))
                return key;

            string[] parts = value.Split(',');
            int n;
            if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                return key;

            key.Code = n;
            key.Control = parts.Length > 1 && parts[1].Trim() == "1";
            key.Shift = parts.Length > 2 && parts[2].Trim() == "1";
            key.Alt = parts.Length > 3 && parts[3].Trim() == "1";
            return key;
        }

        public override string ToString()
        {
            return (Control ? "Ctrl+" : "") + (Shift ? "Shift+" : "") + (Alt ? "Alt+" : "") + "VK " + Code;
        }
    }

    /// <summary>
    /// What the capture needs from ReShade.ini (next to Cities.exe): the screenshot key ([INPUT]
    /// KeyScreenshot), whether a screenshot also saves the frame BEFORE ReShade's effects
    /// ([SCREENSHOT] SaveBeforeShot) and where screenshots go ([SCREENSHOT] SavePath; unset = the
    /// game's folder, where the author's ReShade screenshots of 2026-09 are). PURE.
    /// </summary>
    public sealed class ReShadeSettings
    {
        public ReShadeKey Screenshot;
        public bool SaveBeforeShot;
        public string SavePath = "";

        public static ReShadeSettings Parse(string ini)
        {
            ReShadeSettings s = new ReShadeSettings();
            string section = "";

            foreach (string raw in (ini ?? "").Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == ';' || line[0] == '#')
                    continue;

                if (line[0] == '[' && line[line.Length - 1] == ']')
                {
                    section = line.Substring(1, line.Length - 2).Trim();
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq <= 0)
                    continue;

                string name = line.Substring(0, eq).Trim();
                string value = line.Substring(eq + 1).Trim();

                if (Is(section, "INPUT") && Is(name, "KeyScreenshot"))
                    s.Screenshot = ReShadeKey.Parse(value);
                else if (Is(section, "SCREENSHOT") && Is(name, "SaveBeforeShot"))
                    s.SaveBeforeShot = value == "1" || Is(value, "true");
                else if (Is(section, "SCREENSHOT") && Is(name, "SavePath"))
                    s.SavePath = value.Trim('"');
            }

            return s;
        }

        /// <summary>The folder ReShade saves into: SavePath against the game's folder (ReShade's base path).</summary>
        public string ScreenshotFolder(string gameFolder)
        {
            if (string.IsNullOrEmpty(SavePath))
                return gameFolder;

            return Path.GetFullPath(Path.IsPathRooted(SavePath) ? SavePath : Path.Combine(gameFolder, SavePath));
        }

        private static bool Is(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// The game's sun against its clock (IL 2026-10-24). SimulationManager.Update: m_TimeOfDay =
    /// Lagrange4(hour; 0, SUNRISE_HOUR, SUNSET_HOUR, 24 -> 0, 6, 18, 24). DayNightProperties.UpdateSun:
    /// the sun Light's rotation = Euler(0, m_Longitude, m_Latitude) x Euler(15 m_TimeOfDay - 90, 0, 0)
    /// and sunDir = -forward, so the sun's height is asin(sin(15 t - 90) cos(latitude)): 0 at t 6
    /// and 18 (the clock's 5:00 and 20:00), the highest (90 - |latitude|) at t 12. PURE.
    /// </summary>
    public static class GameSun
    {
        private const double Deg = Math.PI / 180.0;

        /// <summary>DayNightProperties.m_TimeOfDay for a clock hour (SimulationManager.Lagrange4 through the four points).</summary>
        public static double TimeOfDay(double hour, double sunrise, double sunset)
        {
            return Lagrange4(hour, 0.0, sunrise, sunset, 24.0, 0.0, 6.0, 18.0, 24.0);
        }

        /// <summary>The sun's height in degrees at a time of day.</summary>
        public static double Height(double timeOfDay, double latitude)
        {
            double s = Math.Sin((15.0 * timeOfDay - 90.0) * Deg) * Math.Cos(latitude * Deg);
            return Math.Asin(Math.Max(-1.0, Math.Min(1.0, s))) / Deg;
        }

        /// <summary>The clock hour of a time of day (TimeOfDay rises through the whole day: bisection).</summary>
        public static double HourOf(double timeOfDay, double sunrise, double sunset)
        {
            double lo = 0.0, hi = 24.0;
            for (int i = 0; i < 60; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (TimeOfDay(mid, sunrise, sunset) < timeOfDay)
                    lo = mid;
                else
                    hi = mid;
            }

            return 0.5 * (lo + hi);
        }

        /// <summary>The clock hour of noon (time of day 12), when the sun is highest.</summary>
        public static double Noon(double sunrise, double sunset)
        {
            return HourOf(12.0, sunrise, sunset);
        }

        /// <summary>
        /// The clock hour the sun stands at <paramref name="height"/> degrees, rising (the
        /// morning) or setting; NaN if it never does (higher than noon's, or lower than midnight's).
        /// </summary>
        public static double HourAt(double height, bool rising, double sunrise, double sunset, double latitude)
        {
            double c = Math.Cos(latitude * Deg);
            if (c <= 0.0)
                return double.NaN;

            double s = Math.Sin(height * Deg) / c;
            if (s < -1.0 || s > 1.0)
                return double.NaN;

            double a = Math.Asin(s) / Deg;
            return HourOf(((rising ? a : 180.0 - a) + 90.0) / 15.0, sunrise, sunset);
        }

        /// <summary>The game's SimulationManager.Lagrange4: the cubic through four points.</summary>
        public static double Lagrange4(double x, double x1, double x2, double x3, double x4, double y1, double y2, double y3, double y4)
        {
            return y1 * (x - x2) * (x - x3) * (x - x4) / ((x1 - x2) * (x1 - x3) * (x1 - x4))
                 + y2 * (x - x1) * (x - x3) * (x - x4) / ((x2 - x1) * (x2 - x3) * (x2 - x4))
                 + y3 * (x - x1) * (x - x2) * (x - x4) / ((x3 - x1) * (x3 - x2) * (x3 - x4))
                 + y4 * (x - x1) * (x - x2) * (x - x3) / ((x4 - x1) * (x4 - x2) * (x4 - x3));
        }
    }

    /// <summary>One stop of the capture: the sun at a height, rising or setting, or noon. PURE.</summary>
    public struct CapturePoint
    {
        public string Label;
        public double Height;   // degrees; NaN at noon (the day's highest, whatever it is here)
        public bool Rising;
        public bool Noon;
    }

    /// <summary>Where the capture stops and how its files are named. PURE.</summary>
    public static class CapturePlan
    {
        /// <summary>
        /// The sun's heights, visited rising and setting:
        /// dense where the light changes fastest, from the twilight (-8, where the author's night
        /// starts) to 17 (where the light's changes end), and 25 (everything back to the game's).
        /// </summary>
        public static readonly double[] Heights = { -8, -5, -3, -1.5, 0, 1, 2, 3, 4.5, 6, 8, 10, 13, 17, 25 };

        /// <summary>Two shots a stop, a second apart: what DLSS 5 changes between two frames of a still scene.</summary>
        public static readonly string[] Shots = { "a", "b" };

        /// <summary>The stops in the day's order: the heights rising, noon, the heights setting.</summary>
        public static CapturePoint[] Points()
        {
            List<CapturePoint> points = new List<CapturePoint>();
            for (int i = 0; i < Heights.Length; i++)
                points.Add(new CapturePoint { Label = HeightLabel(Heights[i], true), Height = Heights[i], Rising = true });

            points.Add(new CapturePoint { Label = "noon", Height = double.NaN, Noon = true });

            for (int i = Heights.Length - 1; i >= 0; i--)
                points.Add(new CapturePoint { Label = HeightLabel(Heights[i], false), Height = Heights[i], Rising = false });

            return points.ToArray();
        }

        /// <summary>-1.5 rising -> "am-01.5", 4.5 setting -> "pm+04.5".</summary>
        public static string HeightLabel(double height, bool rising)
        {
            return (rising ? "am" : "pm") + (height < 0 ? "-" : "+") + Math.Abs(height).ToString("00.0", CultureInfo.InvariantCulture);
        }

        /// <summary>6.5 -> "0630".</summary>
        public static string Label(double hour)
        {
            int minutes = (int)Math.Round(hour * 60.0) % (24 * 60);
            return (minutes / 60).ToString("00", CultureInfo.InvariantCulture) + (minutes % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// ReShade names the two files of one press by its FileNaming plus "Before" / "After"
        /// ("Overlay" for SaveOverlayShot): "before", "overlay", else "after".
        /// </summary>
        public static string Kind(string fileName)
        {
            string name = Path.GetFileNameWithoutExtension(fileName) ?? "";
            if (name.IndexOf("Before", StringComparison.OrdinalIgnoreCase) >= 0)
                return "before";
            if (name.IndexOf("Overlay", StringComparison.OrdinalIgnoreCase) >= 0)
                return "overlay";
            return "after";
        }

        /// <summary>The formats ReShade writes (FileFormat: BMP, PNG, JPEG).</summary>
        public static bool IsImage(string fileName)
        {
            string ext = (Path.GetExtension(fileName) ?? "").ToLowerInvariant();
            return ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp";
        }
    }

    /// <summary>
    /// A capture's camera, written into its capture.tsv so a later capture can stand at the same
    /// view (the plan's step 4 replays step 0's): CameraController's TARGET state (the free camera
    /// draws it as it is; IL 2026-10-24: UpdateCurrentPosition eases the current state onto it, and
    /// outside the free camera tilts it by the distance), the zoom popup's field of view and zoom,
    /// and where the camera stood, to check a replay against. PURE.
    /// </summary>
    public struct CaptureView
    {
        public const string Prefix = "# view";

        public Vector3 Target;      // m_targetPosition (the point looked at)
        public Vector2 Angle;       // m_targetAngle (degrees: x round the compass, y the tilt)
        public float Size;          // m_targetSize (the distance)
        public float FieldOfView;   // the one the game positions with (the zoom popup's); NaN = not written
        public float Zoom;          // the zoom popup's magnification, 1 = none
        public Vector3 Camera;      // transform.position; NaN = not written
        public Vector3 Rotation;    // transform.eulerAngles

        public string Format()
        {
            return Prefix + "\ttarget " + F(Target.x) + " " + F(Target.y) + " " + F(Target.z) +
                   "\tangle " + F(Angle.x) + " " + F(Angle.y) + "\tsize " + F(Size) +
                   "\tfov " + F(FieldOfView) + "\tzoom " + F(Zoom) +
                   "\tcamera " + F(Camera.x) + " " + F(Camera.y) + " " + F(Camera.z) +
                   "\trotation " + F(Rotation.x) + " " + F(Rotation.y) + " " + F(Rotation.z);
        }

        /// <summary>A "# view" line back; the target, angle and size are needed, the rest may be missing.</summary>
        public static bool TryParse(string line, out CaptureView view)
        {
            view = new CaptureView
            {
                FieldOfView = float.NaN,
                Zoom = 1f,
                Camera = new Vector3(float.NaN, float.NaN, float.NaN),
                Rotation = new Vector3(float.NaN, float.NaN, float.NaN)
            };
            if (line == null || !line.StartsWith(Prefix + "\t", StringComparison.Ordinal))
                return false;

            bool target = false, angle = false, size = false;
            string[] parts = line.Split('\t');
            for (int p = 1; p < parts.Length; p++)
            {
                string[] words = parts[p].Trim().Split(' ');
                float[] v = new float[words.Length - 1];
                bool ok = true;
                for (int i = 1; i < words.Length; i++)
                    ok &= float.TryParse(words[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i - 1]);
                if (!ok)
                    return false;

                switch (words[0])
                {
                    case "target":
                        if (v.Length != 3) return false;
                        view.Target = new Vector3(v[0], v[1], v[2]);
                        target = true;
                        break;
                    case "angle":
                        if (v.Length != 2) return false;
                        view.Angle = new Vector2(v[0], v[1]);
                        angle = true;
                        break;
                    case "size":
                        if (v.Length != 1) return false;
                        view.Size = v[0];
                        size = true;
                        break;
                    case "fov":
                        if (v.Length == 1) view.FieldOfView = v[0];
                        break;
                    case "zoom":
                        if (v.Length == 1) view.Zoom = v[0];
                        break;
                    case "camera":
                        if (v.Length == 3) view.Camera = new Vector3(v[0], v[1], v[2]);
                        break;
                    case "rotation":
                        if (v.Length == 3) view.Rotation = new Vector3(v[0], v[1], v[2]);
                        break;
                }
            }

            return target && angle && size;
        }

        /// <summary>
        /// The same target, as the player would leave it untouched: within 0.5 m across the ground
        /// (the height is the terrain's, re-read by the game), 0.05 deg, 0.2% of the distance.
        /// </summary>
        public bool SameTarget(CaptureView other)
        {
            float dx = Target.x - other.Target.x, dz = Target.z - other.Target.z;
            return dx * dx + dz * dz < 0.25f
                && Mathf.Abs(Mathf.DeltaAngle(Angle.x, other.Angle.x)) < 0.05f
                && Mathf.Abs(Angle.y - other.Angle.y) < 0.05f
                && Mathf.Abs(Size - other.Size) <= 0.002f * Mathf.Max(1f, Mathf.Abs(other.Size));
        }

        /// <summary>The first view in <paramref name="views"/> with the same target, or -1.</summary>
        public static int IndexOf(IList<CaptureView> views, CaptureView view)
        {
            for (int i = 0; i < views.Count; i++)
                if (views[i].SameTarget(view))
                    return i;
            return -1;
        }

        /// <summary>
        /// The view to go to next, cycling newest to oldest: the one after <paramref name="at"/>
        /// (the index of the view the camera still stands at), else the newest (0).
        /// </summary>
        public static int Next(int count, int at)
        {
            return count <= 0 ? -1 : at < 0 ? 0 : (at + 1) % count;
        }

        /// <summary>The largest difference of two cameras' euler angles, in degrees.</summary>
        public static float AngleBetween(Vector3 a, Vector3 b)
        {
            return Mathf.Max(Mathf.Abs(Mathf.DeltaAngle(a.x, b.x)), Mathf.Max(Mathf.Abs(Mathf.DeltaAngle(a.y, b.y)), Mathf.Abs(Mathf.DeltaAngle(a.z, b.z))));
        }

        private static string F(float v)
        {
            return v.ToString("R", CultureInfo.InvariantCulture);
        }
    }
}
