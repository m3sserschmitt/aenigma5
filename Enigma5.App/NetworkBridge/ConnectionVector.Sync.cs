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
using Enigma5.App.Models;
using Enigma5.App.Hubs.Contracts;
using Enigma5.App.Models.HubInvocation;
using Microsoft.AspNetCore.SignalR.Client;
using Enigma5.App.NetworkBridge.Models;

namespace Enigma5.App.NetworkBridge;

// Moving the stored messages of each side to the other, page by page, and confirming them (Enigma5.Docs, Chapter 11).
public partial class ConnectionVector
{
    // Pulls the pending messages of one connection (from) page by page and routes them to the other (to), a page per
    // RouteMessage2 call. Each page is confirmed on from with Cleanup2, up to the last message taken without a gap,
    // so that a break repeats at most the rest of the page in progress.
    private async Task<bool> SyncMessagesAsync(HubConnection from, HubConnection to, CancellationToken cancellationToken = default)
    {
        if (!Authenticated || !Connected)
        {
            _logger.LogError(VectorNotStarted, this);
            return false;
        }

        try
        {
            long? lastPulledId = null;
            var pendingMessages = new List<PendingMessageDto>();
            do
            {
                var pullResult = await ReservedCallAsync<InvocationResultDto<List<PendingMessageDto>>>(from, nameof(IEnigmaHub.Pull2), cancellationToken, new PullRequestDto(lastPulledId));
                if (!pullResult.Success)
                {
                    _logger.LogError($"Failed to pull pending messages on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}", this);
                    return false;
                }
                pendingMessages = pullResult.Data ?? [];
                var routing = await RoutePageAsync(to, pendingMessages, cancellationToken);
                if (routing.RoutedUpToId is long routedUpToId)
                {
                    lastPulledId = routedUpToId;
                    var confirmation = await ReservedCallAsync<InvocationResultDto<bool>>(from, nameof(IEnigmaHub.Cleanup2), cancellationToken, new CleanupRequestDto(routedUpToId));
                    if (!confirmation.Success)
                    {
                        _logger.LogError($"Failed to confirm pending messages on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}", this);
                        return false;
                    }
                }

                if (!routing.AllRouted)
                {
                    _logger.LogError($"Failed to route pending message on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}", this);
                    return false;
                }
            } while (pendingMessages.Count > 0);
            _logger.LogDebug($"Pending messages synchronized on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.", this);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, ExceptionInMethod, nameof(SyncMessagesAsync), this);
            return false;
        }
    }

    // Routes one page to the connection to, in one RouteMessage2 call.
    private async Task<PageRouting> RoutePageAsync(HubConnection to, List<PendingMessageDto> page, CancellationToken cancellationToken)
    {
        long? routedUpToId = null;
        if (page.Count == 0)
        {
            return new(null, true);
        }
        var answer = await ReservedCallAsync<InvocationResultDto<List<RoutingResultDto>>>(to, nameof(IEnigmaHub.RouteMessage2), cancellationToken,
            new RoutingRequest2Dto([.. page.Select(message => new RoutingMessageDto(message.Content, message.Uuid))]));
        var results = answer.Success ? answer.Data ?? [] : [];
        for (var i = 0; i < page.Count; i++)
        {
            if (i >= results.Count || !results[i].Success || results[i].Uuid != page[i].Uuid)
            {
                return new(routedUpToId, false);
            }
            routedUpToId = page[i].Id;
        }
        return new(routedUpToId, true);
    }

    public async Task<bool> SyncMessagesAsync(CancellationToken cancellationToken = default)
    {
        // Both directions at the same time, so that a backlog in one direction does not hold up the other.
        _logger.LogDebug($"Syncing pending messages in both directions on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.", this);
        var sourceToTarget = SyncMessagesAsync(_source, _target, cancellationToken);
        var targetToSource = SyncMessagesAsync(_target, _source, cancellationToken);
        var result = await sourceToTarget & await targetToSource;
        // A synchronization that failed on a slow but working link (a call ran out of time) leaves the vector as it
        // is: what is still pending is moved by the next synchronization. Only a vector that lost a connection is
        // stopped, so that the bridge replaces it.
        if (!result && !Connected)
        {
            await StopAsync(cancellationToken);
        }
        return result;
    }
}
