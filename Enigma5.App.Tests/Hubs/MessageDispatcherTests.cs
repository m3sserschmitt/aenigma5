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

using System.Collections.Concurrent;
using Enigma5.App.Common;
using Enigma5.App.Common.Utils;
using Enigma5.App.Data;
using Enigma5.App.Hubs;
using Enigma5.App.Models;
using Enigma5.App.Resources.Commands;
using Enigma5.App.Resources.Handlers;
using Enigma5.App.Resources.Queries;
using Enigma5.App.UI;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Enigma5.Tests.Base;
using NSubstitute;

namespace Enigma5.App.Tests.Hubs;

// The dispatcher with a substitute mediator: each page "answers" when the test completes it, and the stored content
// of a message is read from the substitute, which leaves out the ids the test has confirmed. The node (key 1) has the
// node of key 2 as its neighbor; key 3 is a client.
public sealed class MessageDispatcherTests : IAsyncLifetime
{
    private const string Connection = "connection-2";

    private const string Payload = "dGVzdA==";

    private readonly SimpleSingleThreadRunner _graphRunner = new();

    private readonly SimpleSingleThreadRunner _dashboardRunner = new();

    private readonly NetworkGraph _graph;

    private readonly IMediator _mediator = Substitute.For<IMediator>();

    // Pages sent so far, each with the answer the test gives it.
    private readonly ConcurrentQueue<(List<RoutingMessageDto> Messages, TaskCompletionSource<CommandResult<int>> Answer)> _pages = new();

    private readonly ConcurrentQueue<DeliverMessageCommand> _singles = new();

    // The number of ids of each storage read, in order.
    private readonly ConcurrentQueue<int> _reads = new();

    // Ids of messages confirmed in the meantime: the read before sending leaves them out.
    private readonly ConcurrentDictionary<long, bool> _confirmed = new();

    // Holds the graph's runner, and with it the neighbor lookup of the queue, until the test has queued its
    // messages, so that the first page does not leave early.
    private readonly TaskCompletionSource<bool> _graphHeld = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly MessageDispatcher _dispatcher;

    private long _nextId;

