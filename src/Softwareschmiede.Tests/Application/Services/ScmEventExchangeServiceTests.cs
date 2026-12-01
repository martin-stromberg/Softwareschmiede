using System.Diagnostics;
using System.Text.Json;
using FluentAssertions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.TestSupport;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Exercises the real workspace-local exchange including Git exclusion and hostile messages.</summary>
public sealed class ScmEventExchangeServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "scm-channel-tests-" + Guid.NewGuid().ToString("N"));
    private readonly ScmEventExchangeProtocol _protocol = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Erstellt ein isoliertes Repository, ohne Anmeldedaten oder Remote.</summary>
    public ScmEventExchangeServiceTests()
    {
        Directory.CreateDirectory(_root);
        Git("init", "--quiet");
    }

    /// <summary>Der vollständige Originaltext ist JSON-Dateninhalt und niemals Terminal-Steuerbytes.</summary>
    [Fact]
    public async Task Prepare_ExcludesChannelAndEscapesAllTerminalControls()
    {
        var body = "\"remote\"\r\n" + new string(Enumerable.Range(0, 160).Where(value => value < 32 || value >= 127).Select(value => (char)value).ToArray());
        var request = Request(body);
        var attempt = await _protocol.PrepareAsync(request, _root, TestContext.Current.CancellationToken);
        attempt.Prompt.Any(char.IsControl).Should().BeFalse();
        using var document = JsonDocument.Parse(attempt.Prompt);
        document.RootElement.GetProperty("request").GetProperty("body").GetString().Should().Be(body);
        JsonSerializer.Deserialize<ScmExchangeRequest>(await File.ReadAllTextAsync(attempt.RequestPath, TestContext.Current.CancellationToken), Json).Should().Be(request);
        Git("check-ignore", "--", attempt.RequestPath).Should().Contain("request.json");
        Git("ls-files", "--", ScmEventExchangeProtocol.DirectoryName).Should().BeEmpty();
        Git("status", "--porcelain").Should().BeEmpty();
    }

    /// <summary>Ein konfigurierter Anhang erscheint als eigenes promptSuffix-Feld nur im Prompt —
    /// request.json und der unveränderliche Auftrag bleiben frei davon; Zeilenumbrüche bleiben JSON-Daten.</summary>
    [Fact]
    public async Task Prepare_PromptSuffixAppearsOnlyInPrompt_NotInStoredRequest()
    {
        var suffix = "Bearbeitungsregeln:\nImmer Tests ausführen.";
        var request = Request();
        var attempt = await _protocol.PrepareAsync(request, _root, TestContext.Current.CancellationToken, promptSuffix: suffix);
        attempt.PromptSuffix.Should().Be(suffix);
        attempt.Prompt.Any(char.IsControl).Should().BeFalse("der Anhang muss einzeilig im JSON-Prompt kodiert bleiben");
        using var document = JsonDocument.Parse(attempt.Prompt);
        document.RootElement.GetProperty("promptSuffix").GetString().Should().Be(suffix);
        document.RootElement.GetProperty("request").GetProperty("body").GetString().Should().Be(request.Body);
        JsonSerializer.Deserialize<ScmExchangeRequest>(await File.ReadAllTextAsync(attempt.RequestPath, TestContext.Current.CancellationToken), Json).Should().Be(request);
    }

    /// <summary>Ohne Anhang bleibt der Prompt unverändert: Es gibt kein leeres promptSuffix-Feld.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Prepare_EmptyPromptSuffix_OmitsField(string? suffix)
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken, promptSuffix: suffix);
        using var document = JsonDocument.Parse(attempt.Prompt);
        document.RootElement.TryGetProperty("promptSuffix", out _).Should().BeFalse();
    }

    /// <summary>Die lokale Kanalprobe ist kein SCM-Ereignis und erhält grundsätzlich keinen Anhang.</summary>
    [Fact]
    public void AccessProbePrompt_NeverCarriesAPromptSuffix()
    {
        var probe = new ScmExchangeAccessProbe(Guid.NewGuid(), "nonce", "fingerprint",
            Path.Combine(_root, "probe"), []);
        using var document = JsonDocument.Parse(ScmEventExchangeProtocol.BuildAccessProbePrompt(probe));
        document.RootElement.TryGetProperty("promptSuffix", out _).Should().BeFalse();
    }

    /// <summary>Der Sitzungsname steht als erstes Feld im Probe-Prompt und wird in der Anweisung als
    /// Sitzungstitel benannt; Sonderzeichen bleiben JSON-kodiert, die Probe-Pfade unverändert.</summary>
    [Fact]
    public void AccessProbePrompt_WithSessionName_NameTheSession()
    {
        var probe = new ScmExchangeAccessProbe(Guid.NewGuid(), "nonce", "fingerprint",
            Path.Combine(_root, "probe"), []);
        var prompt = ScmEventExchangeProtocol.BuildAccessProbePrompt(probe, "  Neues Spiel: \"Vokabel-Quiz\"\n(Multiple Choice) ");
        prompt.Should().NotContain("\n");
        using var document = JsonDocument.Parse(prompt);
        var first = document.RootElement.EnumerateObject().First();
        first.Name.Should().Be("sessionName");
        first.Value.GetString().Should().Be("Neues Spiel: \"Vokabel-Quiz\"\n(Multiple Choice)");
        document.RootElement.GetProperty("instruction").GetString().Should().Contain("sessionName").And.Contain("Titel der Sitzung");
        document.RootElement.GetProperty("challengePath").GetString().Should().Be(probe.ChallengePath);
    }

    /// <summary>Ohne Namen bleibt der Probe-Prompt ohne Namensfeld.</summary>
    /// <param name="sessionName">Fehlender oder leerer Sitzungsname.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void AccessProbePrompt_WithoutSessionName_HasNoNameField(string? sessionName)
    {
        var probe = new ScmExchangeAccessProbe(Guid.NewGuid(), "nonce", "fingerprint",
            Path.Combine(_root, "probe"), []);
        using var document = JsonDocument.Parse(ScmEventExchangeProtocol.BuildAccessProbePrompt(probe, sessionName));
        document.RootElement.TryGetProperty("sessionName", out _).Should().BeFalse();
        document.RootElement.GetProperty("instruction").GetString().Should().NotContain("sessionName");
    }

    /// <summary>Ein belegter oder verfolgter Kanal wird niemals überschrieben.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Prepare_PreservesForeignAndTrackedContents(bool tracked)
    {
        var directory = Directory.CreateDirectory(Path.Combine(_root, ScmEventExchangeProtocol.DirectoryName));
        var path = Path.Combine(directory.FullName, "foreign.txt");
        await File.WriteAllTextAsync(path, "belongs to the user", TestContext.Current.CancellationToken);
        if (tracked) Git("add", "--", path);
        var prepare = () => _protocol.PrepareAsync(Request(), _root);
        await prepare.Should().ThrowAsync<IOException>();
        (await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken)).Should().Be("belongs to the user");
    }

    /// <summary>Two stable observations are required for direct Write publication.</summary>
    [Fact]
    public async Task Read_DoesNotExecutePartialOrFirstObservedMessages()
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        var request = attempt.Request;
        var path = Path.Combine(attempt.DirectoryPath, "accepted.json");
        await File.WriteAllTextAsync(path, "{\"protocolVersion\":", TestContext.Current.CancellationToken);
        (await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken)).Accepted.Should().BeNull();
        await Write(path, new ScmExchangeAccepted(1, request.EventId, request.AttemptId, request.CliRunId));
        (await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken)).Accepted.Should().BeNull();
        (await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken)).Accepted.Should().NotBeNull();
        (await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken)).Complete.Should().BeNull("acceptance does not imply completion");
    }

    /// <summary>Responses cannot change remote targets or correlate to another delivery attempt.</summary>
    [Theory]
    [InlineData("event")]
    [InlineData("attempt")]
    [InlineData("run")]
    [InlineData("version")]
    [InlineData("target")]
    public async Task Read_RejectsInvalidCorrelationAndUnknownRemoteTargets(string invalid)
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        var request = attempt.Request;
        var id = Guid.NewGuid();
        var data = new Dictionary<string, object?>
        {
            ["protocolVersion"] = invalid == "version" ? 2 : 1,
            ["eventId"] = invalid == "event" ? Guid.NewGuid() : request.EventId,
            ["attemptId"] = invalid == "attempt" ? Guid.NewGuid() : request.AttemptId,
            ["cliRunId"] = invalid == "run" ? Guid.NewGuid() : request.CliRunId,
            ["actionId"] = id,
            ["kind"] = "comment",
            ["body"] = "reply",
        };
        if (invalid == "target") data["url"] = "https://example.invalid/another-repository";
        await Write(Path.Combine(attempt.DirectoryPath, "actions", id + ".json"), data);
        await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        var result = await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        result.Actions.Should().BeEmpty();
        result.Diagnostic.Should().BeNull("korrigierbare Dateifehler wandern in FileErrors, nicht in die Kanaldiagnose");
        var error = Assert.Single(result.FileErrors);
        error.File.Should().Be("actions/" + id + ".json");
        error.Kind.Should().Be(invalid == "target" ? "parse" : "schema",
            "Fremdfelder scheitern an der Deserialisierung, Korrelationsverstöße an der fachlichen Prüfung");
    }

    /// <summary>Mutated request data never authorizes a later response — Host-Integrität bleibt
    /// eine kanalweite Diagnose ohne korrigierbaren Dateieintrag.</summary>
    [Fact]
    public async Task Read_ModifiedRequest_RemainsChannelDiagnostic()
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        await Write(attempt.RequestPath, attempt.Request with { OriginUrl = "https://example.invalid/changed" });
        var result = await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        result.Diagnostic.Should().Contain("verändert");
        result.FileErrors.Should().BeEmpty();
    }

    /// <summary>Ein stabil abgelegtes, syntaktisch ungültiges accepted.json wird als
    /// korrigierbarer Parse-Fehler je Datei gemeldet — mit Parser-Position, ohne Kanaldiagnose.</summary>
    [Fact]
    public async Task Read_InvalidAcceptedJson_ReportsParseFileError()
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(attempt.DirectoryPath, "accepted.json"),
            "{\"protocolVersion\":1,\"eventId\":", TestContext.Current.CancellationToken);
        await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        var result = await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        result.Accepted.Should().BeNull();
        result.Diagnostic.Should().BeNull();
        var error = Assert.Single(result.FileErrors);
        error.File.Should().Be("accepted.json");
        error.Kind.Should().Be("parse");
        error.LineNumber.Should().NotBeNull();
        error.BytePositionInLine.Should().NotBeNull();
    }

    /// <summary>Fachliche Verstöße je Antwortdatei (Korrelation, Aktionskennung, Aktionsart,
    /// Aktionsdateiname, Abschluss-Mengenregel) werden als schema-Fehler der benannten Datei gemeldet.</summary>
    [Theory]
    [InlineData("correlation")]
    [InlineData("actionId")]
    [InlineData("kind")]
    [InlineData("fileName")]
    [InlineData("completion")]
    public async Task Read_SchemaViolation_ReportsSchemaFileError(string violation)
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        var request = attempt.Request;
        var actionId = Guid.NewGuid();
        var expectedFile = violation is "correlation" or "completion" ? "complete.json"
            : violation == "fileName" ? "actions/not-a-guid.json"
            : "actions/" + actionId + ".json";
        switch (violation)
        {
            case "correlation":
                await Write(Path.Combine(attempt.DirectoryPath, "complete.json"),
                    new ScmExchangeComplete(1, Guid.NewGuid(), request.AttemptId, request.CliRunId, [], false, Report: "fertig."));
                break;
            case "actionId":
                await Write(Path.Combine(attempt.DirectoryPath, "actions", actionId + ".json"),
                    new ScmExchangeAction(1, request.EventId, request.AttemptId, request.CliRunId,
                        Guid.NewGuid(), "comment", Body: "reply"));
                break;
            case "kind":
                await Write(Path.Combine(attempt.DirectoryPath, "actions", actionId + ".json"),
                    new ScmExchangeAction(1, request.EventId, request.AttemptId, request.CliRunId,
                        actionId, "bogus", Body: "reply"));
                break;
            case "fileName":
                await Write(Path.Combine(attempt.DirectoryPath, "actions", "not-a-guid.json"),
                    new ScmExchangeAction(1, request.EventId, request.AttemptId, request.CliRunId,
                        Guid.NewGuid(), "comment", Body: "reply"));
                break;
            case "completion":
                await Write(Path.Combine(attempt.DirectoryPath, "complete.json"),
                    new ScmExchangeComplete(1, request.EventId, request.AttemptId, request.CliRunId, []));
                break;
        }
        await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        var result = await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        result.Diagnostic.Should().BeNull();
        var error = Assert.Single(result.FileErrors);
        error.File.Should().Be(expectedFile);
        error.Kind.Should().Be("schema");
    }

    /// <summary>Mischlage: Eine einzelne ungültige Aktionsdatei blockiert weder die Annahme
    /// noch die übrigen validen Aktionen desselben Reads — nur sie selbst landet in FileErrors.</summary>
    [Fact]
    public async Task Read_InvalidActionFile_KeepsValidMessages()
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        var request = attempt.Request;
        await Write(Path.Combine(attempt.DirectoryPath, "accepted.json"),
            new ScmExchangeAccepted(1, request.EventId, request.AttemptId, request.CliRunId));
        var validId = Guid.NewGuid();
        await Write(Path.Combine(attempt.DirectoryPath, "actions", validId + ".json"),
            new ScmExchangeAction(1, request.EventId, request.AttemptId, request.CliRunId, validId, "comment", Body: "ok"));
        var invalidId = Guid.NewGuid();
        await File.WriteAllTextAsync(Path.Combine(attempt.DirectoryPath, "actions", invalidId + ".json"),
            "{\"protocolVersion\":", TestContext.Current.CancellationToken);
        await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        var result = await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        result.Diagnostic.Should().BeNull();
        result.Accepted.Should().NotBeNull();
        result.Actions.Should().ContainSingle().Which.ActionId.Should().Be(validId);
        var error = Assert.Single(result.FileErrors);
        error.File.Should().Be("actions/" + invalidId + ".json");
        error.Kind.Should().Be("parse");
    }

    /// <summary>Eine übergroße Antwortdatei ist ein kanalweiter Integritätsfehler (Diagnostic) —
    /// niemals ein korrigierbarer FileError; das Limit gilt in der Vorprüfung wie beim Lesen
    /// (<see cref="ScmEventExchangeProtocol.MaximumMessageBytes"/>).</summary>
    [Fact]
    public async Task Read_OversizedResponseFile_RemainsChannelDiagnostic()
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(attempt.DirectoryPath, "accepted.json"),
            new string('x', ScmEventExchangeProtocol.MaximumMessageBytes + 1), TestContext.Current.CancellationToken);
        var result = await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        result.Diagnostic.Should().Contain("Größenlimit");
        result.FileErrors.Should().BeEmpty();
    }

    /// <summary>Mehr als 128 Aktionsdateien bleiben ein kanalweiter Integritätsfehler —
    /// keine korrigierbare Einzelablage.</summary>
    [Fact]
    public async Task Read_TooManyActions_RemainsChannelDiagnostic()
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        var request = attempt.Request;
        for (var i = 0; i < 129; i++)
        {
            var id = Guid.NewGuid();
            await Write(Path.Combine(attempt.DirectoryPath, "actions", id + ".json"),
                new ScmExchangeAction(1, request.EventId, request.AttemptId, request.CliRunId, id, "comment", Body: "x"));
        }
        await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        var result = await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        result.Diagnostic.Should().Contain("Zu viele Aktionen");
        result.FileErrors.Should().BeEmpty();
    }

    /// <summary>Die Fehler-Rückmeldung wird atomar mit allen Korrelationsfeldern abgelegt;
    /// eine neue Fehlerrunde überschreibt die Datei vollständig.</summary>
    [Fact]
    public async Task Error_WritesAndOverwritesAtomically()
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        var request = attempt.Request;
        File.Exists(attempt.ErrorPath).Should().BeFalse();
        var report = new ScmExchangeErrorReport(1, request.EventId, request.AttemptId, request.CliRunId,
            [new ScmExchangeFileError("complete.json", "parse", "unexpected end", null, 2, 17)],
            1, ScmEventExchangeProtocol.ErrorReportInstruction);
        await _protocol.WriteResponseErrorAsync(attempt, report, TestContext.Current.CancellationToken);
        var stored = JsonSerializer.Deserialize<ScmExchangeErrorReport>(
            await File.ReadAllTextAsync(attempt.ErrorPath, TestContext.Current.CancellationToken),
            ScmEventExchangeProtocol.Json)!;
        stored.ProtocolVersion.Should().Be(1);
        stored.EventId.Should().Be(request.EventId);
        stored.AttemptId.Should().Be(request.AttemptId);
        stored.CliRunId.Should().Be(request.CliRunId);
        stored.Round.Should().Be(1);
        stored.Instruction.Should().Be(ScmEventExchangeProtocol.ErrorReportInstruction);
        var error = Assert.Single(stored.Errors);
        error.File.Should().Be("complete.json");
        error.Kind.Should().Be("parse");
        error.LineNumber.Should().Be(2);
        error.BytePositionInLine.Should().Be(17);
        var next = report with { Round = 2, Errors = [new ScmExchangeFileError("accepted.json", "schema", "falsche Korrelation")] };
        await _protocol.WriteResponseErrorAsync(attempt, next, TestContext.Current.CancellationToken);
        var updated = JsonSerializer.Deserialize<ScmExchangeErrorReport>(
            await File.ReadAllTextAsync(attempt.ErrorPath, TestContext.Current.CancellationToken),
            ScmEventExchangeProtocol.Json)!;
        updated.Round.Should().Be(2);
        Assert.Single(updated.Errors).File.Should().Be("accepted.json");
    }

    /// <summary>Das Räumen der Fehler-Rückmeldung entfernt error.json; eine fehlende
    /// Datei wird fehlertolerant ignoriert.</summary>
    [Fact]
    public async Task Error_ClearedAfterCleanRead()
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        var request = attempt.Request;
        await _protocol.ClearResponseErrorAsync(attempt, TestContext.Current.CancellationToken);
        await _protocol.WriteResponseErrorAsync(attempt, new(1, request.EventId, request.AttemptId,
            request.CliRunId, [new ScmExchangeFileError("accepted.json", "parse", "x")], 1,
            ScmEventExchangeProtocol.ErrorReportInstruction), TestContext.Current.CancellationToken);
        File.Exists(attempt.ErrorPath).Should().BeTrue();
        await _protocol.ClearResponseErrorAsync(attempt, TestContext.Current.CancellationToken);
        File.Exists(attempt.ErrorPath).Should().BeFalse();
    }

    /// <summary>Der Prompt dokumentiert den Fehler-Rückkanal: errorPath als Envelope-Feld,
    /// das errors-Schema und die Anweisung zur korrigierten Neuablage im selben Versuch.</summary>
    [Fact]
    public async Task Prompt_DocumentsErrorChannel()
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        using var document = JsonDocument.Parse(attempt.Prompt);
        var instruction = document.RootElement.GetProperty("instruction").GetString()!;
        instruction.Should().Contain("errorPath");
        instruction.Should().Contain("korrigiere die benannte Datei");
        instruction.Should().Contain("selben Versuchsverzeichnis");
        instruction.Should().Contain("begrenzten Zahl");
        document.RootElement.GetProperty("errorPath").GetString().Should().Be(attempt.ErrorPath);
        var errorSchema = document.RootElement.GetProperty("errorSchema").GetString()!;
        errorSchema.Should().Contain("errors:[{file,kind");
        errorSchema.Should().Contain("bytePositionInLine");
        errorSchema.Should().Contain("round");
    }

    /// <summary>Ein korreliertes Ergebnis darf Fehlschlag in Erfolg überführen, Erfolg ist jedoch unveränderlich.</summary>
    [Fact]
    public async Task Result_AllowsRetryButNeverChangesSuccess()
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        var request = attempt.Request;
        var failed = new ScmExchangeActionResult(1, request.EventId, request.AttemptId, request.CliRunId, Guid.NewGuid(), false, Error: "403");
        await _protocol.WriteResultAsync(attempt, failed, TestContext.Current.CancellationToken);
        var success = failed with { Success = true, Error = null, RemoteId = "comment-1" };
        await _protocol.WriteResultAsync(attempt, success, TestContext.Current.CancellationToken);
        await _protocol.WriteResultAsync(attempt, success, TestContext.Current.CancellationToken);
        var overwrite = () => _protocol.WriteResultAsync(attempt, success with { RemoteId = "comment-2" });
        await overwrite.Should().ThrowAsync<IOException>();
    }

    /// <summary>Finishing without a remote action requires an explicit reason.</summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData("No change needed", true)]
    public async Task Complete_RequiresReasonForNoAction(string? reason, bool valid)
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        var request = attempt.Request;
        await Write(Path.Combine(attempt.DirectoryPath, "complete.json"),
            new ScmExchangeComplete(1, request.EventId, request.AttemptId, request.CliRunId, [], true, reason));
        await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        var result = await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        (result.Complete is not null).Should().Be(valid);
        if (!valid)
        {
            result.Diagnostic.Should().BeNull();
            var error = Assert.Single(result.FileErrors);
            error.File.Should().Be("complete.json");
            error.Kind.Should().Be("schema");
        }
    }

    /// <summary>Selbst über die SCM-Anbindung ausgeführte Remoteaktionen schließen ohne Kanalaktion
    /// ab — aber nur mit einem nicht leeren Ergebnisbericht; ein völlig belegloser Abschluss bleibt
    /// ein Protokollfehler.</summary>
    [Theory]
    [InlineData("Konflikt behoben und PR #7 per Admin-Merge gemergt.", true)]
    [InlineData("   ", false)]
    [InlineData(null, false)]
    public async Task Complete_SelfExecutedRemoteActions_RequireReport(string? report, bool valid)
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        var request = attempt.Request;
        await Write(Path.Combine(attempt.DirectoryPath, "complete.json"),
            new ScmExchangeComplete(1, request.EventId, request.AttemptId, request.CliRunId, [], false, Report: report));
        await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        var result = await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        (result.Complete is not null).Should().Be(valid);
        if (valid)
        {
            result.Complete!.Report.Should().Be(report);
        }
        else
        {
            result.Diagnostic.Should().BeNull();
            var error = Assert.Single(result.FileErrors);
            error.File.Should().Be("complete.json");
            error.Kind.Should().Be("schema");
            error.Error.Should().Contain("Remoteaktionen");
        }
    }

    /// <summary>Kanalaktionen bleiben ohne report gültig; ein report kann sie zusätzlich dokumentieren.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("Zusätzlich Label gesetzt.")]
    public async Task Complete_ChannelActions_StayValidWithOrWithoutReport(string? report)
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        var request = attempt.Request;
        var actionId = Guid.NewGuid();
        await Write(Path.Combine(attempt.DirectoryPath, "complete.json"),
            new ScmExchangeComplete(1, request.EventId, request.AttemptId, request.CliRunId, [actionId], false, Report: report));
        await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        var result = await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        result.Complete.Should().NotBeNull();
        result.Complete!.ActionIds.Should().BeEquivalentTo([actionId]);
    }

    /// <summary>Eine im Abschluss gemeldete Pull-Request-Nummer wird gelesen und verknüpfbar;
    /// nicht positive Werte bleiben ein Protokollfehler.</summary>
    [Theory]
    [InlineData(7, true)]
    [InlineData(0, false)]
    [InlineData(-3, false)]
    public async Task Complete_ReportedPullRequestNumber_IsValidated(int number, bool valid)
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        var request = attempt.Request;
        await Write(Path.Combine(attempt.DirectoryPath, "complete.json"),
            new ScmExchangeComplete(1, request.EventId, request.AttemptId, request.CliRunId,
                [], false, Report: "PR angelegt.", PullRequestNumber: number));
        await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        var result = await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        (result.Complete is not null).Should().Be(valid);
        if (valid)
        {
            result.Complete!.PullRequestNumber.Should().Be(number);
        }
        else
        {
            result.Diagnostic.Should().BeNull();
            var error = Assert.Single(result.FileErrors);
            error.File.Should().Be("complete.json");
            error.Kind.Should().Be("schema");
        }
    }

    /// <summary>Der Prompt dokumentiert das pullRequestNumber-Feld für vom Agenten angelegte Pull Requests.</summary>
    [Fact]
    public async Task Prompt_DocumentsPullRequestNumberReporting()
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        using var document = JsonDocument.Parse(attempt.Prompt);
        document.RootElement.GetProperty("instruction").GetString()!.Should().Contain("pullRequestNumber");
        document.RootElement.GetProperty("completeSchema").GetString()!.Should().Contain("pullRequestNumber");
    }

    /// <summary>Jeder Versuchskanal erhält ein privates screenshots/-Verzeichnis neben
    /// actions/ und results/; die Root-Ausschlussregel deckt es mit ab.</summary>
    [Fact]
    public async Task Prepare_CreatesPrivateScreenshotsDirectory()
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        attempt.AttachmentsPath.Should().Be(Path.Combine(attempt.DirectoryPath, "screenshots"));
        Directory.Exists(attempt.AttachmentsPath).Should().BeTrue();
        Git("check-ignore", "--", Path.Combine(attempt.AttachmentsPath, "probe.png")).Should().NotBeEmpty();
    }

    /// <summary>Der Prompt nennt das Konventionsverzeichnis attachmentsPath, dokumentiert das
    /// attachments-Feld samt seinen Grenzen im completeSchema und untersagt den Selbst-Upload.</summary>
    [Fact]
    public async Task Prompt_DocumentsAttachmentsPathAndCompleteAttachments()
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        using var document = JsonDocument.Parse(attempt.Prompt);
        document.RootElement.GetProperty("attachmentsPath").GetString().Should().Be(attempt.AttachmentsPath);
        var instruction = document.RootElement.GetProperty("instruction").GetString()!;
        instruction.Should().Contain("attachmentsPath");
        instruction.Should().Contain("nicht selbst hochladen");
        instruction.Should().Contain("1000");
        instruction.Should().Contain("16 Dateien");
        instruction.Should().Contain("alle passenden Dateien");
        instruction.Should().NotContain("gezielte Auswahl");
        var completeSchema = document.RootElement.GetProperty("completeSchema").GetString()!;
        completeSchema.Should().Contain("attachments?:[{path,caption?}]");
        completeSchema.Should().Contain("32").And.Contain("1024").And.Contain("1000");
    }

    /// <summary>Das optionale attachments-Feld wird gelesen; inhaltlich ungültige Einträge sind
    /// Datenwerte, die den Abschluss nie kippen — sie werden erst beim Einsammeln übersprungen.</summary>
    [Theory]
    [InlineData("screenshots/nachweis.png", "Vorher")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    public async Task Complete_Attachments_AreParsedWithoutRejectingTheCompletion(string? path, string? caption)
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        var request = attempt.Request;
        var data = new Dictionary<string, object?>
        {
            ["protocolVersion"] = 1,
            ["eventId"] = request.EventId,
            ["attemptId"] = request.AttemptId,
            ["cliRunId"] = request.CliRunId,
            ["actionIds"] = Array.Empty<Guid>(),
            ["noRemoteAction"] = true,
            ["reason"] = "Nichts geändert.",
            ["attachments"] = new[] { new Dictionary<string, object?> { ["path"] = path, ["caption"] = caption } }
        };
        await Write(Path.Combine(attempt.DirectoryPath, "complete.json"), data);
        await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        var result = await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        result.Diagnostic.Should().BeNull();
        var attachment = Assert.Single(result.Complete!.Attachments!);
        attachment.Path.Should().Be(path);
        attachment.Caption.Should().Be(caption);
    }

    /// <summary>Zu viele Einträge oder eine zu lange Unterschrift verwerfen nicht den Abschluss:
    /// Die Deklarationen werden gelesen und erst beim Einsammeln einzeln begründet übersprungen.</summary>
    [Theory]
    [InlineData(33, null)]
    [InlineData(1, 1001)]
    public async Task Complete_Attachments_OversizedDeclarations_ParseAndSkipAtCollection(int entries, int? captionChars)
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        var request = attempt.Request;
        var attachments = Enumerable.Range(0, entries)
            .Select(_ => (object)new { path = "screenshots/nachweis.png", caption = captionChars is { } c ? new string('x', c) : null })
            .ToArray();
        var data = new Dictionary<string, object?>
        {
            ["protocolVersion"] = 1,
            ["eventId"] = request.EventId,
            ["attemptId"] = request.AttemptId,
            ["cliRunId"] = request.CliRunId,
            ["actionIds"] = Array.Empty<Guid>(),
            ["noRemoteAction"] = true,
            ["reason"] = "Nichts geändert.",
            ["attachments"] = attachments
        };
        await Write(Path.Combine(attempt.DirectoryPath, "complete.json"), data);
        await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        var result = await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        result.Diagnostic.Should().BeNull();
        result.Complete.Should().NotBeNull();
        var collected = await _protocol.CollectAttachmentsAsync(attempt, result.Complete, TestContext.Current.CancellationToken);
        collected.Attachments.Should().BeEmpty();
        if (entries > ScmEventExchangeProtocol.MaximumAttachmentEntries)
            collected.Skipped.Should().Contain(x => x.Contains("Eintragslimit"));
        else
            collected.Skipped.Should().ContainSingle(x => x.Contains("Längenlimit"));
    }

    /// <summary>Ein null-Element im attachments-Array ist wie jede andere ungültige Deklaration
    /// ein Datenwert — es kippt den Abschluss nicht und wird beim Einsammeln übersprungen.</summary>
    [Fact]
    public async Task Complete_Attachments_NullElement_ParsesAndIsSkippedAtCollection()
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        var request = attempt.Request;
        var data = new Dictionary<string, object?>
        {
            ["protocolVersion"] = 1,
            ["eventId"] = request.EventId,
            ["attemptId"] = request.AttemptId,
            ["cliRunId"] = request.CliRunId,
            ["actionIds"] = Array.Empty<Guid>(),
            ["noRemoteAction"] = true,
            ["reason"] = "Nichts geändert.",
            ["attachments"] = new object?[] { null }
        };
        await Write(Path.Combine(attempt.DirectoryPath, "complete.json"), data);
        await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        var result = await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        result.Diagnostic.Should().BeNull();
        Assert.Single(result.Complete!.Attachments!).Should().BeNull();
        var collected = await _protocol.CollectAttachmentsAsync(attempt, result.Complete, TestContext.Current.CancellationToken);
        collected.Attachments.Should().BeEmpty();
        collected.Skipped.Should().ContainSingle(x => x.Contains("ohne verwertbaren Pfad"));
    }

    /// <summary>Ein strukturell falsches attachments-Feld (Skalar oder Objekt statt Array)
    /// erzeugt kein JsonException-Diagnostic: Die Deklaration wird als nicht verwertbar
    /// gelesen und beim Einsammeln begründet übersprungen — der Abschluss bleibt gültig.</summary>
    [Theory]
    [InlineData("\"a.png\"")]
    [InlineData("42")]
    [InlineData("{\"path\":\"screenshots/a.png\"}")]
    public async Task Complete_Attachments_StructurallyWrongField_ParsesAndIsSkippedAtCollection(string attachmentsJson)
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        var request = attempt.Request;
        await File.WriteAllTextAsync(Path.Combine(attempt.DirectoryPath, "complete.json"), "{\"protocolVersion\":1,\"eventId\":\"" + request.EventId + "\",\"attemptId\":\"" + request.AttemptId
            + "\",\"cliRunId\":\"" + request.CliRunId + "\",\"actionIds\":[],\"noRemoteAction\":true,"
            + "\"reason\":\"Nichts geändert.\",\"attachments\":" + attachmentsJson + "}", TestContext.Current.CancellationToken);
        await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        var result = await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        result.Diagnostic.Should().BeNull();
        result.Complete.Should().NotBeNull();
        var collected = await _protocol.CollectAttachmentsAsync(attempt, result.Complete, TestContext.Current.CancellationToken);
        collected.Attachments.Should().BeEmpty();
        collected.Skipped.Should().ContainSingle(x => x.Contains("ohne verwertbaren Pfad"));
    }

    /// <summary>Gemischte ungültige und gültige Einträge bleiben parsebar: Skalare, typfremde
    /// Felder und Objekte ohne Pfad werden einzeln übersprungen; ein gültiger Eintrag mit
    /// Zusatzfeldern wird normal verwertet — das strikte Fremdfeld-Verbot gilt nur außerhalb
    /// von attachments.</summary>
    [Fact]
    public async Task Complete_Attachments_MixedInvalidEntries_ParseAndSkipIndividually()
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        var request = attempt.Request;
        await File.WriteAllBytesAsync(Path.Combine(attempt.AttachmentsPath, "echt.png"), [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(attempt.DirectoryPath, "complete.json"), "{\"protocolVersion\":1,\"eventId\":\"" + request.EventId + "\",\"attemptId\":\"" + request.AttemptId
            + "\",\"cliRunId\":\"" + request.CliRunId + "\",\"actionIds\":[],\"noRemoteAction\":true,"
            + "\"reason\":\"Nichts geändert.\",\"attachments\":[\"screenshots/echt.png\",7,"
            + "{\"path\":123,\"caption\":\"c\"},{\"path\":\"screenshots/echt.png\",\"extra\":true,\"caption\":\"Vorher\"},"
            + "{\"caption\":\"kein pfad\"}]}", TestContext.Current.CancellationToken);
        await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        var result = await _protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
        result.Diagnostic.Should().BeNull();
        result.Complete!.Attachments.Should().HaveCount(5);
        var collected = await _protocol.CollectAttachmentsAsync(attempt, result.Complete, TestContext.Current.CancellationToken);
        var attachment = collected.Attachments.Should().ContainSingle().Subject;
        attachment.Name.Should().Be("echt.png");
        attachment.Caption.Should().Be("Vorher");
        collected.Skipped.Should().HaveCount(4).And.OnlyContain(x => x.Contains("ohne verwertbaren Pfad"));
    }

    /// <summary>Der Prompt weist den Agenten an, erlaubte Issue-/PR-Aktionen selbst über die
    /// SCM-Anbindung auszuführen, und dokumentiert das report-Feld; Repo- und Ursprungskontext
    /// bleiben Daten im request.</summary>
    [Fact]
    public async Task Prompt_InstructsSelfExecutedActionsWithRepositoryContext()
    {
        var attempt = await _protocol.PrepareAsync(Request(), _root, TestContext.Current.CancellationToken);
        using var document = JsonDocument.Parse(attempt.Prompt);
        var instruction = document.RootElement.GetProperty("instruction").GetString()!;
        instruction.Should().Contain("request.repository");
        instruction.Should().Contain("request.originUrl");
        instruction.Should().Contain("GH_TOKEN");
        instruction.Should().Contain("selbst");
        instruction.Should().Contain("Admin-Merge");
        instruction.Should().Contain("noRemoteAction");
        document.RootElement.GetProperty("completeSchema").GetString().Should().Contain("report");
        document.RootElement.GetProperty("request").GetProperty("repository").GetString().Should().Be("owner/repo");
        document.RootElement.GetProperty("request").GetProperty("originUrl").GetString()
            .Should().Be("https://github.com/owner/repo/issues/1#issuecomment-1");
    }

    private static ScmExchangeRequest Request(string body = "$Softwareschmiede: requirement") =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), body, "IssueComment", "owner/repo", "https://github.com/owner/repo/issues/1#issuecomment-1");

    private static Task Write<T>(string path, T value) => File.WriteAllTextAsync(path, JsonSerializer.Serialize(value, Json));

    private string Git(params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = _root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.Should().Be(0, error);
        return output;
    }

    /// <summary>Removes only the newly created isolated test repository.</summary>
    public void Dispose()
    {
        // Git-Objektdateien sind unter Windows schreibgeschützt, einschließlich Objekten, die vom Tracked-Content-
        TempDirectoryCleanup.DeleteBestEffort(_root, normalizeAttributes: true);
    }
}
