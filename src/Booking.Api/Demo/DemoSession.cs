using System.Collections.Concurrent;

namespace Booking.Api.Demo;

/// <summary>The visitor whose copy the current request or sweep works on, for the parts that run outside DI scopes.</summary>
internal static class DemoSession
{
    private static readonly AsyncLocal<string?> _current = new();

    public static string? Current
    {
        get => _current.Value;
        set => _current.Value = value;
    }
}

/// <summary>An email the demo caught instead of sending.</summary>
internal sealed record DemoEmail(Guid Id, DateTimeOffset SentAt, string To, string Subject, string TextBody, string HtmlBody);

/// <summary>
/// Catches every email the app sends, per visitor, so the demo can show them in the page and nothing
/// leaves the machine. Keeps the last 30 per visitor, in memory.
/// </summary>
internal sealed class DemoEmailTransport(TimeProvider time) : IEmailTransport
{
    private const int Keep = 30;
    private readonly ConcurrentDictionary<string, List<DemoEmail>> _inboxes = new(StringComparer.Ordinal);

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        if (DemoSession.Current is { } session)
        {
            var inbox = _inboxes.GetOrAdd(session, _ => []);
            lock (inbox)
            {
                inbox.Insert(0, new DemoEmail(Guid.NewGuid(), time.GetUtcNow(), message.To, message.Subject, message.TextBody, message.HtmlBody));
                if (inbox.Count > Keep)
                {
                    inbox.RemoveRange(Keep, inbox.Count - Keep);
                }
            }
        }

        return Task.CompletedTask;
    }

    public IReadOnlyList<DemoEmail> InboxOf(string session)
    {
        if (!_inboxes.TryGetValue(session, out var inbox))
        {
            return [];
        }

        lock (inbox)
        {
            return [.. inbox];
        }
    }

    public void Forget(IEnumerable<string> liveSessions)
    {
        var live = liveSessions.ToHashSet(StringComparer.Ordinal);
        foreach (var session in _inboxes.Keys.Where(id => !live.Contains(id)))
        {
            _inboxes.TryRemove(session, out _);
        }
    }
}

/// <summary>In the demo, booking emails go out in the request itself, so they show in the page at once.</summary>
internal sealed class DemoBookingEmailQueue(BookingEmailSweep sweep) : IBookingEmailQueue
{
    public Task NotifyAsync(CancellationToken cancellationToken) => sweep.RunAsync(cancellationToken);
}
