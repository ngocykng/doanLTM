using System.Collections.Concurrent;
using System.Threading.Channels;
using BilingualVocabApi.Models;

namespace BilingualVocabApi.Services;

public sealed class ServerLogEventHub
{
    private readonly ConcurrentDictionary<Guid, Channel<ApiLog>> _subscribers = new();

    public Subscription Subscribe()
    {
        var id = Guid.NewGuid();
        var channel = Channel.CreateUnbounded<ApiLog>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });
        _subscribers[id] = channel;
        return new Subscription(this, id, channel.Reader);
    }

    public void Publish(ApiLog log)
    {
        foreach (var channel in _subscribers.Values)
            channel.Writer.TryWrite(log);
    }

    private void Unsubscribe(Guid id)
    {
        if (_subscribers.TryRemove(id, out var channel))
            channel.Writer.TryComplete();
    }

    public sealed class Subscription : IDisposable
    {
        private readonly ServerLogEventHub _hub;
        private readonly Guid _id;

        internal Subscription(ServerLogEventHub hub, Guid id, ChannelReader<ApiLog> reader)
        {
            _hub = hub;
            _id = id;
            Reader = reader;
        }

        public ChannelReader<ApiLog> Reader { get; }

        public void Dispose() => _hub.Unsubscribe(_id);
    }
}
