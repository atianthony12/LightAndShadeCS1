// One atmosphere (step 11c): Eric Bruneton's precomputed atmospheric scattering, "A Qualitative
// and Quantitative Evaluation of 8 Clear Sky Models" (2017) and its reference implementation
// (github.com/ebruneton/precomputed_atmospheric_scattering, atmosphere/functions.glsl, BSD 3-clause,
// (c) 2017 Eric Bruneton), after Bruneton & Neyret, "Precomputed Atmospheric Scattering" (EGSR 2008).
// Ported to Unity's shader language: the parameters are uniforms in place of a compile-time struct
// (RealLight/Lighting/Atmosphere.cs works them out for the three wavelengths a pass is for), each
// function has one return (an early return blocks this project's bundles), and the precompute's
// textures are passed in. Lengths in km. The tables (Bruneton's sizes): transmittance 256 x 64,
// scattering 4D (r 32, mu 128, mu_s 32, nu 8) packed into a 256 x 128 x 32 volume, irradiance 64 x 16.
#ifndef REALLIGHT_ATMOSPHERE_INCLUDED
#define REALLIGHT_ATMOSPHERE_INCLUDED

#define TRANSMITTANCE_TEXTURE_WIDTH 256
#define TRANSMITTANCE_TEXTURE_HEIGHT 64
#define SCATTERING_TEXTURE_R_SIZE 32
#define SCATTERING_TEXTURE_MU_SIZE 128
#define SCATTERING_TEXTURE_MU_S_SIZE 32
#define SCATTERING_TEXTURE_NU_SIZE 8
#define SCATTERING_TEXTURE_WIDTH (SCATTERING_TEXTURE_NU_SIZE * SCATTERING_TEXTURE_MU_S_SIZE)
#define SCATTERING_TEXTURE_HEIGHT SCATTERING_TEXTURE_MU_SIZE
#define SCATTERING_TEXTURE_DEPTH SCATTERING_TEXTURE_R_SIZE
#define IRRADIANCE_TEXTURE_WIDTH 64
#define IRRADIANCE_TEXTURE_HEIGHT 16
#define ATMO_PI 3.14159265358979323846

// The atmosphere (AtmosphereParameters), at the three wavelengths in hand.
float4 _RLAtmoSolar;      // rgb: the solar irradiance above the air; w: the sun's angular radius (rad)
float4 _RLAtmoRadii;      // x: the planet's radius, y: the top of the air (km), z: mu_s_min, w: Mie's g
float4 _RLAtmoRayleigh;   // rgb: Rayleigh scattering at the ground (/km)
float4 _RLAtmoMieScat;    // rgb: Mie scattering at the ground (/km)
float4 _RLAtmoMieExt;     // rgb: Mie extinction at the ground (/km)
float4 _RLAtmoAbsorb;     // rgb: absorption (ozone) extinction at its densest (/km)
float4 _RLAtmoGround;     // rgb: the ground's albedo
// The density profiles, two layers each: (exp_term, exp_scale, linear_term, constant_term); the
// first layers' widths in _RLAtmoWidths (x Rayleigh, y Mie, z absorption).
float4 _RLAtmoRayleigh0;
float4 _RLAtmoRayleigh1;
float4 _RLAtmoMie0;
float4 _RLAtmoMie1;
float4 _RLAtmoAbsorb0;
float4 _RLAtmoAbsorb1;
float4 _RLAtmoWidths;

#define BOTTOM_RADIUS (_RLAtmoRadii.x)
#define TOP_RADIUS (_RLAtmoRadii.y)
#define MU_S_MIN (_RLAtmoRadii.z)
#define MIE_G (_RLAtmoRadii.w)

float ClampCosine(float mu)
{
    return clamp(mu, -1.0, 1.0);
}

float ClampDistance(float d)
{
    return max(d, 0.0);
}

float ClampRadius(float r)
{
    return clamp(r, BOTTOM_RADIUS, TOP_RADIUS);
}

float SafeSqrt(float a)
{
    return sqrt(max(a, 0.0));
}

float DistanceToTopAtmosphereBoundary(float r, float mu)
{
    float discriminant = r * r * (mu * mu - 1.0) + TOP_RADIUS * TOP_RADIUS;
    return ClampDistance(-r * mu + SafeSqrt(discriminant));
}

