# Light and Shade's light bench in Unreal Engine 5.8: the Unity bench's scene (UnityProject/Assets/Bench/
# Editor/LightBench.cs, BuildScene) in grey, lit by a sun and Unreal's physical sky, path-traced, and a
# 4-degree camera on every probe -- the lighting reference the bench's numbers are held against.
#
# Run by tools/ue-bench.ps1 in the editor (-ExecutePythonScript): it builds one level per sun height,
# renders each through Movie Render Queue's path tracer into linear EXRs, writes the probe list and
# quits.
#
# Unity (x, y, z) metres -> Unreal (X, Y, Z) = (z, x, y) x 100 cm: the sun comes from +X, as from +z on
# the Unity bench.

import json
import math
import os

import unreal

SUNS = [float(s) for s in os.environ.get("RL_UE_SUNS", "10,25,51").split(",")]
SAMPLES = int(os.environ.get("RL_UE_SAMPLES", "1024"))
SIZE = int(os.environ.get("RL_UE_SIZE", "32"))
OUT = os.environ.get("RL_UE_OUT", os.path.join(unreal.Paths.project_saved_dir(), "BenchOut"))
DIR = "/Game/Bench"

WALL_ALBEDO = 0.5      # the bench's PHYSICAL buildings
GROUND_ALBEDO = 0.15   # and ground
SUN_ANGLE = float(os.environ.get("RL_UE_SUNANGLE", "0.5357"))   # the sun's full angle, degrees
AEROSOL_DEPTH = float(os.environ.get("RL_UE_AOD", "0.1335"))   # the table's at 60 km
SWATCHES = os.environ.get("RL_UE_SWATCHES", "") == "1"
# Tag, roughness (Unreal's is perceptual, GGX alpha = roughness^2, as Light and Shade's), specular (0.5 = F0 0.04).
SWATCH_KINDS = (("m", 1.0, 0.0), ("r80", 0.8, 0.5), ("r50", 0.5, 0.5), ("r30", 0.3, 0.5), ("r15", 0.15, 0.5))

eas = unreal.get_editor_subsystem(unreal.EditorActorSubsystem)
les = unreal.get_editor_subsystem(unreal.LevelEditorSubsystem)
eal = unreal.EditorAssetLibrary
tools = unreal.AssetToolsHelpers.get_asset_tools()
mel = unreal.MaterialEditingLibrary

CUBE = unreal.load_asset("/Engine/BasicShapes/Cube.Cube")
PLANE = unreal.load_asset("/Engine/BasicShapes/Plane.Plane")


def log(text):
    unreal.log("RLBENCH " + text)


def v(x, y, z):
    return unreal.Vector(x * 100.0, y * 100.0, z * 100.0)


def from_unity(p):
    """Unity metres (x, y, z) -> Unreal metres (X, Y, Z)."""
    return (p[2], p[0], p[1])


def material(name, albedo, roughness=1.0, specular=0.0):
    path = DIR + "/" + name
    if eal.does_asset_exist(path):
        eal.delete_asset(path)
    m = tools.create_asset(name, DIR, unreal.Material, unreal.MaterialFactoryNew())
    colour = mel.create_material_expression(m, unreal.MaterialExpressionConstant3Vector, -400, 0)
    colour.set_editor_property("constant", unreal.LinearColor(albedo, albedo, albedo, 1.0))
    mel.connect_material_property(colour, "", unreal.MaterialProperty.MP_BASE_COLOR)
    rough = mel.create_material_expression(m, unreal.MaterialExpressionConstant, -400, 200)
    rough.set_editor_property("r", roughness)
    mel.connect_material_property(rough, "", unreal.MaterialProperty.MP_ROUGHNESS)
    spec = mel.create_material_expression(m, unreal.MaterialExpressionConstant, -400, 300)
    spec.set_editor_property("r", specular)
    mel.connect_material_property(spec, "", unreal.MaterialProperty.MP_SPECULAR)
    mel.recompile_material(m)
    eal.save_asset(path)
    return m


