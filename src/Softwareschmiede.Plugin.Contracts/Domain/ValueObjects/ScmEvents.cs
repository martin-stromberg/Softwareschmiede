using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.Domain.ValueObjects;

/// <summary>Art der verknüpften SCM-Referenz. Neue Werte werden aus Kompatibilitätsgründen
/// ausschließlich am Ende angehängt, weil die Werte numerisch in JSON persistiert werden.</summary>
public enum ScmReferenceKind { Issue, PullRequest, SecurityAlert, WorkflowRun }

/// <summary>Getrennte ID-Namensräume der beobachteten Texte bzw. inhaltsloser Zustandsereignisse.
/// Neue Werte werden aus Kompatibilitätsgründen ausschließlich am Ende angehängt.</summary>
public enum ScmContentKind { Description, IssueComment, ReviewComment, PullRequestReview, State }

/// <summary>Einordnung der beobachteten Textarten.</summary>
public static class ScmContentKindExtensions
{
    /// <summary>Die Kommentar-Arten — alle beobachteten Texte außer der Referenzbeschreibung.
    /// Nur für diese wertet der Host eine Kontoreaktion als Quittierung aus und filtert das
    /// Plugin eigene Antwortmarker — marker-tragende Kommentare sind in keinem Pfad
    /// legitimierbar, während Beschreibungen über den Assign-Auslöser legitimiert werden können.</summary>
    public static bool IsCommentKind(this ScmContentKind kind)
        => kind is ScmContentKind.IssueComment or ScmContentKind.ReviewComment or ScmContentKind.PullRequestReview;
}

/// <summary>Vom Provider geladene Repository- und Authentifizierungsdaten, ohne Credentials.</summary>
public sealed record ScmEventRepository(string ProviderPrefix, string Host, string RepositoryId,
    string Owner, string Name, string? OwnerId, string ViewerId, string ViewerLogin, bool CanWrite,
    [property: JsonPropertyName("konto")] ScmAccountMode Account = ScmAccountMode.UserAccount,
    string? NumericRepositoryId = null);

/// <summary>Validierter Ursprung einer Beobachtung oder Antwort.</summary>
public sealed record ScmEventReference(ScmEventRepository Repository, ScmReferenceKind Kind, int Number);

/// <summary>Eine separat checkpointbare Quelle. SinceUtc enthält bereits die Überlappung des Aufrufers.</summary>
public sealed record ScmEventReadRequest(ScmEventReference Reference, ScmContentKind ContentKind,
    DateTimeOffset? SinceUtc, DateTimeOffset WatermarkUtc);

/// <summary>Vollständig gelesene Quelle, die atomar mit ihrem Checkpoint gespeichert werden kann.</summary>
public sealed record ScmEventBatch(ScmEventReadRequest Request, IReadOnlyList<ScmEventObservation> Observations);

/// <summary>Serialisierte Auslöseherkunft einer Beobachtung; <see langword="null"/> auf der
/// Beobachtung bedeutet den regulären Texttrigger (Erwähnung/Keyword im Inhalt).</summary>
public sealed record ScmEventTrigger(string Reason, string? ActorId, string? ActorLogin,
    string? EventNodeId, DateTimeOffset? OccurredAt);

/// <summary>Versionskonstante des additiven, normalisierten SCM-Ereignisdatenvertrags.
/// Version 1 ist der ursprüngliche reine Textbeobachtungsvertrag ohne eingebettetes
/// normalisiertes Ereignis; Version 2 beschreibt das erweiterte serverseitige Modell.</summary>
public static class ScmNormalizedEventContractVersion
{
    /// <summary>Die aktuell vom Server erzeugte Vertragsversion.</summary>
    public const int Current = 2;
}