float DistanceToBottomAtmosphereBoundary(float r, float mu)
{
    float discriminant = r * r * (mu * mu - 1.0) + BOTTOM_RADIUS * BOTTOM_RADIUS;
    return ClampDistance(-r * mu - SafeSqrt(discriminant));
}

bool RayIntersectsGround(float r, float mu)
{
    return mu < 0.0 && r * r * (mu * mu - 1.0) + BOTTOM_RADIUS * BOTTOM_RADIUS >= 0.0;
}

float GetLayerDensity(float4 layer, float altitude)
{
    float density = layer.x * exp(layer.y * altitude) + layer.z * altitude + layer.w;
    return clamp(density, 0.0, 1.0);
}

float GetProfileDensity(float4 layer0, float4 layer1, float width0, float altitude)
{
    return altitude < width0 ? GetLayerDensity(layer0, altitude) : GetLayerDensity(layer1, altitude);
}

float RayleighDensity(float altitude)
{
    return GetProfileDensity(_RLAtmoRayleigh0, _RLAtmoRayleigh1, _RLAtmoWidths.x, altitude);
}

float MieDensity(float altitude)
{
    return GetProfileDensity(_RLAtmoMie0, _RLAtmoMie1, _RLAtmoWidths.y, altitude);
}

float AbsorptionDensity(float altitude)
{
    return GetProfileDensity(_RLAtmoAbsorb0, _RLAtmoAbsorb1, _RLAtmoWidths.z, altitude);
}

// The three optical lengths (Rayleigh, Mie, absorption) to the top of the air, by the trapezoidal
// rule over 500 intervals (ComputeOpticalLengthToTopAtmosphereBoundary, the three profiles at once).
float3 ComputeOpticalLengthsToTopAtmosphereBoundary(float r, float mu)
{
    const int SAMPLE_COUNT = 500;
    float dx = DistanceToTopAtmosphereBoundary(r, mu) / SAMPLE_COUNT;
    float3 result = 0.0;
    [loop]
    for (int i = 0; i <= SAMPLE_COUNT; ++i)
    {
        float d_i = i * dx;
        float r_i = sqrt(d_i * d_i + 2.0 * r * mu * d_i + r * r);
        float altitude = r_i - BOTTOM_RADIUS;
        float weight_i = i == 0 || i == SAMPLE_COUNT ? 0.5 : 1.0;
        result += float3(RayleighDensity(altitude), MieDensity(altitude), AbsorptionDensity(altitude)) * weight_i * dx;
    }
    return result;
}

float3 ComputeTransmittanceToTopAtmosphereBoundary(float r, float mu)
{
    float3 lengths = ComputeOpticalLengthsToTopAtmosphereBoundary(r, mu);
    return exp(-(_RLAtmoRayleigh.rgb * lengths.x + _RLAtmoMieExt.rgb * lengths.y + _RLAtmoAbsorb.rgb * lengths.z));
}

float GetTextureCoordFromUnitRange(float x, float texture_size)
{
    return 0.5 / texture_size + x * (1.0 - 1.0 / texture_size);
}

float GetUnitRangeFromTextureCoord(float u, float texture_size)
{
    return (u - 0.5 / texture_size) / (1.0 - 1.0 / texture_size);
}

float2 GetTransmittanceTextureUvFromRMu(float r, float mu)
{
    float H = sqrt(TOP_RADIUS * TOP_RADIUS - BOTTOM_RADIUS * BOTTOM_RADIUS);
    float rho = SafeSqrt(r * r - BOTTOM_RADIUS * BOTTOM_RADIUS);
    float d = DistanceToTopAtmosphereBoundary(r, mu);
    float d_min = TOP_RADIUS - r;
    float d_max = rho + H;
    float x_mu = (d - d_min) / (d_max - d_min);
    float x_r = rho / H;
    return float2(GetTextureCoordFromUnitRange(x_mu, TRANSMITTANCE_TEXTURE_WIDTH),
                  GetTextureCoordFromUnitRange(x_r, TRANSMITTANCE_TEXTURE_HEIGHT));
}

void GetRMuFromTransmittanceTextureUv(float2 uv, out float r, out float mu)
{
    float x_mu = GetUnitRangeFromTextureCoord(uv.x, TRANSMITTANCE_TEXTURE_WIDTH);
    float x_r = GetUnitRangeFromTextureCoord(uv.y, TRANSMITTANCE_TEXTURE_HEIGHT);
    float H = sqrt(TOP_RADIUS * TOP_RADIUS - BOTTOM_RADIUS * BOTTOM_RADIUS);
    float rho = H * x_r;
    r = sqrt(rho * rho + BOTTOM_RADIUS * BOTTOM_RADIUS);
    float d_min = TOP_RADIUS - r;
    float d_max = rho + H;
    float d = d_min + x_mu * (d_max - d_min);
    mu = d == 0.0 ? 1.0 : (H * H - rho * rho - d * d) / (2.0 * r * d);
    mu = ClampCosine(mu);
}

