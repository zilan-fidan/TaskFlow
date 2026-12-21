using Microsoft.Extensions.DependencyInjection;
using TaskFlow.Application.Common;
using TaskFlow.Application.Exceptions;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Infrastructure.DependencyInjection;

namespace TaskFlow.Infrastructure.Tests.Common;

/// <summary>
/// Zamanlayıcı testleri gerçek zamana bağlı değildir: bekleme işlevi testte kontrol edilen görevlerle değiştirilir.
/// </summary>
public class DeadlineReminderSchedulerTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);

    // ---------------------------------------------------------------- Tekrar deneme

    [Fact]
    public async Task RunWithRetry_Success_ReturnsCreatedCountAfterOneAttempt()
    {
        var calls = 0;

        var outcome = await DeadlineReminderScheduler.RunWithRetryAsync(_ =>
        {
            calls++;
            return Task.FromResult(ServiceResult<int>.Success(3));
        }, CancellationToken.None);

        Assert.Equal(ReminderCheckStatus.Succeeded, outcome.Status);
        Assert.Equal(3, outcome.CreatedCount);
        Assert.Equal(1, outcome.Attempts);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task RunWithRetry_DuplicateOnce_RetriesExactlyOnceAndSucceeds()
    {
        var calls = 0;

        var outcome = await DeadlineReminderScheduler.RunWithRetryAsync(_ =>
        {
            calls++;
            return calls == 1
                ? throw new DuplicateDeadlineReminderException()
                : Task.FromResult(ServiceResult<int>.Success(1));
        }, CancellationToken.None);

        Assert.Equal(ReminderCheckStatus.Succeeded, outcome.Status);
        Assert.Equal(2, outcome.Attempts);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task RunWithRetry_DuplicateTwice_StopsAfterSecondAttempt()
    {
        var calls = 0;

        var outcome = await DeadlineReminderScheduler.RunWithRetryAsync(_ =>
        {
            calls++;
            throw new DuplicateDeadlineReminderException();
        }, CancellationToken.None);

        Assert.Equal(ReminderCheckStatus.DuplicateAfterRetry, outcome.Status);
        Assert.Equal(2, calls);
        Assert.IsType<DuplicateDeadlineReminderException>(outcome.Exception);
    }

    [Fact]
    public async Task RunWithRetry_OtherException_IsNotRetried()
    {
        var calls = 0;

        var outcome = await DeadlineReminderScheduler.RunWithRetryAsync(_ =>
        {
            calls++;
            throw new InvalidOperationException("veritabanı kilitli");
        }, CancellationToken.None);

        Assert.Equal(ReminderCheckStatus.Error, outcome.Status);
        Assert.Equal(1, calls);
        Assert.IsType<InvalidOperationException>(outcome.Exception);
    }

    [Fact]
    public async Task RunWithRetry_FailedServiceResult_IsNotRetried()
    {
        var calls = 0;

        var outcome = await DeadlineReminderScheduler.RunWithRetryAsync(_ =>
        {
            calls++;
            return Task.FromResult(ServiceResult<int>.NotFound("Kullanıcı bulunamadı."));
        }, CancellationToken.None);

        Assert.Equal(ReminderCheckStatus.Failed, outcome.Status);
        Assert.Equal("Kullanıcı bulunamadı.", outcome.ErrorMessage);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task RunWithRetry_Cancelled_Throws()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            DeadlineReminderScheduler.RunWithRetryAsync(_ => Task.FromResult(ServiceResult<int>.Success(0)), cts.Token));
    }

    [Fact]
    public async Task RunWithRetry_CancelledDuringGenerate_Throws()
    {
        using var cts = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            DeadlineReminderScheduler.RunWithRetryAsync(async token =>
            {
                await cts.CancelAsync();
                token.ThrowIfCancellationRequested();
                return ServiceResult<int>.Success(0);
            }, cts.Token));
    }

    [Fact]
    public async Task RunWithRetry_WithScopedOperationRunner_DisposesFailedScopeBeforeRetry()
    {
        var events = new List<string>();
        var services = new ServiceCollection();
        var instance = 0;
        services.AddScoped<IDeadlineReminderService>(_ => new TrackingReminderService(++instance, events));
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var runner = new ScopedOperationRunner(provider.GetRequiredService<IServiceScopeFactory>());

        var outcome = await DeadlineReminderScheduler.RunWithRetryAsync(
            token => runner.RunAsync<IDeadlineReminderService, ServiceResult<int>>(
                (service, ct) => service.GenerateAsync(Guid.NewGuid(), ct), token),
            CancellationToken.None);

        Assert.Equal(ReminderCheckStatus.Succeeded, outcome.Status);
        Assert.Equal(["generate#1", "dispose#1", "generate#2", "dispose#2"], events);
    }

    // ---------------------------------------------------------------- Çakışma

    [Fact]
    public async Task CheckOnce_WhileAnotherCheckRuns_IsSkippedWithoutCallingService()
    {
        var gate = new TaskCompletionSource<ServiceResult<int>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        await using var scheduler = new DeadlineReminderScheduler(_ =>
        {
            Interlocked.Increment(ref calls);
            return gate.Task;
        });

        var first = scheduler.CheckOnceAsync();
        var second = await scheduler.CheckOnceAsync();
        gate.SetResult(ServiceResult<int>.Success(2));
        var firstOutcome = await first.WaitAsync(TestTimeout);

        Assert.Equal(ReminderCheckStatus.Skipped, second.Status);
        Assert.Equal(ReminderCheckStatus.Succeeded, firstOutcome.Status);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task CheckOnce_AfterPreviousCompletes_RunsAgain()
    {
        var calls = 0;
        await using var scheduler = new DeadlineReminderScheduler(_ =>
        {
            calls++;
            return Task.FromResult(ServiceResult<int>.Success(0));
        });

        await scheduler.CheckOnceAsync();
        await scheduler.CheckOnceAsync();

        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task CheckOnce_AfterException_ReleasesGate()
    {
        var calls = 0;
        await using var scheduler = new DeadlineReminderScheduler(_ =>
        {
            calls++;
            return calls == 1 ? throw new InvalidOperationException() : Task.FromResult(ServiceResult<int>.Success(0));
        });

        var first = await scheduler.CheckOnceAsync();
        var second = await scheduler.CheckOnceAsync();

        Assert.Equal(ReminderCheckStatus.Error, first.Status);
        Assert.Equal(ReminderCheckStatus.Succeeded, second.Status);
    }

    // ---------------------------------------------------------------- Periyodik döngü

    [Fact]
    public async Task Start_RunsFirstCheckImmediatelyThenWaitsInterval()
    {
        var harness = new LoopHarness();
        await using var scheduler = harness.Create();

        scheduler.Start();
        var firstOutcome = await harness.NextOutcomeAsync();
        var firstDelay = await harness.NextDelayAsync();

        Assert.Equal(ReminderCheckStatus.Succeeded, firstOutcome.Status);
        Assert.Equal(1, harness.Calls);
        Assert.Equal(DeadlineReminderScheduler.DefaultInterval, firstDelay.Interval);
    }

    [Fact]
    public async Task Loop_NextCheckStartsOnlyAfterDelayCompletes()
    {
        var harness = new LoopHarness();
        await using var scheduler = harness.Create();

        scheduler.Start();
        await harness.NextOutcomeAsync();
        var delay = await harness.NextDelayAsync();
        Assert.Equal(1, harness.Calls);

        delay.Complete();
        await harness.NextOutcomeAsync();

        Assert.Equal(2, harness.Calls);
    }

    [Fact]
    public async Task Loop_ErrorDoesNotStopLoopOrRetryImmediately()
    {
        var harness = new LoopHarness { Generate = call => call == 1 ? throw new InvalidOperationException() : ServiceResult<int>.Success(0) };
        await using var scheduler = harness.Create();

        scheduler.Start();
        var first = await harness.NextOutcomeAsync();
        var delay = await harness.NextDelayAsync();
        Assert.Equal(1, harness.Calls); // hata sonrası hemen tekrar yok

        delay.Complete();
        var second = await harness.NextOutcomeAsync();

        Assert.Equal(ReminderCheckStatus.Error, first.Status);
        Assert.Equal(ReminderCheckStatus.Succeeded, second.Status);
    }

    [Fact]
    public async Task Loop_CallbackExceptionDoesNotStopLoop()
    {
        var harness = new LoopHarness { ThrowFromCallback = true };
        await using var scheduler = harness.Create();

        scheduler.Start();
        await harness.NextOutcomeAsync();
        (await harness.NextDelayAsync()).Complete();
        await harness.NextOutcomeAsync();

        Assert.Equal(2, harness.Calls);
    }

    [Fact]
    public async Task Start_CalledTwice_RunsSingleLoop()
    {
        var harness = new LoopHarness();
        await using var scheduler = harness.Create();

        scheduler.Start();
        scheduler.Start();
        await harness.NextOutcomeAsync();
        await harness.NextDelayAsync();

        Assert.Equal(1, harness.Calls);
        Assert.True(scheduler.IsStarted);
    }

    // ---------------------------------------------------------------- İptal ve oturum sonlandırma

    [Fact]
    public async Task Stop_DuringDelay_CancelsDelayAndRunsNoMoreChecks()
    {
        var harness = new LoopHarness();
        var scheduler = harness.Create();

        scheduler.Start();
        await harness.NextOutcomeAsync();
        var delay = await harness.NextDelayAsync();

        await scheduler.StopAsync().WaitAsync(TestTimeout);

        Assert.True(delay.Token.IsCancellationRequested);
        Assert.True(scheduler.IsStopped);
        Assert.Equal(1, harness.Calls);
        await scheduler.DisposeAsync();
    }

    [Fact]
    public async Task Stop_DuringCheck_CancelsServiceTokenAndDoesNotReportOutcome()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken serviceToken = default;
        var reported = 0;
        var scheduler = new DeadlineReminderScheduler(
            async token =>
            {
                serviceToken = token;
                started.SetResult();
                await Task.Delay(Timeout.Infinite, token);
                return ServiceResult<int>.Success(1);
            },
            _ => Interlocked.Increment(ref reported),
            delay: (_, token) => Task.Delay(Timeout.Infinite, token));

        scheduler.Start();
        await started.Task.WaitAsync(TestTimeout);
        await scheduler.StopAsync().WaitAsync(TestTimeout);

        Assert.True(serviceToken.IsCancellationRequested);
        Assert.Equal(0, reported);
        await scheduler.DisposeAsync();
    }

    [Fact]
    public async Task Stop_ResultArrivingAfterStop_IsNotReported()
    {
        // Servis iptali yok sayıp sonuç döndürse bile (eski oturum), sonuç bildirilmez.
        var gate = new TaskCompletionSource<ServiceResult<int>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reported = 0;
        var scheduler = new DeadlineReminderScheduler(
            _ => gate.Task,
            _ => Interlocked.Increment(ref reported),
            delay: (_, token) => Task.Delay(Timeout.Infinite, token));

        scheduler.Start();
        var stopping = scheduler.StopAsync();
        gate.SetResult(ServiceResult<int>.Success(5));
        await stopping.WaitAsync(TestTimeout);

        Assert.Equal(0, reported);
        await scheduler.DisposeAsync();
    }

    [Fact]
    public async Task Dispose_IsIdempotentAndPreventsRestart()
    {
        var harness = new LoopHarness();
        var scheduler = harness.Create();
        scheduler.Start();
        await harness.NextOutcomeAsync();

        await scheduler.DisposeAsync();
        await scheduler.DisposeAsync();

        Assert.Throws<ObjectDisposedException>(scheduler.Start);
    }

    [Fact]
    public async Task Stop_WithoutStart_CompletesAndPreventsStart()
    {
        var scheduler = new DeadlineReminderScheduler(_ => Task.FromResult(ServiceResult<int>.Success(0)));

        await scheduler.StopAsync();

        Assert.Throws<ObjectDisposedException>(scheduler.Start);
        await scheduler.DisposeAsync();
    }

    [Fact]
    public async Task CheckOnce_AfterStop_IsCancelled()
    {
        var calls = 0;
        var scheduler = new DeadlineReminderScheduler(_ =>
        {
            calls++;
            return Task.FromResult(ServiceResult<int>.Success(0));
        });
        await scheduler.StopAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scheduler.CheckOnceAsync());
        Assert.Equal(0, calls);
        await scheduler.DisposeAsync();
    }

    [Fact]
    public void Constructor_NonPositiveInterval_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new DeadlineReminderScheduler(_ => Task.FromResult(ServiceResult<int>.Success(0)), interval: TimeSpan.Zero));
    }

    // ---------------------------------------------------------------- Yardımcılar

    private sealed class TrackingReminderService(int id, List<string> events) : IDeadlineReminderService, IDisposable
    {
        public Task<ServiceResult<int>> GenerateAsync(Guid ownerId, CancellationToken cancellationToken = default)
        {
            events.Add($"generate#{id}");
            return id == 1
                ? throw new DuplicateDeadlineReminderException()
                : Task.FromResult(ServiceResult<int>.Success(1));
        }

        public void Dispose() => events.Add($"dispose#{id}");
    }

    private sealed record PendingDelay(TimeSpan Interval, CancellationToken Token, TaskCompletionSource Source)
    {
        public void Complete() => Source.TrySetResult();
    }

    /// <summary>Kontrol sonuçlarını ve beklemeleri sırayla yakalayan test düzeneği.</summary>
    private sealed class LoopHarness
    {
        private readonly System.Threading.Channels.Channel<ReminderCheckOutcome> _outcomes =
            System.Threading.Channels.Channel.CreateUnbounded<ReminderCheckOutcome>();
        private readonly System.Threading.Channels.Channel<PendingDelay> _delays =
            System.Threading.Channels.Channel.CreateUnbounded<PendingDelay>();
        private int _calls;

        public Func<int, ServiceResult<int>> Generate { get; init; } = _ => ServiceResult<int>.Success(0);

        public bool ThrowFromCallback { get; init; }

        public int Calls => Volatile.Read(ref _calls);

        public DeadlineReminderScheduler Create() => new(
            _ => Task.FromResult(Generate(Interlocked.Increment(ref _calls))),
            outcome =>
            {
                _outcomes.Writer.TryWrite(outcome);
                if (ThrowFromCallback)
                {
                    throw new InvalidOperationException("işleyici hatası");
                }
            },
            delay: (interval, token) =>
            {
                var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                token.Register(() => source.TrySetCanceled(token));
                _delays.Writer.TryWrite(new PendingDelay(interval, token, source));
                return source.Task;
            });

        public Task<ReminderCheckOutcome> NextOutcomeAsync() => _outcomes.Reader.ReadAsync().AsTask().WaitAsync(TestTimeout);

        public Task<PendingDelay> NextDelayAsync() => _delays.Reader.ReadAsync().AsTask().WaitAsync(TestTimeout);
    }
}
