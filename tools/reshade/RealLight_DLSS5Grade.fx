// Light and Shade's DLSS 5 grade, to look at live WITHOUT DLSS 5: the colour grade fitted from Light and
// Shade's captures (the game's frame -> DLSS 5's, tools\dlss5-look.ps1 -ExportLut), as 32^3
// lookup tables. One technique a grade; switch DLSS5_Feed off to see one alone (Ctrl+F12 still
// turns everything off: the game as it is).
//
// The tables map the back buffer's stored code values (sRGB, as the captures were measured), so
// the back buffer is read and written without an sRGB conversion (no SRGBTexture /
// SRGBWriteEnable). Layout as ReShade's LUT.fx: 1024 x 32, blue picks the 32-pixel tile, red runs
// across it, green down.

#include "ReShade.fxh"

#define RL_LUT 32

texture RLGradeMorningTex < source = "dlss5-grade-0600.png"; > { Width = RL_LUT * RL_LUT; Height = RL_LUT; Format = RGBA8; };
texture RLGradeNoonTex < source = "dlss5-grade-1230.png"; > { Width = RL_LUT * RL_LUT; Height = RL_LUT; Format = RGBA8; };
texture RLGradeDayTex < source = "dlss5-grade-day.png"; > { Width = RL_LUT * RL_LUT; Height = RL_LUT; Format = RGBA8; };
texture RLGradePresetTex < source = "dlss5-grade-preset.png"; > { Width = RL_LUT * RL_LUT; Height = RL_LUT; Format = RGBA8; };

sampler RLGradeMorning { Texture = RLGradeMorningTex; };
sampler RLGradeNoon { Texture = RLGradeNoonTex; };
sampler RLGradeDay { Texture = RLGradeDayTex; };
sampler RLGradePreset { Texture = RLGradePresetTex; };

texture RLBackTex : COLOR;
sampler RLBack { Texture = RLBackTex; };

uniform float Strength <
    ui_type = "slider"; ui_min = 0.0; ui_max = 1.0;
    ui_label = "Strength";
    ui_tooltip = "1 = the grade as fitted, 0 = the game's picture.";
> = 1.0;

// Red and green by the texture's bilinear filter inside a tile, blue between two tiles.
float3 Grade(sampler lut, float3 c)
{
    c = saturate(c) * (RL_LUT - 1);
    float b0 = floor(c.b);
    float b1 = min(b0 + 1.0, RL_LUT - 1.0);
    float2 inTile = (c.rg + 0.5) / float2(RL_LUT * RL_LUT, RL_LUT);
    float3 g0 = tex2D(lut, float2(inTile.x + b0 / RL_LUT, inTile.y)).rgb;
    float3 g1 = tex2D(lut, float2(inTile.x + b1 / RL_LUT, inTile.y)).rgb;
    return lerp(g0, g1, c.b - b0);
}

float4 Apply(sampler lut, float2 uv)
{
    float4 c = tex2D(RLBack, uv);
    return float4(lerp(c.rgb, Grade(lut, c.rgb), Strength), c.a);
}

float4 PS_Morning(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target { return Apply(RLGradeMorning, uv); }
float4 PS_Noon(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target { return Apply(RLGradeNoon, uv); }
float4 PS_Day(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target { return Apply(RLGradeDay, uv); }
float4 PS_Preset(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target { return Apply(RLGradePreset, uv); }

technique RL_DLSS5Grade_Morning < ui_label = "Light and Shade: DLSS 5 grade, morning (06:00)"; >
{
    pass { VertexShader = PostProcessVS; PixelShader = PS_Morning; }
}

technique RL_DLSS5Grade_Noon < ui_label = "Light and Shade: DLSS 5 grade, noon (12:30)"; >
{
    pass { VertexShader = PostProcessVS; PixelShader = PS_Noon; }
}

technique RL_DLSS5Grade_Day < ui_label = "Light and Shade: DLSS 5 grade, all day (sun 10 deg and up)"; >
{
    pass { VertexShader = PostProcessVS; PixelShader = PS_Day; }
}

// The author's gentler DLSS 5 settings (2026-10-22: style 2, structure 2, preset 0), all day 06:00-19:15.
technique RL_DLSS5Grade_Preset < ui_label = "Light and Shade: DLSS 5 grade, your preset (all day)"; >
{
    pass { VertexShader = PostProcessVS; PixelShader = PS_Preset; }
}
