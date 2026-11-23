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

using Enigma5.App.Resources.Handlers;
using MediatR;

namespace Enigma5.App.Resources.Commands;

// Sends a stored message to the connection signed in as its destination, without waiting for an answer: a client,
// or a neighbor whose bridge does not take pages (DeliverMessagePageCommand). The stored copy stays pending: the
// client pulls and confirms it, and the bridge synchronization moves it for a neighbor.
public class DeliverMessageCommand(string connectionId, string destination, string payload, string uuid)
: IRequest<CommandResult<bool>>
{
    public string ConnectionId { get; private set; } = connectionId;

    public string Destination { get; private set; } = destination;

    public string Payload { get; private set; } = payload;

    public string Uuid { get; private set; } = uuid;
}
