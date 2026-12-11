// Particle fountains: each particle is a camera-facing quad (triangle strip, gl_VertexID 0..3). Its emitter, launch
// velocity, lifetime and age derive from the instance id and the frame time (ballistic motion under gravity).
uniform mat4 uViewProj;
uniform vec3 uCameraRight;
uniform vec3 uCameraUp;
uniform float uTime;
uniform int uEmitters;

out vec2 vCorner;
out vec3 vColor;
out float vFade;

void main()
{
    uint id = uint(gl_InstanceID);
    vec2 corner = vec2(float(gl_VertexID & 1), float((gl_VertexID >> 1) & 1)) * 2.0 - 1.0;
    int emitter = gl_InstanceID % uEmitters;
    float ring = 2.0 + 4.0 * float(emitter % 4);
    float theta = float(emitter) * 2.3999632 + uTime * 0.15;
    vec3 origin = vec3(cos(theta) * ring, 0.0, sin(theta) * ring);
    float life = 2.0 + 2.0 * hb_rand(id * 6u + 1u);
    float age = mod(uTime + hb_rand(id * 6u + 2u) * life, life);
    vec3 velocity = vec3((hb_rand(id * 6u + 3u) - 0.5) * 2.5, 6.0 + 4.0 * hb_rand(id * 6u + 4u), (hb_rand(id * 6u + 5u) - 0.5) * 2.5);
    vec3 position = origin + velocity * age + vec3(0.0, -4.9, 0.0) * age * age;
    position.y = abs(position.y);
    float size = 0.04 + 0.08 * hb_rand(id * 6u);
    vec3 world = position + (uCameraRight * corner.x + uCameraUp * corner.y) * size;
    gl_Position = uViewProj * vec4(world, 1.0);
    vCorner = corner;
    vColor = hb_palette(float(emitter) / float(uEmitters) + 0.1 * hb_rand(id * 6u + 1u));
    vFade = 1.0 - age / life;
}
