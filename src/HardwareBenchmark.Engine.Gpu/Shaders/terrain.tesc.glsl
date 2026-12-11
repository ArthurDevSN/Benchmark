// Uniform tessellation level per patch (the preset sets it): the work per frame is fixed.
layout(vertices = 4) out;

uniform float uLevel;

in vec2 vCoord[];
out vec2 tcCoord[];

void main()
{
    tcCoord[gl_InvocationID] = vCoord[gl_InvocationID];
    if (gl_InvocationID == 0)
    {
        gl_TessLevelOuter[0] = uLevel;
        gl_TessLevelOuter[1] = uLevel;
        gl_TessLevelOuter[2] = uLevel;
        gl_TessLevelOuter[3] = uLevel;
        gl_TessLevelInner[0] = uLevel;
        gl_TessLevelInner[1] = uLevel;
    }
}