def box(label, mesh, mat, centre, size, yaw=0.0):
    """A basic shape (1 m) at centre (Unreal metres), scaled to size (metres), turned by yaw."""
    actor = eas.spawn_actor_from_object(mesh, v(*centre), unreal.Rotator(roll=0.0, pitch=0.0, yaw=yaw))
    actor.set_actor_label(label)
    actor.set_actor_scale3d(unreal.Vector(*size))
    actor.static_mesh_component.set_material(0, mat)
    return actor


def scene(wall, ground, sun_height):
    probes = []
    # The ground: 3 km square, as the Unity bench's.
    box("ground", PLANE, ground, (0.0, 0.0, 0.0), (3000.0, 3000.0, 1.0))

    # The tower: eight walls 10 m from its axis, 60 m tall -- each a slab 4 m deep (a little wider
    # than the octagon's side so neighbours close at the corners) round a square core; wall k faces
    # k x 45 degrees from the sun's azimuth.
    apothem, height, slab = 10.0, 60.0, 4.0
    side = 2.0 * apothem * math.tan(math.radians(22.5)) + 0.12
    for k in range(8):
        a = math.radians(k * 45.0)
        n = (math.cos(a), math.sin(a))
        c = (n[0] * (apothem - slab / 2.0), n[1] * (apothem - slab / 2.0), height / 2.0)
        box("tower wall %d" % k, CUBE, wall, c, (slab, side, height), yaw=k * 45.0)
    box("tower core", CUBE, wall, (0.0, 0.0, height / 2.0), (12.0, 12.0, height))
    for k in range(5):
        a = math.radians(k * 45.0)
        n = (math.cos(a), math.sin(a), 0.0)
        probes.append(("wall%03d" % (k * 45), (n[0] * apothem, n[1] * apothem, height / 2.0), n))
    probes.append(("roof", (0.0, 0.0, height), (0.0, 0.0, 1.0)))
    probes.append(("ground-sun", from_unity((0.0, 0.0, 120.0)), (0.0, 0.0, 1.0)))
    probes.append(("ground-shade", from_unity((0.0, 0.0, -apothem - 4.0)), (0.0, 0.0, 1.0)))

    # The canyon, 300 m off: a 20 m street between two rows 40 m tall and 20 m deep, running across
    # the sun -- one wall faces it, the other turns its back.
    street, rows, depth, x0 = 20.0, 40.0, 20.0, 300.0
    for s in (1.0, -1.0):
        c = from_unity((x0, rows / 2.0, s * (street / 2.0 + depth / 2.0)))
        box("row %s the sun" % ("towards" if s > 0 else "away from"), CUBE, wall, c, (depth, 200.0, rows))
    probes.append(("canyon-sunward-mid", from_unity((x0, rows / 2.0, -street / 2.0)), (1.0, 0.0, 0.0)))
    probes.append(("canyon-sunward-top", from_unity((x0, rows - 4.0, -street / 2.0)), (1.0, 0.0, 0.0)))
    probes.append(("canyon-back-mid", from_unity((x0, rows / 2.0, street / 2.0)), (-1.0, 0.0, 0.0)))
    probes.append(("canyon-street", from_unity((x0, 0.0, 0.0)), (0.0, 0.0, 1.0)))

    # The points the Unity bench reads its shade by pixel at, from game-like views (LightBench.cs,
    # BuildViews): a Lambert surface's light does not depend on where it is seen from, so each gets a
    # probe camera here like the others. (Unity point, Unity normal.)
    for name, p, n in (
        ("v-away-low", (0.0, 3.0, -10.0), (0.0, 0.0, -1.0)),
        ("v-away-mid", (0.0, 30.0, -10.0), (0.0, 0.0, -1.0)),
        ("v-foot-shade", (0.0, 0.0, -11.5), (0.0, 1.0, 0.0)),
        ("v-ground-shade", (0.0, 0.0, -20.0), (0.0, 1.0, 0.0)),
        ("v-sunward-low", (0.0, 3.0, 10.0), (0.0, 0.0, 1.0)),
        ("v-sunward-mid", (0.0, 30.0, 10.0), (0.0, 0.0, 1.0)),
        ("v-foot-sun", (0.0, 0.0, 11.5), (0.0, 1.0, 0.0)),
        ("v-side-mid", (10.0, 30.0, 0.0), (1.0, 0.0, 0.0)),
        ("v-roof", (0.0, 60.0, 0.0), (0.0, 1.0, 0.0)),
        ("v-ground-open", (-150.0, 0.0, -150.0), (0.0, 1.0, 0.0)),
        ("v-street", (300.0, 0.0, 0.0), (0.0, 1.0, 0.0)),
        ("v-street-back", (300.0, 0.0, 8.0), (0.0, 1.0, 0.0)),
        ("v-street-front", (300.0, 0.0, -8.0), (0.0, 1.0, 0.0)),
        ("v-back-low", (300.0, 3.0, 10.0), (0.0, 0.0, -1.0)),
        ("v-back-mid", (300.0, 20.0, 10.0), (0.0, 0.0, -1.0)),
        ("v-front-low", (300.0, 3.0, -10.0), (0.0, 0.0, 1.0)),
        ("v-front-mid", (300.0, 20.0, -10.0), (0.0, 0.0, 1.0)),
    ):
        probes.append((name, from_unity(p), from_unity(n)))

    # The facade (LightBench.cs, BuildFacade / FacadeViews): 30 m wide, 20 tall, facing the sun, its
    # ground floor (5 m) recessed 3 m under the floors above, five letters 0.8 x 1.2 m, 0.1 m thick,
    # 0.25 m off the wall with their foot 11 m up. Its points are small (5 cm under a letter): 0.5-degree
    # cameras 6 m off (5 cm across), the floor under the overhang from 3 m.
    fx, fz = -600.0, 150.0
    box("facade upper", CUBE, wall, from_unity((fx, 12.5, fz - 7.5)), (15.0, 30.0, 15.0))
    box("facade lower", CUBE, wall, from_unity((fx, 2.5, fz - 9.0)), (12.0, 30.0, 5.0))
    for i in range(5):
        box("facade letter %d" % i, CUBE, wall, from_unity((fx + (i - 2) * 1.0, 11.6, fz + 0.3)), (0.1, 0.8, 1.2))
    out = from_unity((0.0, 0.0, 1.0))
    up = (0.0, 0.0, 1.0)
    for name, p, n, fov, dist in (
        ("f-wall-open", (fx + 6.0, 16.0, fz), out, 4.0, 6.0),
        ("f-wall-low", (fx + 6.0, 8.0, fz), out, 4.0, 6.0),
        ("f-letter-05", (fx, 10.95, fz), out, 0.5, 6.0),
        ("f-letter-15", (fx, 10.85, fz), out, 0.5, 6.0),
        ("f-letter-30", (fx, 10.7, fz), out, 0.5, 6.0),
        ("f-letter-60", (fx, 10.4, fz), out, 0.5, 6.0),
        ("f-recess-05", (fx + 6.0, 0.5, fz - 3.0), out, 1.0, 6.0),
        ("f-recess-15", (fx + 6.0, 1.5, fz - 3.0), out, 1.0, 6.0),
        ("f-recess-25", (fx + 6.0, 2.5, fz - 3.0), out, 1.0, 6.0),
        ("f-recess-35", (fx + 6.0, 3.5, fz - 3.0), out, 1.0, 6.0),
        ("f-recess-45", (fx + 6.0, 4.5, fz - 3.0), out, 1.0, 6.0),
        ("f-recess-floor", (fx + 6.0, 0.0, fz - 1.5), up, 4.0, 3.0),
    ):
        probes.append((name, from_unity(p), n, fov, dist))

    # Open field, far from the tower and the canyon: the shade alone, as Light and Shade's shade model
    # gives it (LightFrame, AmbientProbe) -- level ground and three panels 4 m square floating 6 m
    # up (toward the sun, side-on, away), the sun's beam held off the level and the toward probes by
    # a 3 m block 30 m along the sun (it hides 0.01 sr of sky round the sun: a shadow hides that too).
    h = math.radians(sun_height)
    toward_sun = (math.cos(h), 0.0, math.sin(h))

    def block(p, label):
        c = (p[0] + toward_sun[0] * 30.0, p[1], p[2] + toward_sun[2] * 30.0)
        box(label, CUBE, wall, c, (3.0, 3.0, 3.0))

    level = (-300.0, -900.0, 0.0)
    block(level, "sun block, level")
    probes.append(("open-sky-level", level, (0.0, 0.0, 1.0)))
    for k, (name, yaw) in enumerate((("open-sky-toward", 0.0), ("open-sky-side", 90.0), ("open-sky-away", 180.0))):
        a = math.radians(yaw)
        n = (math.cos(a), math.sin(a), 0.0)
        face = (-300.0, -700.0 - 60.0 * k, 8.0)
        box("panel " + name, CUBE, wall, (face[0] - n[0] * 0.1, face[1] - n[1] * 0.1, face[2]), (0.2, 4.0, 4.0), yaw=yaw)
        if yaw == 0.0:
            block(face, "sun block, toward")
        probes.append((name, face, n))
    if SWATCHES:
        probes += swatches()
    return probes


