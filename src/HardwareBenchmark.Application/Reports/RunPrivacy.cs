using System.Text.Json.Nodes;
using HardwareBenchmark.Domain.Results;

namespace HardwareBenchmark.Application.Reports;

/// <summary>
/// Privacy rules for stored and exported results. Hardware identifiers are never stored raw (see
/// <see cref="Devices.DeviceIdentityFactory"/>); the user's home directory and user name are removed from every text
/// of a run when it is recorded; the host name is kept only in the local history and removed from exports unless the
/// user enables it.
/// </summary>
public static class RunPrivacy
{
    /// <summary>Replaces the home directory (and the user name in removable media paths) by "~" in every string.</summary>
    public static BenchmarkRun RemoveUserPaths(BenchmarkRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var replacements = UserPathReplacements();
        if (replacements.Count == 0)
        {
            return run;
        }

        var changed = false;
        var copy = ReportSerializer.Transform(run, root => changed = Rewrite(root, replacements));
        return changed ? copy : run;
    }

    /// <summary>Copy of the run prepared for export.</summary>
    public static BenchmarkRun ForExport(BenchmarkRun run, bool includeHostName)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (includeHostName || run.Hardware.System.HostName is null)
        {
            return run;
        }

        return ReportSerializer.Transform(run, root =>
        {
            if (root["hardware"]?["system"] is JsonObject system)
            {
                system.Remove("hostName");
            }
        });
    }

    internal static List<(string From, string To)> UserPathReplacements()
    {
        var list = new List<(string, string)>();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify);
        if (!string.IsNullOrEmpty(home) && home.Length > 3)
        {
            list.Add((home.TrimEnd('/', '\\'), "~"));
        }

        var user = Environment.UserName;
        if (!string.IsNullOrEmpty(user) && user.Length > 1)
        {
            list.Add(($"/media/{user}/", "/media/~/"));
            list.Add(($"/run/media/{user}/", "/run/media/~/"));
            list.Add(($"/Volumes/{user}", "/Volumes/~"));
        }

        return list;
    }

    private static bool Rewrite(JsonNode? node, List<(string From, string To)> replacements)
    {
        var changed = false;
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(p => p.Key).ToList())
                {
                    if (obj[key] is JsonValue value && value.TryGetValue<string>(out var text))
                    {
                        var rewritten = Replace(text, replacements);
                        if (!ReferenceEquals(rewritten, text))
                        {
                            obj[key] = rewritten;
                            changed = true;
                        }
                    }
                    else
                    {
                        changed |= Rewrite(obj[key], replacements);
                    }
                }

                break;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    if (array[i] is JsonValue value && value.TryGetValue<string>(out var text))
                    {
                        var rewritten = Replace(text, replacements);
                        if (!ReferenceEquals(rewritten, text))
                        {
                            array[i] = rewritten;
                            changed = true;
                        }
                    }
                    else
                    {
                        changed |= Rewrite(array[i], replacements);
                    }
                }

                break;
        }

        return changed;
    }

    private static string Replace(string text, List<(string From, string To)> replacements)
    {
        var result = text;
        var comparison = OperatingSystem.IsLinux() || OperatingSystem.IsAndroid() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        foreach (var (from, to) in replacements)
        {
            if (result.Contains(from, comparison))
            {
                result = result.Replace(from, to, comparison);
            }
        }

        return result;
    }
}
