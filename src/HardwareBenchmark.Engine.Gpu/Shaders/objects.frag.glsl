in vec3 vWorld;
in vec3 vNormal;
in vec3 vAlbedo;
in vec4 vShadowCoord;

out vec4 fragColor;

void main()
{
    vec3 n = normalize(vNormal);
    fragColor = vec4(finish(shade(vAlbedo, n, vWorld, vShadowCoord, 48.0, 0.6), vWorld), 1.0);
}