    public MessageDispatcherTests()
    {
        var configuration = TestConfiguration.Create([("Hostname", "http://node.example")]);
        _graph = new NetworkGraph(FixedKeyCertificateManager.Key1(), new NetworkGraphValidationPolicy(configuration), configuration,
            _graphRunner, new CapturingLogger<NetworkGraph>(), new DashboardUIState(_dashboardRunner, new CapturingLogger<DashboardUIState>()));
        _mediator.Send(Arg.Any<GetPendingMessagesByIdsQuery>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var query = call.Arg<GetPendingMessagesByIdsQuery>();
            _reads.Enqueue(query.Ids.Count);
            return Task.FromResult(CommandResult.CreateResultSuccess(query.Ids
                .Where(id => !_confirmed.ContainsKey(id))
                .Select(id => new PendingMessageDto { Id = id, Uuid = Uuid(id), Destination = query.Destination, Content = Payload })
                .ToList()));
        });
        _mediator.Send(Arg.Any<DeliverMessagePageCommand>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var answer = new TaskCompletionSource<CommandResult<int>>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pages.Enqueue((call.Arg<DeliverMessagePageCommand>().Messages, answer));
            return answer.Task;
        });
        _mediator.Send(Arg.Any<DeliverMessageCommand>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            _singles.Enqueue(call.Arg<DeliverMessageCommand>());
            return Task.FromResult(CommandResult.CreateResultSuccess(false));
        });
        var services = new ServiceCollection().AddSingleton(_mediator).BuildServiceProvider();
        _dispatcher = new MessageDispatcher(services.GetRequiredService<IServiceScopeFactory>(), _graph, NullLogger<MessageDispatcher>.Instance);
    }

    public async Task InitializeAsync()
    {
        Assert.True(await _graph.GenerateLocalVertexAsync());
        await _graph.AddAdjacencyAsync([TestKeys.Address2]);
        _ = _graphRunner.RunAsync(() => _graphHeld.Task);
    }

    public Task DisposeAsync()
    {
        _graphHeld.TrySetResult(true);
        _graph.Dispose();
        _graphRunner.Dispose();
        _dashboardRunner.Dispose();
        return Task.CompletedTask;
    }

    private static string Uuid(long id) => new Guid((int)id, 0, 0, new byte[8]).ToString();

    // To the neighbor, unless a destination is given. Returns the ids, in order.
    private List<long> Queue(int count, string? destination = null)
    {
        var ids = new List<long>();
        for (var i = 0; i < count; i++)
        {
            var id = Interlocked.Increment(ref _nextId);
            ids.Add(id);
            _dispatcher.Dispatch(Connection, destination ?? TestKeys.Address2, id);
        }
        return ids;
    }

    private void ReleaseGraph() => _graphHeld.SetResult(true);

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            await Task.Delay(10);
        }
        Assert.True(condition());
    }

    // Long enough for a page that should not leave to have left.
    private static Task Settle() => Task.Delay(200);

    private static CommandResult<int> Answer() => CommandResult.CreateResultSuccess(0);

    private int SentCount => _pages.Sum(page => page.Messages.Count);

    // Answers each page as it comes, until the given number of messages has left.
    private async Task AnswerUntil(int count)
    {
        await Until(() =>
        {
            foreach (var page in _pages) { page.Answer.TrySetResult(Answer()); }
            return SentCount == count;
        });
    }

    [Theory]
    [InlineData(63, new[] { 3, 20, 20, 20 })]
    [InlineData(51, new[] { 11, 20, 20 })]
    [InlineData(20, new[] { 20 })]
    [InlineData(7, new[] { 7 })]
    public async Task A_backlog_leaves_in_full_pages_and_one_with_the_rest(int count, int[] pages)
    {
        Queue(count);
        ReleaseGraph();

        await Until(() => SentCount == count);
        await Settle();

        Assert.Equal(pages, _pages.Select(page => page.Messages.Count).Order());
    }

    [Fact]
    public async Task No_more_pages_than_workers_are_in_flight_and_a_slow_page_holds_only_its_worker()
    {
        Queue(Constants.LiveDeliveryClientQueueSize);
        ReleaseGraph();

        await Until(() => _pages.Count == Constants.LiveDeliveryWorkersPerConnection);
        await Settle();
        Assert.Equal(Constants.LiveDeliveryWorkersPerConnection, _pages.Count);

        // The first page stays unanswered; the next answer frees its worker for the next page at once.
        _pages.ElementAt(1).Answer.SetResult(Answer());
        await Until(() => _pages.Count == Constants.LiveDeliveryWorkersPerConnection + 1);
        await Settle();
        Assert.Equal(Constants.LiveDeliveryWorkersPerConnection + 1, _pages.Count);
        Assert.False(_pages.First().Answer.Task.IsCompleted);
    }

    [Fact]
    public async Task Every_message_leaves_once_when_the_pages_are_answered()
    {
        var ids = Queue(Constants.LiveDeliveryClientQueueSize);
        ReleaseGraph();

        await AnswerUntil(ids.Count);

        Assert.Equal(ids.Select(Uuid).Order(), _pages.SelectMany(page => page.Messages).Select(message => message.Uuid!).Order());
        Assert.All(_pages, page => Assert.InRange(page.Messages.Count, 1, Constants.MessagesPageSize));
        Assert.All(_pages.SelectMany(page => page.Messages), message => Assert.Equal(Payload, message.Payload));
    }

    [Fact]
    public async Task A_message_confirmed_while_it_waits_is_not_sent()
    {
        var ids = Queue(30);
        _confirmed[ids[3]] = true;
        _confirmed[ids[25]] = true;
        ReleaseGraph();

        await AnswerUntil(28);
        await Settle();

        var sent = _pages.SelectMany(page => page.Messages).Select(message => message.Uuid).ToList();
        Assert.Equal(28, sent.Count);
        Assert.DoesNotContain(Uuid(ids[3]), sent);
        Assert.DoesNotContain(Uuid(ids[25]), sent);
    }

    [Fact]
    public async Task The_queue_of_a_neighbor_holds_more_than_the_queue_of_a_client()
    {
        // The first send tells the queue that the destination is a neighbor.
        Queue(1);
        ReleaseGraph();
        await AnswerUntil(1);

        var count = Constants.LiveDeliveryClientQueueSize * 5;
        Queue(count);
        await AnswerUntil(count + 1);
    }

    [Fact]
    public async Task The_queue_of_a_client_leaves_out_what_does_not_fit()
    {
        Queue(Constants.LiveDeliveryClientQueueSize + 50, TestKeys.Address3);
        ReleaseGraph();

        await Until(() => _singles.Count == Constants.LiveDeliveryClientQueueSize);
        await Settle();

        Assert.Equal(Constants.LiveDeliveryClientQueueSize, _singles.Count);
    }

    [Fact]
    public async Task A_client_gets_one_message_per_call_without_waiting()
    {
        Queue(5, TestKeys.Address3);
        ReleaseGraph();

        await Until(() => _singles.Count == 5);
        await Settle();

        Assert.Equal(5, _singles.Count);
        Assert.All(_singles, single => Assert.Equal(Payload, single.Payload));
        Assert.Empty(_pages);
    }

    [Fact]
    public async Task A_client_backlog_is_read_one_page_at_a_time_and_sent_one_message_per_call_in_order()
    {
        var ids = Queue(2 * Constants.MessagesPageSize + 5, TestKeys.Address3);
        ReleaseGraph();

        await Until(() => _singles.Count == ids.Count);
        await Settle();

        Assert.Equal([.. ids.Select(Uuid)], _singles.Select(single => single.Uuid).ToList());
        Assert.Equal([Constants.MessagesPageSize, Constants.MessagesPageSize, 5], _reads.ToList());
        Assert.Empty(_pages);
    }

    [Fact]
    public async Task The_floor_is_the_lowest_message_queued_or_in_flight_to_a_neighbor()
    {
        var ids = Queue(Constants.MessagesPageSize * (Constants.LiveDeliveryWorkersPerConnection + 1));
        ReleaseGraph();
        await Until(() => _pages.Count == Constants.LiveDeliveryWorkersPerConnection);

        Assert.Equal(ids[0], _dispatcher.GetFloor(Connection));

        // The first page is answered: its messages are no longer outstanding, so the floor is the first of the next.
        _pages.First().Answer.SetResult(Answer());
        await Until(() => _dispatcher.GetFloor(Connection) == ids[Constants.MessagesPageSize]);

        await AnswerUntil(ids.Count);
        await Until(() => _dispatcher.GetFloor(Connection) is null);
    }

    [Fact]
    public async Task A_page_that_fails_falls_below_the_floor()
    {
        var ids = Queue(Constants.MessagesPageSize * 2);
        ReleaseGraph();
        await Until(() => _pages.Count == 2);

        _pages.First().Answer.SetException(new InvalidOperationException("The call failed."));

        await Until(() => _dispatcher.GetFloor(Connection) == ids[Constants.MessagesPageSize]);
    }

    [Fact]
    public async Task A_client_has_no_floor()
    {
        Queue(5, TestKeys.Address3);

        Assert.Null(_dispatcher.GetFloor(Connection));
        ReleaseGraph();
        await Until(() => _singles.Count == 5);
        Assert.Null(_dispatcher.GetFloor(Connection));
    }

    [Fact]
    public void A_connection_without_a_queue_has_no_floor()
    {
        Assert.Null(_dispatcher.GetFloor("another-connection"));
    }
}