def swatches():
    """LightBench.cs, BuildSwatches / SwatchViews: the same plate and wall, matte to polished, seen from real cameras."""
    probes = []
    for i, (tag, roughness, specular) in enumerate(SWATCH_KINDS):
        x = 650.0 + 70.0 * i
        plate = unreal.load_asset(DIR + "/M_SwatchPlate_" + tag)
        wall = unreal.load_asset(DIR + "/M_SwatchWall_" + tag)
        box("plate " + tag, CUBE, plate, from_unity((x, 0.1, -400.0)), (30.0, 30.0, 0.2))
        box("wall " + tag, CUBE, wall, from_unity((x, 10.0, -700.0)), (1.0, 30.0, 20.0))
        for kind, point, views in (
            ("plate", (x, 0.2, -400.0), (("low", (0.0, 25.0, -93.3)), ("city", (0.0, 200.0, -200.0)), ("away", (0.0, 200.0, 200.0)))),
            ("wall", (x, 12.0, -699.5), (("front", (0.0, 100.0, 170.0)), ("side", (150.0, 100.0, 100.0)), ("street", (30.0, -9.0, 60.0)))),
        ):
            for name, off in views:
                d = from_unity(off)
                dist = math.sqrt(d[0] * d[0] + d[1] * d[1] + d[2] * d[2])
                n = (d[0] / dist, d[1] / dist, d[2] / dist)
                # 2 degrees: a few metres of the swatch, from a real camera, so a highlight is where it would be.
                probes.append(("s-%s-%s-%s" % (kind, tag, name), from_unity(point), n, 2.0, dist))
    return probes


