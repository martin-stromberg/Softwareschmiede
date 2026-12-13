using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Application.Services;

/// <summary>Verwaltet den globalen Orchestrierungs-Prompt als eigenen persistenten Datensatz nach
/// dem <see cref="PromptTemplate"/>-Muster (unbegrenztes Textfeld, <c>UpdatedUtc</c>,
/// SHA-256-Versions-/Hash-Information). Der Prompt wird bewusst niemals in
/// <c>AppSetting.Value</c> (Limit 2000 Zeichen) gespeichert; <c>AppSetting</c> bleibt kleinen
/// skalaren Einstellungen vorbehalten.</summary>
public sealed class OrchestrationPromptService(SoftwareschmiedeDbContext db, ILogger<OrchestrationPromptService> logger)
{
    /// <summary>Liefert den aktuellen globalen Orchestrierungs-Prompt; leer, wenn keiner gesetzt ist.</summary>
    public async Task<string> GetAsync(CancellationToken ct = default)
    {
        var row = await db.OrchestrationPrompts.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Key == OrchestrationPrompt.GlobalKey, ct);
        return row?.PromptText ?? string.Empty;
    }

    /// <summary>Liefert den vollständigen Datensatz des globalen Orchestrierungs-Prompts
    /// (inkl. <c>UpdatedUtc</c> und Hash); <see langword="null"/>, wenn noch nie einer gesetzt wurde.</summary>
    public async Task<OrchestrationPrompt?> GetEntryAsync(CancellationToken ct = default)
        => await db.OrchestrationPrompts.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Key == OrchestrationPrompt.GlobalKey, ct);

    /// <summary>Speichert den globalen Orchestrierungs-Prompt mit 64-KiB-Validierung.
    /// Leer bedeutet „kein globaler Prompt". Überschreitungen werden abgelehnt, nicht trunkiert.</summary>
    public async Task<OrchestrationPrompt> SetAsync(string? promptText, CancellationToken ct = default)
    {
        OrchestrationPromptValidator.Validate(promptText);
        var text = promptText ?? string.Empty;

        var row = await db.OrchestrationPrompts
            .FirstOrDefaultAsync(x => x.Key == OrchestrationPrompt.GlobalKey, ct);
        if (row is null)
        {
            row = new OrchestrationPrompt { Id = Guid.NewGuid(), Key = OrchestrationPrompt.GlobalKey };
            db.OrchestrationPrompts.Add(row);
        }

        row.PromptText = text;
        row.TextSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        row.UpdatedUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Globaler Orchestrierungs-Prompt gespeichert ({Bytes} UTF-8-Bytes).", Encoding.UTF8.GetByteCount(text));
        return row;
    }
}
