namespace NovaERP.BuildingBlocks;

/// <summary>Evento de dominio: algo relevante que ocurrió en un módulo.</summary>
public interface IDomainEvent
{
    Guid EventId { get; }
    DateTimeOffset OccurredOn { get; }
}

/// <summary>Entidad base con identidad y eventos de dominio pendientes de publicar (patrón outbox).</summary>
public abstract class Entity<TId> where TId : notnull
{
    private readonly List<IDomainEvent> _events = [];

    public TId Id { get; protected set; } = default!;
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _events;

    protected void Raise(IDomainEvent @event) => _events.Add(@event);
    public void ClearDomainEvents() => _events.Clear();
}