def sky(sun_height):
    # The sun from +X, sun_height up (its light travels toward -X and down).
    sun = eas.spawn_actor_from_class(unreal.DirectionalLight, v(0, 0, 100),
                                     unreal.Rotator(roll=0.0, pitch=-sun_height, yaw=180.0))
    sun.set_actor_label("sun")
    light = sun.get_component_by_class(unreal.DirectionalLightComponent)
    light.set_editor_property("mobility", unreal.ComponentMobility.MOVABLE)
    light.set_editor_property("intensity", 10.0)
    light.set_editor_property("light_source_angle", SUN_ANGLE)
    light.set_editor_property("atmosphere_sun_light", True)
    light.set_editor_property("atmosphere_sun_light_index", 0)

    atmosphere = eas.spawn_actor_from_class(unreal.SkyAtmosphere, v(0, 0, 0))
    atmosphere.set_actor_label("atmosphere")
    a = atmosphere.get_component_by_class(unreal.SkyAtmosphereComponent)
    # The ground beyond the plane: albedo 0.15 (an FColor in sRGB: 108).
    a.set_editor_property("ground_albedo", unreal.Color(r=108, g=108, b=108, a=255))
    # Haze: the aerosol optical depth at 550 nm of Light and Shade's daylight table for this visibility
    # (DaylightTable.AerosolDepth550, passed in by tools/ue-bench.ps1), over Unreal's 1.2 km scale
    # height -- Unreal's default aerosol (scattering 0.003996, absorption 0.000444 per km) scaled to it.
    k = (AEROSOL_DEPTH / 1.2) / (0.003996 + 0.000444)
    a.set_editor_property("mie_scattering_scale", 0.003996 * k)
    a.set_editor_property("mie_absorption_scale", 0.000444 * k)

    skylight = eas.spawn_actor_from_class(unreal.SkyLight, v(0, 0, 200))
    skylight.set_actor_label("sky light")
    s = skylight.get_component_by_class(unreal.SkyLightComponent)
    s.set_editor_property("mobility", unreal.ComponentMobility.MOVABLE)
    s.set_editor_property("real_time_capture", True)
    s.set_editor_property("lower_hemisphere_is_black", False)

    ppv = eas.spawn_actor_from_class(unreal.PostProcessVolume, v(0, 0, 0))
    ppv.set_actor_label("reading")
    ppv.set_editor_property("unbound", True)
    pp = ppv.get_editor_property("settings")
    for name, value in (
        ("auto_exposure_method", unreal.AutoExposureMethod.AEM_MANUAL),
        ("auto_exposure_apply_physical_camera_exposure", False),
        ("auto_exposure_bias", 0.0),
        ("local_exposure_highlight_contrast_scale", 1.0),
        ("local_exposure_shadow_contrast_scale", 1.0),
        ("local_exposure_detail_strength", 1.0),
        ("bloom_intensity", 0.0),
        ("vignette_intensity", 0.0),
        ("film_grain_intensity", 0.0),
        ("path_tracing_enable_denoiser", False),
        ("path_tracing_max_bounces", 32),
    ):
        try:
            pp.set_editor_property(name, value)
            pp.set_editor_property("override_" + name, True)
        except Exception as e:
            log("post process: %s not set (%s)" % (name, e))
    ppv.set_editor_property("settings", pp)


