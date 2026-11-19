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

using Enigma5.App.Models;
using Enigma5.App.Hubs.Contracts;
using Enigma5.App.Models.HubInvocation;
using Enigma5.Security.Contracts;
using Microsoft.AspNetCore.SignalR.Client;

namespace Enigma5.App.NetworkBridge.Extensions;

public static class HubConnectionExtensions
{
    public static async Task<bool> AuthenticateAsync(
        this HubConnection connection,
        ICertificateManager certificateManager,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var publicKey = await certificateManager.GetPublicKeyAsync();
            if(string.IsNullOrWhiteSpace(publicKey))
            {
                return false;
            }

            var nonce = await connection.InvokeAsync<InvocationResultDto<string>>(nameof(IEnigmaHub.GenerateToken), cancellationToken);

            if (!nonce.Success || nonce.Data is null)
            {
                return false;
            }

            using var signer = await certificateManager.CreateSignerAsync();
            var data = signer.Sign(Convert.FromBase64String(nonce.Data));

            if (data is null)
            {
                return false;
            }

            var authentication = await connection.InvokeAsync<InvocationResultDto<bool>>(
                nameof(IEnigmaHub.Authenticate),
                new AuthenticationRequestDto(publicKey, Convert.ToBase64String(data)),
                cancellationToken);

            return authentication.Success && authentication.Data;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static Task InvokeAsync<T>(HubConnection target, string method, T data)
    {
        try
        {
            return target.InvokeAsync(method, data);
        }
        catch (Exception)
        {
            // TODO: Log this exception!
            return Task.CompletedTask;
        }
    }

    public static void Forward<T>(this ConnectionVector connectionVector, string method)
    where T : class
    {
        connectionVector.SourceOn<T>(method, async data => await connectionVector.InvokeTargetAsync(method, data, CancellationToken.None));
        connectionVector.TargetOn<T>(method, async data => await connectionVector.InvokeSourceAsync(method, data, CancellationToken.None));
    }

    public static void ForwardMessageRouting(this ConnectionVector connection)
    {
        connection.Forward<RoutingRequestDto>(nameof(IEnigmaHub.RouteMessage));
    }

    public static void ForwardBroadcasts(this ConnectionVector connection)
    {
        connection.Forward<VertexBroadcastRequestDto>(nameof(IEnigmaHub.Broadcast));
    }


    public static async Task<bool> StartAsync(this IEnumerable<ConnectionVector> connections, CancellationToken cancellationToken = default)
    {
        var results = await Task.WhenAll(connections.Select(async connection => await connection.StartAsync(cancellationToken)));
        return results.All(result => result);
    }

    public static async Task<bool> StopAsync(this IEnumerable<ConnectionVector> connections, CancellationToken cancellationToken = default)
    {
        var results = await Task.WhenAll(connections.Select(async connection => await connection.StopAsync(cancellationToken)));
        return results.All(result => result);
    }

    public static async Task<bool> StartAuthenticationAsync(this IEnumerable<ConnectionVector> connections, CancellationToken cancellationToken = default)
    {
        var results = await Task.WhenAll(connections.Select(async connection => await connection.StartAuthenticationAsync(cancellationToken)));
        return results.All(result => result);
    }

    public static async Task<bool> CleanupAsync(this IEnumerable<ConnectionVector> connections, CancellationToken cancellationToken = default)
    {
        var results = await Task.WhenAll(connections.Select(async connection => await connection.CleanupAsync(cancellationToken)));
        return results.All(result => result);
    }

    public static async Task<bool> SyncMessagesAsync(this IEnumerable<ConnectionVector> connections, CancellationToken cancellationToken = default)
    {
        var results = await Task.WhenAll(connections.Select(async connection => await connection.SyncMessagesAsync(cancellationToken)));
        return results.All(result => result);
    }
}