float3 ComputeTransmittanceToTopAtmosphereBoundaryTexture(float2 frag_coord)
{
    float r, mu;
    GetRMuFromTransmittanceTextureUv(frag_coord / float2(TRANSMITTANCE_TEXTURE_WIDTH, TRANSMITTANCE_TEXTURE_HEIGHT), r, mu);
    return ComputeTransmittanceToTopAtmosphereBoundary(r, mu);
}

float3 GetTransmittanceToTopAtmosphereBoundary(sampler2D transmittance_texture, float r, float mu)
{
    float2 uv = GetTransmittanceTextureUvFromRMu(r, mu);
    return tex2Dlod(transmittance_texture, float4(uv, 0.0, 0.0)).rgb;
}

float3 GetTransmittance(sampler2D transmittance_texture, float r, float mu, float d, bool ray_r_mu_intersects_ground)
{
    float r_d = ClampRadius(sqrt(d * d + 2.0 * r * mu * d + r * r));
    float mu_d = ClampCosine((r * mu + d) / r_d);
    float3 near = ray_r_mu_intersects_ground ? GetTransmittanceToTopAtmosphereBoundary(transmittance_texture, r_d, -mu_d)
                                             : GetTransmittanceToTopAtmosphereBoundary(transmittance_texture, r, mu);
    float3 far = ray_r_mu_intersects_ground ? GetTransmittanceToTopAtmosphereBoundary(transmittance_texture, r, -mu)
                                            : GetTransmittanceToTopAtmosphereBoundary(transmittance_texture, r_d, mu_d);
    return min(near / far, 1.0);
}

float3 GetTransmittanceToSun(sampler2D transmittance_texture, float r, float mu_s)
{
    float sin_theta_h = BOTTOM_RADIUS / r;
    float cos_theta_h = -sqrt(max(1.0 - sin_theta_h * sin_theta_h, 0.0));
    return GetTransmittanceToTopAtmosphereBoundary(transmittance_texture, r, mu_s) *
           smoothstep(-sin_theta_h * _RLAtmoSolar.w, sin_theta_h * _RLAtmoSolar.w, mu_s - cos_theta_h);
}

void ComputeSingleScatteringIntegrand(sampler2D transmittance_texture, float r, float mu, float mu_s, float nu, float d,
                                      bool ray_r_mu_intersects_ground, out float3 rayleigh, out float3 mie)
{
    float r_d = ClampRadius(sqrt(d * d + 2.0 * r * mu * d + r * r));
    float mu_s_d = ClampCosine((r * mu_s + d * nu) / r_d);
    float3 transmittance = GetTransmittance(transmittance_texture, r, mu, d, ray_r_mu_intersects_ground) *
                           GetTransmittanceToSun(transmittance_texture, r_d, mu_s_d);
    rayleigh = transmittance * RayleighDensity(r_d - BOTTOM_RADIUS);
    mie = transmittance * MieDensity(r_d - BOTTOM_RADIUS);
}

float DistanceToNearestAtmosphereBoundary(float r, float mu, bool ray_r_mu_intersects_ground)
{
    return ray_r_mu_intersects_ground ? DistanceToBottomAtmosphereBoundary(r, mu) : DistanceToTopAtmosphereBoundary(r, mu);
}

void ComputeSingleScattering(sampler2D transmittance_texture, float r, float mu, float mu_s, float nu,
                             bool ray_r_mu_intersects_ground, out float3 rayleigh, out float3 mie)
{
    const int SAMPLE_COUNT = 50;
    float dx = DistanceToNearestAtmosphereBoundary(r, mu, ray_r_mu_intersects_ground) / SAMPLE_COUNT;
    float3 rayleigh_sum = 0.0;
    float3 mie_sum = 0.0;
    [loop]
    for (int i = 0; i <= SAMPLE_COUNT; ++i)
    {
        float d_i = i * dx;
        float3 rayleigh_i, mie_i;
        ComputeSingleScatteringIntegrand(transmittance_texture, r, mu, mu_s, nu, d_i, ray_r_mu_intersects_ground, rayleigh_i, mie_i);
        float weight_i = (i == 0 || i == SAMPLE_COUNT) ? 0.5 : 1.0;
        rayleigh_sum += rayleigh_i * weight_i;
        mie_sum += mie_i * weight_i;
    }
    rayleigh = rayleigh_sum * dx * _RLAtmoSolar.rgb * _RLAtmoRayleigh.rgb;
    mie = mie_sum * dx * _RLAtmoSolar.rgb * _RLAtmoMieScat.rgb;
}