def cameras(probes, sequence):
    """A 4-degree camera 6 m off each probe's normal (or its own field and distance), looking back at it, one frame each."""
    cut_track = sequence.add_track(unreal.MovieSceneCameraCutTrack)
    for i, probe in enumerate(probes):
        name, p, n = probe[0], probe[1], probe[2]
        fov, dist = (probe[3], probe[4]) if len(probe) > 3 else (4.0, 6.0)
        eye = (p[0] + n[0] * dist, p[1] + n[1] * dist, p[2] + n[2] * dist)
        if n[2] > 0.99:
            rot = unreal.Rotator(roll=0.0, pitch=-90.0, yaw=0.0)
        else:
            rot = unreal.MathLibrary.find_look_at_rotation(v(*eye), v(*p))
        cam = eas.spawn_actor_from_class(unreal.CameraActor, v(*eye), rot)
        cam.set_actor_label("probe " + name)
        c = cam.get_component_by_class(unreal.CameraComponent)
        c.set_editor_property("field_of_view", fov)
        c.set_editor_property("aspect_ratio", 1.0)
        c.set_editor_property("constrain_aspect_ratio", True)
        binding = sequence.add_possessable(cam)
        section = cut_track.add_section()
        section.set_range(i, i + 1)
        try:
            bid = sequence.get_portable_binding_id(sequence, binding)
        except Exception:
            bid = sequence.get_binding_id(binding)
        section.set_camera_binding_id(bid)