/// <summary>Stabile Kennungen der normalisierten logischen Ereignisarten.</summary>
public static class ScmNormalizedEventKinds
{
    /// <summary>Ein Issue wurde erstellt.</summary>
    public const string IssueOpened = "issueOpened";
    /// <summary>Ein Issue-Kommentar wurde hinzugefügt.</summary>
    public const string IssueCommentAdded = "issueCommentAdded";
    /// <summary>Ein Pull Request wurde erstellt.</summary>
    public const string PullRequestOpened = "pullRequestOpened";
    /// <summary>Ein Pull-Request-Kommentar wurde hinzugefügt.</summary>
    public const string PullRequestCommentAdded = "pullRequestCommentAdded";
    /// <summary>Ein Issue wurde zugewiesen.</summary>
    public const string IssueAssigned = "issueAssigned";
    /// <summary>Ein Pull Request wurde zugewiesen.</summary>
    public const string PullRequestAssigned = "pullRequestAssigned";
    /// <summary>Ein Pull-Request-Review wurde angefordert.</summary>
    public const string PullRequestReviewRequested = "pullRequestReviewRequested";
    /// <summary>Ein Issue wurde geschlossen.</summary>
    public const string IssueClosed = "issueClosed";
    /// <summary>Ein Pull Request wurde geschlossen.</summary>
    public const string PullRequestClosed = "pullRequestClosed";
    /// <summary>Ein Issue wurde wiedereröffnet.</summary>
    public const string IssueReopened = "issueReopened";
    /// <summary>Eine Security-Vulnerability wurde erstellt oder wiedereröffnet.</summary>
    public const string SecurityVulnerabilityOpened = "securityVulnerabilityOpened";
    /// <summary>Eine Security-Vulnerability wurde geschlossen.</summary>
    public const string SecurityVulnerabilityClosed = "securityVulnerabilityClosed";
    /// <summary>Ein Workflow-Lauf ist fehlgeschlagen oder handlungsbedürftig.</summary>
    public const string WorkflowRunFailed = "workflowRunFailed";
}

/// <summary>Ein verifizierbarer technischer Akteur im normalisierten Ereignis.</summary>
public sealed record ScmEventActor(string? NodeId, string? NumericId, string? Login, string? Type);

/// <summary>Repository-Stammdaten im normalisierten Ereignis.</summary>
public sealed record ScmNormalizedRepository(string NodeId, string NumericId, string FullName,
    string? DefaultBranch, ScmEventActor Owner);

/// <summary>Fachliche Ursprungsreferenz im normalisierten Ereignis.</summary>
public sealed record ScmNormalizedReference(string Kind, int Number, string NodeId,
    string HtmlUrl, string? TitleOrName);

/// <summary>Pull-Request-Kontext für Backlog-, Staging- und Pre-Release-Bewertungen.</summary>
public sealed record ScmPullRequestEventContext(string? HeadRef, string? HeadSha,
    string? BaseRef, string? BaseSha, bool? Draft, bool? Merged, DateTimeOffset? MergedAt,
    string? MergeCommitSha);

/// <summary>Dependabot-/Security-Alert-Kontext eines normalisierten Ereignisses.</summary>
public sealed record ScmSecurityAlertEventContext(string? State, string? PackageEcosystem,
    string? PackageName, string? ManifestPath, string? GhsaId, string? CveId, string? Severity,
    string? Summary, string? VulnerableVersionRange, string? FirstPatchedVersion,
    DateTimeOffset? FixedAt, DateTimeOffset? DismissedAt, DateTimeOffset? AutoDismissedAt,
    string? DismissedReason, string? DismissedComment);

/// <summary>Verknüpfung eines Workflow-Laufs zu einem Pull Request.</summary>
public sealed record ScmWorkflowRunPullRequest(int? Number, string? Url, string? HeadRef,
    string? HeadSha, string? BaseRef, string? BaseSha);

/// <summary>Workflow-Run-Kontext eines normalisierten Ereignisses.</summary>
public sealed record ScmWorkflowRunEventContext(long RunId, string? Name, int? RunNumber,
    int? RunAttempt, string? HtmlUrl, string? Conclusion, string? TriggerEvent, string? HeadBranch,
    string? HeadSha, DateTimeOffset? CreatedAt, DateTimeOffset? UpdatedAt, string? PreviousAttemptUrl,
    IReadOnlyList<ScmWorkflowRunPullRequest>? PullRequests);

