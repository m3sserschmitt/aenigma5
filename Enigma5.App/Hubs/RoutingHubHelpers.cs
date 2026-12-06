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

using Enigma5.App.Common.Extensions;
using Enigma5.App.Models;
using Enigma5.App.Models.HubInvocation;
using Enigma5.App.Resources.Commands;
using Enigma5.App.Resources.Handlers;
using Enigma5.App.Resources.Queries;
using Enigma5.Crypto;
using Microsoft.AspNetCore.SignalR;

namespace Enigma5.App.Hubs;

public partial class RoutingHub
{
    private async Task<bool> IsLocalAddress(string publicKey)
    => await _certificateManager.GetAddressAsync() == CertificateHelper.GetHexAddressFromPublicKey(publicKey);

    private async Task<bool> Authenticate(string publicKey, string signature)
    => await _sessionManager.AuthenticateAsync(
            Context.ConnectionId,
            publicKey!,
            signature!,
            await IsLocalAddress(publicKey!) ? Context.Items[Common.Constants.XImpersonateServiceHeaderKey] as string : null);

    private Task<bool> SendAsync(string connectionId, string method, object? arg1)
    {
        try
        {
            var clientProxy = Clients.Client(connectionId);
            Task.Run(() => clientProxy.SendAsync(method, arg1));
            return Task.FromResult(true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error encountered while calling {{{nameof(HubInvocationContext.HubMethodName)}}} for {{{nameof(Context.ConnectionId)}}}.",
            nameof(SendAsync),
            Context.ConnectionId);
            return Task.FromResult(false);
        }
    }

    private async Task<VertexBroadcastRequestDto?> AddNewAdjacencies(List<string> addresses)
    => (await _commandRouter.Send(new UpdateLocalAdjacencyCommand(addresses, true))).Value;


    private async Task<VertexBroadcastRequestDto?> RemoveAdjacencies(List<string> addresses)
    => (await _commandRouter.Send(new UpdateLocalAdjacencyCommand(addresses, false))).Value;

    private async Task<IEnumerable<Task<bool>>> GenerateBroadcastTask(IEnumerable<VertexBroadcastRequestDto> adjacencyLists)
    {
        var tasks = new List<Task<bool>>();
        var result = await _commandRouter.Send(new GetNeighborAddressesQuery());

        if (!result.IsSuccessNotNullResultValue())
        {
            return tasks;
        }

        foreach (var address in result.Value ?? [])
        {
            var connectionId = await _sessionManager.TryGetConnectionIdAsync(address);
            if (connectionId != null)
            {
                foreach (var adjacencyList in adjacencyLists)
                {
                    tasks.Add(SendAsync(connectionId!, nameof(Broadcast), adjacencyList));
                }
            }
        }
        return tasks;
    }

    private async Task<bool> SendBroadcast(IEnumerable<VertexBroadcastRequestDto> adjacencyLists)
    => (await Task.WhenAll(await GenerateBroadcastTask(adjacencyLists))).All(success => success);

    // Stores the message the filters have parsed for this call and hands it over for delivery. Returns whether the
    // message was taken, and its uuid: the one stored, or the one given if nothing was stored.
    private async Task<(bool Success, string? Uuid)> RouteParsedMessageAsync()
    {
        if (Content is null)
        {
            return (false, Uuid);
        }
        var result = await CreatePendingMessage();
        if (DestinationConnectionId != null && result.IsSuccessNotNullResultValue())
        {
            _messageDispatcher.Dispatch(DestinationConnectionId, Next!, result!.Value!.Id);
        }
        var storedUuid = result?.Value?.Uuid;
        var success = (Uuid == null && storedUuid != null) || (Uuid != null && Uuid == storedUuid);
        return (success, storedUuid ?? Uuid);
    }

