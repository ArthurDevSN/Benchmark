// Shared helpers, included in every stage after the #version line (and the GLSL ES precision statements).
// Everything procedural derives from integer hashes, so every frame is a pure function of its index.

// Low-bias 32-bit integer hash (C. Wellons). Unsigned arithmetic wraps identically on every driver.
uint hb_hash(uint x)
{
    x ^= x >> 16;
    x *= 0x7feb352du;
    x ^= x >> 15;
    x *= 0x846ca68bu;
    x ^= x >> 16;
    return x;
}

// Uniform value in [0, 1) with 24 bits of resolution.
float hb_rand(uint x)
{
    return float(hb_hash(x) >> 8) * (1.0 / 16777216.0);
}

// Smooth colour ramp (cosine palette).
vec3 hb_palette(float t)
{
    return vec3(0.55) + vec3(0.45) * cos(6.2831853 * (vec3(0.0, 0.33, 0.67) + vec3(t)));
}
