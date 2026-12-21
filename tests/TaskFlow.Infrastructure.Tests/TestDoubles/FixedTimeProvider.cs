namespace TaskFlow.Infrastructure.Tests.TestDoubles;

/// <summary>Testlerde "şimdi" değerini sabitleyen ve elle ilerletilebilen TimeProvider.</summary>
public sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = utcNow;

    public override DateTimeOffset GetUtcNow() => UtcNow;

    public void Advance(TimeSpan delta) => UtcNow += delta;
}
