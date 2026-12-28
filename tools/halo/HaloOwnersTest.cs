using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Light and Shade's halos (HaloLight) and Volumetric Weather's (HaloOverride) on the same LightSystem: both mods' REAL DLLs and the
/// game's own classes, loaded by reflection (tools/test-halo-owners.ps1). The managers are empty objects with the few fields the
/// two read. A "frame" runs both mods' own per-frame call, either one first; then who holds each halo material is read.
/// </summary>
public static class HaloOwnersTest
{
    private const BindingFlags All = (BindingFlags)62;
    private static readonly List<string> Out = new List<string>();
    private static object _lights, _render, _weather;
    private static Type _weatherType, _ourType;
    private static object _ours, _layer, _mega;
    private static Shader _game, _oursShader;
    private static Material _single, _group;
    private static bool _oursFirst, _oursOn, _weatherOn;
    private static MethodInfo _hold, _giveBack, _late, _destroy;
    private static object _weatherSetting;
    private static FieldInfo _weatherSwitch;
    private static int _checks, _wrong;

    public static void Run()
    {
        try { Go(); }
        catch (Exception e) { Out.Add("EXCEPTION " + e.ToString().Replace("\r", "").Replace("\n", " | ")); }
        File.WriteAllLines("owners-output.txt", Out.ToArray());
    }

    private static void Go()
    {
        string managed = Environment.GetEnvironmentVariable("HALO_GAME"), ls = Environment.GetEnvironmentVariable("HALO_LS"), vw = Environment.GetEnvironmentVariable("HALO_VW");
        var dirs = new[] { managed, Path.GetDirectoryName(ls), Path.GetDirectoryName(vw) };
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            foreach (string d in dirs)
            {
                string f = Path.Combine(d, new AssemblyName(e.Name).Name + ".dll");
                if (File.Exists(f))
                    return Assembly.LoadFrom(f);
            }
            return null;
        };
        Assembly game = Assembly.LoadFrom(Path.Combine(managed, "Assembly-CSharp.dll")), us = Assembly.LoadFrom(ls), them = Assembly.LoadFrom(vw);
        // First of all: neither may write into the game's own log files.
        us.GetType("RealLight.Log").GetField("_path", All).SetValue(null, Path.GetFullPath("ls.log"));
        them.GetType("VolumetricClouds.Log").GetField("_path", All).SetValue(null, Path.GetFullPath("vw.log"));
        Out.Add("versions " + us.GetName().Version + " " + them.GetName().Version);

        _game = AssetDatabase.LoadAssetAtPath<Shader>("Assets/GameHalo.shader");
        _single = new Material(_game) { name = "game single" };
        _single.EnableKeyword("MULTI_INSTANCE");
        _group = new Material(_game) { name = "game group" };

        // The game's managers.
        Type lightSystem = game.GetType("LightSystem"), renderManager = game.GetType("RenderManager"), weatherManager = game.GetType("WeatherManager");
        _lights = Alive(lightSystem);
        Set(_lights, "m_lightMaterialVolume", _single);
        Set(_lights, "m_lightMaterialVolumeGroup", _group);
        Set(_lights, "m_lightLayer", 20);
        Set(_lights, "m_lightLayerFloating", 21);
        _render = Alive(renderManager);
        foreach (FieldInfo f in renderManager.GetFields(All))
            if (f.FieldType == lightSystem)
                f.SetValue(_render, _lights);
        _layer = Layer(game.GetType("RenderGroup"), "m_groups");
        _mega = Layer(game.GetType("MegaRenderGroup"), "m_megaGroups");
        _weather = Alive(weatherManager);
        Instance(renderManager, _render);
        Instance(weatherManager, _weather);

