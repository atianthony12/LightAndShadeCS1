using System;
using System.Collections.Generic;
using UnityEngine;

// What the mod's TemporalAA.cs, RenderSize.cs and FsrShaders.cs need of the rest of the mod, for the Unity editor's test project
// (tools/fsr/make-project.sh copies the real files beside this one and writes Independence's numbers from the mod's own).
namespace RealLight
{
    public static class Allocation
    {
        public static string Fail;
    }

    public static class Log
    {
        public static readonly List<string> Lines = new List<string>();
        public static void Msg(string s) { Lines.Add(s); }
        public static void Warn(string s) { Lines.Add("WARN " + s); }
        public static void Error(string s) { Lines.Add("ERROR " + s); }
        public static void Error(string s, Exception e) { Lines.Add("ERROR " + s + " " + e); }
    }

    public static class Settings
    {
        public const double TaaClearestMovingBlend = 0.85;
    }

    public static class ShaderBundle
    {
        public const string Taa = "RealLight/Taa";
        public static Shader Get(string name) { return Shader.Find(name); }
    }
}

namespace RealLight.Performance
{
    public static class StutterProbe
    {
        public enum Ev { Resize }
        public static void Note(Ev e) { }
    }
}

namespace RealLight.Lighting
{
    public sealed class ToneEffect : MonoBehaviour { }
    public sealed class LensEffect : MonoBehaviour { }
}
