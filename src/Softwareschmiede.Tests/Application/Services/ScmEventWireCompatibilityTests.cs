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
