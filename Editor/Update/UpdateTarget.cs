using System;

namespace DTech.LinkGuard.Editor.Update
{
    internal sealed class UpdateTarget
    {
        public Version Version { get; }
        public string Reference { get; }

        public UpdateTarget(Version version, string reference)
        {
            Version = version;
            Reference = reference;
        }
    }
}
