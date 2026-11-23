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

using Enigma5.App.Hubs;
using Enigma5.App.Models;
using Enigma5.App.Hubs.Contracts;
using Enigma5.App.Resources.Commands;
using MediatR;
using Microsoft.AspNetCore.SignalR;

namespace Enigma5.App.Resources.Handlers;

public class DeliverMessageHandler(IHubContext<RoutingHub> hubContext) : IRequestHandler<DeliverMessageCommand, CommandResult<bool>>
{
    private readonly IHubContext<RoutingHub> _hubContext = hubContext;

    // Success once the message was sent; the value is always false, as the stored copy stays pending.
    public async Task<CommandResult<bool>> Handle(DeliverMessageCommand request, CancellationToken cancellationToken)
    {
        // The hub context, not the hub: the hub of the call that stored the message is gone by now.
        var client = _hubContext.Clients.Client(request.ConnectionId);
        await client.SendAsync(nameof(IEnigmaHub.RouteMessage), new RoutingRequestDto([request.Payload], request.Uuid), cancellationToken);
        return CommandResult.CreateResultSuccess(false);
    }
}
