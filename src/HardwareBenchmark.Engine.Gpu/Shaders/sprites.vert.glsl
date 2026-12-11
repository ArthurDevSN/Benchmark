// 2D sprites: one instanced quad (triangle strip, gl_VertexID 0..3) per sprite. Position, motion, size, rotation and
// tint derive from the instance id; sprites bounce inside the viewport.
uniform float uTime;
uniform float uSize;
uniform vec2 uAspect;

out vec2 vUv;
out vec4 vTint;
flat out int vCell;

void main()
{
    uint id = uint(gl_InstanceID);
    vec2 corner = vec2(float(gl_VertexID & 1), float((gl_VertexID >> 1) & 1)) * 2.0 - 1.0;
    vec2 start = vec2(hb_rand(id * 8u), hb_rand(id * 8u + 1u)) * 2.0 - 1.0;
    vec2 velocity = (vec2(hb_rand(id * 8u + 2u), hb_rand(id * 8u + 3u)) - 0.5) * 0.6;
    vec2 p = start + velocity * uTime;
    p = abs(mod(p + 1.0, 4.0) - 2.0) - 1.0;
    float scale = uSize * (0.5 + hb_rand(id * 8u + 4u));
    float angle = hb_rand(id * 8u + 5u) * 6.2831853 + uTime * (hb_rand(id * 8u + 6u) - 0.5) * 3.0;
    float c = cos(angle);
    float s = sin(angle);
    vec2 offset = mat2(c, s, -s, c) * corner * scale;
    gl_Position = vec4(p + offset * uAspect, 0.0, 1.0);
    vUv = corner * 0.5 + 0.5;
    vTint = vec4(hb_palette(hb_rand(id * 8u + 7u)), 0.45 + 0.5 * hb_rand(id * 8u + 4u));
    vCell = int(id % 4u);
}
