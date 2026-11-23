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

// The handler runs on a real node (database); only the connection it delivers to is a substitute.
public class DeliverMessagePageHandlerTests
{
    private const string Connection = "connection-2";

    private const string Payload = "dGVzdC1zdHJpbmc=";

    private readonly ISingleClientProxy _connection = Substitute.For<ISingleClientProxy>();

    private DeliverMessagePageHandler Handler(TestNode node)
    {
        var clients = Substitute.For<IHubClients>();
        clients.Client(Connection).Returns(_connection);
        var hubContext = Substitute.For<IHubContext<RoutingHub>>();
        hubContext.Clients.Returns(clients);
        return ActivatorUtilities.CreateInstance<DeliverMessagePageHandler>(node.Get<IServiceProvider>(), hubContext);
    }

    // What the connection answers when it is given a page.
    private void Answers(Func<CancellationToken, Task<InvocationResultDto<List<RoutingResultDto>>>> answer)
    => _connection.InvokeCoreAsync<InvocationResultDto<List<RoutingResultDto>>>(Arg.Any<string>(), Arg.Any<object?[]>(), Arg.Any<CancellationToken>())
        .Returns(call => answer(call.ArgAt<CancellationToken>(2)));

    private void AnswersWith(params RoutingResultDto[] results)
    => Answers(_ => Task.FromResult<InvocationResultDto<List<RoutingResultDto>>>(new SuccessResultDto<List<RoutingResultDto>>([.. results])));

    private static async Task<string> Store(TestNode node)
    => (await node.Send(new CreatePendingMessageCommand(TestKeys.Address2, Payload, Guid.NewGuid().ToString()))).Value!.Uuid!;

    private static DeliverMessagePageCommand Page(params string[] uuids)
    => new(Connection, TestKeys.Address2, [.. uuids.Select(uuid => new RoutingMessageDto(Payload, uuid))]);

    private static Task<(bool Sent, string? Content)> Stored(TestNode node, string uuid)
    => node.Database(async context => await context.Messages.Where(message => message.Uuid == uuid).Select(message => new ValueTuple<bool, string?>(message.Sent, message.Content)).SingleAsync());

    [Fact]
    public async Task The_page_is_sent_in_one_call_and_the_messages_taken_are_marked_as_delivered()
    {
        await using var node = await TestNode.StartAsync();
        var first = await Store(node);
        var second = await Store(node);
        AnswersWith(new RoutingResultDto(first, true), new RoutingResultDto(second, true));

        var result = await Handler(node).Handle(Page(first, second), default);

        Assert.True(result.Success);
        Assert.Equal(2, result.Value);
        await _connection.Received(1).InvokeCoreAsync<InvocationResultDto<List<RoutingResultDto>>>(nameof(RoutingHub.RouteMessage2),
            Arg.Is<object?[]>(args => args.Length == 1 && ((RoutingRequest2Dto)args[0]!).Messages!.Select(message => message!.Uuid).SequenceEqual(new[] { first, second })),
            Arg.Any<CancellationToken>());
        Assert.Equal((true, null), await Stored(node, first));
        Assert.Equal((true, null), await Stored(node, second));
    }

    [Fact]
    public async Task A_message_that_was_not_taken_stays_pending()
    {
        await using var node = await TestNode.StartAsync();
        var taken = await Store(node);
        var refused = await Store(node);
        AnswersWith(new RoutingResultDto(taken, true), new RoutingResultDto(refused, false));

        var result = await Handler(node).Handle(Page(taken, refused), default);

        Assert.Equal(1, result.Value);
        Assert.Equal((true, null), await Stored(node, taken));
        Assert.Equal((false, Payload), await Stored(node, refused));
    }

    // An answer can only confirm messages of the page, each once.
    [Fact]
    public async Task Only_messages_of_the_page_are_marked()
    {
        await using var node = await TestNode.StartAsync();
        var sent = await Store(node);
        var other = await Store(node);
        AnswersWith(new RoutingResultDto(sent, true), new RoutingResultDto(sent, true), new RoutingResultDto(other, true));

        var result = await Handler(node).Handle(Page(sent), default);

        Assert.Equal(1, result.Value);
        Assert.Equal((false, Payload), await Stored(node, other));
    }

    [Fact]
    public async Task A_refused_page_leaves_its_messages_pending()
    {
        await using var node = await TestNode.StartAsync();
        var uuid = await Store(node);
        Answers(_ => Task.FromResult<InvocationResultDto<List<RoutingResultDto>>>(ErrorResultDto<List<RoutingResultDto>>.Create(default, "Failed to route or store message.")));

        var result = await Handler(node).Handle(Page(uuid), default);

        Assert.True(result.Success);
        Assert.Equal(0, result.Value);
        Assert.Equal((false, Payload), await Stored(node, uuid));
    }

    [Fact]
    public async Task A_failed_call_leaves_the_messages_pending()
    {
        await using var node = await TestNode.StartAsync();
        var uuid = await Store(node);
        Answers(_ => Task.FromException<InvocationResultDto<List<RoutingResultDto>>>(new HubException("Client didn't provide a result.")));

        var result = await Handler(node).Handle(Page(uuid), default);

        Assert.False(result.Success);
        Assert.Equal((false, Payload), await Stored(node, uuid));
    }

    // The handler stops waiting after Constants.MessageDeliveryTimeout, or earlier when it is cancelled.
    [Fact]
    public async Task A_page_without_an_answer_in_time_leaves_the_messages_pending()
    {
        await using var node = await TestNode.StartAsync();
        var uuid = await Store(node);
        Answers(async cancellationToken =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new SuccessResultDto<List<RoutingResultDto>>([new RoutingResultDto(uuid, true)]);
        });
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        var result = await Handler(node).Handle(Page(uuid), cancellation.Token);

        Assert.False(result.Success);
        Assert.Equal((false, Payload), await Stored(node, uuid));
    }
}
