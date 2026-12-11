// All-pairs gravitational N-body step (FP32), tiled through shared memory. Positions hold the mass in w.
// 20 floating point operations per interaction by the usual convention (Nyland et al., GPU Gems 3).
layout(local_size_x = 128) in;

layout(std430, binding = 0) readonly buffer PositionsIn { vec4 positionsIn[]; };
layout(std430, binding = 1) readonly buffer VelocitiesIn { vec4 velocitiesIn[]; };
layout(std430, binding = 2) writeonly buffer PositionsOut { vec4 positionsOut[]; };
layout(std430, binding = 3) writeonly buffer VelocitiesOut { vec4 velocitiesOut[]; };

uniform uint uCount;
uniform float uDt;
uniform float uSoftening2;

shared vec4 tile[128];

void main()
{
    uint i = gl_GlobalInvocationID.x;
    vec4 self = positionsIn[i];
    vec3 acceleration = vec3(0.0);
    for (uint start = 0u; start < uCount; start += 128u)
    {
        tile[gl_LocalInvocationID.x] = positionsIn[start + gl_LocalInvocationID.x];
        memoryBarrierShared();
        barrier();
        for (int j = 0; j < 128; ++j)
        {
            vec4 other = tile[j];
            vec3 d = other.xyz - self.xyz;
            float r2 = dot(d, d) + uSoftening2;
            float inv = inversesqrt(r2);
            acceleration += d * (other.w * inv * inv * inv);
        }

        memoryBarrierShared();
        barrier();
    }

    vec3 velocity = velocitiesIn[i].xyz + acceleration * uDt;
    positionsOut[i] = vec4(self.xyz + velocity * uDt, self.w);
    velocitiesOut[i] = vec4(velocity, 0.0);
}
