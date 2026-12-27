using System;
using System.Globalization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace DTech.LinkGuard.Editor.Update
{
    internal static class PackageCompatibility
    {
        private static readonly Regex _editorVersion = new(
            @"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)([abfp])([1-9][0-9]*)\z");
        private static readonly Regex _minimumVersion = new(@"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z");

        public static bool IsCompatible(string json, UpdateTarget target, string editorVersion)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new InvalidOperationException("Missing release package manifest.");
            }

            using XmlDictionaryReader reader = JsonReaderWriterFactory.CreateJsonReader(
                Encoding.UTF8.GetBytes(json), XmlDictionaryReaderQuotas.Max);
            XDocument document = XDocument.Load(reader);
            XElement manifest = document.Root;
            if (manifest == null || (string)manifest.Attribute("type") != "object" ||
                ReadString(manifest, "name") != InstalledPackage.PackageName ||
                ReadString(manifest, "version") != target.Version.ToString())
            {
                throw new InvalidOperationException("The release package manifest has a different name or version.");
            }

            string unity = ReadString(manifest, "unity");
            string release = ReadString(manifest, "unityRelease");
            if (unity == null)
            {
                return true;
            }

            if (!_minimumVersion.IsMatch(unity))
            {
                throw new InvalidOperationException("Invalid minimum Unity version in package manifest.");
            }

            // No patch requirement means any editor in the specified major/minor series.
            return Compare(editorVersion, unity + "." + (release ?? "0a1")) >= 0;
        }

        private static string ReadString(XElement element, string name)
        {
            string result = null;
            foreach (XElement field in element.Elements(name))
            {
                if (result != null || (string)field.Attribute("type") != "string")
                {
                    throw new InvalidOperationException($"Invalid '{name}' in package manifest.");
                }

                result = field.Value;
            }

            return result;
        }

        private static int Compare(string actual, string required)
        {
            Match editor = _editorVersion.Match(actual ?? string.Empty);
            Match minimum = _editorVersion.Match(required);
            if (!editor.Success || !minimum.Success)
            {
                throw new InvalidOperationException("Unsupported Unity editor version or package requirement.");
            }

            for (int group = 1; group <= 5; group++)
            {
                int result = group == 4
                    ? Stage(editor.Groups[group].Value).CompareTo(Stage(minimum.Groups[group].Value))
                    : ParseNumber(editor.Groups[group].Value).CompareTo(ParseNumber(minimum.Groups[group].Value));
                if (result != 0)
                {
                    return result;
                }
            }

            return 0;
        }

        private static int ParseNumber(string value) => int.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);

        private static int Stage(string value) => value switch
        {
            "a" => 0,
            "b" => 1,
            "f" => 2,
            "p" => 3,
            _ => throw new InvalidOperationException("Unknown Unity release stage."),
        };
    }
}