float RayleighPhaseFunction(float nu)
{
    float k = 3.0 / (16.0 * ATMO_PI);
    return k * (1.0 + nu * nu);
}

float MiePhaseFunction(float g, float nu)
{
    float k = 3.0 / (8.0 * ATMO_PI) * (1.0 - g * g) / (2.0 + g * g);
    return k * (1.0 + nu * nu) / pow(max(1.0 + g * g - 2.0 * g * nu, 1e-6), 1.5);
}

float4 GetScatteringTextureUvwzFromRMuMuSNu(float r, float mu, float mu_s, float nu, bool ray_r_mu_intersects_ground)
{
    float H = sqrt(TOP_RADIUS * TOP_RADIUS - BOTTOM_RADIUS * BOTTOM_RADIUS);
    float rho = SafeSqrt(r * r - BOTTOM_RADIUS * BOTTOM_RADIUS);
    float u_r = GetTextureCoordFromUnitRange(rho / H, SCATTERING_TEXTURE_R_SIZE);

    float r_mu = r * mu;
    float discriminant = r_mu * r_mu - r * r + BOTTOM_RADIUS * BOTTOM_RADIUS;
    float u_mu;
    if (ray_r_mu_intersects_ground)
    {
        float d = -r_mu - SafeSqrt(discriminant);
        float d_min = r - BOTTOM_RADIUS;
        float d_max = rho;
        u_mu = 0.5 - 0.5 * GetTextureCoordFromUnitRange(d_max == d_min ? 0.0 : (d - d_min) / (d_max - d_min), SCATTERING_TEXTURE_MU_SIZE / 2);
    }
    else
    {
        float d = -r_mu + SafeSqrt(discriminant + H * H);
        float d_min = TOP_RADIUS - r;
        float d_max = rho + H;
        u_mu = 0.5 + 0.5 * GetTextureCoordFromUnitRange((d - d_min) / (d_max - d_min), SCATTERING_TEXTURE_MU_SIZE / 2);
    }

    float d_s = DistanceToTopAtmosphereBoundary(BOTTOM_RADIUS, mu_s);
    float d_s_min = TOP_RADIUS - BOTTOM_RADIUS;
    float d_s_max = H;
    float a = (d_s - d_s_min) / (d_s_max - d_s_min);
    float D = DistanceToTopAtmosphereBoundary(BOTTOM_RADIUS, MU_S_MIN);
    float A = (D - d_s_min) / (d_s_max - d_s_min);
    float u_mu_s = GetTextureCoordFromUnitRange(max(1.0 - a / A, 0.0) / (1.0 + a), SCATTERING_TEXTURE_MU_S_SIZE);
    float u_nu = (nu + 1.0) / 2.0;
    return float4(u_nu, u_mu_s, u_mu, u_r);
}

