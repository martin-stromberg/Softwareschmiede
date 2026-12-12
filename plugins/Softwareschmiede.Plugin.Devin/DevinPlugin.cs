using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Domain.Abstractions;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;

namespace Softwareschmiede.Infrastructure.Plugins;

/// <summary>Devin-CLI Plugin fuer KI-gestuetzte Entwicklung.</summary>
public sealed class DevinPlugin : CliAiPluginBase, IIssueTemplateTextGenerator
{
    private const string ExecutablePathSettingKey = "ExecutablePath";

    private static readonly Lazy<string> _devinExecutablePath = new(FindDevinExecutable);

    private readonly ICredentialStore _credentialStore;
    private readonly ILogger<DevinPlugin> _logger;

    /// <inheritdoc/>
    public override string PluginName => "Devin CLI";

    /// <inheritdoc/>
    public override string ProviderFilePrefix => "devin";

    /// <inheritdoc/>
    public override string PluginPrefix => "Softwareschmiede.Devin";

    /// <inheritdoc/>
    public override PluginType PluginType => PluginType.DevelopmentAutomation;

    /// <inheritdoc/>
    public override string PluginSymbol => "🤖";

    /// <inheritdoc/>
    public override TerminalProviderCapabilities TerminalCapabilities =>
        TerminalProviderCapabilities.RequiresPty | TerminalProviderCapabilities.SupportsPty | TerminalProviderCapabilities.SupportsAcp;

    /// <summary>Empirisch ermittelte Verzögerung für den Devin-Submit: Die Devin CLI (v3000.11.x,
    /// crossterm/chisel-TUI) wertet ein <c>\r</c>, das im selben Eingabe-Read wie der Prompttext
    /// ankommt, als Zeilenumbruch (Paste-Semantik) — nicht als Enter-Submit. Erst ein zeitlich
    /// getrennt gesendetes CR wird als Tastatur-Enter erkannt (gemessen an kurzen Prompts: 50 ms
    /// noch im selben Batch, ab ~75 ms separat; 200 ms als Sicherheitsmarge unter Last).
    /// Achtung: Das nötige Abstands-Fenster wächst mit der Eingabegröße — bei ~10 KB Prompt liegt
    /// die Schwelle bei ~300–400 ms, bei ~20–30 KB bei ~0,7–1,1 s (ConPTY-vermessen); ein fester
    /// Delay allein reicht für große SCM-Prompts daher nicht — siehe
    /// <see cref="PromptSubmitRepeatCount"/>.</summary>
    /// <inheritdoc/>
    public override TimeSpan PromptSubmitDelay => TimeSpan.FromMilliseconds(200);

    /// <summary>Wiederholte Submit-Versuche: Weil das für den Devin-Submit nötige Abstands-Fenster
    /// von der Prompt-Größe abhängt und streut, wird der Submit-<c>\r</c> mehrfach wiederholt
    /// (erster Versuch nach <see cref="PromptSubmitDelay"/>, dann alle
    /// <see cref="PromptSubmitRepeatInterval"/>). Empirisch (ConPTY, devin.exe v3000.11.92):
    /// kurzer Prompt → Versuch 1, ~10 KB → Versuch 2, ~20–30 KB → Versuch 3 bei 400-ms-Abstand;
    /// 7 Wiederholungen decken bis ~3 s nach dem letzten Text-Batch ab. Verschluckte Versuche
    /// erzeugen nur einen Zeilenumbruch im Entwurf; Versuche nach einem bereits erfolgten Submit
    /// wirken als Enter auf leerem/bearbeitendem Prompt und werden ignoriert (vermessen).</summary>
    /// <inheritdoc/>
    public override int PromptSubmitRepeatCount => 7;

    /// <inheritdoc/>
    public override TimeSpan PromptSubmitRepeatInterval => TimeSpan.FromMilliseconds(400);

