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
using Enigma5.App.Resources.Commands;
using Enigma5.App.Resources.Handlers;
using Enigma5.App.UI;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Enigma5.Tests.Base;
using NSubstitute;

namespace Enigma5.App.Tests.Hubs;

// The dispatcher with a substitute mediator: each page "answers" when the test completes it. The node (key 1) has
// the node of key 2 as its neighbor; key 3 is a client.
public sealed class MessageDispatcherTests : IAsyncLifetime
{
    private const string Connection = "connection-2";

    private readonly SimpleSingleThreadRunner _graphRunner = new();

    private readonly SimpleSingleThreadRunner _dashboardRunner = new();

    private readonly NetworkGraph _graph;

    private readonly IMediator _mediator = Substitute.For<IMediator>();

    // Pages sent so far, each with the answer the test gives it.
    private readonly ConcurrentQueue<(int Size, TaskCompletionSource<CommandResult<int>> Answer)> _pages = new();

    private readonly ConcurrentQueue<DeliverMessageCommand> _singles = new();

    // Holds the graph's runner, and with it the neighbor lookup of the queue, until the test has queued its
    // messages, so that the first page does not leave early.
    private readonly TaskCompletionSource<bool> _graphHeld = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly MessageDispatcher _dispatcher;

    public MessageDispatcherTests()
    {
        var configuration = TestConfiguration.Create([("Hostname", "http://node.example")]);
        _graph = new NetworkGraph(FixedKeyCertificateManager.Key1(), new NetworkGraphValidationPolicy(configuration), configuration,
            _graphRunner, new CapturingLogger<NetworkGraph>(), new DashboardUIState(_dashboardRunner, new CapturingLogger<DashboardUIState>()));
        _mediator.Send(Arg.Any<DeliverMessagePageCommand>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var answer = new TaskCompletionSource<CommandResult<int>>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pages.Enqueue((call.Arg<DeliverMessagePageCommand>().Messages.Count, answer));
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

    // To the neighbor, unless a destination is given.
    private void Queue(int count, string? destination = null)
    {
        for (var i = 0; i < count; i++)
        {
            _dispatcher.Dispatch(new DeliverMessageCommand(Connection, destination ?? TestKeys.Address2, "dGVzdA==", Guid.NewGuid().ToString()));
        }
    }

    private void ReleaseGraph() => _graphHeld.SetResult(true);

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(10);
        }
        Assert.True(condition());
    }

    // Long enough for a page that should not leave to have left.
    private static Task Settle() => Task.Delay(200);

    private static CommandResult<int> Answer() => CommandResult.CreateResultSuccess(0);

    [Theory]
    [InlineData(63, new[] { 3, 20, 20, 20 })]
    [InlineData(51, new[] { 11, 20, 20 })]
    [InlineData(20, new[] { 20 })]
    [InlineData(7, new[] { 7 })]
    public async Task A_backlog_leaves_in_full_pages_and_one_with_the_rest(int count, int[] pages)
    {
        Queue(count);
        ReleaseGraph();

        await Until(() => _pages.Sum(page => page.Size) == count);
        await Settle();

        Assert.Equal(pages, _pages.Select(page => page.Size).Order());
    }

    [Fact]
    public async Task No_more_pages_than_workers_are_in_flight_and_a_slow_page_holds_only_its_worker()
    {
        Queue(Constants.LiveDeliveryQueueSize);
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
        var count = Constants.LiveDeliveryQueueSize;
        Queue(count);
        ReleaseGraph();

        // Answers each page as it comes, until all messages have left.
        var answered = 0;
        await Until(() =>
        {
            foreach (var page in _pages.Skip(answered)) { page.Answer.TrySetResult(Answer()); answered++; }
            return _pages.Sum(page => page.Size) == count;
        });

        Assert.Equal(count, _pages.Sum(page => page.Size));
        Assert.All(_pages, page => Assert.InRange(page.Size, 1, Constants.MessagesPageSize));
    }

    [Fact]
    public async Task A_client_gets_one_message_per_call_without_waiting()
    {
        Queue(5, TestKeys.Address3);
        ReleaseGraph();

        await Until(() => _singles.Count == 5);
        await Settle();

        Assert.Equal(5, _singles.Count);
        Assert.Empty(_pages);
    }
}
