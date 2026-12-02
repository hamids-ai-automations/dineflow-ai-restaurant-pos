using DineFlow.Domain.Common;
using DineFlow.Domain.Enums;

namespace DineFlow.Domain.Entities;

/// <summary>
/// Outbox entry for offline-first synchronisation. Every mutating operation enqueues an entry;
/// the sync worker drains it when connectivity is available. Entries are idempotent through
/// <see cref="IdempotencyKey"/> so retries never duplicate server side effects.
/// </summary>
public class SyncQueueEntry : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public string EntityName { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string Operation { get; set; } = "Upsert";
    public string PayloadJson { get; set; } = "{}";
    public string IdempotencyKey { get; set; } = Guid.NewGuid().ToString("N");
    public SyncStatus Status { get; set; } = SyncStatus.Pending;
    public int AttemptCount { get; set; }
    public DateTime? LastAttemptUtc { get; set; }
    public string? LastError { get; set; }
    public int Priority { get; set; }
}

/// <summary>Telemetry for every AI call: supports token/cost tracking and auditability.</summary>
public class AiInteractionLog : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public string Feature { get; set; } = string.Empty;
    public string Provider { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Prompt { get; set; } = string.Empty;
    public string Response { get; set; } = string.Empty;
    public int TokensIn { get; set; }
    public int TokensOut { get; set; }
    public decimal EstimatedCostUsd { get; set; }
    public int LatencyMs { get; set; }
    public bool Success { get; set; }
    public bool IsSimulated { get; set; }
    public string? Error { get; set; }
    public Guid? EmployeeId { get; set; }
    public string? EmployeeName { get; set; }
}

/// <summary>Operational alert (low stock, delayed order, anomaly, ...).</summary>
public class SystemAlert : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public string Category { get; set; } = "General";
    public AlertSeverity Severity { get; set; } = AlertSeverity.Info;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? Reference { get; set; }
    public bool IsRead { get; set; }
    public DateTime? ReadUtc { get; set; }
}