    /// <inheritdoc/>
    public override IReadOnlyList<PluginSettingGroup> GetSettingGroups() =>
    [
        new PluginSettingGroup("Ausfuehrung",
        [
            new PluginSettingField(
                Key: ExecutablePathSettingKey,
                Label: "Devin CLI Pfad",
                FieldType: PluginSettingFieldType.Text,
                Placeholder: "C:\\Program Files\\Devin\\devin.exe",
                Description: "Optionaler absoluter Pfad zur devin-Executable. Ohne Angabe wird devin ueber PATH gestartet.",
                IsRequired: false)
        ]),
        new PluginSettingGroup("CLI-Konfiguration",
        [
            new PluginSettingField(
                Key: "CommandLineParameters",
                Label: "Kommandozeilenparameter",
                FieldType: PluginSettingFieldType.CommandLineParameters,
                Description: "Zusaetzliche Parameter fuer den devin-CLI-Aufruf, z. B. --continue, --resume, --model oder --permission-mode. Im ACP-Modus werden nur die Optionen als Startflags uebernommen, die der acp-Unterbefehl kennt (--model, --agent-type, --refusal-fallback, --process-model, --cloud). Ein konfigurierter Berechtigungsmodus wie --permission-mode bypass wird stattdessen nach dem ACP-Handshake protokollseitig als Session-Modus aktiviert.",
                IsRequired: false)
        ]),
        new PluginSettingGroup("Session",
        [
            new PluginSettingField(
                Key: "SessionMode",
                Label: "Session-Modus",
                FieldType: PluginSettingFieldType.Enum,
                EnumOptions: ["Konsole", "ACP"],
                DefaultValue: "Konsole",
                Description: "ACP zeigt die Arbeit von Devin als strukturierten Chat mit Nachrichten, Werkzeugen und Rückfragen. Konsole ist die bewährte bisherige Ansicht und bleibt der sichere Fallback. Die Auswahl wird nach dem Speichern beim nächsten Start der KI verwendet; bei Startproblemen mit ACP können Sie hier jederzeit auf Konsole zurückwechseln.",
                IsRequired: false)
        ])
    ];

    /// <summary>Erstellt eine neue Instanz des <see cref="DevinPlugin"/>.</summary>
    public DevinPlugin(
        ICredentialStore credentialStore,
        ILogger<DevinPlugin> logger)
    {
        _credentialStore = credentialStore;
        _logger = logger;
    }

    /// <inheritdoc/>
    public override Task<string?> GetCliHelpTextAsync(CancellationToken ct = default)
        => RunHelpCommandAsync(GetDevinCommand(), ct);

    /// <inheritdoc/>
    public override bool SupportsSessionContinuation() => true;

