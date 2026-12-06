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

using System.Net.Http.Json;
using System.Text.Json;
using Enigma5.Tests.Base;

namespace Enigma5.App.IntegrationTests.Federation;

// Node B (key 2) has nodes A (key 1) and C (key 3) as peers; A also has C as its peer. When A is locked from
// outside, its vertex is no longer signed, and B, which connected to A, stops listing A as a neighbor at its next
// run of the bridge (Enigma5.Docs, Chapter 11). Stopping C starts those runs on A and B at once, instead of after
// the five-minute schedule: every run that follows a closed vector goes through all vectors.
public class LockedPeerTests
{
    private static async Task<List<string>> Neighbors(NodeProcess node)
    {
        var vertex = await node.Public.GetFromJsonAsync<JsonElement>("/LocalVertex");
        return [.. vertex.GetProperty("neighborhood").GetProperty("neighbors").EnumerateArray().Select(item => item.GetString()!)];
    }

    [Fact]
    public async Task A_node_stops_listing_a_peer_it_connected_to_once_that_peer_is_locked()
    {
        await using var a = await NodeProcess.StartAAsync();
        await using var c = await NodeProcess.StartAsync(TestKeys.PrivateKey3);
        await using var b = await NodeProcess.StartBAsync();
        a.AddPeer(c);
        b.AddPeer(a);
        b.AddPeer(c);
        await a.RestartAsync();
        await b.RestartAsync();
        Assert.True(
            await NodeProcess.Eventually(async () => (await Neighbors(b)).Contains(a.Address) && (await Neighbors(a)).Contains(b.Address), seconds: 60),
            $"B did not connect to A. Log of B:{Environment.NewLine}{b.Log}");

        File.WriteAllText(a.PrivateKeyPath, TestKeys.PrivateKey1);
        await c.KillAsync();

        Assert.True(
            await NodeProcess.Eventually(async () => !(await Neighbors(b)).Contains(a.Address), seconds: 60),
            $"B still lists A. Log of B:{Environment.NewLine}{b.Log}");
        Assert.Contains("The vertex of the target is no longer valid on connection vector", b.Log);
    }
}
