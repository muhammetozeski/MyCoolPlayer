using System.Diagnostics;
using System.Runtime.CompilerServices;
using Polly;
using Polly.Retry;

namespace MyCoolPlayer.MainProject.Infrastructure;

/// <summary>Centralizes retries and time budgets while preserving the final failure for the outer boundary.</summary>
public static class Resilience
{
    const bool IsLogEnabled = true;

    public static async Task<T> ExecuteResilientlyAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        Func<Exception, bool> shouldRetry,
        CancellationToken cancellationToken = default,
        int retryCount = 2,
        TimeSpan? attemptTimeout = null,
        TimeSpan? totalTimeout = null,
        TimeSpan? retryDelay = null,
        [CallerMemberName] string operationName = "")
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(shouldRetry);
        ArgumentOutOfRangeException.ThrowIfNegative(retryCount);

        var builder = new ResiliencePipelineBuilder()
            .AddTimeout(totalTimeout ?? TimeSpan.FromSeconds(60));

        if (retryCount > 0)
        {
            builder.AddRetry(new RetryStrategyOptions
            {
                MaxRetryAttempts = retryCount,
                Delay = retryDelay ?? TimeSpan.FromMilliseconds(200),
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                ShouldHandle = arguments => ValueTask.FromResult(
                    arguments.Outcome.Exception is Exception exception &&
                    exception is not OperationCanceledException &&
                    shouldRetry(exception)),
                OnRetry = arguments =>
                {
                    if (IsLogEnabled)
                        LogSafely($"operation={operationName}; state=retry-scheduled; failedAttempt={arguments.AttemptNumber + 1}; delayMs={arguments.RetryDelay.TotalMilliseconds:F3}; error={arguments.Outcome.Exception}", isRun: IsLogEnabled);
                    return ValueTask.CompletedTask;
                }
            });
        }

        ResiliencePipeline pipeline = builder
            .AddTimeout(attemptTimeout ?? TimeSpan.FromSeconds(15))
            .Build();

        int attemptNumber = 0;
        Stopwatch total = Stopwatch.StartNew();
        try
        {
            return await pipeline.ExecuteAsync(async token =>
            {
                int attempt = ++attemptNumber;
                Stopwatch stopwatch = Stopwatch.StartNew();
                bool completed = false;
                try
                {
                    if (IsLogEnabled)
                        LogSafely($"operation={operationName}; state=attempt-started; attempt={attempt}", isRun: IsLogEnabled);
                    Task<T> pending = operation(token);
                    T result;
                    try
                    {
                        result = await pending.WaitAsync(token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        ObserveLateCompletion(pending, operationName, attempt);
                        throw;
                    }
                    completed = true;
                    return result;
                }
                finally
                {
                    stopwatch.Stop();
                    if (IsLogEnabled)
                        LogSafely($"operation={operationName}; state=attempt-finished; attempt={attempt}; completed={completed}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
                }
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            total.Stop();
            if (IsLogEnabled)
                LogSafely($"operation={operationName}; state=resilience-finished; attempts={attemptNumber}; elapsedMs={total.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    public static Task ExecuteResilientlyAsync(
        Func<CancellationToken, Task> operation,
        Func<Exception, bool> shouldRetry,
        CancellationToken cancellationToken = default,
        int retryCount = 2,
        TimeSpan? attemptTimeout = null,
        TimeSpan? totalTimeout = null,
        TimeSpan? retryDelay = null,
        [CallerMemberName] string operationName = "") =>
        ExecuteResilientlyAsync(async token =>
        {
            ArgumentNullException.ThrowIfNull(operation);
            await operation(token).ConfigureAwait(false);
            return true;
        }, shouldRetry, cancellationToken, retryCount, attemptTimeout, totalTimeout, retryDelay, operationName);

    static void ObserveLateCompletion(Task pending, string operationName, int attempt)
    {
        _ = pending.ContinueWith(completed =>
        {
            Exception? exception = completed.Exception;
            if (IsLogEnabled)
                LogSafely($"operation={operationName}; state=abandoned-task-completed; attempt={attempt}; status={completed.Status}; error={exception}", isRun: IsLogEnabled);
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}
