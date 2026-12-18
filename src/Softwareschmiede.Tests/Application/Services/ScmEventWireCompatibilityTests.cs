using System.Text.Json;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.ValueObjects;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Wire-Kompatibilität persistierter SCM-Ereignis-DTOs (ObservationJson/RequestJson).</summary>
public sealed class ScmEventWireCompatibilityTests
{
    /// <summary>Der persistierte Feldname „konto" bleibt nach der Umbenennung von
    /// <see cref="ScmEventRepository.Account"/> stabil.</summary>
    [Fact]
    public void ScmEventRepository_Account_SerializesAsAccount()
    {
        var repository = new ScmEventRepository("test", "host", "R_1", "owner", "repo",
            "42", "viewer", "login", true, ScmAccountMode.SeparateAccount);

        var json = JsonSerializer.Serialize(repository, ScmEventStore.JsonOptions);

        Assert.Contains("\"konto\":1", json);
        Assert.DoesNotContain("\"account\"", json);
    }

    /// <summary>Altbestand-Zeilen mit „konto" lesen den Kontomodus korrekt zurück.</summary>
    [Fact]
    public void ScmEventRepository_LegacyAccount_DeserializesAsAccount()
    {
        const string json = """
            {"providerPrefix":"test","host":"host","repositoryId":"R_1","owner":"owner",
             "name":"repo","ownerId":"42","viewerId":"v","viewerLogin":"login","canWrite":true,
             "konto":1,"numericRepositoryId":null}
            """;

        var repository = JsonSerializer.Deserialize<ScmEventRepository>(json, ScmEventStore.JsonOptions)!;

        Assert.Equal(ScmAccountMode.SeparateAccount, repository.Account);
    }

    /// <summary>Fehlendes „konto" fällt auf das Benutzerkonto zurück (Default).</summary>
    [Fact]
    public void ScmEventRepository_MissingAccount_DefaultsToUserAccount()
    {
        const string json = """
            {"providerPrefix":"test","host":"host","repositoryId":"R_1","owner":"owner",
             "name":"repo","ownerId":"42","viewerId":"v","viewerLogin":"login","canWrite":true}
            """;

        var repository = JsonSerializer.Deserialize<ScmEventRepository>(json, ScmEventStore.JsonOptions)!;

        Assert.Equal(ScmAccountMode.UserAccount, repository.Account);
    }

    /// <summary>Alte serverseitige Beobachtungen ohne eingebettetes NormalizedEvent bleiben
    /// für neue Apps deserialisierbar; das additive Feld ist dann einfach nicht belegt.</summary>
    [Fact]
    public void Observation_LegacyJsonWithoutNormalizedEvent_Deserializes()
    {
        const string json = """
            {"reference":{"repository":{"providerPrefix":"test","host":"host","repositoryId":"R_1","owner":"owner","name":"repo","ownerId":"42","viewerId":"v","viewerLogin":"login","canWrite":true,"konto":0},"kind":0,"number":7},
             "contentKind":0,"remoteNodeId":"I_7","remoteCommentId":null,"createdAt":"2026-12-05T10:15:30+00:00","updatedAt":"2026-12-05T10:15:30+00:00","lastEditedAt":null,
             "authorId":"U_1","authorLogin":"author","editorId":null,"editorLogin":null,"body":"Text","url":"https://example.test/7","observedAt":"2026-12-05T10:15:31+00:00","viewerReactions":null,"trigger":null}
            """;

        var observation = JsonSerializer.Deserialize<ScmEventObservation>(json, ScmEventStore.JsonOptions);

        Assert.NotNull(observation);
        Assert.Null(observation!.NormalizedEvent);
        Assert.Equal("Text", observation.Body);
    }

