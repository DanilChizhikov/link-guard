using System;

namespace DTech.LinkGuard.Editor
{
    [Serializable]
    internal sealed class BatchAssembly
    {
        public string name;
        public string source;
        public string origin;
        public bool disabledByDefine;
        public string[] types;
    }
}
