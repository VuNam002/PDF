namespace PdfTricc.Infrastructure.Common;

public static class MediatorExtensions
{
    public static async Task DispatchDomainEventsAsync(this IPublisher publisher, IEnumerable<BaseEntity> entities, CancellationToken cancellationToken)
    {
        var tracked = entities.Where(e => e.DomainEvents.Count != 0).ToList();
        var events = tracked.SelectMany(e => e.DomainEvents).ToList();

        tracked.ForEach(e => e.ClearDomainEvents());

        foreach (var domainEvent in events)
        {
            await publisher.Publish(domainEvent, cancellationToken);
        }
    }
}
