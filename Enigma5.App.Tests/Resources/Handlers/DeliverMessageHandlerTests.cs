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

using Enigma5.App.Hubs;
using Enigma5.App.Models;
using Enigma5.App.Models.HubInvocation;
using Enigma5.App.Resources.Commands;
using Enigma5.App.Resources.Handlers;
using Enigma5.Tests.Base;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Enigma5.App.Tests.Resources.Handlers;

// The handler runs on a real node (network graph, database); only the connection it delivers to is a substitute.
public class DeliverMessageHandlerTests
{
    private const string Connection = "connection-2";

    private const string Payload = "dGVzdC1zdHJpbmc=";

    private readonly ISingleClientProxy _connection = Substitute.For<ISingleClientProxy>();

    private DeliverMessageHandler Handler(TestNode node)
    {
        var clients = Substitute.For<IHubClients>();
        clients.Client(Connection).Returns(_connection);
        var hubContext = Substitute.For<IHubContext<RoutingHub>>();
        hubContext.Clients.Returns(clients);
        return ActivatorUtilities.CreateInstance<DeliverMessageHandler>(node.Get<IServiceProvider>(), hubContext);
    }

    // The node knows the destination as a neighbor, as it does for a peer node connected to it.
    private static async Task MakeNeighbor(TestNode node, string privateKey, string address)
    {
        await node.SignIn(Connection, privateKey);
        Assert.True((await node.Send(new UpdateLocalAdjacencyCommand([address], true))).Success);
    }

    private static async Task<string> Store(TestNode node, string destination)
    => (await node.Send(new CreatePendingMessageCommand(destination, Payload, Guid.NewGuid().ToString()))).Value!.Uuid!;

    private static Task<(bool Sent, string? Content)> Stored(TestNode node, string uuid)
    => node.Database(async context => await context.Messages.Where(message => message.Uuid == uuid).Select(message => new ValueTuple<bool, string?>(message.Sent, message.Content)).SingleAsync());

    [Fact]
    public async Task A_client_is_sent_the_message_without_waiting_and_it_stays_pending()
    {
        await using var node = await TestNode.StartAsync();
        var uuid = await Store(node, TestKeys.Address3);

        var result = await Handler(node).Handle(new DeliverMessageCommand(Connection, TestKeys.Address3, Payload, uuid), default);

        Assert.True(result.Success);
        Assert.False(result.Value);
        await _connection.Received(1).SendCoreAsync(nameof(RoutingHub.RouteMessage),
            Arg.Is<object?[]>(args => args.Length == 1 && ((RoutingRequestDto)args[0]!).Uuid == uuid && ((RoutingRequestDto)args[0]!).Payloads!.Single() == Payload),
            Arg.Any<CancellationToken>());
        await _connection.DidNotReceiveWithAnyArgs().InvokeCoreAsync<InvocationResultDto<bool>>(default!, default!, default);
        Assert.Equal((false, Payload), await Stored(node, uuid));
    }

    [Fact]
    public async Task A_neighbor_without_pages_is_sent_the_message_without_waiting_and_it_stays_pending()
    {
        await using var node = await TestNode.StartAsync();
        await MakeNeighbor(node, TestKeys.PrivateKey2, TestKeys.Address2);
        var uuid = await Store(node, TestKeys.Address2);

        var result = await Handler(node).Handle(new DeliverMessageCommand(Connection, TestKeys.Address2, Payload, uuid), default);

        Assert.True(result.Success);
        Assert.False(result.Value);
        await _connection.Received(1).SendCoreAsync(nameof(RoutingHub.RouteMessage),
            Arg.Is<object?[]>(args => args.Length == 1 && ((RoutingRequestDto)args[0]!).Uuid == uuid),
            Arg.Any<CancellationToken>());
        await _connection.DidNotReceiveWithAnyArgs().InvokeCoreAsync<InvocationResultDto<bool>>(default!, default!, default);
        Assert.Equal((false, Payload), await Stored(node, uuid));
    }
}