        _ourType = us.GetType("RealLight.Lighting.HaloLight");
        _hold = _ourType.GetMethod("Hold", All, null, new[] { typeof(bool) }, null);
        _giveBack = _ourType.GetMethod("GiveBack", All);
        _weatherType = them.GetType("VolumetricClouds.Lighting.HaloOverride");
        _late = _weatherType.GetMethod("LateUpdate", All);
        _destroy = _weatherType.GetMethod("OnDestroy", All);
        PropertyInfo enabled = them.GetType("VolumetricClouds.Settings").GetProperty("HaloEnabled", All);
        // The switch by its own field, never by its property: that one would have the player's settings file saved.
        _weatherSetting = FormatterServices.GetUninitializedObject(enabled.PropertyType);
        foreach (FieldInfo f in enabled.PropertyType.GetFields(All))
            if (f.FieldType == typeof(bool) && f.Name == "_value")
                _weatherSwitch = f;
        if (_weatherSwitch == null)
            throw new Exception("no _value on " + enabled.PropertyType);
        enabled.GetSetMethod(true).Invoke(null, new[] { _weatherSetting });

        foreach (bool oursFirst in new[] { true, false })
        {
            _oursFirst = oursFirst;
            string who = oursFirst ? "ours first in the frame" : "theirs first in the frame";
            Case(who, "ls+ | vw+ | vw- | vw+ | ls- | ls+ | vw! | vw+ | ls! | ls+ | vw- | ls- | vw+ | vw! | ls+");
            Case(who, "vw+ | ls+ | area | vw- | area | vw+ | area | ls- | area | vw- | ls+ | area | ls!");
            Case(who, "both+ | area | both- | both+ | vw- | ls- | both+ | vw! | ls!");
        }

