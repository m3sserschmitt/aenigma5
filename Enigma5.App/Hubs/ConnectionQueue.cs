/*
    Aenigma - Federated messaging system
    Copyright © 2023-2026 Romulus-Emanuel Ruja <romulus.ruja@aenigma.ro>

    This file is part of Aenigma project.

    Aenigma is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    Aenigma is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with Aenigma.  If not, see <https://www.gnu.org/licenses/>.
*/

using Enigma5.App.Common;
using Enigma5.App.Data;
using Enigma5.App.Models;
using Enigma5.App.Resources.Commands;
using Enigma5.App.Resources.Handlers;
using Enigma5.App.Resources.Queries;
using MediatR;

namespace Enigma5.App.Hubs;

// The messages waiting to be sent to one connection (MessageDispatcher), in order, by a loop that runs while the
// queue has messages. The queue keeps only the ids of stored messages and reads their content just before sending,
// leaving out what has been confirmed in the meantime. The connection of a neighbor (a node's bridge) gets pages, up
// to Constants.LiveDeliveryWorkersPerConnection in flight at once; a client gets one message per call.
internal sealed class ConnectionQueue(
    string connectionId,
    IServiceScopeFactory scopeFactory,
    NetworkGraph networkGraph,
    ILogger logger)
{
    // Guards _messages, _outstanding and _destination.
    private readonly Lock _lock = new();

    private readonly Queue<long> _messages = new();

    // The ids queued or in a page in flight; the lowest is the floor (Floor).
    private readonly SortedSet<long> _outstanding = [];

    // Free places for pages in flight.
    private readonly SemaphoreSlim _workers = new(Constants.LiveDeliveryWorkersPerConnection);

    // All messages of a connection have the same destination.
    private string? _destination;

    // Whether the destination was a neighbor at the last send. Until the first send, the queue counts as a client's.
    private volatile bool _neighbor;

    // 1 while the loop runs.
    private int _running;

    // The lowest id queued or in flight to a neighbor, or null. The bridge synchronization of this connection takes
    // only older messages (Pull2), so that a message is not sent by both; a message of a page that failed or was
    // refused is no longer outstanding, so it falls below the floor and the synchronization takes it.
    public long? Floor
    {
        get
        {
            if (!_neighbor)
            {
                return null;
            }
            lock (_lock)
            {
                return _outstanding.Count > 0 ? _outstanding.Min : null;
            }
        }
    }

    // A message that finds the queue full (Constants.LiveDeliveryNeighborQueueSize, or LiveDeliveryClientQueueSize)
    // is left out: it is stored, so the client pulls it, or the bridge synchronization moves it.
    public void Add(string destination, long id)
    {
        lock (_lock)
        {
            if (_messages.Count >= (_neighbor ? Constants.LiveDeliveryNeighborQueueSize : Constants.LiveDeliveryClientQueueSize))
            {
                logger.LogDebug($"Queue of connectionId {{{Constants.Serilog.ConnectionIdKey}}} is full; message {{Id}} stays pending.", connectionId, id);
                return;
            }
            _destination ??= destination;
            _messages.Enqueue(id);
            _outstanding.Add(id);
        }

        if (Interlocked.Exchange(ref _running, 1) == 0)
        {
            _ = Task.Run(RunAsync);
        }
    }

    private bool IsEmpty
    {
        get
        {
            lock (_lock)
            {
                return _messages.Count == 0;
            }
        }
    }

    // Runs until the queue is empty; pages already sent finish on their own. A message added while the loop stops is
    // either seen by the check after _running is reset, or starts a new loop in Add; never both.
    private async Task RunAsync()
    {
        do
        {
            while (!IsEmpty)
            {
                await SendNextAsync();
            }
            Volatile.Write(ref _running, 0);
        } while (!IsEmpty && Interlocked.Exchange(ref _running, 1) == 0);
    }

    // The next page, of up to Constants.MessagesPageSize messages, is read from storage in one query. A client is
    // sent its messages one per call, without waiting for an answer. A neighbor is sent the page as soon as a worker
    // is free: a backlog leaves in full pages, each one Tor round trip, and a slow page holds only its own worker.
    // Asked for each send, as a node becomes a neighbor only once the graph lists it.
    private async Task SendNextAsync()
    {
        try
        {
            string destination;
            lock (_lock)
            {
                if (_messages.Count == 0 || _destination is null)
                {
                    return;
                }
                destination = _destination;
            }
            _neighbor = (await networkGraph.GetNeighborAddressesAsync()).Contains(destination);
            if (!_neighbor)
            {
                await SendToClientAsync(destination, Dequeue(Constants.MessagesPageSize));
                return;
            }

            await _workers.WaitAsync();
            var page = Dequeue(Constants.MessagesPageSize);
            if (page.Count == 0)
            {
                _workers.Release();
                return;
            }
            _ = SendPageAsync(destination, page);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, $"Could not deliver to connectionId {{{Constants.Serilog.ConnectionIdKey}}}; the messages stay pending.", connectionId);
        }
    }

    private async Task SendToClientAsync(string destination, List<long> ids)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
            foreach (var message in await ReadFromStorageAsync(mediator, destination, ids))
            {
                await mediator.Send(new DeliverMessageCommand(connectionId, destination, message.Content!, message.Uuid!));
            }
        }
        finally
        {
            RemoveFromOutstanding(ids);
        }
    }

    // Sends one page in the background and frees its worker when the answer is in, or the call has failed.
    private async Task SendPageAsync(string destination, List<long> ids)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
            var page = await ReadFromStorageAsync(mediator, destination, ids);
            if (page.Count > 0)
            {
                await mediator.Send(new DeliverMessagePageCommand(
                    connectionId,
                    destination,
                    [.. page.Select(message => new RoutingMessageDto(message.Content, message.Uuid))]));
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, $"Could not deliver to connectionId {{{Constants.Serilog.ConnectionIdKey}}}; the messages stay pending.", connectionId);
        }
        finally
        {
            RemoveFromOutstanding(ids);
            _workers.Release();
        }
    }

    // The messages still pending, with their content. Exceptions of the handlers are caught and logged by the command
    // log behavior.
    private static async Task<List<PendingMessageDto>> ReadFromStorageAsync(IMediator mediator, string destination, List<long> ids)
    {
        if (ids.Count == 0)
        {
            return [];
        }
        var result = await mediator.Send(new GetPendingMessagesByIdsQuery(destination, ids));
        return [.. (result.IsSuccessNotNullResultValue() ? result.Value! : []).Where(message => message.Content is not null && message.Uuid is not null)];
    }

    private List<long> Dequeue(int count)
    {
        var ids = new List<long>(count);
        lock (_lock)
        {
            while (ids.Count < count && _messages.TryDequeue(out var id))
            {
                ids.Add(id);
            }
        }
        return ids;
    }

    // The messages are no longer outstanding: sent, confirmed in the meantime, or failed.
    private void RemoveFromOutstanding(List<long> ids)
    {
        lock (_lock)
        {
            foreach (var id in ids)
            {
                _outstanding.Remove(id);
            }
        }
    }
}
