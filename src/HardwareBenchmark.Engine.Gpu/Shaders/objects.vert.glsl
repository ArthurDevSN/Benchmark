// Field of instanced objects (spheres and tori) on a grid. Each instance bobs and spins; everything derives from the
// instance id and the frame time. uMirror = -1 renders the planar reflection (mirrored across y = 0).
layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec3 aNormal;

uniform mat4 uViewProj;
uniform mat4 uLightViewProj;
uniform float uTime;
uniform int uGrid;
uniform float uSpacing;
uniform int uInstanceOffset;
uniform float uMirror;

out vec3 vWorld;
out vec3 vNormal;
out vec3 vAlbedo;
out vec4 vShadowCoord;

void main()
{
    int index = gl_InstanceID + uInstanceOffset;
    uint id = uint(index);
    int column = index % uGrid;
    int row = index / uGrid;
    float middle = float(uGrid - 1) * 0.5;
    vec3 center = vec3((float(column) - middle) * uSpacing, 0.0, (float(row) - middle) * uSpacing);
    center.xz += (vec2(hb_rand(id * 8u), hb_rand(id * 8u + 1u)) - 0.5) * uSpacing * 0.3;
    center.y = uSpacing * (0.65 + 0.2 * sin(uTime * (0.8 + hb_rand(id * 8u + 3u)) + hb_rand(id * 8u + 4u) * 6.2831853));
    float scale = uSpacing * (0.25 + 0.12 * hb_rand(id * 8u + 2u));
    float angle = uTime * (hb_rand(id * 8u + 5u) - 0.5) * 2.0 + float(index);
    float c = cos(angle);
    float s = sin(angle);
    mat3 spin = mat3(c, 0.0, -s, 0.0, 1.0, 0.0, s, 0.0, c);
    mat3 tilt = mat3(1.0, 0.0, 0.0, 0.0, 0.825, 0.565, 0.0, -0.565, 0.825);
    mat3 rotation = spin * tilt;
    vec3 world = center + rotation * (aPosition * scale);
    vec3 normal = rotation * aNormal;
    world.y *= uMirror;
    normal.y *= uMirror;
    vWorld = world;
    vNormal = normal;
    vAlbedo = hb_palette(hb_rand(id * 8u + 6u));
    vShadowCoord = uLightViewProj * vec4(world, 1.0);
    gl_Position = uViewProj * vec4(world, 1.0);
}
