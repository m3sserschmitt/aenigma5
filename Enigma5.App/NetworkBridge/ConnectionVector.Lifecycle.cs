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
using Microsoft.AspNetCore.SignalR.Client;

namespace Enigma5.App.NetworkBridge;

// Starting and stopping the two connections of a vector, and what happens when one of them closes or reconnects.
public partial class ConnectionVector
{
    public async Task<bool> StartAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            _logger.LogDebug(InvokingMethodOnVector, nameof(StartAsync), this);
            if (_target.State == HubConnectionState.Disconnected)
            {
                _logger.LogDebug($"Starting target connection for connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.", this);
                await WithTimeLimitAsync(_target.StartAsync, cancellationToken);
            }
            else
            {
                _logger.LogDebug($"Target already started for connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.", this);
            }

            if (_source.State == HubConnectionState.Disconnected)
            {
                _logger.LogDebug($"Starting source connection for connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.", this);
                await WithTimeLimitAsync(_source.StartAsync, cancellationToken);
            }
            else
            {
                _logger.LogDebug($"Source already started for connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.", this);
            }

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, ExceptionInMethod, nameof(StartAsync), this);
            await OnTargetClosed(ex);
            return false;
        }
    }

    public async Task<bool> StopAsync(CancellationToken cancellationToken = default)
    => await StopAsync(_target, cancellationToken) && await StopAsync(_source, cancellationToken);

    private async Task OnSourceClosed(Exception? ex)
    {
        _logger.LogError(ex, $"Source closed on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.", this);
        SourceAuthenticated = false;
        await StopAsync(_target);
    }

    private async Task OnTargetClosed(Exception? ex)
    {
        _logger.LogError(ex, $"Target closed on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.", this);
        TargetAuthenticated = false;
        await StopAsync(_source);
        _ = Task.Run(() => Closed?.Invoke(ex, this));
    }

    // After a reconnect the hub sees a new connection, which is not signed in. The vector is stopped,
    // so that the bridge replaces it with a new one that signs in on both sides again.
    private Task OnReconnected(string? connectionId)
    {
        _logger.LogDebug($"Connection vector {{{Constants.Serilog.ConnectionVectorKey}}} reconnected and is no longer signed in. Stopping it...", this);
        SourceAuthenticated = false;
        TargetAuthenticated = false;
        _ = Task.Run(() => StopAsync());
        return Task.CompletedTask;
    }

    private async Task<bool> StopAsync(HubConnection connection, CancellationToken cancellationToken = default)
    {
        try
        {
            if (connection.State != HubConnectionState.Disconnected)
            {
                await WithTimeLimitAsync(connection.StopAsync, cancellationToken);
            }

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error while invoking {{{Constants.Serilog.HubMethodNameKey}}} on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.", nameof(StopAsync), this);
            return false;
        }
    }
}
