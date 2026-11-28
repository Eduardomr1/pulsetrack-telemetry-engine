using System.Runtime.CompilerServices;
using System.Threading.Channels;
using PulseTrack.Application.Abstractions;
using PulseTrack.Application.DTOs;
using PulseTrack.Domain.Entities;

namespace PulseTrack.Infrastructure.Ingestion;

public sealed class TelemetryIngestionChannel : ITelemetryIngestionChannel
{
    private readonly Channel<ProbeSample> _channel;
    private long _totalEnqueued;
    private long _totalFlushed;
    private long _totalBatches;
    private long _droppedCount;
    private int _currentDepth;
    private double _lastBatchDurationMs;
    private long _lastFlushedTicks;

    public TelemetryIngestionChannel(int capacity = 10_000)
    {
        var options = new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        };

        _channel = Channel.CreateBounded<ProbeSample>(options, _ =>
        {
            Interlocked.Increment(ref _droppedCount);
            Interlocked.Decrement(ref _currentDepth);
        });
    }

    public bool TryEnqueue(ProbeSample sample)
    {
        if (!_channel.Writer.TryWrite(sample))
        {
            return false;
        }

        Interlocked.Increment(ref _totalEnqueued);
        Interlocked.Increment(ref _currentDepth);
        return true;
    }

    public async ValueTask EnqueueAsync(ProbeSample sample, CancellationToken cancellationToken = default)
    {
        await _channel.Writer.WriteAsync(sample, cancellationToken);
        Interlocked.Increment(ref _totalEnqueued);
        Interlocked.Increment(ref _currentDepth);
    }

    public async IAsyncEnumerable<IReadOnlyList<ProbeSample>> ReadBatchesAsync(
        int maxBatchSize,
        TimeSpan maxFlushDelay,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var batch = new List<ProbeSample>(Math.Max(1, maxBatchSize));

        while (!cancellationToken.IsCancellationRequested)
        {
            batch.Clear();

            // Wait for at least one sample
            try
            {
                if (!await _channel.Reader.WaitToReadAsync(cancellationToken))
                {
                    yield break;
                }
            }
            catch (OperationCanceledException)
            {
                yield break;
            }

            // Drain immediately available samples up to maxBatchSize
            while (batch.Count < maxBatchSize && _channel.Reader.TryRead(out var sample))
            {
                batch.Add(sample);
                Interlocked.Decrement(ref _currentDepth);
            }

            // If batch is not full yet, wait briefly for more concurrent samples to coalesce into one SQL batch
            if (batch.Count < maxBatchSize && maxFlushDelay > TimeSpan.Zero)
            {
                using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                delayCts.CancelAfter(maxFlushDelay);

                try
                {
                    while (batch.Count < maxBatchSize && await _channel.Reader.WaitToReadAsync(delayCts.Token))
                    {
                        while (batch.Count < maxBatchSize && _channel.Reader.TryRead(out var next))
                        {
                            batch.Add(next);
                            Interlocked.Decrement(ref _currentDepth);
                        }
                    }
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // Flush window elapsed — emit accumulated batch
                }
            }

            if (batch.Count > 0)
            {
                yield return batch.ToArray();
            }
        }
    }

    public void RecordBatchFlushed(int batchSize, double durationMs)
    {
        Interlocked.Add(ref _totalFlushed, batchSize);
        Interlocked.Increment(ref _totalBatches);
        Volatile.Write(ref _lastBatchDurationMs, Math.Round(durationMs, 2));
        Interlocked.Exchange(ref _lastFlushedTicks, DateTime.UtcNow.Ticks);
    }

    public IngestionChannelStatsDto GetStats()
    {
        var ticks = Interlocked.Read(ref _lastFlushedTicks);
        return new IngestionChannelStatsDto(
            Interlocked.Read(ref _totalEnqueued),
            Interlocked.Read(ref _totalFlushed),
            Interlocked.Read(ref _totalBatches),
            Interlocked.Read(ref _droppedCount),
            Math.Max(0, Volatile.Read(ref _currentDepth)),
            Volatile.Read(ref _lastBatchDurationMs),
            ticks > 0 ? new DateTime(ticks, DateTimeKind.Utc) : null);
    }
}
