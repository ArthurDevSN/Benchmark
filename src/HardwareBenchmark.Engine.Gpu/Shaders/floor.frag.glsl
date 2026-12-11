// Checkered floor. With reflections enabled it blends the mirrored scene (rendered to a texture) with animated
// ripples, a Fresnel term and a small blur kernel (uReflectionTaps samples).
uniform int uReflections;
uniform sampler2D uReflection;
uniform vec2 uViewport;
uniform int uReflectionTaps;
uniform float uTime;

in vec3 vWorld;
in vec4 vShadowCoord;

out vec4 fragColor;

void main()
{
    vec2 cell = floor(vWorld.xz * 0.5);
    float checker = mod(cell.x + cell.y, 2.0);
    vec3 albedo = mix(vec3(0.18, 0.20, 0.23), vec3(0.55, 0.56, 0.60), checker);
    vec3 color = shade(albedo, vec3(0.0, 1.0, 0.0), vWorld, vShadowCoord, 32.0, 0.25);
    if (uReflections != 0)
    {
        vec2 ripple = vec2(sin(vWorld.x * 3.1 + uTime * 2.0), cos(vWorld.z * 2.7 + uTime * 1.7)) * 0.004;
        vec2 uv = gl_FragCoord.xy / uViewport + ripple;
        vec3 reflected = vec3(0.0);
        for (int i = 0; i < uReflectionTaps; ++i)
        {
            float a = float(i) * 2.3999632;
            reflected += texture(uReflection, uv + vec2(cos(a), sin(a)) * (float(i) * 0.0012)).rgb;
        }

        // The reflection texture holds gamma-encoded colour: decode before blending in linear space.
        reflected = pow(reflected / float(uReflectionTaps), vec3(2.2));
        vec3 v = normalize(uCameraPos - vWorld);
        float fresnel = 0.25 + 0.75 * pow(1.0 - max(v.y, 0.0), 5.0);
        color = mix(color, reflected, 0.8 * fresnel);
    }

    fragColor = vec4(finish(color, vWorld), 1.0);
}
