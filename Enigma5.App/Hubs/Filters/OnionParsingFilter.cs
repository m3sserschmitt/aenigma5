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

using Microsoft.AspNetCore.SignalR;
using Enigma5.App.Attributes;
using Enigma5.App.Hubs.Extensions;
using Enigma5.App.Hubs.Adapters;
using Enigma5.Structures;
using Enigma5.App.Models;
using Enigma5.App.Models.Contracts;
using Enigma5.App.Models.HubInvocation;
using Enigma5.App.Models.Extensions;
using Enigma5.App.Hubs.Contracts;
using Enigma5.App.Common.Extensions;
using Enigma5.App.Resources.Queries;
using MediatR;

namespace Enigma5.App.Hubs.Filters;

public class OnionParsingFilter(OnionParser parser, IMediator commandRouter, ILogger<OnionParsingFilter> logger)
: BaseFilter<IOnionParsingHub, OnionParsingAttribute>
{
    private readonly OnionParser _parser = parser;

    private readonly IMediator _commandRouter = commandRouter;

    private readonly ILogger<OnionParsingFilter> _logger = logger;

    protected override bool CheckArguments(HubInvocationContext invocationContext)
     => invocationContext.HubMethodArguments.Count == 1 && invocationContext.HubMethodArguments[0] is RoutingRequestDto or RoutingRequest2Dto;

    // Every onion of the request is parsed and passed on, one by one, to the next filter and the hub method, on the
    // same hub object.
    public override async ValueTask<object?> Handle(HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next)
    => invocationContext.HubMethodArguments[0] switch
    {
        RoutingRequest2Dto batch => await HandleBatchAsync(invocationContext, next, batch),
        RoutingRequestDto request => await HandleRequestAsync(invocationContext, next, request),
        _ => InvalidInput(invocationContext)
    };

    // RouteMessage: the answer is the first successful answer of the hub method, or all errors if any onion failed.
    private async ValueTask<object?> HandleRequestAsync(HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next, RoutingRequestDto request)
    {
        object? successResult = null;
        var errors = new HashSet<ErrorDto>();
        var payloads = request.Payloads ?? [];
        var uuid = payloads.Count == 1 ? request.Uuid.NormalizeGuid() : null;

        // Relays (neighbors of this node) route one message per request and must pass its uuid.
        if (await BreaksRelayRulesAsync(invocationContext, payloads.Count != 1 || uuid is null))
        {
            return ErrorResultDto.Create(InvocationErrors.RELAY_ROUTING_RULES_VIOLATED);
        }

        foreach (var payload in payloads)
        {
            if (!await TryParseOnionAsync(invocationContext, payload, uuid))
            {
                errors.AddError(InvocationErrors.ONION_PARSING_FAILED);
                continue;
            }
            var nextResult = await next(invocationContext) as IInvocationResult;
            if (nextResult?.Errors is { } nextErrors)
            {
                errors.AddErrors(nextErrors);
            }
            successResult ??= (nextResult?.Success ?? false) ? nextResult : null;
            _logger.LogDebug($"Onion from connectionId {{{Common.Constants.Serilog.ConnectionIdKey}}} successfully parsed.", invocationContext.Context.ConnectionId);
        }
        if(errors.Count == 0 && successResult is null)
        {
            errors.AddError(InvocationErrors.INTERNAL_ERROR);
        }
        return errors.Count > 0 ? new ErrorResultDto(errors) : successResult;
    }

    // RouteMessage2: every message has its own uuid, also a relay may send several in one request, and the answer
    // tells for each message whether it was taken. An onion that cannot be parsed fails only its own message.
    private async ValueTask<object?> HandleBatchAsync(HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next, RoutingRequest2Dto request)
    {
        var messages = (request.Messages ?? []).Select(message => (Payload: message?.Payload, Uuid: message?.Uuid.NormalizeGuid())).ToList();

        // Relays (neighbors of this node) must give the uuid of every message.
        if (await BreaksRelayRulesAsync(invocationContext, messages.Any(message => message.Uuid is null)))
        {
            return ErrorResultDto.Create(InvocationErrors.RELAY_UUID_REQUIRED);
        }

        var results = new List<RoutingResultDto>();
        foreach (var (payload, uuid) in messages)
        {
            if (!await TryParseOnionAsync(invocationContext, payload, uuid))
            {
                results.Add(new RoutingResultDto(uuid, false));
                continue;
            }
            // A later filter (OnionRoutingFilter) or the hub method that refuses the call refuses all of it, with its
            // own error. Sign-in and validation are checked before this filter runs.
            var answer = await next(invocationContext);
            if (answer is not InvocationResultDto<List<RoutingResultDto>> result || !result.Success)
            {
                return answer;
            }
            results.AddRange(result.Data is { Count: > 0 } answers ? answers : [new RoutingResultDto(uuid, false)]);
        }
        return new SuccessResultDto<List<RoutingResultDto>>(results);
    }

    // Parses one onion and hands its content, next address and uuid to the hub, for the next filter and the hub
    // method.
    private async Task<bool> TryParseOnionAsync(HubInvocationContext invocationContext, string? payload, string? uuid)
    {
        if (!await _parser.ParseAsync(payload!))
        {
            _logger.LogDebug($"Could not parse onion from connectionId {{{Common.Constants.Serilog.ConnectionIdKey}}}", invocationContext.Context.ConnectionId);
            return false;
        }
        _ = new OnionParsingHubAdapter(invocationContext.Hub)
        {
            Content = _parser.Content,
            Next = _parser.NextAddress,
            Uuid = uuid
        };
        return true;
    }

    // True if the caller is a neighbor of this node (a relay) and the request breaks the rules for relays.
    private async Task<bool> BreaksRelayRulesAsync(HubInvocationContext invocationContext, bool rulesBroken)
    {
        if (!await IsNeighborAsync(new IdentityHubAdapter(invocationContext.Hub).ClientAddress) || !rulesBroken)
        {
            return false;
        }
        _logger.LogDebug($"Relay routing rules violated by connectionId {{{Common.Constants.Serilog.ConnectionIdKey}}}.", invocationContext.Context.ConnectionId);
        return true;
    }

    private ErrorResultDto InvalidInput(HubInvocationContext invocationContext)
    {
        _logger.LogDebug($"Invalid input data for {{{Common.Constants.Serilog.HubMethodNameKey}}} method {{@{Common.Constants.Serilog.HubMethodArgumentsKey}}}.", invocationContext.HubMethodName, invocationContext.HubMethodArguments);
        return ErrorResultDto.Create(InvocationErrors.INVALID_INVOCATION_DATA);
    }

    private async Task<bool> IsNeighborAsync(string? address)
    {
        if (address is null)
        {
            return false;
        }

        var neighbors = await _commandRouter.Send(new GetNeighborAddressesQuery());
        return neighbors.Value?.Contains(address) ?? false;
    }
}