        // Any order of anything, 4000 steps.
        var random = new System.Random(12);
        string[] steps = { "ls+", "ls-", "ls!", "vw+", "vw-", "vw!", "area", "both+", "both-" };
        int before = _wrong;
        for (int i = 0; i < 4000; i++)
        {
            _oursFirst = random.Next(2) == 0;
            Step(steps[random.Next(steps.Length)], "random " + i);
        }
        Out.Add("random steps 4000 wrong " + (_wrong - before));
        Step("ls!", "the end");
        Step("vw!", "the end");
        Out.Add("checks " + _checks + " wrong " + _wrong);
    }

    private static void Case(string who, string steps)
    {
        int before = _wrong;
        foreach (string s in steps.Split('|'))
            Step(s.Trim(), who + ", " + steps + " at " + s.Trim());
        Out.Add("case " + (_wrong == before ? "ok " : "WRONG ") + who + ": " + steps);
        Step("ls!", who + " (cleared)");
        Step("vw!", who + " (cleared)");
    }

    // + on, - its switch off, ! the mod gone (a new one next time); area: the game builds an area's lamps again.
    private static object _theirs;

    private static void Step(string s, string where)
    {
        if (s == "ls+" || s == "both+")
        {
            if (_ours == null)
            {
                _ours = _ourType.GetMethod("Create", All).Invoke(null, null);
                if (_ours == null)
                    throw new Exception("no HaloLight");
                _oursShader = (Shader)_ourType.GetField("_shader", All).GetValue(_ours);
            }
            _oursOn = true;
        }
        if (s == "vw+" || s == "both+")
        {
            if (_theirs == null)
                _theirs = Activator.CreateInstance(_weatherType, true);
            _weatherOn = true;
        }
        if (s == "ls-" || s == "both-" || s == "ls!")
        {
            if (_ours != null)
                _giveBack.Invoke(_ours, null);
            _oursOn = false;
            if (s == "ls!")
                _ours = null;
        }
        if (s == "vw-" || s == "both-")
            _weatherOn = false;
        if (s == "vw!")
        {
            if (_theirs != null)
                _destroy.Invoke(_theirs, null);
            _theirs = null;
            _weatherOn = false;
        }
        if (s == "area")
        {
            Set(_layer, "m_renderMaterial", Get(_lights, "m_lightMaterialVolumeGroup"));
            Set(_mega, "m_renderMaterial", Get(_lights, "m_lightMaterialVolumeGroup"));
        }
        _weatherSwitch.SetValue(_weatherSetting, _weatherOn);
        Frame();
        // One frame may still show the one that has just let go; from the second on every halo has its owner.
        Frame();
        Look(where);
    }

    private static void Frame()
    {
        if (_oursFirst && _oursOn)
            _hold.Invoke(_ours, new object[] { true });
        if (_theirs != null)
            _late.Invoke(_theirs, null);
        if (!_oursFirst && _oursOn)
            _hold.Invoke(_ours, new object[] { true });
    }

    private static void Look(string where)
    {
        bool theirs = _theirs != null && _weatherOn;
        var held = new Dictionary<string, Material>
        {
            { "single", (Material)Get(_lights, "m_lightMaterialVolume") }, { "group", (Material)Get(_lights, "m_lightMaterialVolumeGroup") },
            { "area", (Material)Get(_layer, "m_renderMaterial") }, { "far area", (Material)Get(_mega, "m_renderMaterial") },
        };
        foreach (KeyValuePair<string, Material> h in held)
        {
            Material original = h.Key == "single" ? _single : _group;
            bool right;
            if (theirs)
                right = h.Value != null && h.Value != original && h.Value.shader.name.StartsWith("VolumetricClouds/LightHalo") && original.shader == _game;
            else
                right = h.Value == original && original.shader == (_oursOn ? _oursShader : _game);
            _checks++;
            if (right)
                continue;
            _wrong++;
            if (_wrong <= 20)
                Out.Add("wrong " + h.Key + ": '" + (h.Value != null ? h.Value.name + "' on '" + h.Value.shader.name + (h.Value.shader == _oursShader ? "' (ours)" : "'") : "none'") +
                        ", wanted " + (theirs ? "theirs" : _oursOn ? "ours" : "the game's") + " -- " + where);
        }
        // Volumetric Weather's tags ride in the velocity: only its own shader takes them off again.
        PropertyInfo tag = _weatherType.Assembly.GetType("VolumetricClouds.Lighting.HaloAdjuster").GetProperty("TagLamps", All);
        FieldInfo tagField = _weatherType.Assembly.GetType("VolumetricClouds.Lighting.HaloAdjuster").GetField("TagLamps", All);
        bool tagging = tag != null ? (bool)tag.GetValue(null, null) : tagField != null && (bool)tagField.GetValue(null);
        _checks++;
        if (tagging != theirs)
        {
            _wrong++;
            Out.Add("wrong tags " + tagging + " -- " + where);
        }
    }

    /// <summary>An empty object Unity takes for a living one (its native pointer another object's; nothing native is asked of it).</summary>
    private static object Alive(Type type)
    {
        object o = FormatterServices.GetUninitializedObject(type);
        FieldInfo ptr = typeof(UnityEngine.Object).GetField("m_CachedPtr", All);
        var real = new GameObject(type.Name);
        real.hideFlags = HideFlags.HideAndDontSave;
        ptr.SetValue(o, ptr.GetValue(real));
        FieldInfo id = typeof(UnityEngine.Object).GetField("m_InstanceID", All);
        if (id != null)
            id.SetValue(o, real.GetInstanceID());
        return o;
    }

    private static void Instance(Type manager, object value)
    {
        for (Type t = manager; t != null; t = t.BaseType)
            foreach (FieldInfo f in t.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
                if (f.FieldType == manager)
                {
                    f.SetValue(null, value);
                    return;
                }
        throw new Exception("no instance field on " + manager);
    }

    private static object Layer(Type group, string field)
    {
        Type layerType = group.GetNestedType("MeshLayer", All);
        object layer = FormatterServices.GetUninitializedObject(layerType);
        Set(layer, "m_layer", 20);
        Set(layer, "m_renderMaterial", _group);
        object g = FormatterServices.GetUninitializedObject(group);
        Set(g, "m_layers", layer);
        Array groups = Array.CreateInstance(group, 3);
        groups.SetValue(g, 1);
        Set(_render, field, groups);
        return layer;
    }

    private static FieldInfo Field(object o, string name)
    {
        for (Type t = o.GetType(); t != null; t = t.BaseType)
        {
            FieldInfo f = t.GetField(name, All | BindingFlags.DeclaredOnly);
            if (f != null)
                return f;
        }
        throw new Exception("no field " + name + " on " + o.GetType());
    }

    private static void Set(object o, string name, object value) { Field(o, name).SetValue(o, value); }
    private static object Get(object o, string name) { return Field(o, name).GetValue(o); }
}
