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
using Microsoft.AspNetCore.SignalR.Client;

namespace Enigma5.App.NetworkBridge;

// Calls on the two connections: the forwarding used by the bridge, and every call within its time limit and slots.
public partial class ConnectionVector
{
    public void TargetOn<T>(string method, Func<T, Task> handler)
    => _target.On(method, handler);

    public void SourceOn<T>(string method, Func<T, Task> handler)
    => _source.On(method, handler);

    public void TargetOn<T, TResult>(string method, Func<T, Task<TResult>> handler)
    => _target.On(method, handler);

    public void SourceOn<T, TResult>(string method, Func<T, Task<TResult>> handler)
    => _source.On(method, handler);

    public Task<bool> InvokeTargetAsync(string method, object? data, CancellationToken cancellationToken = default)
    => InvokeAsync(_target, method, data, cancellationToken);

    public Task<bool> InvokeSourceAsync(string method, object? data, CancellationToken cancellationToken = default)
    => InvokeAsync(_source, method, data, cancellationToken);

    // Every call of the vector ends within Constants.BridgeCallTimeout, also when its connection hangs, so that a
    // broken connection ends the bridge's run instead of blocking the bridge's runner.
    private static async Task WithTimeLimitAsync(Func<CancellationToken, Task> call, CancellationToken cancellationToken)
    {
        using var timeLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeLimit.CancelAfter(Constants.BridgeCallTimeout);
        await call(timeLimit.Token);
    }

    // A hub method called on one of the two connections by the bridge itself (signing in, synchronization), in one
    // of the places kept for it (Constants.BridgeReservedCallsPerConnection), so that live forwards cannot hold it up.
    private Task<TResult> ReservedCallAsync<TResult>(HubConnection connection, string method, CancellationToken cancellationToken, params object?[] arguments)
    => CallAsync<TResult>(ReferenceEquals(connection, _target) ? _targetReservedSlots : _sourceReservedSlots, connection, method, cancellationToken, arguments);

    // A live forward, in one of the other places of the connection.
    private Task<TResult> LiveCallAsync<TResult>(HubConnection connection, string method, CancellationToken cancellationToken, params object?[] arguments)
    => CallAsync<TResult>(ReferenceEquals(connection, _target) ? _targetLiveSlots : _sourceLiveSlots, connection, method, cancellationToken, arguments);

    // Waiting for a free place and the call itself each have Constants.BridgeCallTimeout, so that a call that is
    // sent always has its whole time for the answer.
    private static async Task<TResult> CallAsync<TResult>(SemaphoreSlim places, HubConnection connection, string method, CancellationToken cancellationToken, object?[] arguments)
    {
        if (!await places.WaitAsync(Constants.BridgeCallTimeout, cancellationToken))
        {
            throw new TimeoutException($"No free place for {method} within {Constants.BridgeCallTimeout}.");
        }
        try
        {
            using var timeLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeLimit.CancelAfter(Constants.BridgeCallTimeout);
            return await connection.InvokeCoreAsync<TResult>(method, arguments, timeLimit.Token);
        }
        finally
        {
            places.Release();
        }
    }

    // The answer of the other side, or an error result if the call failed.
    private async Task<InvocationResultDto<T>> InvokeForResultAsync<T>(HubConnection connection, string method, object? data, CancellationToken cancellationToken = default)
    {
        LogForwarding(connection, method, data);
        try
        {
            return await LiveCallAsync<InvocationResultDto<T>>(connection, method, cancellationToken, data);
        }
        catch (Exception ex)
        {
            // Without the data, which can be an onion: Error events are written also on packaged nodes.
            _logger.LogError(ex, ExceptionInCall, method, this);
            return ErrorResultDto<T>.Create(default, InvocationErrors.ONION_ROUTING_FAILED);
        }
    }

    private async Task<bool> InvokeAsync(HubConnection connection, string method, object? data, CancellationToken cancellationToken = default)
    {
        LogForwarding(connection, method, data);
        try
        {
            await LiveCallAsync<object?>(connection, method, cancellationToken, data);
            return true;
        }
        catch (Exception ex)
        {
            // Without the data, which can be an onion: Error events are written also on packaged nodes.
            _logger.LogError(ex, ExceptionInCall, method, this);
            return false;
        }
    }

    // A page of messages from one side, forwarded to the other in one RouteMessage2 call. The answer has a result for
    // each message, so that the node that gave the page marks as delivered only what was taken.
    public Task<InvocationResultDto<List<RoutingResultDto>>> ForwardPageToTargetAsync(RoutingRequest2Dto page)
    => InvokeForResultAsync<List<RoutingResultDto>>(_target, nameof(IEnigmaHub.RouteMessage2), page);

    public Task<InvocationResultDto<List<RoutingResultDto>>> ForwardPageToSourceAsync(RoutingRequest2Dto page)
    => InvokeForResultAsync<List<RoutingResultDto>>(_source, nameof(IEnigmaHub.RouteMessage2), page);

    private void LogForwarding(HubConnection connection, string method, object? data)
    {
        if (ReferenceEquals(connection, _target))
        {
            _logger.LogDebug($"Invoking target {{{Constants.Serilog.HubMethodNameKey}}} on connection vector {{{Constants.Serilog.ConnectionVectorKey}}} with the following {{@{Constants.Serilog.HubMethodArgumentsKey}}}.", method, this, data);
        }
        else
        {
            _logger.LogDebug($"Invoking source {{{Constants.Serilog.HubMethodNameKey}}} on connection vector {{{Constants.Serilog.ConnectionVectorKey}}} with the following {{@{Constants.Serilog.HubMethodArgumentsKey}}}.", method, this, data);
        }
    }
}
