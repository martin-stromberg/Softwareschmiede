using Microsoft.EntityFrameworkCore;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Application.Services;

/// <summary>Setzt die Wiederholungsplanung persistenter SCM-Beobachtungsquellen nach einer
/// Benutzerkorrektur zurück, ohne terminale Bewertungsentscheidungen wieder zu öffnen.</summary>
public static class ScmObservationCheckpointRetryReset
{
    /// <summary>Löst den nächsten Prüfzeitpunkt aller wiederholbaren Beobachtungs-Checkpoints.
    /// Backmerge-Bewertungen mit dem Endzustand <c>Decided</c> oder <c>Merged</c> bleiben
    /// ausdrücklich terminal; andernfalls würde ein manueller Quellen-Retry alle historisch
    /// bewerteten Pull Requests erneut remote abfragen.</summary>
    /// <param name="db">Der aktive Datenbankkontext.</param>
    /// <param name="ct">Abbruchtoken.</param>
    public static Task ResetAsync(SoftwareschmiedeDbContext db, CancellationToken ct)
        => db.ScmObservationCheckpoints
            .Where(x => x.ErrorCode == null || (x.ErrorCode != ScmBackmergeService.DecidedErrorCode && x.ErrorCode != ScmBackmergeService.MergedErrorCode))
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.NextAttemptUtc, (long?)null), ct);
}
