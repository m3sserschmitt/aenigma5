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

// Calls on the two connections: the forwarding used by the bridge.
public partial class ConnectionVector
{
    public void TargetOn<T>(string method, Func<T, Task> handler)
    => _target.On(method, handler);

    public void SourceOn<T>(string method, Func<T, Task> handler)
    => _source.On(method, handler);

    public Task<bool> InvokeTargetAsync(string method, object? data, CancellationToken cancellationToken = default)
    => InvokeAsync(_target, method, data, cancellationToken);

    public Task<bool> InvokeSourceAsync(string method, object? data, CancellationToken cancellationToken = default)
    => InvokeAsync(_source, method, data, cancellationToken);

    private async Task<bool> InvokeAsync(HubConnection connection, string method, object? data, CancellationToken cancellationToken = default)
    {
        LogForwarding(connection, method, data);
        try
        {
            await connection.InvokeAsync(method, data, cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            // Without the data, which can be an onion: Error events are written also on packaged nodes.
            _logger.LogError(ex, ExceptionInCall, method, this);
            return false;
        }
    }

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
