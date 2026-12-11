// Fills a buffer with the deterministic pattern hb_hash(word index + seed); the CPU checks samples of the copy.
layout(local_size_x = 128) in;

layout(std430, binding = 0) writeonly buffer Target { uvec4 target[]; };

uniform uint uCount;
uniform uint uFirstWord;
uniform uint uSeed;

void main()
{
    uint stride = gl_NumWorkGroups.x * gl_WorkGroupSize.x;
    for (uint i = gl_GlobalInvocationID.x; i < uCount; i += stride)
    {
        uint word = uFirstWord + i * 4u;
        target[i] = uvec4(hb_hash(word + uSeed), hb_hash(word + 1u + uSeed), hb_hash(word + 2u + uSeed), hb_hash(word + 3u + uSeed));
    }
}
