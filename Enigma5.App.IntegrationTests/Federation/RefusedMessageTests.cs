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

using Enigma5.Tests.Base;

namespace Enigma5.App.IntegrationTests.Federation;

// Node A (key 1) holds a backlog for node B (key 2) before B ever connects, and one message of it is one that B
// refuses: an onion that only A can open, stored on A as if it were for B. Then B starts with A as its peer, and its
// bridge moves the backlog. Both log at Debug, so that the calls of B's bridge on A can be read.
public class RefusedMessageFixture : IAsyncLifetime
{
    // Before the refused message, and after it: the refused one is in the first page, and two more pages follow.
    public const int Before = 10;

    public const int After = 2 * Common.Constants.MessagesPageSize + 5;

    public NodeProcess A { get; private set; } = null!;

    public NodeProcess B { get; private set; } = null!;

    public string RefusedUuid { get; } = Guid.NewGuid().ToString();

    public async Task InitializeAsync()
    {
        A = await NodeProcess.StartAAsync(("Serilog:MinimumLevel:Default", "Debug"));
        await using (var sender = await HubClient.SignedInAsync(A.PublicUrl, TestKeys.PrivateKey3))
        {
            await Send(sender, Before);
            var now = DateTimeOffset.UtcNow;
            A.Execute(
                "INSERT INTO Messages (Destination, Content, Sent, Uuid, DateCreated, Timestamp) VALUES ($d, $c, 0, $u, $t, $s)",
                ("$d", TestKeys.Address2), ("$c", TestOnions.ForClientThroughA1), ("$u", RefusedUuid),
                ("$t", now.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFFzzz")), ("$s", now.ToUnixTimeSeconds()));
            await Send(sender, After);
        }
        Assert.Equal(Before + 1 + After, A.Pending(TestKeys.Address2));

        B = await NodeProcess.StartBAsync(("Serilog:MinimumLevel:Default", "Debug"));
        B.AddPeer(A);
        await B.RestartAsync();
    }

    // Through A then B, in calls of up to a page each.
    private static async Task Send(HubClient sender, int count)
    {
        for (var sent = 0; sent < count; sent += Common.Constants.MessagesPageSize)
        {
            var batch = Enumerable.Repeat<string?>(TestOnions.ForClientThroughAThenB, Math.Min(Common.Constants.MessagesPageSize, count - sent)).ToArray();
            Assert.True((await sender.Route(null, batch)).Success);
        }
    }

    public async Task DisposeAsync()
    {
        await B.DisposeAsync();
        await A.DisposeAsync();
    }
}

public class RefusedMessageTests(RefusedMessageFixture fixture) : IClassFixture<RefusedMessageFixture>
{
    private const int Taken = RefusedMessageFixture.Before + RefusedMessageFixture.After;

    private readonly NodeProcess _a = fixture.A;

    private readonly NodeProcess _b = fixture.B;

    private Task<bool> BacklogMoved() => NodeProcess.Eventually(
        () => Task.FromResult(_a.Pending(TestKeys.Address2) == 1 && _b.Pending(TestKeys.Address3) == Taken),
        seconds: 60);

    // The synchronization does not stop at the refused message: the rest of its page, and the pages after it, are
    // moved as well.
    [Fact]
    public async Task The_messages_before_and_after_a_refused_one_are_moved_and_confirmed()
    {
        Assert.True(await BacklogMoved(), $"The backlog was not moved. Log of B:{Environment.NewLine}{_b.Log}");

        Assert.Equal(Taken, _b.Count("SELECT COUNT(*) FROM Messages WHERE Destination = $d", ("$d", TestKeys.Address3)));
        Assert.Equal(Taken, _a.Count("SELECT COUNT(*) FROM Messages WHERE Destination = $d AND Sent = 1", ("$d", TestKeys.Address2)));
    }

    // Each page is confirmed by the uuids of the messages B has taken, so the refused message is not confirmed with
    // its page, and stays pending on A for a later synchronization.
    [Fact]
    public async Task The_refused_message_stays_pending_on_the_node_that_holds_it()
    {
        Assert.True(await BacklogMoved());

        Assert.Equal(1, _a.Count("SELECT COUNT(*) FROM Messages WHERE Uuid = $u AND Sent = 0", ("$u", fixture.RefusedUuid)));
        Assert.Equal(0, _b.Count("SELECT COUNT(*) FROM Messages WHERE Uuid = $u", ("$u", fixture.RefusedUuid)));
    }

    // B's bridge reports the refusal, so that it shows in the log of a packaged node (Error events are written at the
    // default level Warning).
    [Fact]
    public async Task The_bridge_logs_how_many_messages_were_refused()
    {
        Assert.True(await BacklogMoved());

        Assert.True(await NodeProcess.Eventually(() => Task.FromResult(_b.Log.Contains("1 pending messages were refused on connection vector"))),
            $"No refusal in the log of B:{Environment.NewLine}{_b.Log}");
    }
}
