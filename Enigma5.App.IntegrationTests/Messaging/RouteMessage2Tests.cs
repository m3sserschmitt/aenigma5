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

namespace Enigma5.App.IntegrationTests.Messaging;

// Node A has key 1. The sender has key 2 and the recipient key 3; neither is a neighbor of the node.
public class RouteMessage2Tests(NodeAFixture fixture) : IClassFixture<NodeAFixture>
{
    private readonly NodeProcess _node = fixture.Node;

    private Task<HubClient> SenderAsync() => HubClient.SignedInAsync(_node.PublicUrl, TestKeys.PrivateKey2);

    private long StoredWithUuid(string uuid) => _node.Count("SELECT COUNT(*) FROM Messages WHERE Uuid = $u", ("$u", uuid));

    [Fact]
    public async Task Each_message_is_answered_in_order_with_its_uuid_given_or_assigned()
    {
        await using var sender = await SenderAsync();
        var uuid = Guid.NewGuid().ToString();
        var before = _node.Pending(TestKeys.Address3);

        var result = await sender.Route2((TestOnions.ForClientThroughA1, uuid.ToUpperInvariant()), (TestOnions.ForClientThroughA2, null));

        Assert.True(result.Success, result.Error);
        Assert.Equal(2, result.Data!.Count);
        Assert.True(result.Data[0].Success);
        Assert.Equal(uuid, result.Data[0].Uuid);
        Assert.True(result.Data[1].Success);
        Assert.True(Guid.TryParse(result.Data[1].Uuid, out _));
        Assert.Equal(1, StoredWithUuid(result.Data[1].Uuid!));
        Assert.Equal(before + 2, _node.Pending(TestKeys.Address3));
    }

    [Fact]
    public async Task An_onion_that_cannot_be_parsed_fails_only_its_own_message()
    {
        await using var sender = await SenderAsync();
        var before = _node.Pending(TestKeys.Address3);

        var result = await sender.Route2((TestOnions.ForClientThroughA1, null), (TestOnions.ForClientThroughB, null), (TestOnions.ForClientThroughA2, null));

        Assert.True(result.Success, result.Error);
        Assert.Equal([true, false, true], result.Data!.Select(answer => answer.Success));
        Assert.Equal(before + 2, _node.Pending(TestKeys.Address3));
    }

    [Fact]
    public async Task A_message_whose_uuid_is_already_stored_is_taken_but_not_stored_again()
    {
        await using var sender = await SenderAsync();
        var uuid = Guid.NewGuid().ToString();
        Assert.True((await sender.Route2((TestOnions.ForClientThroughA1, uuid))).Success);

        var again = await sender.Route2((TestOnions.ForClientThroughA1, uuid), (TestOnions.ForClientThroughA2, null));

        Assert.True(again.Data![0].Success);
        Assert.Equal(uuid, again.Data[0].Uuid);
        Assert.Equal(1, StoredWithUuid(uuid));
    }

    [Fact]
    public async Task The_same_uuid_for_two_messages_is_refused()
    {
        await using var sender = await SenderAsync();
        var uuid = Guid.NewGuid().ToString();

        var result = await sender.Route2((TestOnions.ForClientThroughA1, uuid), (TestOnions.ForClientThroughA2, uuid));

        Assert.False(result.Success);
        Assert.Equal("The same uuid was given for more than one message.", result.Error);
        Assert.Equal(0, StoredWithUuid(uuid));
    }

    [Fact]
    public async Task A_caller_that_is_not_signed_in_is_refused_with_the_reason()
    {
        await using var caller = await HubClient.ConnectAsync(_node.PublicUrl);

        var result = await caller.Route2((TestOnions.ForClientThroughA1, null));

        Assert.False(result.Success);
        Assert.Equal("Authentication required", result.Error);
    }
}