    /// <summary>Die alte Beobachtungsform ignoriert das additive NormalizedEvent einer neuen
    /// Serverantwort. Zusammen mit der serverseitigen Vertragsfilterung ist der Mischstand damit
    /// in beide Richtungen fehlerfrei.</summary>
    [Fact]
    public void Observation_LegacyShape_IgnoresAdditiveNormalizedEvent()
    {
        var now = new DateTimeOffset(2026, 12, 5, 10, 15, 30, TimeSpan.Zero);
        var repository = new ScmEventRepository("test", "host", "R_1", "owner", "repo", "42", "v", "login", true);
        var reference = new ScmEventReference(repository, ScmReferenceKind.Issue, 7);
        var normalizedRepository = new ScmNormalizedRepository("R_1", "1", "owner/repo", "main", new ScmEventActor("O_1", "42", "owner", "User"));
        var normalized = new ScmNormalizedEvent(
            ScmNormalizedEventContractVersion.Current,
            "event-key",
            null,
            "delivery",
            "issues.opened",
            ScmNormalizedEventKinds.IssueOpened,
            null,
            null,
            null,
            null,
            null,
            normalizedRepository,
            "1",
            new ScmEventActor("U_1", "1", "author", "User"),
            new ScmNormalizedReference("Issue", 7, "I_7", "https://example.test/7", "Titel"),
            now,
            null,
            null,
            null,
            null,
            null,
            "Text",
            "{}",
            false,
            new string('0', 64),
            null,
            null,
            null);
        var observation = new ScmEventObservation(reference, ScmContentKind.Description, "I_7", null, now, now,
            null, "U_1", "author", null, null, "Text", "https://example.test/7", now, NormalizedEvent: normalized);
        var json = JsonSerializer.Serialize(observation, ScmEventStore.JsonOptions);
        Assert.Contains("normalizedEvent", json);

        var legacy = JsonSerializer.Deserialize<LegacyObservationShape>(json, ScmEventStore.JsonOptions);

        Assert.NotNull(legacy);
        Assert.Equal("Text", legacy!.Body);
        Assert.Equal("I_7", legacy.RemoteNodeId);
    }

    private sealed record LegacyObservationShape(ScmEventReference Reference, ScmContentKind ContentKind,
        string RemoteNodeId, string? RemoteCommentId, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
        DateTimeOffset? LastEditedAt, string? AuthorId, string? AuthorLogin, string? EditorId, string? EditorLogin,
        string Body, string Url, DateTimeOffset ObservedAt, IReadOnlyList<string>? ViewerReactions = null,
        ScmEventTrigger? Trigger = null);

    /// <summary>Der Serialisierungsvertrag von <c>error.json</c> (<see cref="ScmExchangeErrorReport"/>
    /// mit <see cref="ScmExchangeFileError"/>) ist Teil des Kanalprotokolls: Korrelationsfelder,
    /// das errors-Array je Datei (file/kind/error/path?/line?/bytePositionInLine?), round und
    /// instruction bleiben unter den kanalseitigen Feldnamen stabil.</summary>
    [Fact]
    public void ErrorReport_WireShape_IsStable()
    {
        var eventId = Guid.NewGuid();
        var attemptId = Guid.NewGuid();
        var runId = Guid.NewGuid();
        var report = new ScmExchangeErrorReport(1, eventId, attemptId, runId,
            [new ScmExchangeFileError("complete.json", "parse", "unexpected end", "actionIds", 2, 17),
             new ScmExchangeFileError("actions/x.json", "schema", "falsche Korrelation")],
            2, "korrigieren und erneut ablegen");

        var json = JsonSerializer.Serialize(report, ScmEventExchangeProtocol.Json);

        Assert.Contains("\"protocolVersion\":1", json);
        Assert.Contains($"\"eventId\":\"{eventId}\"", json);
        Assert.Contains($"\"attemptId\":\"{attemptId}\"", json);
        Assert.Contains($"\"cliRunId\":\"{runId}\"", json);
        Assert.Contains("\"errors\":[{", json);
        Assert.Contains("\"file\":\"complete.json\"", json);
        Assert.Contains("\"kind\":\"parse\"", json);
        Assert.Contains("\"error\":\"unexpected end\"", json);
        Assert.Contains("\"path\":\"actionIds\"", json);
        Assert.Contains("\"line\":2", json);
        Assert.Contains("\"bytePositionInLine\":17", json);
        Assert.DoesNotContain("\"lineNumber\"", json);
        Assert.Contains("\"round\":2", json);
        Assert.Contains("\"instruction\":\"korrigieren und erneut ablegen\"", json);
        // Optionale Positionsfelder entfallen komplett, wenn sie nicht belegt sind.
        var schemaOnly = JsonSerializer.Serialize(report.Errors[1], ScmEventExchangeProtocol.Json);
        Assert.DoesNotContain("\"path\"", schemaOnly);
        Assert.DoesNotContain("\"line\"", schemaOnly);
        Assert.DoesNotContain("\"bytePositionInLine\"", schemaOnly);
    }
}