    private async Task<CommandResult<PendingMessageDto>> CreatePendingMessage()
    {
        if (Content != null)
        {
            _logger.LogDebug($"Saving onion for connectionId {{{nameof(Context.ConnectionId)}}}.", Context.ConnectionId);
            var encodedContent = Convert.ToBase64String(Content);
            if (encodedContent is null)
            {
                _logger.LogError($"Could not base64 onion content for connectionId {{{nameof(Context.ConnectionId)}}}", Context.ConnectionId);
                return CommandResult.CreateResultFailure<PendingMessageDto>();
            }
            return await _commandRouter.Send(new CreatePendingMessageCommand(Next!, encodedContent, Uuid));
        }
        _logger.LogDebug($"Could not save pending message for connectionId {{{nameof(Context.ConnectionId)}}} because the content is null.", Context.ConnectionId);
        return CommandResult.CreateResultFailure<PendingMessageDto>();
    }

    // On the connection of a neighbor, only messages older than any its queue holds (IMessageDispatcher.GetFloor):
    // up to the one before the floor.
    private async Task<List<PendingMessageDto>> GetPendingMessagesAsync(string address, long? infId, int pageSize)
    {
        var result = await _commandRouter.Send(new GetPendingMessagesByDestinationQuery(address, infId, pageSize, _messageDispatcher.GetFloor(Context.ConnectionId) - 1));
        if (!result.IsSuccessNotNullResultValue())
        {
            return [];
        }
        var messages = result.Value ?? [];
        RecordPulledMessages(messages);
        return messages;
    }

    // Highest message id returned by Pull or Pull2 on this connection; Cleanup never confirms beyond it.
    private long? LastPulledMessageId
    => Context.Items.TryGetValue(Common.Constants.HubConnectionLastPulledMessageIdKey, out var value) ? value as long? : null;

    private void RecordPulledMessages(List<PendingMessageDto> messages)
    {
        if (messages.Count == 0)
        {
            return;
        }

        var highestId = messages.Max(message => message.Id);
        if (LastPulledMessageId is not long lastPulled || highestId > lastPulled)
        {
            Context.Items[Common.Constants.HubConnectionLastPulledMessageIdKey] = highestId;
        }
    }

    // All pulled messages up to the requested one, or only those of them with one of the given uuids.
    private async Task<InvocationResultDto<bool>> ConfirmDeliveryAsync(string methodName, long? requestedSupId, List<string?>? uuids = null)
    {
        if (ClientAddress is null)
        {
            _logger.LogError($"ClientAddress null while invoking {{{Common.Constants.Serilog.HubMethodNameKey}}} for connectionId {{{Common.Constants.Serilog.ConnectionIdKey}}}.",
            methodName,
            Context.ConnectionId);
            return Error<bool>(InvocationErrors.INTERNAL_ERROR);
        }

        // Only messages this connection has actually received can be confirmed.
        if (LastPulledMessageId is not long lastPulled)
        {
            return Ok(true);
        }
        var supId = requestedSupId is long requested ? Math.Min(requested, lastPulled) : lastPulled;

        var result = await _commandRouter.Send(new MarkMessagesAsDeliveredCommand(ClientAddress, supId, uuids?.Select(uuid => uuid.NormalizeGuid()!).ToList()));
        if (result.IsSuccessNotNullResultValue())
        {
            return Ok(true);
        }

        _logger.LogError($"Could not clean up pending messages while invoking {{{Common.Constants.Serilog.HubMethodNameKey}}} for connectionId {{{Common.Constants.Serilog.ConnectionIdKey}}}; Command result: {{@{Common.Constants.Serilog.CommandResultKey}}}.",
        methodName,
        Context.ConnectionId,
        result);
        return Error<bool>(InvocationErrors.INTERNAL_ERROR);
    }

    private async Task<bool> SendBroadcast(VertexBroadcastRequestDto adjacencyLists)
    => await SendBroadcast([adjacencyLists]);

    private static InvocationResultDto<T> Ok<T>(T response) => new SuccessResultDto<T>(response);

    private static Task<InvocationResultDto<T>> OkAsync<T>(T response) => Task.FromResult(Ok(response));

    private static InvocationResultDto<T> Error<T>(T? response, string error) => ErrorResultDto<T>.Create(response, error);

    private static Task<InvocationResultDto<T>> ErrorAsync<T>(T? response, string error) => Task.FromResult(Error(response, error));

    private static InvocationResultDto<T> Error<T>(string error) => Error<T>(default, error);

    private static Task<InvocationResultDto<T>> ErrorAsync<T>(string error)
    => Task.FromResult(Error<T>(error));
}
