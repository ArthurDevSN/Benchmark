uniform vec3 uCameraPos;
uniform vec3 uSunDirection;
uniform float uHeight;

in vec3 teWorld;
in vec3 teNormal;

out vec4 fragColor;

void main()
{
    vec3 n = normalize(teNormal);
    float slope = 1.0 - n.y;
    float height = teWorld.y / max(uHeight, 1e-3);
    vec3 grass = vec3(0.20, 0.42, 0.16);
    vec3 rock = vec3(0.42, 0.38, 0.33);
    vec3 snow = vec3(0.92, 0.94, 0.97);
    vec3 albedo = mix(grass, rock, smoothstep(0.25, 0.55, slope));
    albedo = mix(albedo, snow, smoothstep(0.55, 0.75, height) * (1.0 - smoothstep(0.45, 0.75, slope)));
    float diffuse = max(dot(n, uSunDirection), 0.0);
    vec3 color = albedo * (vec3(0.16, 0.18, 0.22) + vec3(1.0, 0.95, 0.85) * diffuse);
    float fog = exp(-0.006 * length(uCameraPos - teWorld));
    color = mix(vec3(0.62, 0.70, 0.80), color, fog);
    fragColor = vec4(pow(color, vec3(1.0 / 2.2)), 1.0);
}
