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
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace Enigma5.App.NetworkBridge;

// Moving the stored messages of each side to the other, page by page, and confirming them (Enigma5.Docs, Chapter 11).
public partial class ConnectionVector
{
    // Result of confirming one page of messages on the hub it was pulled from.
    private enum PageConfirmation { Confirmed, NotSupported, Failed }

    // Confirms the messages pulled from the connection up to supId with Cleanup2 only. Cleanup is never used
    // here: on a peer without Cleanup2 it may confirm messages that were not pulled yet.
    private async Task<PageConfirmation> ConfirmPageAsync(HubConnection connection, long supId, CancellationToken cancellationToken)
    {
        try
        {
            var result = await ReservedCallAsync<InvocationResultDto<bool>>(connection, nameof(IEnigmaHub.Cleanup2), cancellationToken, new CleanupRequestDto(supId));
            return result.Success ? PageConfirmation.Confirmed : PageConfirmation.Failed;
        }
        catch (HubException ex) when (ex.Message.Contains(HubMethodMissingMessage))
        {
            return PageConfirmation.NotSupported;
        }
    }

    // Confirms the messages pulled from the connection, up to supId (null: nothing is left to confirm).
    private async Task<bool> CleanupAsync(HubConnection connection, long? supId, CancellationToken cancellationToken = default)
    {
        if (!Authenticated || !Connected)
        {
            _logger.LogError($"Connection vector {{{Constants.Serilog.ConnectionVectorKey}}} was not properly started or synchronized. Aborting...", this);
            return false;
        }

        if (supId is null)
        {
            return true;
        }

        try
        {
            var result = await ReservedCallAsync<InvocationResultDto<bool>>(connection, nameof(IEnigmaHub.Cleanup2), cancellationToken, new CleanupRequestDto(supId));
            return result.Success;
        }
        catch (HubException ex) when (ex.Message.Contains(HubMethodMissingMessage))
        {
            // Peers running an older version do not have Cleanup2; their Cleanup confirms all pending messages.
            _logger.LogDebug($"Hub of connection vector {{{Constants.Serilog.ConnectionVectorKey}}} has no {nameof(IEnigmaHub.Cleanup2)}; falling back to {nameof(IEnigmaHub.Cleanup)}.", this);
#pragma warning disable CS0618 // Cleanup is obsolete, but it is the only method older peers offer
            var result = await ReservedCallAsync<InvocationResultDto<bool>>(connection, nameof(IEnigmaHub.Cleanup), cancellationToken);
#pragma warning restore CS0618
            return result.Success;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, ExceptionInMethod, nameof(CleanupAsync), this);
            return false;
        }
    }

    public async Task<bool> CleanupAsync(CancellationToken cancellationToken = default)
    {
        _logger.LogDebug($"Cleaning up source for connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.", this);
        var result1 = _sourceToTargetSynchronized && await CleanupAsync(_source, _sourceUnconfirmedUpToId, cancellationToken);
        _logger.LogDebug($"Cleaning up target for connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.", this);
        var result2 = _targetToSourceSynchronized && await CleanupAsync(_target, _targetUnconfirmedUpToId, cancellationToken);
        var result = result1 && result2;
        // As for the synchronization: only a vector that lost a connection is stopped.
        if (!result && !Connected)
        {
            await StopAsync(cancellationToken);
        }
        return result;
    }

    // Pulls the pending messages of one connection (from) page by page and routes them to the other (to). Each page
    // is confirmed on from once all of its messages are routed, so that a break repeats at most the page in
    // progress. A peer without Cleanup2 is confirmed only after the last page, by CleanupAsync: its Cleanup may
    // confirm messages that were never pulled. Returns the highest id that is still to be confirmed that way.
    private async Task<(bool Success, long? UnconfirmedUpToId)> SyncMessagesAsync(HubConnection from, HubConnection to, CancellationToken cancellationToken = default)
    {
        if (!Authenticated || !Connected)
        {
            _logger.LogError(VectorNotStarted, this);
            return (false, null);
        }

        try
        {
            long? lastPulledId = null;
            var confirmEachPage = true;
            var pendingMessages = new List<PendingMessageDto>();
            do
            {
                var pullResult = await ReservedCallAsync<InvocationResultDto<List<PendingMessageDto>>>(from, nameof(IEnigmaHub.Pull2), cancellationToken, new PullRequestDto(lastPulledId));
                if (!pullResult.Success)
                {
                    _logger.LogError($"Failed to pull pending messages on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}", this);
                    return (false, null);
                }
                pendingMessages = pullResult.Data ?? [];
                foreach (var message in pendingMessages)
                {
                    var routeResult = await ReservedCallAsync<InvocationResultDto<bool>>(to, nameof(IEnigmaHub.RouteMessage), cancellationToken, new RoutingRequestDto([message.Content], message.Uuid));
                    if (!routeResult.Success)
                    {
                        _logger.LogError($"Failed to route pending message on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}", this);
                        return (false, null);
                    }
                    lastPulledId = message.Id;
                }

                if (confirmEachPage && lastPulledId is long routedUpToId && pendingMessages.Count > 0)
                {
                    switch (await ConfirmPageAsync(from, routedUpToId, cancellationToken))
                    {
                        case PageConfirmation.NotSupported:
                            _logger.LogDebug($"Hub of connection vector {{{Constants.Serilog.ConnectionVectorKey}}} has no {nameof(IEnigmaHub.Cleanup2)}; the messages are confirmed after the last page.", this);
                            confirmEachPage = false;
                            break;
                        case PageConfirmation.Failed:
                            _logger.LogError($"Failed to confirm pending messages on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}", this);
                            return (false, null);
                    }
                }
            } while (pendingMessages.Count > 0);
            _logger.LogDebug($"Pending messages synchronized on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.", this);
            return (true, confirmEachPage ? null : lastPulledId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, ExceptionInMethod, nameof(SyncMessagesAsync), this);
            return (false, null);
        }
    }

    public async Task<bool> SyncMessagesAsync(CancellationToken cancellationToken = default)
    {
        _logger.LogDebug($"Syncing source to target pending messages on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.", this);
        (_sourceToTargetSynchronized, _sourceUnconfirmedUpToId) = await SyncMessagesAsync(_source, _target, cancellationToken);
        _logger.LogDebug($"Syncing target to source pending messages on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.", this);
        (_targetToSourceSynchronized, _targetUnconfirmedUpToId) = await SyncMessagesAsync(_target, _source, cancellationToken);
        var result = _sourceToTargetSynchronized && _targetToSourceSynchronized;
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
