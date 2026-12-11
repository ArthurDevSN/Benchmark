// Textured, tinted, alpha-blended sprite (2×2 texture atlas, mipmapped).
uniform sampler2D uAtlas;

in vec2 vUv;
in vec4 vTint;
flat in int vCell;

out vec4 fragColor;

void main()
{
    vec2 cell = vec2(float(vCell & 1), float(vCell >> 1));
    vec4 texel = texture(uAtlas, (cell + vUv) * 0.5);
    fragColor = vec4(texel.rgb * vTint.rgb, texel.a * vTint.a);
}