def level(sun_height):
    name = "Sun%02d" % int(round(sun_height))
    path = DIR + "/" + name
    if eal.does_asset_exist(path):
        eal.delete_asset(path)
    les.new_level(path)
    wall = unreal.load_asset(DIR + "/M_Wall")
    ground = unreal.load_asset(DIR + "/M_Ground")
    probes = scene(wall, ground, sun_height)
    sky(sun_height)

    seq_path = DIR + "/Probes" + name
    if eal.does_asset_exist(seq_path):
        eal.delete_asset(seq_path)
    sequence = tools.create_asset("Probes" + name, DIR, unreal.LevelSequence, unreal.LevelSequenceFactoryNew())
    sequence.set_display_rate(unreal.FrameRate(1, 1))
    sequence.set_tick_resolution(unreal.FrameRate(1, 1))
    sequence.set_playback_start(0)
    sequence.set_playback_end(len(probes))
    cameras(probes, sequence)
    eal.save_asset(seq_path)
    les.save_current_level()
    log("built %s: %d probes" % (name, len(probes)))
    return name, path, seq_path, probes


def job(queue, name, map_path, seq_path):
    j = queue.allocate_new_job(unreal.MoviePipelineExecutorJob)
    j.job_name = name
    j.map = unreal.SoftObjectPath(map_path + "." + map_path.split("/")[-1])
    j.sequence = unreal.SoftObjectPath(seq_path + "." + seq_path.split("/")[-1])
    config = j.get_configuration()
    out = config.find_or_add_setting_by_class(unreal.MoviePipelineOutputSetting)
    out.output_directory = unreal.DirectoryPath(OUT)
    out.output_resolution = unreal.IntPoint(SIZE, SIZE)
    out.file_name_format = "{job_name}.{frame_number}"
    out.zero_pad_frame_numbers = 4
    out.override_existing_output = True
    config.find_or_add_setting_by_class(unreal.MoviePipelineDeferredPass_PathTracer)
    exr = config.find_or_add_setting_by_class(unreal.MoviePipelineImageSequenceOutput_EXR)
    exr.set_editor_property("compression", unreal.EXRCompressionFormat.NONE)
    exr.set_editor_property("multilayer", False)
    aa = config.find_or_add_setting_by_class(unreal.MoviePipelineAntiAliasingSetting)
    aa.spatial_sample_count = SAMPLES
    aa.temporal_sample_count = 1
    aa.use_camera_cut_for_warm_up = False
    aa.engine_warm_up_count = 16
    colour = config.find_or_add_setting_by_class(unreal.MoviePipelineColorSetting)
    colour.disable_tone_curve = True
    return j


# ---- the sky mode (tools/ue-bench.ps1 -Sky): Unreal's SkyAtmosphere read in fixed directions ------
# One level per sun height with nothing but the sun, the SkyAtmosphere (Earth defaults, its aerosol
# scaled to RL_UE_AOD as above, ground albedo 0.15), a sky light and a level white card (albedo 0.5,
# read and divided by it); a 1-degree camera 2 m over the planet per direction (the zenith; 45 20 10 5
# 2 and 0.5 degrees up toward the sun's azimuth, across it and away -- 0.5 for the horizon, so the
# frame is all sky). Rendered through the DEFERRED renderer (inZoi's: the rasterised SkyAtmosphere,
# not the path tracer), linear EXR (no tone curve), manual exposure; RL_UE_SKY_TONE=1 instead writes
# PNGs through Unreal's own tonemapper at the exposure bias per sun RL_UE_SKY_BIAS ("h:bias,...").
SKY_MODE = os.environ.get("RL_UE_MODE", "") == "sky"
SKY_TONE = os.environ.get("RL_UE_SKY_TONE", "") == "1"
SKY_BIAS = dict((float(p.split(":")[0]), float(p.split(":")[1])) for p in os.environ.get("RL_UE_SKY_BIAS", "").split(",") if ":" in p)
SKY_VIEWS = [("zenith", 89.9, 0.0)] + [("%02dup-%03daz" % (int(round(el)), int(az)), el, az)
                                         for az in (0.0, 90.0, 180.0) for el in (45.0, 20.0, 10.0, 5.0, 2.0, 0.5)]
CARD_ALBEDO = 0.5


