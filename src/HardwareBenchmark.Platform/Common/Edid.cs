namespace HardwareBenchmark.Platform.Common;

/// <summary>Minimal EDID 1.x parser: monitor name and preferred (first detailed) timing.</summary>
internal static class Edid
{
    public sealed record Info(string? Name, string? Manufacturer, int Width, int Height, double? RefreshRateHz);

    public static Info? Parse(ReadOnlySpan<byte> edid)
    {
        ReadOnlySpan<byte> header = [0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00];
        if (edid.Length < 128 || !edid[..8].SequenceEqual(header))
        {
            return null;
        }

        var id = (edid[8] << 8) | edid[9];
        var manufacturer = new string([(char)('A' - 1 + ((id >> 10) & 0x1F)), (char)('A' - 1 + ((id >> 5) & 0x1F)), (char)('A' - 1 + (id & 0x1F))]);
        string? name = null;
        int width = 0, height = 0;
        double? refresh = null;
        for (var offset = 54; offset <= 108; offset += 18)
        {
            var d = edid.Slice(offset, 18);
            var pixelClock = (d[0] | (d[1] << 8)) * 10_000.0;
            if (pixelClock > 0)
            {
                if (width != 0)
                {
                    continue;
                }

                var hActive = d[2] | ((d[4] & 0xF0) << 4);
                var hBlank = d[3] | ((d[4] & 0x0F) << 8);
                var vActive = d[5] | ((d[7] & 0xF0) << 4);
                var vBlank = d[6] | ((d[7] & 0x0F) << 8);
                width = hActive;
                height = vActive;
                var total = (double)(hActive + hBlank) * (vActive + vBlank);
                if (total > 0)
                {
                    refresh = Math.Round(pixelClock / total, 2);
                }
            }
            else if (d[3] == 0xFC)
            {
                var text = d.Slice(5, 13);
                var end = text.IndexOf((byte)0x0A);
                name = System.Text.Encoding.ASCII.GetString(end >= 0 ? text[..end] : text).Trim();
            }
        }

        return new Info(name, manufacturer, width, height, refresh);
    }
}
