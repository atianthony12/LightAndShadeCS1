using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// Render It!'s own effects stood down while Light and Shade's are drawn in their place (step 10,
    /// <see cref="Independence"/>), on the main camera, every quarter second: the Post-processing
    /// Stack v1's anti-aliasing (Light and Shade's <see cref="TemporalAA"/> draws it), ambient occlusion
    /// (the shade by pixel is the AO), bloom and colour grading (Light and Shade's picture is the grade) --
    /// the author's 'REAL Light' profile has the last three off -- and the game's own Bloom (Render
    /// It!'s "vanilla bloom" row, off there too). Given back as they were; one switched on again
    /// meanwhile (a Render It! profile applied, its info-view refresh) is theirs from then on.
    /// </summary>
    /// <remarks>
    /// Render It! (IL, 2026-10-24): ModManager.Start adds a PostProcessingBehaviour to the main camera
    /// (or takes the one there) and writes its profile's models -- profile.antialiasing /
    /// ambientOcclusion / bloom / colorGrading, each a PostProcessingModel with an enabled property --
    /// only when a profile is applied (ProfileManager.IsActiveProfileUpdated), plus the game's Bloom /
    /// ToneMapping / ColorCorrectionLut on an info-view change. Nothing of the live state is ever read
    /// back into a profile (its Save writes its own Profile objects): standing them down here changes
    /// no saved profile.
    ///
    /// ModManager.Start takes Camera.main (decompiled 2026-12-03). Under Lumina's dynamic resolution /
    /// SSAA or the Dynamic Resolution mod, Camera.main is their empty stand-in (<see cref="GameCamera"/>),
    /// so the stack lands THERE: it runs on the finished, downsampled picture, after every pass of Light and
    /// Shade's on the game's camera. The author's 'Render It Satellite' profile (grading on: post
    /// exposure 1.85, saturation 0.56, contrast 1.18; bloom and AO on) washed Light and Shade's picture out
    /// that way with Lumina on (2026-12-03, its SSAA 225%). So the stack is looked for on the game's
    /// camera first, then on Camera.main (<see cref="Holder"/>).
    /// </remarks>
    public sealed class RenderItStack
    {
        private static readonly string[] Models = { "antialiasing", "ambientOcclusion", "bloom", "colorGrading" };
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private Camera _camera;
        private Camera _holder; // the camera the stack is on: the game's, or a stand-in's (Camera.main)
        private readonly Dictionary<string, bool> _modelsWere = new Dictionary<string, bool>();
        private MonoBehaviour _bloom;
        private bool _bloomWas;
        private bool _loggedNone;

        public bool Held
        {
            get { return _camera != null; }
        }

        /// <summary>
        /// Every quarter second: its anti-aliasing stood down while Light and Shade's draws
        /// (<paramref name="antialiasing"/>), its AO, bloom and grading and the game's bloom while
        /// Light and Shade's effects are the look (<paramref name="effects"/>); a group no longer stood
        /// down is given back.
        /// </summary>
        public void Hold(Camera camera, bool antialiasing, bool effects)
        {
            if (camera == null || (!antialiasing && !effects))
            {
                GiveBack();
                return;
            }

            Camera holder = Holder(camera);
            if (camera != _camera || holder != _holder)
            {
                GiveBack();
                _camera = camera;
                _holder = holder;
            }

            var stoodDown = new List<string>();
            var back = new List<string>();
            object profile = StackProfile(holder);
            if (profile != null)
            {
                foreach (string name in Models)
                {
                    PropertyInfo enabled;
                    object model = Model(profile, name, out enabled);
                    if (model == null)
                        continue;

                    bool down = name == "antialiasing" ? antialiasing : effects;
                    bool was;
                    if (!down)
                    {
                        // Render It!'s again (chosen since): back as found.
                        if (_modelsWere.TryGetValue(name, out was))
                        {
                            _modelsWere.Remove(name);
                            if (was)
                            {
                                enabled.SetValue(model, true, null);
                                back.Add(name);
                            }
                        }

                        continue;
                    }

                    if (!(bool)enabled.GetValue(model, null))
                        continue;

                    // On: Render It!'s (as found, or switched on since) -- stood down, theirs to give back.
                    _modelsWere[name] = true;
                    enabled.SetValue(model, false, null);
                    stoodDown.Add(name);
                }
            }

            if (_bloom == null)
                _bloom = Find(camera, "Bloom");

            if (_bloom != null && effects && _bloom.enabled)
            {
                // On (as found, or switched on since): stood down, on again when given back.
                _bloomWas = true;
                _bloom.enabled = false;
                stoodDown.Add("the game's bloom");
            }
            else if (_bloom != null && !effects && _bloomWas)
            {
                _bloom.enabled = true;
                _bloomWas = false;
                back.Add("the game's bloom");
            }

            if (back.Count > 0)
                Log.Msg("Render It!: its " + string.Join(", ", back.ToArray()) + " on again (Render It!'s chosen)");

            if (stoodDown.Count > 0)
            {
                Log.Msg("Render It!: its " + string.Join(", ", stoodDown.ToArray()) + " stood down" +
                        (holder != camera && profile != null ? " (its stack is on '" + holder.name + "', Camera.main, not the game's camera '" + camera.name + "')" : "") +
                        " -- Light and Shade's own drawn in their place " +
                        "(the anti-aliasing Light and Shade's, the AO the shade by pixel, the grade Light and Shade's picture); given back with Light and Shade off");
            }
            else if (profile == null && !_loggedNone)
            {
                _loggedNone = true;
                Camera main = Camera.main;
                Log.Msg("Render It!: no post-processing stack of its on '" + camera.name + "'" +
                        (main != null && main != camera ? " nor on Camera.main '" + main.name + "'" : "") + " -- nothing of its to stand down");
            }
        }

        /// <summary>
        /// The camera Render It!'s stack is on: the game's (<paramref name="camera"/>) when it has one,
        /// else Camera.main when that is another camera with one (Lumina's or Dynamic Resolution's
        /// stand-in), else the game's.
        /// </summary>
        public static Camera Holder(Camera camera)
        {
            if (camera == null || Find(camera, "PostProcessingBehaviour") != null)
                return camera;

            Camera main = Camera.main;
            return main != null && main != camera && Find(main, "PostProcessingBehaviour") != null ? main : camera;
        }

        public void GiveBack()
        {
            if (_camera == null)
                return;

            var back = new List<string>();
            object profile = StackProfile(_holder); // null when the stand-in is gone (Lumina's resolution switched off): nothing to give back
            if (profile != null)
            {
                foreach (KeyValuePair<string, bool> was in _modelsWere)
                {
                    PropertyInfo enabled;
                    object model = Model(profile, was.Key, out enabled);
                    if (model != null && was.Value)
                    {
                        enabled.SetValue(model, true, null);
                        back.Add(was.Key);
                    }
                }
            }

            if (_bloom != null && _bloomWas)
            {
                _bloom.enabled = true;
                back.Add("the game's bloom");
            }

            _modelsWere.Clear();
            _bloom = null;
            _bloomWas = false;
            _camera = null;
            _holder = null;
            if (back.Count > 0)
                Log.Msg("Render It!: its " + string.Join(", ", back.ToArray()) + " on again");
        }

        /// <summary>Render It!'s colour grading would draw over Light and Shade's picture (it is on, and not stood down).</summary>
        public static bool GradingOn(Camera camera)
        {
            object profile = StackProfile(Holder(camera));
            if (profile == null)
                return false;
            PropertyInfo enabled;
            object model = Model(profile, "colorGrading", out enabled);
            return model != null && (bool)enabled.GetValue(model, null);
        }

        /// <summary>The enabled PostProcessingBehaviour's profile on this camera, or null.</summary>
        private static object StackProfile(Camera camera)
        {
            if (camera == null)
                return null;

            MonoBehaviour stack = Find(camera, "PostProcessingBehaviour");
            if (stack == null)
                return null;

            try
            {
                FieldInfo f = stack.GetType().GetField("profile", Instance);
                return f != null ? f.GetValue(stack) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>One of the profile's models and its enabled property, or null (another stack, another shape).</summary>
        private static object Model(object profile, string name, out PropertyInfo enabled)
        {
            enabled = null;
            try
            {
                FieldInfo f = profile.GetType().GetField(name, Instance);
                object model = f != null ? f.GetValue(profile) : null;
                if (model == null)
                    return null;
                enabled = model.GetType().GetProperty("enabled", Instance);
                return enabled != null && enabled.PropertyType == typeof(bool) && enabled.CanWrite ? model : null;
            }
            catch (Exception)
            {
                enabled = null;
                return null;
            }
        }

        private static MonoBehaviour Find(Camera camera, string typeName)
        {
            foreach (MonoBehaviour b in camera.GetComponents<MonoBehaviour>())
            {
                if (b != null && b.GetType().Name == typeName)
                    return b;
            }

            return null;
        }
    }
}