/// <summary>Vollständiger, additiv versionierter Mindestdatenvertrag eines serverseitig
/// normalisierten SCM-Ereignisses. Textuelle Diskriminatoren bleiben bewusst Strings, damit
/// unbekannte zukünftige Ausprägungen für ältere Clients deserialisierbar bleiben.</summary>
public sealed record ScmNormalizedEvent(
    int EventContractVersion,
    string EventKey,
    long? ServerSequence,
    string DeliveryId,
    string EventType,
    string Kind,
    string? CommentForm,
    bool? Merged,
    string? CloseReason,
    string? AlertClass,
    string? Conclusion,
    ScmNormalizedRepository Repository,
    string InstallationId,
    ScmEventActor Sender,
    ScmNormalizedReference Reference,
    DateTimeOffset OccurredAt,
    ScmEventActor? Assignee,
    ScmEventActor? RequestedReviewer,
    ScmEventActor? RequestedTeam,
    ScmEventActor? DismissedBy,
    ScmEventActor? Actor,
    string? Body,
    string RawPayload,
    bool RawPayloadTruncated,
    string RawPayloadSha256,
    ScmPullRequestEventContext? PullRequest,
    ScmSecurityAlertEventContext? SecurityAlert,
    ScmWorkflowRunEventContext? WorkflowRun,
    string? ContentNodeId = null,
    long? ContentDatabaseId = null);

/// <summary>Text und Identität einer gemeinsamen Remoteversion. Bei serverseitig normalisierten
/// Zustandsereignissen kann <see cref="Body"/> leer sein; die fachlichen Zusatzdaten liegen dann
/// in <see cref="NormalizedEvent"/>.</summary>
public sealed record ScmEventObservation(ScmEventReference Reference, ScmContentKind ContentKind,
    string RemoteNodeId, string? RemoteCommentId, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    DateTimeOffset? LastEditedAt, string? AuthorId, string? AuthorLogin, string? EditorId, string? EditorLogin,
    string Body, string Url, DateTimeOffset ObservedAt, IReadOnlyList<string>? ViewerReactions = null,
    ScmEventTrigger? Trigger = null, ScmNormalizedEvent? NormalizedEvent = null)
{
    /// <summary>SHA-256 über den exakten UTF-8-Text.</summary>
    public string BodyHash => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Body)));

    /// <summary>Das lesende Ereignis-Konto hat auf diesen Text bereits remote reagiert.</summary>
    public bool ViewerHasReacted => ViewerReactions is { Count: > 0 };

    /// <summary>Revision der beobachteten Textversion; Metadatenänderungen zählen nicht.</summary>
    public DateTimeOffset Revision => LastEditedAt ?? CreatedAt;

    /// <summary>Stabiler Schlüssel eines Texts, unabhängig von Inhalt und Version.</summary>
    public string ContentKey => string.Join('/', new[] { Reference.Repository.ProviderPrefix.ToLowerInvariant(),
        Reference.Repository.Host.ToLowerInvariant(), Reference.Repository.RepositoryId,
        Reference.Kind.ToString(), Reference.Number.ToString(CultureInfo.InvariantCulture),
        ContentKind.ToString(), RemoteNodeId }.Select(Uri.EscapeDataString));

    /// <summary>Stabiler Deduplizierungsschlüssel einer beobachteten Version. Für die drei
    /// ursprünglichen Textkombinationen ist dies weiterhin exakt der Pull-kompatible Schlüssel
    /// aus ContentKey, Revision und Body-Hash. Serverseitig normalisierte Zustandsereignisse
    /// ohne Text verwenden den im eingebetteten Vertrag transportierten fachlichen Schlüssel.</summary>
    public string EventKey => NormalizedEvent?.EventKey
        ?? $"{ContentKey}/{Revision.ToUniversalTime():O}/{BodyHash}";
}

/// <summary>Vom Antwortkanal erlaubte Remoteaktion. <see cref="IssueBodyUpdate"/> ersetzt
/// ausschließlich die Beschreibung einer Issue-Referenz — der Titel bleibt ausdrücklich
/// unberührt. Neue Werte werden aus Kompatibilitätsgründen (numerische JSON-Persistenz in
/// der Outbox-Aktionsanfrage) ausschließlich am Ende angehängt.</summary>
public enum ScmResponseKind { Comment, Reaction, PullRequest, IssueBodyUpdate }

/// <summary>Vom Host validierte lokale Nachweis-Datei, die das Plugin zum Attachment-Speicher hochlädt.</summary>
public sealed record ScmResponseAttachment(string Path, string Name, string ContentType, string? Caption);

