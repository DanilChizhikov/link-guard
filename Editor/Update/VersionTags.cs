using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DTech.LinkGuard.Editor.Update
{
    internal static class VersionTags
    {
        private static readonly Regex _installedVersion = new(
            @"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?\z");

        public static bool TryParseInstalled(string value, out Version version, out bool prerelease)
        {
            version = null;
            prerelease = false;
            Match match = _installedVersion.Match(value ?? string.Empty);
            if (!match.Success)
            {
                return false;
            }

            if (match.Groups[4].Success)
            {
                foreach (string identifier in match.Groups[4].Value.Split('.'))
                {
                    if (identifier.Length > 1 && identifier[0] == '0' && IsNumeric(identifier))
                    {
                        return false;
                    }
                }

                prerelease = true;
            }

            version = Parse($"{match.Groups[1].Value}.{match.Groups[2].Value}.{match.Groups[3].Value}");
            return version != null;
        }

        public static bool IsNewer(Version stable, Version current, bool prerelease)
        {
            return stable != null && current != null && (stable > current || (prerelease && stable == current));
        }

        private static bool IsNumeric(string value)
        {
            foreach (char symbol in value)
            {
                if (symbol < '0' || symbol > '9')
                {
                    return false;
                }
            }

            return true;
        }

        public static Version Parse(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag))
            {
                return null;
            }

            string value = tag.Trim();
            if (value.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                value = value.Substring(1);
            }

            string[] parts = value.Split('.');
            if (parts.Length != 3 ||
                !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major) ||
                !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minor) ||
                !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int patch))
            {
                return null;
            }

            var version = new Version(major, minor, patch);
            return value == version.ToString() ? version : null;
        }

        public static UpdateTarget Select(UpdateTarget current, string reference)
        {
            Version version = Parse(reference);
            if (version == null || reference.Trim() != reference)
            {
                return current;
            }

            if (current == null || version > current.Version ||
                (version == current.Version && reference == $"v{version}"))
            {
                return new UpdateTarget(version, reference);
            }

            return current;
        }
    }
}