void GetRMuMuSNuFromScatteringTextureUvwz(float4 uvwz, out float r, out float mu, out float mu_s, out float nu,
                                          out bool ray_r_mu_intersects_ground)
{
    float H = sqrt(TOP_RADIUS * TOP_RADIUS - BOTTOM_RADIUS * BOTTOM_RADIUS);
    float rho = H * GetUnitRangeFromTextureCoord(uvwz.w, SCATTERING_TEXTURE_R_SIZE);
    r = sqrt(rho * rho + BOTTOM_RADIUS * BOTTOM_RADIUS);

    if (uvwz.z < 0.5)
    {
        float d_min = r - BOTTOM_RADIUS;
        float d_max = rho;
        float d = d_min + (d_max - d_min) * GetUnitRangeFromTextureCoord(1.0 - 2.0 * uvwz.z, SCATTERING_TEXTURE_MU_SIZE / 2);
        mu = d == 0.0 ? -1.0 : ClampCosine(-(rho * rho + d * d) / (2.0 * r * d));
        ray_r_mu_intersects_ground = true;
    }
    else
    {
        float d_min = TOP_RADIUS - r;
        float d_max = rho + H;
        float d = d_min + (d_max - d_min) * GetUnitRangeFromTextureCoord(2.0 * uvwz.z - 1.0, SCATTERING_TEXTURE_MU_SIZE / 2);
        mu = d == 0.0 ? 1.0 : ClampCosine((H * H - rho * rho - d * d) / (2.0 * r * d));
        ray_r_mu_intersects_ground = false;
    }

    float x_mu_s = GetUnitRangeFromTextureCoord(uvwz.y, SCATTERING_TEXTURE_MU_S_SIZE);
    float d_s_min = TOP_RADIUS - BOTTOM_RADIUS;
    float d_s_max = H;
    float D = DistanceToTopAtmosphereBoundary(BOTTOM_RADIUS, MU_S_MIN);
    float A = (D - d_s_min) / (d_s_max - d_s_min);
    float a = (A - x_mu_s * A) / (1.0 + x_mu_s * A);
    float d_s = d_s_min + min(a, A) * (d_s_max - d_s_min);
    mu_s = d_s == 0.0 ? 1.0 : ClampCosine((H * H - d_s * d_s) / (2.0 * BOTTOM_RADIUS * d_s));
    nu = ClampCosine(uvwz.x * 2.0 - 1.0);
}

void GetRMuMuSNuFromScatteringTextureFragCoord(float3 frag_coord, out float r, out float mu, out float mu_s, out float nu,
                                               out bool ray_r_mu_intersects_ground)
{
    const float4 SCATTERING_TEXTURE_SIZE = float4(SCATTERING_TEXTURE_NU_SIZE - 1, SCATTERING_TEXTURE_MU_S_SIZE,
                                                  SCATTERING_TEXTURE_MU_SIZE, SCATTERING_TEXTURE_R_SIZE);
    float frag_coord_nu = floor(frag_coord.x / SCATTERING_TEXTURE_MU_S_SIZE);
    float frag_coord_mu_s = fmod(frag_coord.x, SCATTERING_TEXTURE_MU_S_SIZE);
    float4 uvwz = float4(frag_coord_nu, frag_coord_mu_s, frag_coord.y, frag_coord.z) / SCATTERING_TEXTURE_SIZE;
    GetRMuMuSNuFromScatteringTextureUvwz(uvwz, r, mu, mu_s, nu, ray_r_mu_intersects_ground);
    nu = clamp(nu, mu * mu_s - sqrt((1.0 - mu * mu) * (1.0 - mu_s * mu_s)), mu * mu_s + sqrt((1.0 - mu * mu) * (1.0 - mu_s * mu_s)));
}

void ComputeSingleScatteringTexture(sampler2D transmittance_texture, float3 frag_coord, out float3 rayleigh, out float3 mie)
{
    float r, mu, mu_s, nu;
    bool ray_r_mu_intersects_ground;
    GetRMuMuSNuFromScatteringTextureFragCoord(frag_coord, r, mu, mu_s, nu, ray_r_mu_intersects_ground);
    ComputeSingleScattering(transmittance_texture, r, mu, mu_s, nu, ray_r_mu_intersects_ground, rayleigh, mie);
}

// A 4D lookup: two filtered taps of the volume, interpolated along nu by hand.
float3 GetScattering(sampler3D scattering_texture, float r, float mu, float mu_s, float nu, bool ray_r_mu_intersects_ground)
{
    float4 uvwz = GetScatteringTextureUvwzFromRMuMuSNu(r, mu, mu_s, nu, ray_r_mu_intersects_ground);
    float tex_coord_x = uvwz.x * (SCATTERING_TEXTURE_NU_SIZE - 1);
    float tex_x = floor(tex_coord_x);
    float t = tex_coord_x - tex_x;
    float3 uvw0 = float3((tex_x + uvwz.y) / SCATTERING_TEXTURE_NU_SIZE, uvwz.z, uvwz.w);
    float3 uvw1 = float3((tex_x + 1.0 + uvwz.y) / SCATTERING_TEXTURE_NU_SIZE, uvwz.z, uvwz.w);
    return tex3Dlod(scattering_texture, float4(uvw0, 0.0)).rgb * (1.0 - t) + tex3Dlod(scattering_texture, float4(uvw1, 0.0)).rgb * t;
}

