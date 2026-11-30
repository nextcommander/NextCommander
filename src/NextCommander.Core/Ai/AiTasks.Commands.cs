using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace NextCommander.Core.Ai;

/// <summary>Where a suggested command goes: the program's command line (shell commands and nc_ chains) or a terminal tab.</summary>
public enum CommandTarget
{
    CommandLine,
    Terminal,
}

/// <summary>A command the AI suggests: a shell command or a chain of the program's commands, with what it does.</summary>
public sealed record CommandSuggestion(bool IsProgramCommands, string Command, string Explanation);

/// <summary>
/// The command line and the terminal (user's request, 29 November 2026): a command from a description (the program never
/// runs it by itself) and a shell's output explained. No paths or file names are sent with a description.
/// </summary>
public static partial class AiTasks
{
    /// <summary>The operating system as the AI should know it ("Windows 11 (10.0.26300)").</summary>
    public static string OperatingSystemName() =>
        (OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsLinux() ? "Linux" : RuntimeInformation.OSDescription)
        + " (" + RuntimeInformation.OSDescription.Trim() + ")";

    private static readonly JsonElement s_commandSchema = JsonElement.Parse("""
        {
          "type": "object",
          "properties": {
            "kind": { "type": "string", "enum": ["shell", "commands"] },
            "command": { "type": "string" },
            "explanation": { "type": "string" }
          },
          "required": ["kind", "command", "explanation"],
          "additionalProperties": false
        }
        """);

    /// <summary>
    /// A command for <paramref name="description"/>: for the command line also from the program's own commands
    /// (<paramref name="programCommands"/>: name and description), for a terminal only for its shell.
    /// </summary>
    public static AiRequest SuggestCommand(string description, CommandTarget target, string shell, string operatingSystem,
        IReadOnlyList<(string Name, string Description)> programCommands, string languageName)
    {
        var where = target == CommandTarget.CommandLine
            ? $"""
              the command line of NextCommander, a dual-pane file manager. A line there is either a shell command run by
              {shell} in the active panel's folder (in a new window), or a chain of the file manager's own commands
              separated by commas ("nc_SelectAll, nc_Copy"), some taking a parameter after a space ("nc_Config
              Operation/AI"). Prefer the file manager's commands when they do what is asked (kind "commands", only names
              from the list); otherwise a shell command (kind "shell"), on one line.
              """
            : $"""
              a terminal tab of NextCommander running {shell}. Answer with a command for that shell (kind "shell"); it is
              typed into the terminal for the user to check and run.
              """;
        var system = $"""
            You suggest one command for what a user describes, for {where}
            The operating system: {operatingSystem}.
            Rules: the safest command that does what is asked; nothing destructive unless it is clearly asked, and then say
            so in the explanation; no sudo / administrator rights unless needed; relative paths (the command runs in the
            current folder); no placeholders the user must fill in unless unavoidable, and then name them in the
            explanation. The explanation: one or two short sentences in {languageName} about what the command does.
            Answer only with JSON following the schema.
            """;
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Wanted: {description.Trim()}");
        if (target == CommandTarget.CommandLine && programCommands.Count > 0)
        {
            text.AppendLine().AppendLine("The file manager's commands (name: what it does):");
            foreach (var (name, about) in programCommands.OrderBy(c => c.Name, StringComparer.Ordinal))
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"{name}: {about}");
            }
        }
        return new AiRequest(system, text.ToString().TrimEnd(), s_commandSchema, 2000);
    }

    /// <summary>
    /// The suggestion of an answer to <see cref="SuggestCommand"/>; a chain may only name <paramref name="known"/> commands,
    /// and a shell command for the command line is put on one line (<paramref name="joiner"/> between its lines).
    /// </summary>
    public static CommandSuggestion ReadCommandSuggestion(string answer, CommandTarget target, Func<string, bool> known, string joiner)
    {
        var root = ParseAnswer(answer);
        string Text(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;
        var command = Text("command").Trim();
        if (command.Length == 0)
        {
            throw new AiException("The answer had no command. Try describing it differently.");
        }
        var isProgram = Text("kind") == "commands" && target == CommandTarget.CommandLine;
        if (isProgram)
        {
            var unknown = Commands.CommandRegistry.Parse(command).Select(c => c.Name).Where(n => !known(n)).ToList();
            if (unknown.Count > 0)
            {
                throw new AiException($"The answer named commands the program does not have: {string.Join(", ", unknown)}");
            }
        }
        else if (target == CommandTarget.CommandLine)
        {
            command = string.Join(joiner, command.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
        return new CommandSuggestion(isProgram, command, Text("explanation").Trim());
    }

    /// <summary>At most this much of a terminal's output goes with an explanation (the newest lines matter).</summary>
    public const int ExplainOutputChars = 6000;

    /// <summary>The end of a terminal's output explained in plain words: what went wrong and what to try.</summary>
    public static AiRequest ExplainTerminalOutput(string shell, string operatingSystem, string output, string languageName)
    {
        var system = $"""
            You help a user of a terminal ({shell} on {operatingSystem}) inside a file manager. From the end of the
            terminal's output, explain the last error or problem in plain words: what it means, the most likely cause and
            what to try (a corrected command when it is clear). When the output shows no error, say briefly what the last
            command did. Be short: a few sentences or a short list, no headings. Answer in {languageName}.
            """;
        var tail = output.TrimEnd();
        if (tail.Length > ExplainOutputChars)
        {
            tail = tail[^ExplainOutputChars..];
            var cut = tail.IndexOf('\n', StringComparison.Ordinal);
            if (cut >= 0)
            {
                tail = tail[(cut + 1)..]; // from a whole line on
            }
        }
        return new AiRequest(system, "The end of the terminal's output:\n" + tail, MaxTokens: 2000);
    }
}
