// Soft round particle, additive blending (ONE, ONE).
in vec2 vCorner;
in vec3 vColor;
in float vFade;

out vec4 fragColor;

void main()
{
    float d = dot(vCorner, vCorner);
    if (d > 1.0)
    {
        discard;
    }

    float a = (1.0 - d) * (1.0 - d) * vFade;
    fragColor = vec4(vColor * a, a);
}