float3 GetScatteringOfOrder(sampler3D single_rayleigh_scattering_texture, sampler3D single_mie_scattering_texture,
                            sampler3D multiple_scattering_texture, float r, float mu, float mu_s, float nu,
                            bool ray_r_mu_intersects_ground, int scattering_order)
{
    float3 result;
    [branch]
    if (scattering_order == 1)
    {
        result = GetScattering(single_rayleigh_scattering_texture, r, mu, mu_s, nu, ray_r_mu_intersects_ground) * RayleighPhaseFunction(nu) +
                 GetScattering(single_mie_scattering_texture, r, mu, mu_s, nu, ray_r_mu_intersects_ground) * MiePhaseFunction(MIE_G, nu);
    }
    else
    {
        result = GetScattering(multiple_scattering_texture, r, mu, mu_s, nu, ray_r_mu_intersects_ground);
    }
    return result;
}

float2 GetIrradianceTextureUvFromRMuS(float r, float mu_s)
{
    float x_r = (r - BOTTOM_RADIUS) / (TOP_RADIUS - BOTTOM_RADIUS);
    float x_mu_s = mu_s * 0.5 + 0.5;
    return float2(GetTextureCoordFromUnitRange(x_mu_s, IRRADIANCE_TEXTURE_WIDTH), GetTextureCoordFromUnitRange(x_r, IRRADIANCE_TEXTURE_HEIGHT));
}

void GetRMuSFromIrradianceTextureUv(float2 uv, out float r, out float mu_s)
{
    float x_mu_s = GetUnitRangeFromTextureCoord(uv.x, IRRADIANCE_TEXTURE_WIDTH);
    float x_r = GetUnitRangeFromTextureCoord(uv.y, IRRADIANCE_TEXTURE_HEIGHT);
    r = BOTTOM_RADIUS + x_r * (TOP_RADIUS - BOTTOM_RADIUS);
    mu_s = ClampCosine(2.0 * x_mu_s - 1.0);
}

float3 GetIrradiance(sampler2D irradiance_texture, float r, float mu_s)
{
    float2 uv = GetIrradianceTextureUvFromRMuS(r, mu_s);
    return tex2Dlod(irradiance_texture, float4(uv, 0.0, 0.0)).rgb;
}

float3 ComputeScatteringDensity(sampler2D transmittance_texture, sampler3D single_rayleigh_scattering_texture,
                                sampler3D single_mie_scattering_texture, sampler3D multiple_scattering_texture,
                                sampler2D irradiance_texture, float r, float mu, float mu_s, float nu, int scattering_order)
{
    float3 zenith_direction = float3(0.0, 0.0, 1.0);
    float3 omega = float3(sqrt(1.0 - mu * mu), 0.0, mu);
    float sun_dir_x = omega.x == 0.0 ? 0.0 : (nu - mu * mu_s) / omega.x;
    float sun_dir_y = sqrt(max(1.0 - sun_dir_x * sun_dir_x - mu_s * mu_s, 0.0));
    float3 omega_s = float3(sun_dir_x, sun_dir_y, mu_s);

    const int SAMPLE_COUNT = 16;
    const float dphi = ATMO_PI / SAMPLE_COUNT;
    const float dtheta = ATMO_PI / SAMPLE_COUNT;
    float3 rayleigh_mie = 0.0;
    float rayleigh_density = RayleighDensity(r - BOTTOM_RADIUS);
    float mie_density = MieDensity(r - BOTTOM_RADIUS);

    [loop]
    for (int l = 0; l < SAMPLE_COUNT; ++l)
    {
        float theta = (l + 0.5) * dtheta;
        float cos_theta = cos(theta);
        float sin_theta = sin(theta);
        bool ray_r_theta_intersects_ground = RayIntersectsGround(r, cos_theta);

        float distance_to_ground = 0.0;
        float3 transmittance_to_ground = 0.0;
        float3 ground_albedo = 0.0;
        if (ray_r_theta_intersects_ground)
        {
            distance_to_ground = DistanceToBottomAtmosphereBoundary(r, cos_theta);
            transmittance_to_ground = GetTransmittance(transmittance_texture, r, cos_theta, distance_to_ground, true);
            ground_albedo = _RLAtmoGround.rgb;
        }

        [loop]
        for (int m = 0; m < 2 * SAMPLE_COUNT; ++m)
        {
            float phi = (m + 0.5) * dphi;
            float3 omega_i = float3(cos(phi) * sin_theta, sin(phi) * sin_theta, cos_theta);
            float domega_i = dtheta * dphi * sin(theta);

            float nu1 = dot(omega_s, omega_i);
            float3 incident_radiance = GetScatteringOfOrder(single_rayleigh_scattering_texture, single_mie_scattering_texture,
                                                            multiple_scattering_texture, r, omega_i.z, mu_s, nu1,
                                                            ray_r_theta_intersects_ground, scattering_order - 1);

            float3 ground_normal = normalize(zenith_direction * r + omega_i * distance_to_ground);
            float3 ground_irradiance = GetIrradiance(irradiance_texture, BOTTOM_RADIUS, dot(ground_normal, omega_s));
            incident_radiance += transmittance_to_ground * ground_albedo * (1.0 / ATMO_PI) * ground_irradiance;

            float nu2 = dot(omega, omega_i);
            rayleigh_mie += incident_radiance * (_RLAtmoRayleigh.rgb * rayleigh_density * RayleighPhaseFunction(nu2) +
                                                 _RLAtmoMieScat.rgb * mie_density * MiePhaseFunction(MIE_G, nu2)) * domega_i;
        }
    }
    return rayleigh_mie;
}

