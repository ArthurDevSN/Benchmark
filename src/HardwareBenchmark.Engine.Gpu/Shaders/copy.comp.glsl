// Device memory copy, 16 bytes per element, grid-stride loop (any buffer size, any work group count).
layout(local_size_x = 128) in;

layout(std430, binding = 0) readonly buffer Source { uvec4 source[]; };
layout(std430, binding = 1) writeonly buffer Destination { uvec4 destination[]; };

uniform uint uCount;

void main()
{
    uint stride = gl_NumWorkGroups.x * gl_WorkGroupSize.x;
    for (uint i = gl_GlobalInvocationID.x; i < uCount; i += stride)
    {
        destination[i] = source[i];
    }
}
