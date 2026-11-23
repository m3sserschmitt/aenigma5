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

using System.Collections.Concurrent;
using Enigma5.App.Common;
using Enigma5.App.Data;
using Enigma5.App.Models;
using Enigma5.App.Resources.Commands;
using MediatR;

namespace Enigma5.App.Hubs;

// The messages waiting to be sent to one connection (MessageDispatcher), in order, by a loop that runs while the
// queue has messages. The connection of a neighbor (a node's bridge) gets pages, up to
// Constants.LiveDeliveryWorkersPerConnection in flight at once.
internal sealed class ConnectionQueue(
    string connectionId,
    IServiceScopeFactory scopeFactory,
    NetworkGraph networkGraph,
    ILogger logger)
{
    private readonly ConcurrentQueue<DeliverMessageCommand> _messages = new();

    // Free places for pages in flight.
    private readonly SemaphoreSlim _workers = new(Constants.LiveDeliveryWorkersPerConnection);

    private int _count;

    // 1 while the loop runs.
    private int _running;

    // A message that finds the queue full (Constants.LiveDeliveryQueueSize) is left out: it is stored, so the
    // client pulls it, or the bridge synchronization moves it.
    public void Add(DeliverMessageCommand command)
    {
        if (Interlocked.Increment(ref _count) > Constants.LiveDeliveryQueueSize)
        {
            Interlocked.Decrement(ref _count);
            logger.LogDebug($"Queue of connectionId {{{Constants.Serilog.ConnectionIdKey}}} is full; message {{{Constants.Serilog.UuidKey}}} stays pending.", connectionId, command.Uuid);
            return;
        }

        _messages.Enqueue(command);
        if (Interlocked.Exchange(ref _running, 1) == 0)
        {
            _ = Task.Run(RunAsync);
        }
    }

    // Runs until the queue is empty; pages already sent finish on their own. A message added while the loop stops is
    // either seen by the check after _running is reset, or starts a new loop in Add; never both.
    private async Task RunAsync()
    {
        do
        {
            while (!_messages.IsEmpty)
            {
                await SendNextAsync();
            }
            Volatile.Write(ref _running, 0);
        } while (!_messages.IsEmpty && Interlocked.Exchange(ref _running, 1) == 0);
    }

    // A client is sent one message, without waiting for an answer. A neighbor is sent the next page as soon as a
    // worker is free, with up to Constants.MessagesPageSize messages: a backlog leaves in full pages, each one Tor
    // round trip, and a slow page holds only its own worker. Asked for each send, as a node becomes a neighbor
    // only once the graph lists it; all messages of a connection have the same destination.
    private async Task SendNextAsync()
    {
        try
        {
            if (!_messages.TryPeek(out var next))
            {
                return;
            }
            if (!(await networkGraph.GetNeighborAddressesAsync()).Contains(next.Destination))
            {
                var message = Take(1);
                if (message.Count > 0)
                {
                    await SendAsync(message[0]);
                }
                return;
            }

            await _workers.WaitAsync();
            var page = Take(Constants.MessagesPageSize);
            if (page.Count == 0)
            {
                _workers.Release();
                return;
            }
            _ = SendPageAsync(page);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, $"Could not deliver to connectionId {{{Constants.Serilog.ConnectionIdKey}}}; the messages stay pending.", connectionId);
        }
    }

    // Sends one page in the background and frees its worker when the answer is in, or the call has failed.
    private async Task SendPageAsync(List<DeliverMessageCommand> page)
    {
        try
        {
            await SendAsync(new DeliverMessagePageCommand(
                connectionId,
                page[0].Destination,
                [.. page.Select(message => new RoutingMessageDto(message.Payload, message.Uuid))]));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, $"Could not deliver to connectionId {{{Constants.Serilog.ConnectionIdKey}}}; the messages stay pending.", connectionId);
        }
        finally
        {
            _workers.Release();
        }
    }

    // Exceptions of the handlers are caught and logged by the command log behavior.
    private async Task SendAsync<TResult>(IRequest<TResult> command)
    {
        using var scope = scopeFactory.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IMediator>().Send(command);
    }

    private List<DeliverMessageCommand> Take(int count)
    {
        var messages = new List<DeliverMessageCommand>(count);
        while (messages.Count < count && _messages.TryDequeue(out var message))
        {
            messages.Add(message);
            Interlocked.Decrement(ref _count);
        }
        return messages;
    }
}
