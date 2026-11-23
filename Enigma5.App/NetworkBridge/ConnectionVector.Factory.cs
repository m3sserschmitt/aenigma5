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
using Enigma5.App.Data;
using Enigma5.App.Models;
using Enigma5.Security.Contracts;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.SignalR.Client;

namespace Enigma5.App.NetworkBridge;

// Creating vectors for the configured peers, and the SignalR connections they use.
public partial class ConnectionVector
{
    public static ConnectionVector Create(
        string sourceHubUrl,
        PeerDto peer,
        NetworkGraphValidationPolicy networkGraphValidationPolicy,
        ICertificateManager certificateManager,
        IConfiguration configuration,
        ILoggerFactory loggerFactory,
        ILogger logger)
    => new(
        sourceHubUrl,
        (string.IsNullOrWhiteSpace(peer.Host) ? null : peer.Host)
        ?? throw new ArgumentException("Peer host could not be null or white spaces."),
        peer.Address,
        networkGraphValidationPolicy,
        certificateManager,
        configuration,
        loggerFactory,
        logger);

    private static HubConnection CreateHubConnection(string baseUrl, ILoggerFactory loggerFactory, Action<HttpConnectionOptions> httpOptions)
    {
        var builder = new HubConnectionBuilder().WithUrl(
        $"{baseUrl.Trim('/')}/{Constants.OnionRoutingEndpoint}",
        options => httpOptions(options))
        .WithAutomaticReconnect([.. Constants.SignalRReconnectDelays])
        .WithKeepAliveInterval(Constants.SignalRKeepAliveInterval)
        .WithServerTimeout(Constants.SignalRServerTimeoutInterval);
        // The client logs through the node's logging, with its levels, so that a transport that fails or falls back
        // shows in the node's log.
        builder.Services.AddSingleton(loggerFactory);
        var connection = builder.Build();
        connection.HandshakeTimeout = Constants.SignalRHandshakeTimeout;
        return connection;
    }

    public static HubConnection CreateHubConnection(string baseUrl, ILoggerFactory loggerFactory)
    => CreateHubConnection(baseUrl, loggerFactory, x => { });

    public static HashSet<ConnectionVector> CreateConnections(
        string sourceUrl,
        List<PeerDto> peers,
        NetworkGraphValidationPolicy networkGraphValidationPolicy,
        ICertificateManager certificateManager,
        IConfiguration configuration,
        ILoggerFactory loggerFactory,
        ILogger logger)
    => [.. peers.Where(item => !string.IsNullOrWhiteSpace(item.Host))
    .Select(item => Create(sourceUrl, item, networkGraphValidationPolicy, certificateManager, configuration, loggerFactory, logger))
    ];
}
