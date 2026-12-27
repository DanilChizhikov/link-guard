using System;

namespace DTech.LinkGuard.Editor
{
    [Serializable]
    internal sealed class BatchReport
    {
        public int schemaVersion = 1;
        public string command;
        public string buildTarget;
        public bool success = true;
        public bool preview = true;
        public bool changed;
        public bool fileChanged;
        public bool settingsChanged;
        public bool settingsWritten;
        public bool reportingFailed;
        public bool written;
        public string outputPath;
        public string content;
        public string message;
        public string[] details = Array.Empty<string>();
        public BatchAssembly[] assemblies = Array.Empty<BatchAssembly>();
    }
}
