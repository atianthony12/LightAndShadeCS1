using System;
using System.Collections;
using System.IO;
using ColossalFramework;
using ColossalFramework.IO;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// The translations against the game's shaders in the player's own city: Ctrl+Shift+F9 pauses the
    /// simulation, and for each part shoots the game's, the port's with the channel and relief off, then
    /// the game's again. The port must differ from the game no more than two shots of the game do.
    /// The numbers go to the log, the pictures to "RealLight port check" next to it. Nothing is saved.
    /// </summary>
    public sealed class PortCheck : MonoBehaviour
    {
        private const float Settle = 4f;

        /// <summary>A code difference this large on a pixel is a real one, not the TAA's noise.</summary>
        private const int LargeDifference = 50;

        /// <summary>Mean codes two shots of the game may differ for a comparison to mean anything.</summary>
        private const double MostGameDifference = 5.0;

        private PortedMaterials _materials;
        private bool _running;

        public void Bind(PortedMaterials materials)
        {
            _materials = materials;
        }

        private void Update()
        {
            if (_running || _materials == null || !Input.GetKeyDown(KeyCode.F9))
                return;
            bool control = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (control && shift)
                StartCoroutine(Run());
        }

        private IEnumerator Run()
        {
            _running = true;
            bool paused = Singleton<SimulationManager>.instance.SimulationPaused;
            Singleton<SimulationManager>.instance.SimulationPaused = true;
            string stamp = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
            string folder = Path.Combine(Path.Combine(DataLocation.localApplicationData, "RealLight port check"), stamp);
            Directory.CreateDirectory(folder);
            Log.Msg("port check: starting, the simulation paused; pictures in " + folder);

            _materials.BeginCheck();
            yield return new WaitForSeconds(Settle);
            foreach (PortedMaterials.Part part in Enum.GetValues(typeof(PortedMaterials.Part)))
            {
                Texture2D first = null, port = null, again = null;
                yield return Shot(t => first = t);
                int moved = _materials.CheckPart(part, true);
                yield return new WaitForSeconds(Settle);
                yield return Shot(t => port = t);
                _materials.CheckPart(part, false);
                yield return new WaitForSeconds(Settle);
                yield return Shot(t => again = t);

                double meanPort, largePort, meanGame, largeGame;
                Compare(first, port, out meanPort, out largePort);
                Compare(first, again, out meanGame, out largeGame);
                bool passed = meanPort <= meanGame * 1.5 + 0.5 && largePort <= largeGame * 1.5 + 0.0005;
                // The game against itself is the yardstick: if that moved, nothing can be told apart.
                bool still = meanGame <= MostGameDifference;
                Log.Msg("port check: " + part + ": " + moved + " materials | game against port " + meanPort.ToString("F2") + " codes, over " + LargeDifference + ": " +
                        (largePort * 100).ToString("F2") + "% | game against game " + meanGame.ToString("F2") + " codes, " + (largeGame * 100).ToString("F2") +
                        "% | " + (moved == 0 ? "NOTHING MOVED" : !still ? "UNSURE: the picture itself moved (camera, clouds), run it again" : passed ? "PASS" : "DIFFERS"));
                File.WriteAllBytes(Path.Combine(folder, part + " game.png"), first.EncodeToPNG());
                File.WriteAllBytes(Path.Combine(folder, part + " port.png"), port.EncodeToPNG());
                Destroy(first);
                Destroy(port);
                Destroy(again);
            }

            _materials.EndCheck();
            Singleton<SimulationManager>.instance.SimulationPaused = paused;
            Log.Msg("port check: done");
            _running = false;
        }

        private static IEnumerator Shot(Action<Texture2D> done)
        {
            yield return new WaitForEndOfFrame();
            var shot = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            shot.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0, false);
            shot.Apply(false);
            done(shot);
        }

        private static void Compare(Texture2D a, Texture2D b, out double mean, out double large)
        {
            Color32[] x = a.GetPixels32(), y = b.GetPixels32();
            long sum = 0, count = 0;
            for (int i = 0; i < x.Length; i++)
            {
                int d = Math.Abs(x[i].r - y[i].r) + Math.Abs(x[i].g - y[i].g) + Math.Abs(x[i].b - y[i].b);
                sum += d;
                if (d > LargeDifference * 3)
                    count++;
            }
            mean = sum / (3.0 * x.Length);
            large = count / (double)x.Length;
        }
    }
}
