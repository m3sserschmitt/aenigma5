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
using Enigma5.App.Data;
using Enigma5.App.Hubs.Contracts;

namespace Enigma5.App.Hubs;

// Delivers messages in the background, so that the hub call that stored a message returns without waiting for the
// destination. Each connection has its own queue (ConnectionQueue). The connection of a neighbor (a node's bridge)
// is sent up to Constants.MessagesPageSize messages per RouteMessage2 call, and its queue waits for the answer; a
// client is sent each message with RouteMessage, without waiting.
public class MessageDispatcher(
    IServiceScopeFactory scopeFactory,
    NetworkGraph networkGraph,
    ILogger<MessageDispatcher> logger) : IMessageDispatcher
{
    private readonly IServiceScopeFactory _scopeFactory = scopeFactory;

    private readonly NetworkGraph _networkGraph = networkGraph;

    private readonly ILogger<MessageDispatcher> _logger = logger;

    private readonly ConcurrentDictionary<string, ConnectionQueue> _queues = new();

    public void Dispatch(string connectionId, string destination, long id)
    => _queues.GetOrAdd(connectionId, connectionId => new ConnectionQueue(connectionId, _scopeFactory, _networkGraph, _logger)).Add(destination, id);

    public long? GetFloor(string connectionId)
    => _queues.TryGetValue(connectionId, out var queue) ? queue.Floor : null;

    // A loop that is still running sends what it has left; the connection is gone, so those calls fail and the
    // messages stay pending.
    public void Close(string connectionId) => _queues.TryRemove(connectionId, out _);
}
