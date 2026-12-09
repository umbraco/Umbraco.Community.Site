using System.Collections.Concurrent;
using System.Threading.Channels;

namespace UmbracoCommunity.Web.Features.Profiles;

/// <summary>
/// The members whose older activity is waiting to be fetched (see <see cref="ProfileHistory"/>), worked through by
/// <see cref="ProfileHistoryFillService"/>. A member is queued once, however often their profile is asked for meanwhile.
/// </summary>
public sealed class ProfileHistoryFillQueue
{
    private readonly Channel<ProfileHistoryFillRequest> _channel = Channel.CreateUnbounded<ProfileHistoryFillRequest>();
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _pending = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Queues a fill of <paramref name="groups"/> for <paramref name="handle"/>, unless one is queued or running already.
    /// The task completes when that fill is done (whether or not it fetched everything); it never faults.
    /// </summary>
    public Task Enqueue(string handle, IReadOnlySet<string> groups)
    {
        var created = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = _pending.GetOrAdd(handle, created);
        if (ReferenceEquals(pending, created) && !_channel.Writer.TryWrite(new ProfileHistoryFillRequest(handle, groups)))
        {
            _pending.TryRemove(handle, out _);
            created.TrySetResult();
        }

        return pending.Task;
    }

    /// <summary>True while a fill for <paramref name="handle"/> is queued or running.</summary>
    public bool IsPending(string handle) => _pending.ContainsKey(handle);

    internal ValueTask<ProfileHistoryFillRequest> ReadAsync(CancellationToken cancellationToken) => _channel.Reader.ReadAsync(cancellationToken);

    /// <summary>Marks the fill for <paramref name="handle"/> done, so the next request for it can queue another.</summary>
    internal void Complete(string handle)
    {
        if (_pending.TryRemove(handle, out var pending))
        {
            pending.TrySetResult();
        }
    }
}

/// <summary>A queued fill: the member's handle and the groups to fetch.</summary>
public sealed record ProfileHistoryFillRequest(string Handle, IReadOnlySet<string> Groups);