float3 ComputeMultipleScattering(sampler2D transmittance_texture, sampler3D scattering_density_texture, float r, float mu,
                                 float mu_s, float nu, bool ray_r_mu_intersects_ground)
{
    const int SAMPLE_COUNT = 50;
    float dx = DistanceToNearestAtmosphereBoundary(r, mu, ray_r_mu_intersects_ground) / SAMPLE_COUNT;
    float3 rayleigh_mie_sum = 0.0;
    [loop]
    for (int i = 0; i <= SAMPLE_COUNT; ++i)
    {
        float d_i = i * dx;
        float r_i = ClampRadius(sqrt(d_i * d_i + 2.0 * r * mu * d_i + r * r));
        float mu_i = ClampCosine((r * mu + d_i) / r_i);
        float mu_s_i = ClampCosine((r * mu_s + d_i * nu) / r_i);
        float3 rayleigh_mie_i = GetScattering(scattering_density_texture, r_i, mu_i, mu_s_i, nu, ray_r_mu_intersects_ground) *
                                GetTransmittance(transmittance_texture, r, mu, d_i, ray_r_mu_intersects_ground) * dx;
        float weight_i = (i == 0 || i == SAMPLE_COUNT) ? 0.5 : 1.0;
        rayleigh_mie_sum += rayleigh_mie_i * weight_i;
    }
    return rayleigh_mie_sum;
}

float3 ComputeScatteringDensityTexture(sampler2D transmittance_texture, sampler3D single_rayleigh_scattering_texture,
                                       sampler3D single_mie_scattering_texture, sampler3D multiple_scattering_texture,
                                       sampler2D irradiance_texture, float3 frag_coord, int scattering_order)
{
    float r, mu, mu_s, nu;
    bool ray_r_mu_intersects_ground;
    GetRMuMuSNuFromScatteringTextureFragCoord(frag_coord, r, mu, mu_s, nu, ray_r_mu_intersects_ground);
    return ComputeScatteringDensity(transmittance_texture, single_rayleigh_scattering_texture, single_mie_scattering_texture,
                                    multiple_scattering_texture, irradiance_texture, r, mu, mu_s, nu, scattering_order);
}

float3 ComputeMultipleScatteringTexture(sampler2D transmittance_texture, sampler3D scattering_density_texture, float3 frag_coord,
                                        out float nu)
{
    float r, mu, mu_s;
    bool ray_r_mu_intersects_ground;
    GetRMuMuSNuFromScatteringTextureFragCoord(frag_coord, r, mu, mu_s, nu, ray_r_mu_intersects_ground);
    return ComputeMultipleScattering(transmittance_texture, scattering_density_texture, r, mu, mu_s, nu, ray_r_mu_intersects_ground);
}

float3 ComputeDirectIrradiance(sampler2D transmittance_texture, float r, float mu_s)
{
    float alpha_s = _RLAtmoSolar.w;
    float average_cosine_factor = mu_s < -alpha_s ? 0.0 : (mu_s > alpha_s ? mu_s : (mu_s + alpha_s) * (mu_s + alpha_s) / (4.0 * alpha_s));
    return _RLAtmoSolar.rgb * GetTransmittanceToTopAtmosphereBoundary(transmittance_texture, r, mu_s) * average_cosine_factor;
}

