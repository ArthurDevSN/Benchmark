// Forward lighting shared by the 3D scenes: ambient, a directional sun (optionally shadowed, PCF) and point lights
// with a smooth range cut-off (Blinn-Phong).
#define MAX_LIGHTS 32

uniform vec3 uCameraPos;
uniform vec3 uSunDirection;
uniform vec3 uSunColor;
uniform int uLightCount;
uniform vec4 uLightPos[MAX_LIGHTS];
uniform vec4 uLightColor[MAX_LIGHTS];
uniform int uShadows;
uniform int uPcfRadius;
uniform float uShadowTexel;
uniform sampler2DShadow uShadowMap;
uniform vec3 uFogColor;
uniform float uFogDensity;

float shadowFactor(vec4 shadowCoord)
{
    if (uShadows == 0)
    {
        return 1.0;
    }

    vec3 coord = shadowCoord.xyz / shadowCoord.w * 0.5 + 0.5;
    if (coord.x <= 0.0 || coord.x >= 1.0 || coord.y <= 0.0 || coord.y >= 1.0 || coord.z >= 1.0)
    {
        return 1.0;
    }

    float sum = 0.0;
    for (int y = -uPcfRadius; y <= uPcfRadius; ++y)
    {
        for (int x = -uPcfRadius; x <= uPcfRadius; ++x)
        {
            sum += texture(uShadowMap, vec3(coord.xy + vec2(float(x), float(y)) * uShadowTexel, coord.z - 0.0015));
        }
    }

    float side = float(2 * uPcfRadius + 1);
    return sum / (side * side);
}

vec3 shade(vec3 albedo, vec3 n, vec3 world, vec4 shadowCoord, float shininess, float specular)
{
    vec3 v = normalize(uCameraPos - world);
    vec3 color = albedo * vec3(0.10, 0.11, 0.14);
    float sun = max(dot(n, uSunDirection), 0.0);
    if (sun > 0.0)
    {
        vec3 h = normalize(uSunDirection + v);
        color += shadowFactor(shadowCoord) * uSunColor * (albedo * sun + vec3(specular * pow(max(dot(n, h), 0.0), shininess)));
    }

    for (int i = 0; i < uLightCount; ++i)
    {
        vec3 toLight = uLightPos[i].xyz - world;
        float d2 = max(dot(toLight, toLight), 1e-4);
        float range = uLightPos[i].w;
        float window = max(1.0 - d2 / (range * range), 0.0);
        float attenuation = window * window / (1.0 + d2);
        vec3 l = toLight * inversesqrt(d2);
        float diffuse = max(dot(n, l), 0.0);
        vec3 h = normalize(l + v);
        float highlight = specular * pow(max(dot(n, h), 0.0), shininess);
        color += uLightColor[i].rgb * (uLightColor[i].w * attenuation) * (albedo * diffuse + vec3(highlight));
    }

    return color;
}

vec3 finish(vec3 color, vec3 world)
{
    float fog = exp(-uFogDensity * length(uCameraPos - world));
    color = mix(uFogColor, color, fog);
    return pow(max(color, vec3(0.0)), vec3(1.0 / 2.2));
}
