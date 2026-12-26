using System;

namespace DTech.LinkGuard.Editor.Update
{
    [Serializable]
    internal sealed class UpdateSkipState
    {
        public bool SkipAlways;
        public string SkippedVersion;
    }
}