def sky_level(sun_height):
    name = ("SkySun%+03d" % int(round(sun_height))).replace("+", "p").replace("-", "m")
    path = DIR + "/" + name
    if eal.does_asset_exist(path):
        eal.delete_asset(path)
    les.new_level(path)
    sky(sun_height)
    # The post process: manual exposure, at the bias the tonemapped pass asks for.
    for actor in eas.get_all_level_actors():
        if isinstance(actor, unreal.PostProcessVolume):
            pp = actor.get_editor_property("settings")
            pp.set_editor_property("auto_exposure_bias", SKY_BIAS.get(sun_height, 0.0))
            pp.set_editor_property("override_auto_exposure_bias", True)
            actor.set_editor_property("settings", pp)
    card = unreal.load_asset(DIR + "/M_Card")
    box("white card", PLANE, card, (0.0, 0.0, 1.0), (4.0, 4.0, 1.0))
    probes = [("card", (0.0, 0.0, 1.0), (0.0, 0.0, 1.0), 4.0, 6.0)]
    # The sky cameras, after the card: 1 degree, 2 m over the planet, 1 km off the card, each looking
    # along its direction (cameras() looks from p + n dist back at p: n = -direction).
    eye = (-1000.0, 0.0, 2.0)
    for label, el, az in SKY_VIEWS:
        e, a = math.radians(el), math.radians(az)
        d = (math.cos(e) * math.cos(a), math.cos(e) * math.sin(a), math.sin(e))
        probes.append(("sky-" + label, (eye[0] + d[0] * 1000.0, eye[1] + d[1] * 1000.0, eye[2] + d[2] * 1000.0),
                       (-d[0], -d[1], -d[2]), 1.0, 1000.0))
    seq_path = DIR + "/Probes" + name
    if eal.does_asset_exist(seq_path):
        eal.delete_asset(seq_path)
    sequence = tools.create_asset("Probes" + name, DIR, unreal.LevelSequence, unreal.LevelSequenceFactoryNew())
    sequence.set_display_rate(unreal.FrameRate(1, 1))
    sequence.set_tick_resolution(unreal.FrameRate(1, 1))
    frames = len(probes)
    sequence.set_playback_start(0)
    sequence.set_playback_end(frames)
    cameras(probes, sequence)
    eal.save_asset(seq_path)
    les.save_current_level()
    log("built %s: %d frames" % (name, frames))
    return name, path, seq_path, [p[0] for p in probes]


def sky_job(queue, name, map_path, seq_path):
    j = queue.allocate_new_job(unreal.MoviePipelineExecutorJob)
    j.job_name = name
    j.map = unreal.SoftObjectPath(map_path + "." + map_path.split("/")[-1])
    j.sequence = unreal.SoftObjectPath(seq_path + "." + seq_path.split("/")[-1])
    config = j.get_configuration()
    out = config.find_or_add_setting_by_class(unreal.MoviePipelineOutputSetting)
    out.output_directory = unreal.DirectoryPath(OUT)
    out.output_resolution = unreal.IntPoint(SIZE, SIZE)
    out.file_name_format = "{job_name}.{frame_number}"
    out.zero_pad_frame_numbers = 4
    out.override_existing_output = True
    config.find_or_add_setting_by_class(unreal.MoviePipelineDeferredPassBase)
    if SKY_TONE:
        config.find_or_add_setting_by_class(unreal.MoviePipelineImageSequenceOutput_PNG)
    else:
        exr = config.find_or_add_setting_by_class(unreal.MoviePipelineImageSequenceOutput_EXR)
        exr.set_editor_property("compression", unreal.EXRCompressionFormat.NONE)
        exr.set_editor_property("multilayer", False)
        colour = config.find_or_add_setting_by_class(unreal.MoviePipelineColorSetting)
        colour.disable_tone_curve = True
    aa = config.find_or_add_setting_by_class(unreal.MoviePipelineAntiAliasingSetting)
    aa.spatial_sample_count = 1
    aa.temporal_sample_count = 1
    aa.use_camera_cut_for_warm_up = False
    aa.engine_warm_up_count = 32
    return j