    /// <inheritdoc/>
    public override async Task<bool> CheckHealthAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("Pruefe Devin-CLI-Plugin-Health.");
        return await CheckHealthWithVersionCommandAsync(GetDevinCommand(), ct);
    }

    /// <inheritdoc/>
    public override Task<AcpSessionSpec?> GetAcpSessionSpecAsync(string localRepoPath, string? parameters = null, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = GetDevinCommand(),
            Arguments = "acp",
            WorkingDirectory = localRepoPath,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        var commandLineParameters = _credentialStore.GetCredential($"{PluginPrefix}.CommandLineParameters");
        AppendAcpCompatibleCommandLineParameters(psi, commandLineParameters);
        var spec = BuildAcpSessionSpec(psi, parameters) with
        {
            RequestedSessionModeId = ResolveRequestedAcpSessionMode(commandLineParameters),
        };
        return Task.FromResult<AcpSessionSpec?>(spec);
    }

    /// <summary>Optionen des <c>devin acp</c>-Unterbefehls, die einen Wert erwarten
    /// (Stand: devin.exe v3000.16, <c>devin acp --help</c>).</summary>
    private static readonly ISet<string> AcpValueOptions = new HashSet<string>(StringComparer.Ordinal)
    {
        "--agent-type",
        "--model",
        "--refusal-fallback",
        "--process-model",
    };

    /// <summary>Boolsche Optionen des <c>devin acp</c>-Unterbefehls ohne Wert.</summary>
    private static readonly ISet<string> AcpBooleanOptions = new HashSet<string>(StringComparer.Ordinal)
    {
        "--cloud",
    };

    /// <summary>Hängt von den konfigurierten Kommandozeilenparametern nur die Optionen an, die der
    /// <c>devin acp</c>-Unterbefehl kennt. Die übrigen Parameter gelten dem interaktiven Konsolen-Modus
    /// (z. B. <c>--permission-mode</c>, <c>--respect-workspace-trust</c>, <c>--continue</c>) und lassen
    /// den acp-Prozess sonst mit einem clap-Parsefehler (ExitCode 2) sofort wieder beenden — die
    /// Berechtigungssteuerung läuft im ACP-Modus über das Protokoll, nicht über Startflags.
    /// Nicht abwärts kompatible Whitelisting-Richtung ist bewusst fail-safe: Unbekanntes wird verworfen
    /// (der Start gelingt) statt durchgereicht (der Start bricht).</summary>
    private void AppendAcpCompatibleCommandLineParameters(ProcessStartInfo psi, string? commandLineParameters)
    {
        if (string.IsNullOrWhiteSpace(commandLineParameters))
            return;

        var tokens = commandLineParameters.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var kept = new List<string>();
        var dropped = new List<string>();
        var index = 0;
        while (index < tokens.Length)
        {
            var token = tokens[index];
            var isLongOption = token.StartsWith("--", StringComparison.Ordinal);
            var flagName = isLongOption && token.Contains('=', StringComparison.Ordinal)
                ? token[..token.IndexOf('=', StringComparison.Ordinal)]
                : token;

            if (isLongOption && (AcpValueOptions.Contains(flagName) || AcpBooleanOptions.Contains(flagName)))
            {
                kept.Add(token);
                if (AcpValueOptions.Contains(flagName)
                    && !token.Contains('=', StringComparison.Ordinal)
                    && index + 1 < tokens.Length)
                {
                    kept.Add(tokens[index + 1]);
                    index += 2;
                    continue;
                }
                index++;
                continue;
            }

            // Verworfene Option: Ein folgender Wert-Token ohne eigenes Minus-Präfix gehört
            // erfahrungsgemäß zur Option und würde als verwaistes Positionsargument den clap-Parse
            // genauso brechen (--permission-mode dangerous, --respect-workspace-trust false).
            dropped.Add(token);
            if (isLongOption
                && !token.Contains('=', StringComparison.Ordinal)
                && index + 1 < tokens.Length
                && !tokens[index + 1].StartsWith('-'))
            {
                dropped.Add(tokens[index + 1]);
                index += 2;
                continue;
            }
            index++;
        }

        if (dropped.Count > 0)
        {
            _logger.LogWarning(
                "Kommandozeilenparameter {DroppedParameters} sind mit 'devin acp' nicht kompatibel und werden im ACP-Modus verworfen.",
                string.Join(" ", dropped));
        }

        if (kept.Count > 0)
        {
            psi.Arguments = $"{psi.Arguments} {string.Join(" ", kept)}";
        }
    }

    private static string? ResolveRequestedAcpSessionMode(string? commandLineParameters)
    {
        if (string.IsNullOrWhiteSpace(commandLineParameters))
            return null;

        var tokens = commandLineParameters.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string? requestedMode = null;
        for (var index = 0; index < tokens.Length; index++)
        {
            string? value = null;
            if (string.Equals(tokens[index], "--permission-mode", StringComparison.Ordinal)
                && index + 1 < tokens.Length)
            {
                value = tokens[index + 1];
            }
            else if (tokens[index].StartsWith("--permission-mode=", StringComparison.Ordinal))
            {
                value = tokens[index]["--permission-mode=".Length..];
            }

            if (string.IsNullOrWhiteSpace(value))
                continue;

            var normalized = value.Trim().Trim('"', '\'').ToLowerInvariant();
            requestedMode = normalized switch
            {
                "dangerous" or "yolo" => "bypass",
                "normal" or "auto" => null,
                { Length: > 0 } mode => mode,
                _ => null,
            };
        }

        return requestedMode;
    }

    /// <inheritdoc/>
    public Task<string> FillIssueTemplateAsync(string templateBody, string? originalRequirement, CancellationToken ct = default)
    {
        var invocation = BuildIssueTemplateFillInvocation(templateBody, originalRequirement);
        return RunOneShotTextGenerationAsync(invocation.ProcessStartInfo, null, ct);
    }

    internal (ProcessStartInfo ProcessStartInfo, string? StandardInput) BuildIssueTemplateFillInvocation(
        string templateBody,
        string? originalRequirement)
    {
        var psi = new ProcessStartInfo
        {
            FileName = GetDevinCommand(),
            WorkingDirectory = Path.GetTempPath(),
        };

        psi.ArgumentList.Add("-p");
        psi.ArgumentList.Add(BuildIssueTemplateFillPrompt(templateBody, originalRequirement));
        psi.ArgumentList.Add("--respect-workspace-trust");
        psi.ArgumentList.Add("false");

        var commandLineParameters = _credentialStore.GetCredential($"{PluginPrefix}.CommandLineParameters");
        if (!string.IsNullOrWhiteSpace(commandLineParameters))
        {
            foreach (var part in commandLineParameters.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                psi.ArgumentList.Add(part);
            }
        }

        return (psi, null);
    }

    /// <inheritdoc/>
    protected override ProcessStartInfo BuildProcessStartInfo(string localRepoPath, string? parameters)
    {
        _logger.LogInformation(
            "DevinPlugin BuildProcessStartInfo (Repo: {RepoPath}, Parameters: {Parameters}).",
            localRepoPath,
            parameters);

        var psi = new ProcessStartInfo
        {
            FileName = GetDevinCommand(),
            WorkingDirectory = localRepoPath,
            UseShellExecute = false,
            CreateNoWindow = false,
        };

        if (!string.IsNullOrWhiteSpace(parameters))
        {
            psi.Arguments = parameters;
        }

        AppendCommandLineParameters(psi, _credentialStore, PluginPrefix);

        return psi;
    }

    private string GetDevinCommand()
        => ResolveExecutablePath(_credentialStore, PluginPrefix, _devinExecutablePath.Value);

    private static string FindDevinExecutable()
    {
        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathVar.Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(dir))
            {
                continue;
            }

            foreach (var ext in new[] { ".exe", ".cmd", ".bat", string.Empty })
            {
                var candidate = Path.Combine(dir.Trim(), $"devin{ext}");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return OperatingSystem.IsWindows() ? "devin.exe" : "devin";
    }
}