/// <summary>Antwort mit ausschließlich vom Host vorgegebenem Ursprung und deterministischer Aktions-ID.
/// Bei <see cref="ScmResponseKind.IssueBodyUpdate"/> trägt <see cref="Body"/> die vollständige neue
/// Issue-Beschreibung; der Anbieter versieht den Remote-Text wie bei Kommentaren mit dem
/// <see cref="Marker"/> als Reconcile-Anker. <see cref="Title"/>, <see cref="Reaction"/>,
/// <see cref="HeadBranch"/>, <see cref="BaseBranch"/>, <see cref="Attachments"/>,
/// <see cref="RemoteCommentId"/> und <see cref="RemoteNodeId"/> bleiben dabei ohne Wirkung —
/// insbesondere wird der Issue-Titel niemals verändert.</summary>
public sealed record ScmResponseRequest(ScmEventReference Reference, string ActionId, ScmResponseKind Kind,
    string? Body = null, string? Reaction = null, ScmContentKind? ContentKind = null,
    string? RemoteCommentId = null, string? RemoteNodeId = null, string? Title = null,
    string? HeadBranch = null, string? BaseBranch = null, IReadOnlyList<ScmResponseAttachment>? Attachments = null)
{
    /// <summary>Wiedererkennungsmarker ohne ausführbaren Trigger.</summary>
    public string Marker => $"<!-- softwareschmiede:action:{ActionId} -->";
}

/// <summary>Bestätigte oder wiedergefundene Remoteaktion.</summary>
public sealed record ScmResponseResult(string RemoteId, string? Url = null, bool AlreadyExisted = false);

/// <summary>Ein roher Eintrag der Notifications-Inbox des separaten Kontos.</summary>
public sealed record ScmNotification(string ThreadId, string RepositoryNodeId, string Host,
    string Owner, string Name, ScmReferenceKind Kind, int Number, string Reason, DateTimeOffset UpdatedAt)
{
    /// <summary><see cref="Reason"/>-Wert, der eine direkte Erwähnung des Kontos kennzeichnet
    /// (GitHub: <c>"mention"</c>); löst die Beobachtung einer Referenz über den Texttrigger aus.</summary>
    public const string MentionReason = "mention";

    /// <summary><see cref="Reason"/>-Wert, der eine Zuweisung der Referenz an das überwachte
    /// Konto kennzeichnet (GitHub: <c>"assign"</c>); die Referenzbeschreibung wird dabei ohne
    /// Erwähnungs-/Keyword-Pflicht zum Auftragsinhalt.</summary>
    public const string AssignReason = "assign";
}

/// <summary>Die jüngste wirksame Zuweisung des Viewer-Kontos auf einer Referenz samt
/// Zuweisendem und Ereignisidentität.</summary>
public sealed record ScmAssignment(string EventNodeId, DateTimeOffset OccurredAt,
    string? AssignerId, string? AssignerLogin, string? AssigneeId, string? AssigneeLogin);

/// <summary>Fehlerklasse für gezielte Sperren und zeitgesteuerte Wiederholungen.</summary>
public enum ScmProviderFailureKind { Authentication, Permission, RateLimit, Temporary, Permanent }

/// <summary>Inhaltsarme, credentialfreie Fehlerbeschreibung des Providers.</summary>
public sealed class ScmProviderException : Exception
{
    /// <summary>Erstellt einen typisierten Providerfehler.</summary>
    public ScmProviderException(ScmProviderFailureKind failureKind, string message,
        DateTimeOffset? retryAfterUtc = null, bool outcomeUncertain = false) : base(message)
    {
        FailureKind = failureKind;
        RetryAfterUtc = retryAfterUtc;
        OutcomeUncertain = outcomeUncertain;
    }

    /// <summary>Fehlerkategorie.</summary>
    public ScmProviderFailureKind FailureKind { get; }
    /// <summary>Frühester sinnvoller Wiederholungszeitpunkt.</summary>
    public DateTimeOffset? RetryAfterUtc { get; }
    /// <summary>Eine Remoteänderung kann trotz Fehler stattgefunden haben.</summary>
    public bool OutcomeUncertain { get; }
}
