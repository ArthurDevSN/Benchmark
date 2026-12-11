// Terrain patches: 4 control points per grid cell, generated from gl_VertexID (no vertex buffer).
uniform int uPatches;
uniform float uExtent;

out vec2 vCoord;

void main()
{
    int patchIndex = gl_VertexID / 4;
    int corner = gl_VertexID % 4;
    vec2 cell = vec2(float(patchIndex % uPatches), float(patchIndex / uPatches));
    vec2 offset = vec2(float(corner & 1), float(corner >> 1));
    vCoord = ((cell + offset) / float(uPatches) * 2.0 - 1.0) * uExtent;
    gl_Position = vec4(vCoord.x, 0.0, vCoord.y, 1.0);
}
