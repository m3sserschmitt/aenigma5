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
    // RouteMessage2 call. Each page is confirmed on from with Cleanup2, by the uuids of the messages to has taken; a
    // message it refused stays pending, and the next page follows. A call that fails ends the synchronization, and
    // the next one repeats at most the page in progress.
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
            var refused = 0;
            while (true)
            {
                var pullResult = await ReservedCallAsync<InvocationResultDto<List<PendingMessageDto>>>(from, nameof(IEnigmaHub.Pull2), cancellationToken, new PullRequestDto(lastPulledId));
                if (!pullResult.Success)
                {
                    _logger.LogError($"Failed to pull pending messages on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}", this);
                    return false;
                }
                var pendingMessages = pullResult.Data ?? [];
                if (pendingMessages.Count == 0)
                {
                    break;
                }

                var routing = await RoutePageAsync(to, pendingMessages, cancellationToken);
                if (!routing.Answered)
                {
                    _logger.LogError($"Failed to route pending messages on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}", this);
                    return false;
                }

                lastPulledId = pendingMessages.Max(message => message.Id);
                if (routing.Taken.Count > 0)
                {
                    var confirmation = await ReservedCallAsync<InvocationResultDto<bool>>(from, nameof(IEnigmaHub.Cleanup2), cancellationToken, new CleanupRequestDto(lastPulledId, routing.Taken));
                    if (!confirmation.Success)
                    {
                        _logger.LogError($"Failed to confirm pending messages on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}", this);
                        return false;
                    }
                }
                refused += pendingMessages.Count - routing.Taken.Count;
            }

            if (refused > 0)
            {
                _logger.LogError($"{{Refused}} pending messages were refused on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}; they stay pending.", refused, this);
                return false;
            }
            _logger.LogDebug($"Pending messages synchronized on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.", this);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, ExceptionInMethod, nameof(SyncMessagesAsync), this);
            return false;
        }
    }

    // Routes one page to the connection to, in one RouteMessage2 call. Only uuids of this page count, each once.
    private async Task<PageRouting> RoutePageAsync(HubConnection to, List<PendingMessageDto> page, CancellationToken cancellationToken)
    {
        var answer = await ReservedCallAsync<InvocationResultDto<List<RoutingResultDto>>>(to, nameof(IEnigmaHub.RouteMessage2), cancellationToken,
            new RoutingRequest2Dto([.. page.Select(message => new RoutingMessageDto(message.Content, message.Uuid))]));
        if (!answer.Success)
        {
            return new(false, []);
        }
        var sent = page.Select(message => message.Uuid).OfType<string>().ToHashSet();
        var taken = (answer.Data ?? [])
            .Where(result => result.Success && result.Uuid is not null && sent.Remove(result.Uuid))
            .Select(result => (string?)result.Uuid)
            .ToList();
        return new(true, taken);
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
