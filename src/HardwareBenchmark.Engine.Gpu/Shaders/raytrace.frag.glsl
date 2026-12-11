// Ray tracing in a fragment shader (analytic spheres and a plane, hard sun shadows, mirror bounces). This is
// shader-based ray tracing on the programmable pipeline, NOT hardware ray tracing: no RT cores or ray tracing API is
// used. The CPU reference in RayTraceScene.cs implements the same algorithm to validate sampled pixels.
#define MAX_SPHERES 32

uniform vec2 uResolution;
uniform vec3 uEye;
uniform vec3 uRight;
uniform vec3 uUp;
uniform vec3 uForward;
uniform float uTanHalfFov;
uniform int uSphereCount;
uniform vec4 uSpheres[MAX_SPHERES];
uniform vec4 uMaterials[MAX_SPHERES];
uniform int uBounces;
uniform int uSamples;
uniform vec3 uSun;

out vec4 fragColor;

const float FAR = 1e9;

// Nearest hit along the ray: t, surface normal, albedo and reflectivity. Returns false on a miss.
bool nearest(vec3 ro, vec3 rd, out float tHit, out vec3 normal, out vec3 albedo, out float reflectivity)
{
    tHit = FAR;
    int hitSphere = -1;
    for (int i = 0; i < uSphereCount; ++i)
    {
        vec3 oc = ro - uSpheres[i].xyz;
        float b = dot(oc, rd);
        float c = dot(oc, oc) - uSpheres[i].w * uSpheres[i].w;
        float h = b * b - c;
        if (h > 0.0)
        {
            float t = -b - sqrt(h);
            if (t > 1e-3 && t < tHit)
            {
                tHit = t;
                hitSphere = i;
            }
        }
    }

    if (rd.y < -1e-6)
    {
        float t = -ro.y / rd.y;
        if (t > 1e-3 && t < tHit)
        {
            tHit = t;
            hitSphere = -2;
        }
    }

    if (hitSphere == -1)
    {
        return false;
    }

    vec3 p = ro + rd * tHit;
    if (hitSphere == -2)
    {
        normal = vec3(0.0, 1.0, 0.0);
        float checker = mod(floor(p.x) + floor(p.z), 2.0);
        albedo = mix(vec3(0.25), vec3(0.85), checker);
        reflectivity = 0.25;
    }
    else
    {
        normal = (p - uSpheres[hitSphere].xyz) / uSpheres[hitSphere].w;
        albedo = uMaterials[hitSphere].rgb;
        reflectivity = uMaterials[hitSphere].w;
    }

    return true;
}

bool occluded(vec3 ro, vec3 rd)
{
    for (int i = 0; i < uSphereCount; ++i)
    {
        vec3 oc = ro - uSpheres[i].xyz;
        float b = dot(oc, rd);
        float c = dot(oc, oc) - uSpheres[i].w * uSpheres[i].w;
        float h = b * b - c;
        if (h > 0.0 && -b - sqrt(h) > 1e-3)
        {
            return true;
        }
    }

    return false;
}

vec3 sky(vec3 rd)
{
    float t = 0.5 * (rd.y + 1.0);
    vec3 color = mix(vec3(0.90, 0.85, 0.80), vec3(0.35, 0.55, 0.90), t);
    return color + vec3(4.0) * pow(max(dot(rd, uSun), 0.0), 256.0);
}

vec3 trace(vec3 ro, vec3 rd)
{
    vec3 color = vec3(0.0);
    vec3 throughput = vec3(1.0);
    for (int bounce = 0; bounce <= uBounces; ++bounce)
    {
        float t;
        vec3 n;
        vec3 albedo;
        float reflectivity;
        if (!nearest(ro, rd, t, n, albedo, reflectivity))
        {
            color += throughput * sky(rd);
            break;
        }

        vec3 p = ro + rd * t + n * 1e-3;
        float ndl = max(dot(n, uSun), 0.0);
        float lit = (ndl > 0.0 && !occluded(p, uSun)) ? ndl : 0.0;
        color += throughput * albedo * (0.12 + 0.88 * lit) * (1.0 - reflectivity);
        throughput *= albedo * reflectivity;
        ro = p;
        rd = reflect(rd, n);
        if (max(throughput.r, max(throughput.g, throughput.b)) < 0.01)
        {
            break;
        }
    }

    return color;
}

void main()
{
    vec3 sum = vec3(0.0);
    float aspect = uResolution.x / uResolution.y;
    for (int s = 0; s < uSamples; ++s)
    {
        // Fixed sub-pixel pattern (1, 2 or 4 samples): deterministic super-sampling.
        vec2 offset = uSamples == 1 ? vec2(0.0) : vec2(float(s & 1) - 0.5, float((s >> 1) & 1) - 0.5) * 0.5;
        vec2 ndc = (gl_FragCoord.xy + offset) / uResolution * 2.0 - 1.0;
        vec3 rd = normalize(uForward + uRight * (ndc.x * aspect * uTanHalfFov) + uUp * (ndc.y * uTanHalfFov));
        sum += trace(uEye, rd);
    }

    fragColor = vec4(pow(sum / float(uSamples), vec3(1.0 / 2.2)), 1.0);
}
