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

using Enigma5.App.Data;
using Enigma5.App.Resources.Commands;
using Enigma5.App.Resources.Queries;
using Enigma5.Tests.Base;
using Microsoft.EntityFrameworkCore;

namespace Enigma5.App.Tests.Resources.Handlers;

public class MarkMessagesAsDeliveredHandlerTests
{
    private const string Content = "dGVzdC1zdHJpbmc=";

    private static async Task<long> Store(TestNode node, string destination)
    => (await node.Send(new CreatePendingMessageCommand(destination, Content, null))).Value!.Id;

    private static Task<List<long>> Pending(TestNode node)
    => node.Database(context => context.Messages.Where(message => !message.Sent).OrderBy(message => message.Id).Select(message => message.Id).ToListAsync());

    [Fact]
    public async Task Messages_of_the_destination_up_to_the_given_id_are_marked()
    {
        await using var node = await TestNode.StartAsync();
        var first = await Store(node, TestKeys.Address2);
        var second = await Store(node, TestKeys.Address2);
        var third = await Store(node, TestKeys.Address2);

        var result = await node.Send(new MarkMessagesAsDeliveredCommand(TestKeys.Address2, second));

        Assert.True(result.Success);
        Assert.Equal(2, result.Value);
        Assert.Equal([third], await Pending(node));
        Assert.NotEqual(first, third);
    }

    [Fact]
    public async Task Messages_of_other_destinations_are_left_alone()
    {
        await using var node = await TestNode.StartAsync();
        await Store(node, TestKeys.Address2);
        var other = await Store(node, TestKeys.Address3);

        var result = await node.Send(new MarkMessagesAsDeliveredCommand(TestKeys.Address2, long.MaxValue));

        Assert.Equal(1, result.Value);
        Assert.Equal([other], await Pending(node));
    }

    [Fact]
    public async Task Without_an_id_all_messages_of_the_destination_are_marked()
    {
        await using var node = await TestNode.StartAsync();
        await Store(node, TestKeys.Address2);
        await Store(node, TestKeys.Address2);

        var result = await node.Send(new MarkMessagesAsDeliveredCommand(TestKeys.Address2, null));

        Assert.Equal(2, result.Value);
        Assert.Empty(await Pending(node));
    }

    [Fact]
    public async Task A_message_is_not_marked_twice()
    {
        await using var node = await TestNode.StartAsync();
        var id = await Store(node, TestKeys.Address2);
        await node.Send(new MarkMessagesAsDeliveredCommand(TestKeys.Address2, id));

        var result = await node.Send(new MarkMessagesAsDeliveredCommand(TestKeys.Address2, id));

        Assert.True(result.Success);
        Assert.Equal(0, result.Value);
    }

    [Fact]
    public async Task With_a_uuid_only_that_message_of_the_destination_is_marked_and_its_content_removed()
    {
        await using var node = await TestNode.StartAsync();
        var uuid = Guid.NewGuid().ToString();
        var marked = (await node.Send(new CreatePendingMessageCommand(TestKeys.Address2, Content, uuid))).Value!.Id;
        var other = await Store(node, TestKeys.Address2);
        await node.Send(new CreatePendingMessageCommand(TestKeys.Address3, Content, Guid.NewGuid().ToString()));

        var result = await node.Send(new MarkMessagesAsDeliveredCommand(TestKeys.Address2, null, [uuid]));

        Assert.Equal(1, result.Value);
        Assert.DoesNotContain(marked, await Pending(node));
        Assert.Contains(other, await Pending(node));
        Assert.Null(await node.Database(context => context.Messages.Where(message => message.Id == marked).Select(message => message.Content).SingleAsync()));
    }

    [Fact]
    public async Task A_uuid_of_another_destination_marks_nothing()
    {
        await using var node = await TestNode.StartAsync();
        var uuid = Guid.NewGuid().ToString();
        await node.Send(new CreatePendingMessageCommand(TestKeys.Address3, Content, uuid));

        var result = await node.Send(new MarkMessagesAsDeliveredCommand(TestKeys.Address2, null, [uuid]));

        Assert.Equal(0, result.Value);
    }

    [Fact]
    public async Task Several_uuids_are_marked_in_one_call()
    {
        await using var node = await TestNode.StartAsync();
        string[] uuids = [Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), Guid.NewGuid().ToString()];
        foreach (var uuid in uuids)
        {
            await node.Send(new CreatePendingMessageCommand(TestKeys.Address2, Content, uuid));
        }
        var other = await Store(node, TestKeys.Address2);

        var result = await node.Send(new MarkMessagesAsDeliveredCommand(TestKeys.Address2, null, uuids));

        Assert.Equal(3, result.Value);
        Assert.Equal([other], await Pending(node));
    }

    [Fact]
    public async Task An_id_and_uuids_narrow_each_other()
    {
        await using var node = await TestNode.StartAsync();
        string[] uuids = [Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), Guid.NewGuid().ToString()];
        var ids = new List<long>();
        foreach (var uuid in uuids)
        {
            ids.Add((await node.Send(new CreatePendingMessageCommand(TestKeys.Address2, Content, uuid))).Value!.Id);
        }

        var result = await node.Send(new MarkMessagesAsDeliveredCommand(TestKeys.Address2, ids[1], uuids));

        Assert.Equal(2, result.Value);
        Assert.Equal([ids[2]], await Pending(node));
    }

    // An empty list must not fall back to marking every message of the destination, with or without an id.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_empty_list_of_uuids_marks_nothing(bool withId)
    {
        await using var node = await TestNode.StartAsync();
        var id = await Store(node, TestKeys.Address2);

        var result = await node.Send(new MarkMessagesAsDeliveredCommand(TestKeys.Address2, withId ? id : null, []));

        Assert.True(result.Success);
        Assert.Equal(0, result.Value);
        Assert.Equal([id], await Pending(node));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-an-address")]
    public async Task A_destination_that_is_not_an_address_is_refused(string? destination)
    {
        await using var node = await TestNode.StartAsync();
        var id = await Store(node, TestKeys.Address2);

        var result = await node.Send(new MarkMessagesAsDeliveredCommand(destination, null));

        Assert.False(result.Success);
        Assert.Equal([id], await Pending(node));
    }
}