float3 ComputeIndirectIrradiance(sampler3D single_rayleigh_scattering_texture, sampler3D single_mie_scattering_texture,
                                 sampler3D multiple_scattering_texture, float r, float mu_s, int scattering_order)
{
    const int SAMPLE_COUNT = 32;
    const float dphi = ATMO_PI / SAMPLE_COUNT;
    const float dtheta = ATMO_PI / SAMPLE_COUNT;
    float3 result = 0.0;
    float3 omega_s = float3(sqrt(1.0 - mu_s * mu_s), 0.0, mu_s);
    [loop]
    for (int j = 0; j < SAMPLE_COUNT / 2; ++j)
    {
        float theta = (j + 0.5) * dtheta;
        [loop]
        for (int i = 0; i < 2 * SAMPLE_COUNT; ++i)
        {
            float phi = (i + 0.5) * dphi;
            float3 omega = float3(cos(phi) * sin(theta), sin(phi) * sin(theta), cos(theta));
            float domega = dtheta * dphi * sin(theta);
            float nu = dot(omega, omega_s);
            result += GetScatteringOfOrder(single_rayleigh_scattering_texture, single_mie_scattering_texture, multiple_scattering_texture,
                                           r, omega.z, mu_s, nu, false, scattering_order) * omega.z * domega;
        }
    }
    return result;
}

float3 ComputeDirectIrradianceTexture(sampler2D transmittance_texture, float2 frag_coord)
{
    float r, mu_s;
    GetRMuSFromIrradianceTextureUv(frag_coord / float2(IRRADIANCE_TEXTURE_WIDTH, IRRADIANCE_TEXTURE_HEIGHT), r, mu_s);
    return ComputeDirectIrradiance(transmittance_texture, r, mu_s);
}

float3 ComputeIndirectIrradianceTexture(sampler3D single_rayleigh_scattering_texture, sampler3D single_mie_scattering_texture,
                                        sampler3D multiple_scattering_texture, float2 frag_coord, int scattering_order)
{
    float r, mu_s;
    GetRMuSFromIrradianceTextureUv(frag_coord / float2(IRRADIANCE_TEXTURE_WIDTH, IRRADIANCE_TEXTURE_HEIGHT), r, mu_s);
    return ComputeIndirectIrradiance(single_rayleigh_scattering_texture, single_mie_scattering_texture, multiple_scattering_texture,
                                     r, mu_s, scattering_order);
}

// ---- the finished tables (the sky, the air, the light) --------------------------------------------

// Bruneton's GetCombinedScattering with separate textures: the multiple-and-Rayleigh volume and the
// single Mie volume at the same 4D point.
float3 GetCombinedScattering(sampler3D scattering_texture, sampler3D single_mie_scattering_texture, float r, float mu, float mu_s,
                             float nu, bool ray_r_mu_intersects_ground, out float3 single_mie_scattering)
{
    single_mie_scattering = GetScattering(single_mie_scattering_texture, r, mu, mu_s, nu, ray_r_mu_intersects_ground);
    return GetScattering(scattering_texture, r, mu, mu_s, nu, ray_r_mu_intersects_ground);
}

// The sky seen from a point (camera, from the planet's centre, km) along view_ray, the sun along
// sun_direction (Bruneton's GetSkyRadiance, the camera inside the air, no light shafts); its
// transmittance to space out.
float3 GetSkyRadiance(sampler2D transmittance_texture, sampler3D scattering_texture, sampler3D single_mie_scattering_texture,
                      float3 camera, float3 view_ray, float3 sun_direction, out float3 transmittance)
{
    float r = length(camera);
    float rmu = dot(camera, view_ray);
    float mu = rmu / r;
    float mu_s = dot(camera, sun_direction) / r;
    float nu = dot(view_ray, sun_direction);
    bool ray_r_mu_intersects_ground = RayIntersectsGround(r, mu);
    transmittance = ray_r_mu_intersects_ground ? 0.0 : GetTransmittanceToTopAtmosphereBoundary(transmittance_texture, r, mu);
    float3 single_mie_scattering;
    float3 scattering = GetCombinedScattering(scattering_texture, single_mie_scattering_texture, r, mu, mu_s, nu,
                                              ray_r_mu_intersects_ground, single_mie_scattering);
    return scattering * RayleighPhaseFunction(nu) + single_mie_scattering * MiePhaseFunction(MIE_G, nu);
}

#endif
