// Displacement: fractal value noise (5 octaves) evaluated per generated vertex, normal by central differences.
layout(quads, equal_spacing, ccw) in;

uniform mat4 uViewProj;
uniform float uTime;
uniform float uHeight;

in vec2 tcCoord[];
out vec3 teWorld;
out vec3 teNormal;

float valueNoise(vec2 p)
{
    vec2 cell = floor(p);
    vec2 f = p - cell;
    vec2 u = f * f * (3.0 - 2.0 * f);
    uvec2 c = uvec2(ivec2(cell) + ivec2(32768));
    float a = hb_rand(c.x * 1973u + c.y * 9277u);
    float b = hb_rand((c.x + 1u) * 1973u + c.y * 9277u);
    float d = hb_rand(c.x * 1973u + (c.y + 1u) * 9277u);
    float e = hb_rand((c.x + 1u) * 1973u + (c.y + 1u) * 9277u);
    return mix(mix(a, b, u.x), mix(d, e, u.x), u.y);
}

float terrainHeight(vec2 p)
{
    vec2 q = p * 0.09 + vec2(uTime * 0.05, 0.0);
    float amplitude = 1.0;
    float sum = 0.0;
    for (int octave = 0; octave < 5; ++octave)
    {
        sum += amplitude * valueNoise(q);
        q = q * 2.03 + vec2(17.1, 9.2);
        amplitude *= 0.5;
    }

    return (sum - 0.9) * uHeight;
}

void main()
{
    vec2 a = mix(tcCoord[0], tcCoord[1], gl_TessCoord.x);
    vec2 b = mix(tcCoord[2], tcCoord[3], gl_TessCoord.x);
    vec2 xz = mix(a, b, gl_TessCoord.y);
    float e = 0.05;
    float h = terrainHeight(xz);
    vec3 n = vec3(terrainHeight(xz - vec2(e, 0.0)) - terrainHeight(xz + vec2(e, 0.0)), 2.0 * e,
                  terrainHeight(xz - vec2(0.0, e)) - terrainHeight(xz + vec2(0.0, e)));
    teWorld = vec3(xz.x, h, xz.y);
    teNormal = normalize(n);
    gl_Position = uViewProj * vec4(teWorld, 1.0);
}
