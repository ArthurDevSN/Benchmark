layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec3 aNormal;

uniform mat4 uViewProj;
uniform mat4 uLightViewProj;

out vec3 vWorld;
out vec4 vShadowCoord;

void main()
{
    vWorld = aPosition;
    vShadowCoord = uLightViewProj * vec4(aPosition, 1.0);
    gl_Position = uViewProj * vec4(aPosition, 1.0);
}
