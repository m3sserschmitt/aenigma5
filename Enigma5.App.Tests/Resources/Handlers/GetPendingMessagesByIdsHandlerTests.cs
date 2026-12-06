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

using Enigma5.App.Resources.Commands;
using Enigma5.App.Resources.Queries;
using Enigma5.Tests.Base;

namespace Enigma5.App.Tests.Resources.Handlers;

public class GetPendingMessagesByIdsHandlerTests
{
    private const string Content = "dGVzdC1zdHJpbmc=";

    private static async Task<List<long>> Store(TestNode node, string destination, int count)
    {
        var ids = new List<long>();
        for (var index = 0; index < count; index++)
        {
            ids.Add((await node.Send(new CreatePendingMessageCommand(destination, Content, null))).Value!.Id);
        }
        return ids;
    }

    [Fact]
    public async Task The_messages_with_the_given_ids_are_returned_with_their_content_oldest_first()
    {
        await using var node = await TestNode.StartAsync();
        var ids = await Store(node, TestKeys.Address2, 5);

        var messages = await node.Send(new GetPendingMessagesByIdsQuery(TestKeys.Address2, [ids[3], ids[1]]));

        Assert.True(messages.Success);
        Assert.Equal([ids[1], ids[3]], messages.Value!.Select(message => message.Id));
        Assert.All(messages.Value!, message => Assert.Equal(Content, message.Content));
    }

    [Fact]
    public async Task A_delivered_message_is_left_out()
    {
        await using var node = await TestNode.StartAsync();
        var ids = await Store(node, TestKeys.Address2, 3);
        await node.Send(new MarkMessagesAsDeliveredCommand(TestKeys.Address2, ids[0]));

        var messages = await node.Send(new GetPendingMessagesByIdsQuery(TestKeys.Address2, ids));

        Assert.Equal(ids.Skip(1), messages.Value!.Select(message => message.Id));
    }

    [Fact]
    public async Task A_message_of_another_destination_is_left_out()
    {
        await using var node = await TestNode.StartAsync();
        var ids = await Store(node, TestKeys.Address2, 1);
        ids.AddRange(await Store(node, TestKeys.Address3, 1));

        var messages = await node.Send(new GetPendingMessagesByIdsQuery(TestKeys.Address2, ids));

        Assert.Equal([ids[0]], messages.Value!.Select(message => message.Id));
    }

    [Fact]
    public async Task No_ids_give_no_messages()
    {
        await using var node = await TestNode.StartAsync();
        await Store(node, TestKeys.Address2, 1);

        var messages = await node.Send(new GetPendingMessagesByIdsQuery(TestKeys.Address2, []));

        Assert.True(messages.Success);
        Assert.Empty(messages.Value!);
    }
}
