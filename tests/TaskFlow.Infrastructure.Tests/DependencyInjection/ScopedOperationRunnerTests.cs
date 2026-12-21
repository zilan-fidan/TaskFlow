using Microsoft.Extensions.DependencyInjection;
using TaskFlow.Infrastructure.AI;
using TaskFlow.Infrastructure.DependencyInjection;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.Infrastructure.Tests.DependencyInjection;

public sealed class ScopedOperationRunnerTests : IDisposable
{
    private readonly TemporaryDatabaseDirectory _database = new();
    private readonly ServiceProvider _provider;
    private readonly ScopedOperationRunner _runner;

    public ScopedOperationRunnerTests()
    {
        _provider = new ServiceCollection()
            .AddTaskFlow(_database.ConnectionString(), new GeminiOptions(null))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        _runner = _provider.GetRequiredService<ScopedOperationRunner>();
    }

    public void Dispose()
    {
        _provider.Dispose();
        _database.Dispose();
    }

    [Fact]
    public async Task RunAsync_EachOperationGetsOwnScopeAndDisposesIt()
    {
        // Act
        var first = await _runner.RunAsync<TaskFlowDbContext, TaskFlowDbContext>((context, _) => Task.FromResult(context));
        var second = await _runner.RunAsync<TaskFlowDbContext, TaskFlowDbContext>((context, _) => Task.FromResult(context));

        // Assert
        Assert.NotSame(first, second);
        Assert.Throws<ObjectDisposedException>(() => first.ChangeTracker.Entries().ToList());
    }

    [Fact]
    public async Task RunAsync_FailingOperation_StillDisposesScopeAndPropagates()
    {
        // Arrange
        TaskFlowDbContext? captured = null;

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(() => _runner.RunAsync<TaskFlowDbContext>((context, _) =>
        {
            captured = context;
            throw new InvalidOperationException("işlem hatası");
        }));

        // Assert
        Assert.NotNull(captured);
        Assert.Throws<ObjectDisposedException>(() => captured.ChangeTracker.Entries().ToList());
    }

    [Fact]
    public async Task RunAsync_PassesCancellationTokenToOperation()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();

        // Act
        var received = await _runner.RunAsync<TimeProvider, CancellationToken>(
            (_, token) => Task.FromResult(token), cancellation.Token);

        // Assert
        Assert.Equal(cancellation.Token, received);
    }

    [Fact]
    public async Task RunAsync_WithCanceledToken_ThrowsWithoutRunningOperation()
    {
        // Arrange
        var ran = false;

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _runner.RunAsync<TimeProvider>(
            (_, _) => { ran = true; return Task.CompletedTask; },
            new CancellationToken(canceled: true)));
        Assert.False(ran);
    }
}
