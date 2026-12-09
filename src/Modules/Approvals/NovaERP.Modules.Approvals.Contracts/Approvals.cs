using Npgsql;

namespace NovaERP.Modules.Approvals.Contracts;

public static class ApprovalsPermissions
{
    public const string Read = "approvals.read";
    public const string Manage = "approvals.manage";      // plantillas
    public const string Decide = "approvals.decide";      // aprobar o rechazar
    public static readonly IReadOnlyList<string> All = [Read, Manage, Decide];
}

public static class ApprovalStates
{
    public const string NotRequired = "not_required", Pending = "pending", Approved = "approved", Rejected = "rejected", Cancelled = "cancelled";
}

/// <summary>Hechos del documento sobre los que se evalúan las condiciones.</summary>
public static class ApprovalFacts
{
    public const string Amount = "amount", DiscountPct = "discount_pct";
}

public sealed record ApprovalRequestDraft(string DocumentType, Guid DocumentId, string DocumentNumber, Guid? RequestedBy, string? RequestedByName,
    IReadOnlyDictionary<string, decimal> Facts, string? SnapshotJson = null);
public sealed record ApprovalOutcome(string State, Guid? RequestId);

/// <summary>
/// Puerto del motor de aprobaciones. El documento que dispara una autorización llama a <see cref="EvaluateAsync"/> antes de confirmarse:
/// NotRequired o Approved → puede confirmarse; Pending → queda esperando; Rejected → el último intento fue rechazado
/// (volver a evaluar abre una solicitud nueva).
/// </summary>
public interface IApprovalGate
{
    Task<ApprovalOutcome> EvaluateAsync(NpgsqlConnection c, NpgsqlTransaction tx, ApprovalRequestDraft draft, CancellationToken ct = default);
    /// <summary>Cancela la solicitud pendiente del documento (p. ej. porque se editó o anuló).</summary>
    Task CancelPendingAsync(NpgsqlConnection c, NpgsqlTransaction tx, string documentType, Guid documentId, CancellationToken ct = default);
}

public sealed record TemplateStageDto(int StageNo, IReadOnlyList<string> Approvers, int Required);
public sealed record SaveTemplateRequest(string DocumentType, string Name, bool IsActive, decimal? AmountMin, decimal? AmountMax, decimal? DiscountMin, IReadOnlyList<TemplateStageDto> Stages);
public sealed record TemplateDto(Guid Id, string DocumentType, string Name, bool IsActive, decimal? AmountMin, decimal? AmountMax, decimal? DiscountMin, IReadOnlyList<TemplateStageDto> Stages);

public sealed record DecideRequest(string Decision, string? Comment);
public sealed record DecisionDto(string Username, string Decision, string? Comment, DateTimeOffset At);
public sealed record RequestStageDto(int Seq, string TemplateName, IReadOnlyList<string> Approvers, int Required, int Approvals, string Status, IReadOnlyList<DecisionDto> Decisions);
public sealed record RequestSummary(Guid Id, string DocumentType, Guid DocumentId, string DocumentNumber, string Status, string? RequestedByName, DateTimeOffset CreatedAt, IReadOnlyDictionary<string, decimal> Facts);
public sealed record RequestDetail(RequestSummary Summary, IReadOnlyList<RequestStageDto> Stages, string? SnapshotJson, DateTimeOffset? DecidedAt);
