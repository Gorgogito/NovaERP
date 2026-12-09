namespace NovaERP.Modules.Crm.Contracts;

public static class CrmPermissions
{
    public const string Read = "crm.read";
    public const string Manage = "crm.manage";
    public static readonly IReadOnlyList<string> All = [Read, Manage];
}

public static class ActivityKinds
{
    public static readonly IReadOnlyList<string> All = ["call", "meeting", "email", "task"];
}

public sealed record StageDto(string Code, string Name, int Position, int Probability, bool IsWon, bool IsLost);

public sealed record SaveOpportunityRequest(string Title, Guid? PartnerId, string? ProspectName, string? ContactName, string? ContactEmail, string? ContactPhone,
    decimal Amount, string? CurrencyCode, DateOnly? ExpectedClose, Guid? OwnerUserId, string? Source, string? Notes);
public sealed record MoveStageRequest(string StageCode, string? LostReason);
public sealed record SaveActivityRequest(string Kind, string Subject, DateTimeOffset? DueAt, string? Notes);

public sealed record HistoryDto(string? FromStage, string ToStage, string? Username, DateTimeOffset At, string? Note);
public sealed record ActivityDto(Guid Id, string Kind, string Subject, DateTimeOffset? DueAt, DateTimeOffset? DoneAt, string? Notes);
public sealed record OpportunityDto(Guid Id, string Number, string Title, Guid? PartnerId, string DisplayName, string? ContactName, string? ContactEmail, string? ContactPhone,
    string StageCode, string StageName, int Probability, string Status, decimal Amount, string CurrencyCode, DateOnly? ExpectedClose, Guid? OwnerUserId,
    string? Source, string? Notes, string? LostReason, DateTimeOffset CreatedAt, DateTimeOffset? ClosedAt,
    IReadOnlyList<HistoryDto> History, IReadOnlyList<ActivityDto> Activities);
public sealed record OpportunitySummary(Guid Id, string Number, string Title, string DisplayName, string StageCode, string Status, decimal Amount, string CurrencyCode, DateOnly? ExpectedClose);
public sealed record PipelineRow(string StageCode, string StageName, int Probability, int Count, decimal Amount, decimal Weighted);
