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
using Enigma5.App.Hubs;
using Enigma5.App.Hubs.Contracts;
using Enigma5.App.Models;
using Enigma5.App.Models.HubInvocation;
using Enigma5.App.Resources.Commands;
using MediatR;
using Microsoft.AspNetCore.SignalR;

namespace Enigma5.App.Resources.Handlers;

public class DeliverMessagePageHandler(
    IHubContext<RoutingHub> hubContext,
    IMediator commandRouter,
    ILogger<DeliverMessagePageHandler> logger) : IRequestHandler<DeliverMessagePageCommand, CommandResult<int>>
{
    private readonly IHubContext<RoutingHub> _hubContext = hubContext;

    private readonly IMediator _commandRouter = commandRouter;

    private readonly ILogger<DeliverMessagePageHandler> _logger = logger;

    // Success with the number of stored copies marked as delivered: one for each message the neighbor answered as
    // taken. A refused message stays pending, and so does the whole page when the call fails or is not answered.
    public async Task<CommandResult<int>> Handle(DeliverMessagePageCommand request, CancellationToken cancellationToken)
    {
        // The hub context, not the hub: the hub of the call that stored the messages is gone by now.
        var client = _hubContext.Clients.Client(request.ConnectionId);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Constants.MessageDeliveryTimeout);
        InvocationResultDto<List<RoutingResultDto>>? answer;
        try
        {
            answer = await client.InvokeAsync<InvocationResultDto<List<RoutingResultDto>>>(
                nameof(IEnigmaHub.RouteMessage2),
                new RoutingRequest2Dto([.. request.Messages]),
                timeout.Token);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, $"A page of {{Count}} messages was not confirmed by connectionId {{{Constants.Serilog.ConnectionIdKey}}}; the messages stay pending.", request.Messages.Count, request.ConnectionId);
            return CommandResult.CreateResultFailure<int>();
        }

        // Only uuids of this page count, each once.
        var sent = request.Messages.Select(message => message.Uuid).OfType<string>().ToHashSet();
        var taken = (answer?.Success == true ? answer.Data ?? [] : [])
            .Where(result => result.Success && result.Uuid is not null && sent.Remove(result.Uuid))
            .Select(result => result.Uuid!)
            .ToList();

        if (taken.Count == 0)
        {
            return CommandResult.CreateResultSuccess(0);
        }

        var marked = await _commandRouter.Send(new MarkMessagesAsDeliveredCommand(request.Destination, null, taken), cancellationToken);
        return CommandResult.CreateResultSuccess(marked.IsSuccessNotNullResultValue() ? marked.Value : 0);
    }
}
