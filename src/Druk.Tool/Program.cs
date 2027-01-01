using System.Reflection;
using System.Text;
using Druk.Tool;

return Commands.Run(args);

namespace Druk.Tool
{
    /// <summary>The command line.</summary>
    internal static class Commands
    {
        private static string Version => typeof(Commands).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "";

        public static int Run(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            if (args is [] or ["help" or "--help" or "-h" or "-?"])
            {
                Console.Out.Write(Help());
                return args.Length == 0 ? 2 : 0;
            }
            if (args is ["--version"])
            {
                Console.Out.WriteLine(Version);
                return 0;
            }
            if (args[0] == "mcp")
            {
                var folder = Path.GetFullPath(args.Length > 1 ? args[1] : ".");
                if (args.Length > 2 || !Directory.Exists(folder)) return Say(new(false, args.Length > 2 ? "After mcp there may be one folder." : $"There is no folder '{folder}'."), 2);
                using var input = Console.OpenStandardInput();
                using var output = Console.OpenStandardOutput();
                new Server(new Files(folder, confined: true), folder, Version).Run(input, output);
                return 0;
            }
            var files = new Files(".", confined: false);
            var names = new List<string>();
            var known = args[0] switch { "make" => Setting.OfDocuments, "join" => [.. Setting.OfPages, new("password", ""), new("turn", ""), new("replace", "") { IsFlag = true }], "info" => [new("password", "")], "read" => [new("first", ""), new("last", ""), new("markdown", "") { IsFlag = true }, new("text", "") { IsFlag = true }], "revise" or "compare" => [new("author", ""), new("replace", "") { IsFlag = true }], _ => null };
            if (known is null) return Say(new(false, $"There is no command '{args[0]}'. 'druk help' lists them."), 2);
            var settings = new Dictionary<string, string>();
            for (var i = 1; i < args.Length; i++)
            {
                if (args[i].StartsWith('-') && args[i] != "-" && !args[i].StartsWith("--", StringComparison.Ordinal)) return Say(new(false, $"There is no setting '{args[i]}'. 'druk help' lists them."), 2);
                if (!args[i].StartsWith("--", StringComparison.Ordinal))
                {
                    names.Add(args[i]);
                    continue;
                }
                var (name, value) = args[i].IndexOf('=') is > 0 and var equals ? (args[i][2..equals], args[i][(equals + 1)..]) : (args[i][2..], null);
                if (Array.Find(known, one => one.Name == name) is not { } setting) return Say(new(false, $"There is no setting '--{name}'. 'druk help' lists them."), 2);
                if (setting.IsFlag ? value is not null : value is null && ++i == args.Length) return Say(new(false, setting.IsFlag ? $"--{name} takes no value." : $"The value after --{name} is missing."), 2);
                settings[name] = setting.IsFlag ? "" : value ?? args[i];
            }
            switch (args[0])
            {
                case "make" when names.Count is 1 or 2:
                    var output = names.Count == 2 ? names[1] : names[0] == "-" ? "document.pdf" : Path.ChangeExtension(names[0], ".pdf");
                    if (names[0] == "-") return Say(Report.Make(files, files, new StreamReader(Console.OpenStandardInput(), Encoding.UTF8).ReadToEnd(), output, settings, true));
                    if (files.Read(names[0], out var problem) is not { } bytes) return Say(new(false, problem));
                    if (Path.GetFullPath(output) == Path.GetFullPath(names[0])) return Say(new(false, "The text and the new file are the same file."), 2);
                    return Say(Report.Make(files, files.Beside(names[0]), Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'), output, settings, true));
                case "join" when names.Count > 1:
                    if (settings.GetValueOrDefault("turn", "0") is var said && !int.TryParse(said, out var turn)) return Say(new(false, $"'{said}' is not a number of degrees."), 2);
                    return Say(Joining.Join(files, [.. names.Skip(1).Select(name => Piece(name) with { Turn = turn, Password = settings.GetValueOrDefault("password") })], names[0], settings, settings.ContainsKey("replace")));
                case "read" when names.Count == 1 && (settings.ContainsKey("markdown") || settings.ContainsKey("text")):
                    if (settings.Count > 1) return Say(new(false, "--markdown and --text give all of the file, so neither goes with another setting."), 2);
                    return Say(Wording.Whole(files, names[0], settings.ContainsKey("markdown")));
                case "read" when names.Count == 1:
                    if (!int.TryParse(settings.GetValueOrDefault("first", "1"), out var first) || !int.TryParse(settings.GetValueOrDefault("last", "0"), out var last)) return Say(new(false, "After --first and --last there is the number of a paragraph."), 2);
                    return Say(Wording.Read(files, names[0], first, settings.ContainsKey("last") ? last : null, all: true));
                case "revise" when names.Count == 3:
                    if (files.Read(names[1], out var missing) is not { } edits) return Say(new(false, missing));
                    return Say(Wording.Revise(files, names[0], names[2], Encoding.UTF8.GetString(edits).TrimStart('\uFEFF'), settings.GetValueOrDefault("author"), settings.ContainsKey("replace")));
                case "compare" when names.Count == 3: return Say(Wording.Compare(files, names[0], names[1], names[2], settings.GetValueOrDefault("author"), settings.ContainsKey("replace")));
                case "info" when names.Count > 0: return names.Max(name => Say(Joining.Describe(files, name, settings.GetValueOrDefault("password"))));
                default: return Say(new(false, "The names of the files are missing. 'druk help' tells more."), 2);
            }
        }

        /// <summary>A file, perhaps with pages after a colon: <c>scan.pdf:2-5,8</c>.</summary>
        internal static Piece Piece(string text)
        {
            var colon = text.LastIndexOf(':');
            return colon > 1 && colon < text.Length - 1 && !text.AsSpan(colon + 1).ContainsAnyExcept("0123456789-,") ? new(text[..colon], text[(colon + 1)..]) : new(text);
        }

        private static int Say(Outcome outcome, int code = 1)
        {
            (outcome.Done ? Console.Out : Console.Error).WriteLine(outcome.Text);
            return outcome.Done ? 0 : code;
        }

        private static string Help()
        {
            var text = new StringBuilder($"""
                druk {Version}: makes PDF, Word and PNG files from Markdown, works on the pages of PDF files and changes Word files of others

                druk make report.md [report.pdf, .docx or .png] [settings]
                druk join new.pdf one.pdf two.pdf:2-5,8 [settings]      whole files, or pages after a colon
                druk make new.md changes.docx --since old.md            what has changed, for Word or as PDF
                druk join all.pdf one.pdf two.pdf --contents            a bundle with a list and a label on every page
                druk info file.pdf [--password text]
                druk read contract.docx [--first 1] [--last 200]        what a Word file of others says, paragraph by paragraph
                druk read contract.docx --markdown                      all of it as Markdown, with the changes and comments in it; --text for the words alone
                druk revise contract.docx edits.json new.docx           puts changes and comments in; Word shows them as such
                druk compare old.docx new.docx changes.docx             what the new one says otherwise, as changes in the old one
                druk mcp [folder]                                       serves language models; they see nothing but the folder

                Settings of make:

                """);
            foreach (var setting in Setting.OfDocuments) Line(setting);
            text.Append("\nSettings of join:\n");
            foreach (var setting in Setting.OfPages) Line(setting);
            Line(new("password", "What opens the files, if they are locked."));
            Line(new("turn", "By how many degrees the pages are turned to the right: 90, 180 or 270."));
            Line(new("replace", "The new file, which comes first, may replace one that is there.") { IsFlag = true });
            text.Append("\nSettings of revise and compare:\n");
            Line(new("author", "Whose changes they are, as Word shows it."));
            Line(new("replace", "The new file, which comes last, may replace one that is there.") { IsFlag = true });
            return text.ToString().ReplaceLineEndings();

            void Line(Setting setting) => text.Append("  --").Append((setting.Name + (setting.IsFlag ? "" : setting.Choices is null ? " text" : " " + string.Join('|', setting.Choices))).PadRight(24)).Append(setting.About).Append('\n');
        }
    }
}
