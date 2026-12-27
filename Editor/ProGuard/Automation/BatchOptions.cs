using System;
using System.Collections.Generic;

namespace DTech.LinkGuard.Editor
{
    internal sealed class BatchOptions
    {
        public string Command { get; private set; } = "help";
        public string ReportPath { get; private set; }
        public bool Apply { get; private set; }
        public bool Overwrite { get; private set; }
        public bool IncludeExternal { get; private set; }
        public List<string> Assemblies { get; } = new();
        public List<string> Scopes { get; } = new();

        public static BatchOptions Parse(string[] arguments)
        {
            BatchOptions options = ParseArguments(arguments);
            options.Validate();
            return options;
        }

        internal static string ParseReportPath(string[] arguments)
        {
            string path = null;
            for (int i = 0; i < arguments.Length; i++)
            {
                if (arguments[i] != "-linkGuardReport")
                    continue;

                if (path != null)
                    throw new ArgumentException("Specify at most one report path.");

                path = ReadValue(arguments, ref i);
                if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Report path must end with .json.");
            }

            return path;
        }

        internal static BatchOptions ParseArguments(string[] arguments)
        {
            var options = new BatchOptions { ReportPath = ParseReportPath(arguments) };
            bool commandSeen = false;
            for (int i = 0; i < arguments.Length; i++)
            {
                switch (arguments[i])
                {
                    case "-linkGuardCommand":
                        if (commandSeen)
                        {
                            throw new ArgumentException("Specify exactly one -linkGuardCommand.");
                        }
                        options.Command = ReadValue(arguments, ref i);
                        commandSeen = true;
                        break;
                    case "-linkGuardReport":
                        ReadValue(arguments, ref i);
                        break;
                    case "-linkGuardApply":
                        options.Apply = true;
                        break;
                    case "-linkGuardOverwrite":
                        options.Overwrite = true;
                        break;
                    case "-linkGuardIncludeExternal":
                        options.IncludeExternal = true;
                        break;
                    case "-linkGuardAssembly":
                        options.Assemblies.Add(ReadValue(arguments, ref i));
                        break;
                    case "-linkGuardScope":
                        options.Scopes.Add(ReadValue(arguments, ref i));
                        break;
                    default:
                        if (arguments[i].StartsWith("-linkGuard", StringComparison.OrdinalIgnoreCase))
                        {
                            throw new ArgumentException("Unknown Link Guard argument: " + arguments[i]);
                        }
                        break;
                }
            }

            return options;
        }

        internal void Validate()
        {
            switch (Command)
            {
                case "help":
                case "scan":
                    if (Apply)
                        throw new ArgumentException("This command is read-only.");
                    break;
                case "generate":
                    if (Assemblies.Count == 0)
                        throw new ArgumentException("Generate requires at least one -linkGuardAssembly.");
                    break;
                case "merge":
                case "validate":
                case "sync":
                case "proguard":
                    break;
                default:
                    throw new ArgumentException("Unknown Link Guard command: " + Command);
            }

            if (Overwrite && !Apply)
                throw new ArgumentException("-linkGuardOverwrite requires -linkGuardApply.");
            if (Assemblies.Count > 0 && Command != "generate")
                throw new ArgumentException("-linkGuardAssembly is only supported by generate.");
            if ((IncludeExternal || Scopes.Count > 0) && Command != "sync")
                throw new ArgumentException("Scope options are only supported by sync.");
        }

        private static string ReadValue(string[] arguments, ref int index)
        {
            if (index + 1 >= arguments.Length || arguments[index + 1].StartsWith("-", StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(arguments[index + 1]))
            {
                throw new ArgumentException("Missing value for " + arguments[index]);
            }

            return arguments[++index];
        }
    }
}
