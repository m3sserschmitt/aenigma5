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

using Enigma5.App.Models;
using Enigma5.App.Resources.Handlers;
using MediatR;

namespace Enigma5.App.Resources.Commands;

// Gives up to Constants.MessagesPageSize stored messages, all for the same neighbor, to the connection signed in as
// that neighbor (its bridge), in one RouteMessage2 call. Each message the neighbor takes is marked as delivered.
public class DeliverMessagePageCommand(string connectionId, string destination, List<RoutingMessageDto> messages)
: IRequest<CommandResult<int>>
{
    public string ConnectionId { get; private set; } = connectionId;

    public string Destination { get; private set; } = destination;

    public List<RoutingMessageDto> Messages { get; private set; } = messages;
}