def sky_main():
    os.makedirs(OUT, exist_ok=True)
    if not eal.does_directory_exist(DIR):
        eal.make_directory(DIR)
    material("M_Card", CARD_ALBEDO)
    manifest = {"mode": "sky", "tone": SKY_TONE, "card_albedo": CARD_ALBEDO, "aod": AEROSOL_DEPTH, "size": SIZE, "levels": []}
    subsystem = unreal.get_editor_subsystem(unreal.MoviePipelineQueueSubsystem)
    queue = subsystem.get_queue()
    queue.delete_all_jobs()
    for h in SUNS:
        name, map_path, seq_path, frames = sky_level(h)
        manifest["levels"].append({"job": name, "sun": h, "bias": SKY_BIAS.get(h, 0.0), "frames": frames})
        sky_job(queue, name, map_path, seq_path)
    with open(os.path.join(OUT, "sky.json"), "w") as f:
        json.dump(manifest, f, indent=1)
    return subsystem


_executor = None
_tick = None


def quit_next_tick(delta):
    # Quitting from inside the executor's callback crashed the editor (Niagara, 5.8.3): a tick later.
    unreal.unregister_slate_post_tick_callback(_tick)
    unreal.SystemLibrary.quit_editor()


def finished(executor, success):
    global _tick
    log("render finished, success=%s" % success)
    with open(os.path.join(OUT, "done.txt"), "w") as f:
        f.write("ok\n" if success else "failed\n")
    _tick = unreal.register_slate_post_tick_callback(quit_next_tick)


def main():
    global _executor
    if SKY_MODE:
        subsystem = sky_main()
        done = os.path.join(OUT, "done.txt")
        if os.path.exists(done):
            os.remove(done)
        log("rendering the sky: %d suns at %d px into %s (tone %s)" % (len(SUNS), SIZE, OUT, SKY_TONE))
        unreal.EditorPythonScripting.set_keep_python_script_alive(True)
        _executor = subsystem.render_queue_with_executor(unreal.MoviePipelinePIEExecutor)
        _executor.on_executor_finished_delegate.add_callable(finished)
        return
    os.makedirs(OUT, exist_ok=True)
    if not eal.does_directory_exist(DIR):
        eal.make_directory(DIR)
    material("M_Wall", WALL_ALBEDO)
    material("M_Ground", GROUND_ALBEDO)
    if SWATCHES:
        for tag, roughness, specular in SWATCH_KINDS:
            material("M_SwatchPlate_" + tag, GROUND_ALBEDO, roughness, specular)
            material("M_SwatchWall_" + tag, WALL_ALBEDO, roughness, specular)

    manifest = {"albedo": {"wall": WALL_ALBEDO, "ground": GROUND_ALBEDO}, "size": SIZE, "samples": SAMPLES, "levels": []}
    subsystem = unreal.get_editor_subsystem(unreal.MoviePipelineQueueSubsystem)
    queue = subsystem.get_queue()
    queue.delete_all_jobs()
    for h in SUNS:
        name, map_path, seq_path, probes = level(h)
        manifest["levels"].append({"job": name, "sun": h, "probes": [
            {"name": p[0], "surface": "ground" if p[2][2] > 0.99 and p[1][2] < 0.5 else "wall"}
            for p in probes]})
        job(queue, name, map_path, seq_path)
    with open(os.path.join(OUT, "probes.json"), "w") as f:
        json.dump(manifest, f, indent=1)

    done = os.path.join(OUT, "done.txt")
    if os.path.exists(done):
        os.remove(done)
    log("rendering %d jobs, %d spp at %d px into %s" % (len(SUNS), SAMPLES, SIZE, OUT))
    # -ExecutePythonScript quits the editor once the script returns unless it is kept alive: the
    # render runs on after it, and finished() quits.
    unreal.EditorPythonScripting.set_keep_python_script_alive(True)
    _executor = subsystem.render_queue_with_executor(unreal.MoviePipelinePIEExecutor)
    _executor.on_executor_finished_delegate.add_callable(finished)


main()
