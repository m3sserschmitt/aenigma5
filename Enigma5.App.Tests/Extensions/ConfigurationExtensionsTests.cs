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

using System.Net;
using Enigma5.App.Extensions;
using Enigma5.App.Hubs;
using Enigma5.Tests.Base;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using NSubstitute;

namespace Enigma5.App.Tests.Extensions;

public class ConfigurationExtensionsTests
{
    private const string Public = "http://127.0.0.1:8080";

    // The shipped rules: on the public endpoint the dashboard pages are closed, and so is the hub method TriggerBroadcast.
    private static IConfiguration Shipped(string httpEndpoint = Public, string hubEndpoint = Public) => TestConfiguration.Create(
        ("HttpBlacklists:0:Endpoint", httpEndpoint),
        ("HttpBlacklists:0:Items:0:Path", "/Dashboard"),
        ("HttpBlacklists:0:Items:0:Methods:0", "GET"),
        ("HttpBlacklists:0:Items:1:Path", "/_blazor"),
        ("HttpBlacklists:0:Items:1:Methods:0", "GET"),
        ("HttpBlacklists:0:Items:1:Methods:1", "POST"),
        ("HubBlacklists:0:Endpoint", hubEndpoint),
        ("HubBlacklists:0:Items:0:Methods:0", "TriggerBroadcast"));

    private static HttpContext Request(string method, string path, string localAddress = "127.0.0.1", int localPort = 8080)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        context.Connection.LocalIpAddress = IPAddress.Parse(localAddress);
        context.Connection.LocalPort = localPort;
        return context;
    }

    private static HubInvocationContext HubCall(string methodName, string? localAddress = "127.0.0.1", int? localPort = 8080)
    {
        // The hub stores both values when a connection opens; a value it could not find out is stored as null.
        var items = new Dictionary<object, object?>
        {
            [Common.Constants.HubConnectionLocalIpKey] = localAddress is null ? null : IPAddress.Parse(localAddress),
            [Common.Constants.HubConnectionLocalPortKey] = localPort
        };
        var caller = Substitute.For<HubCallerContext>();
        caller.Items.Returns(items);
        caller.Features.Returns(new FeatureCollection());
        return new HubInvocationContext(caller, Substitute.For<IServiceProvider>(), Substitute.For<Hub>(), typeof(RoutingHub).GetMethod(methodName)!, []);
    }

    #region HTTP requests

    [Theory]
    [InlineData("GET", "/Dashboard")]
    [InlineData("get", "/Dashboard")]
    [InlineData("GET", "/dashboard")]
    [InlineData("GET", "/Dashboard/anything")]
    [InlineData("GET", "/_blazor")]
    [InlineData("POST", "/_blazor/negotiate")]
    public void A_request_named_by_a_rule_of_its_endpoint_is_refused(string method, string path)
    {
        Assert.False(Shipped().IsHttpRequestCallAuthorized(Request(method, path)));
    }

    [Theory]
    [InlineData("GET", "/Info")]
    [InlineData("POST", "/Share")]
    [InlineData("GET", "/DashboardX")]
    [InlineData("POST", "/Dashboard")]
    public void A_request_with_another_path_or_method_is_allowed(string method, string path)
    {
        Assert.True(Shipped().IsHttpRequestCallAuthorized(Request(method, path)));
    }

    [Fact]
    public void A_request_on_another_endpoint_is_allowed()
    {
        Assert.True(Shipped().IsHttpRequestCallAuthorized(Request("GET", "/Dashboard", localPort: 8081)));
        Assert.True(Shipped().IsHttpRequestCallAuthorized(Request("GET", "/Dashboard", localAddress: "10.0.0.1")));
    }

    [Fact]
    public void A_rule_for_all_addresses_applies_to_every_address_on_its_port()
    {
        var configuration = Shipped(httpEndpoint: "http://0.0.0.0:8080");

        Assert.False(configuration.IsHttpRequestCallAuthorized(Request("GET", "/Dashboard", localAddress: "10.0.0.1")));
        Assert.True(configuration.IsHttpRequestCallAuthorized(Request("GET", "/Dashboard", localAddress: "10.0.0.1", localPort: 8081)));
    }

    [Fact]
    public void A_rule_whose_endpoint_has_a_host_name_never_applies()
    {
        var configuration = Shipped(httpEndpoint: "http://localhost:8080");

        Assert.True(configuration.IsHttpRequestCallAuthorized(Request("GET", "/Dashboard")));
    }

    [Fact]
    public void Without_rules_every_request_is_allowed()
    {
        Assert.True(TestConfiguration.Create().IsHttpRequestCallAuthorized(Request("GET", "/Dashboard")));
    }

    [Fact]
    public void A_request_whose_local_address_is_unknown_is_refused_when_rules_exist()
    {
        var request = Request("GET", "/Info");
        request.Connection.LocalIpAddress = null;

        Assert.False(Shipped().IsHttpRequestCallAuthorized(request));
    }

    [Fact]
    public void The_rules_of_every_list_that_matches_the_endpoint_apply()
    {
        var configuration = TestConfiguration.Create(
            ("HttpBlacklists:0:Endpoint", Public),
            ("HttpBlacklists:0:Items:0:Path", "/Dashboard"),
            ("HttpBlacklists:0:Items:0:Methods:0", "GET"),
            ("HttpBlacklists:1:Endpoint", Public),
            ("HttpBlacklists:1:Items:0:Path", "/Info"),
            ("HttpBlacklists:1:Items:0:Methods:0", "GET"));

        Assert.False(configuration.IsHttpRequestCallAuthorized(Request("GET", "/Dashboard")));
        Assert.False(configuration.IsHttpRequestCallAuthorized(Request("GET", "/Info")));
        Assert.True(configuration.IsHttpRequestCallAuthorized(Request("GET", "/Vertices")));
    }

    [Fact]
    public void A_list_for_every_address_and_a_list_for_one_address_both_apply_to_that_address()
    {
        var configuration = TestConfiguration.Create(
            ("HttpBlacklists:0:Endpoint", "http://0.0.0.0:8080"),
            ("HttpBlacklists:0:Items:0:Path", "/Dashboard"),
            ("HttpBlacklists:0:Items:0:Methods:0", "GET"),
            ("HttpBlacklists:1:Endpoint", Public),
            ("HttpBlacklists:1:Items:0:Path", "/Info"),
            ("HttpBlacklists:1:Items:0:Methods:0", "GET"));

        Assert.False(configuration.IsHttpRequestCallAuthorized(Request("GET", "/Dashboard")));
        Assert.False(configuration.IsHttpRequestCallAuthorized(Request("GET", "/Info")));
        Assert.False(configuration.IsHttpRequestCallAuthorized(Request("GET", "/Dashboard", localAddress: "10.0.0.1")));
        Assert.True(configuration.IsHttpRequestCallAuthorized(Request("GET", "/Info", localAddress: "10.0.0.1")));
    }

    #endregion

    #region Hub methods

    [Fact]
    public void A_hub_method_named_by_a_rule_of_its_endpoint_is_refused()
    {
        Assert.False(Shipped().IsHubMethodCallAuthorized(HubCall(nameof(RoutingHub.TriggerBroadcast))));
    }

    [Fact]
    public void Another_hub_method_is_allowed()
    {
        Assert.True(Shipped().IsHubMethodCallAuthorized(HubCall(nameof(RoutingHub.GenerateToken))));
    }

    [Fact]
    public void A_hub_method_on_another_endpoint_is_allowed()
    {
        Assert.True(Shipped().IsHubMethodCallAuthorized(HubCall(nameof(RoutingHub.TriggerBroadcast), localPort: 8081)));
    }

    [Fact]
    public void The_hub_methods_of_every_list_that_matches_the_endpoint_are_refused()
    {
        var configuration = TestConfiguration.Create(
            ("HubBlacklists:0:Endpoint", Public),
            ("HubBlacklists:0:Items:0:Methods:0", nameof(RoutingHub.TriggerBroadcast)),
            ("HubBlacklists:1:Endpoint", Public),
            ("HubBlacklists:1:Items:0:Methods:0", nameof(RoutingHub.Broadcast)));

        Assert.False(configuration.IsHubMethodCallAuthorized(HubCall(nameof(RoutingHub.TriggerBroadcast))));
        Assert.False(configuration.IsHubMethodCallAuthorized(HubCall(nameof(RoutingHub.Broadcast))));
        Assert.True(configuration.IsHubMethodCallAuthorized(HubCall(nameof(RoutingHub.Pull2))));
    }

    [Fact]
    public void A_hub_call_whose_local_address_or_port_is_unknown_is_refused_when_rules_exist()
    {
        Assert.False(Shipped().IsHubMethodCallAuthorized(HubCall(nameof(RoutingHub.GenerateToken), localAddress: null)));
        Assert.False(Shipped().IsHubMethodCallAuthorized(HubCall(nameof(RoutingHub.GenerateToken), localPort: null)));
    }

    [Fact]
    public void Without_rules_every_hub_method_is_allowed()
    {
        Assert.True(TestConfiguration.Create().IsHubMethodCallAuthorized(HubCall(nameof(RoutingHub.TriggerBroadcast), localAddress: null, localPort: null)));
    }

    #endregion

    #region Warnings

    [Fact]
    public void No_warning_is_logged_for_rules_whose_endpoints_have_an_ip_address()
    {
        var logger = new CapturingLogger<ConfigurationExtensionsTests>();

        Shipped().WarnAboutBlacklistsThatNeverMatch(logger);

        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void A_warning_names_each_rule_list_whose_endpoint_can_never_match()
    {
        var logger = new CapturingLogger<ConfigurationExtensionsTests>();

        Shipped(httpEndpoint: "http://localhost:8080", hubEndpoint: "nonsense").WarnAboutBlacklistsThatNeverMatch(logger);

        Assert.Equal(2, logger.Warnings.Count);
        Assert.Contains(logger.Warnings, entry => Equals(entry.Properties["Section"], "HttpBlacklists") && Equals(entry.Properties["Endpoint"], "http://localhost:8080"));
        Assert.Contains(logger.Warnings, entry => Equals(entry.Properties["Section"], "HubBlacklists") && Equals(entry.Properties["Endpoint"], "nonsense"));
    }

    // The shipped rule lists on the given endpoints, with the node's public and control endpoints.
    private static IConfiguration WithNodeEndpoints(string publicUrl, string httpEndpoint = Public, string hubEndpoint = Public) => TestConfiguration.Create(
        ("Kestrel:EndPoints:Http:Url", publicUrl),
        ("Kestrel:EndPoints:HttpControl:Url", "http://127.0.0.1:8081"),
        ("HttpBlacklists:0:Endpoint", httpEndpoint),
        ("HttpBlacklists:0:Items:0:Path", "/Dashboard"),
        ("HttpBlacklists:0:Items:0:Methods:0", "GET"),
        ("HubBlacklists:0:Endpoint", hubEndpoint),
        ("HubBlacklists:0:Items:0:Methods:0", "TriggerBroadcast"));

    [Fact]
    public void No_warning_is_logged_when_the_rule_lists_cover_the_shipped_endpoints()
    {
        var logger = new CapturingLogger<ConfigurationExtensionsTests>();

        WithNodeEndpoints("http://127.0.0.1:8080").WarnAboutBlacklistsThatNeverMatch(logger);

        Assert.Empty(logger.Entries);
    }

    [Theory]
    [InlineData("http://[::]:8080", "http://[::]:8080")]
    [InlineData("http://[::]:8080", "http://0.0.0.0:8080")]
    [InlineData("http://0.0.0.0:8080", "http://[::]:8080")]
    [InlineData("http://*:8080", "http://0.0.0.0:8080")]
    public void No_warning_is_logged_when_rule_lists_for_every_address_cover_an_endpoint_on_every_address(string publicUrl, string listEndpoint)
    {
        var logger = new CapturingLogger<ConfigurationExtensionsTests>();

        WithNodeEndpoints(publicUrl, listEndpoint, listEndpoint).WarnAboutBlacklistsThatNeverMatch(logger);

        Assert.Empty(logger.Entries);
    }

    [Theory]
    [InlineData("http://[::]:8080")]
    [InlineData("http://0.0.0.0:8080")]
    [InlineData("http://+:8080")]
    [InlineData("http://localhost:8080")]
    public void A_warning_names_each_rule_list_that_covers_only_one_address_of_an_endpoint(string publicUrl)
    {
        var logger = new CapturingLogger<ConfigurationExtensionsTests>();

        WithNodeEndpoints(publicUrl).WarnAboutBlacklistsThatNeverMatch(logger);

        Assert.Equal(2, logger.Warnings.Count);
        Assert.All(logger.Warnings, entry => Assert.Equal(publicUrl, entry.Properties["NodeEndpoint"]));
        Assert.Contains(logger.Warnings, entry => Equals(entry.Properties["Section"], "HttpBlacklists"));
        Assert.Contains(logger.Warnings, entry => Equals(entry.Properties["Section"], "HubBlacklists"));
    }

    [Fact]
    public void A_warning_names_each_rule_list_on_a_port_the_node_does_not_listen_on()
    {
        var logger = new CapturingLogger<ConfigurationExtensionsTests>();

        WithNodeEndpoints("http://127.0.0.1:9090").WarnAboutBlacklistsThatNeverMatch(logger);

        Assert.Equal(2, logger.Warnings.Count);
        Assert.All(logger.Warnings, entry => Assert.Equal(8080, entry.Properties["Port"]));
    }

    [Fact]
    public void A_rule_list_for_every_address_also_covers_an_endpoint_that_another_list_covers_only_partly()
    {
        var logger = new CapturingLogger<ConfigurationExtensionsTests>();
        var configuration = TestConfiguration.Create(
            ("Kestrel:EndPoints:Http:Url", "http://[::]:8080"),
            ("HubBlacklists:0:Endpoint", "http://127.0.0.1:8080"),
            ("HubBlacklists:0:Items:0:Methods:0", "TriggerBroadcast"),
            ("HubBlacklists:1:Endpoint", "http://[::]:8080"),
            ("HubBlacklists:1:Items:0:Methods:0", "TriggerBroadcast"));

        configuration.WarnAboutBlacklistsThatNeverMatch(logger);

        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void A_warning_names_each_setting_whose_value_cannot_be_read()
    {
        var logger = new CapturingLogger<ConfigurationExtensionsTests>();
        var configuration = TestConfiguration.Create(("VertexLifetime", "half an hour"), ("KeySource", "Foo"), ("SharedDataMaxSize", "1024"));

        configuration.WarnAboutInvalidSettings(logger);

        Assert.Equal(2, logger.Warnings.Count);
        var warning = Assert.Single(logger.Warnings, entry => Equals(entry.Properties["Setting"], "VertexLifetime"));
        Assert.Equal("half an hour", warning.Properties["Value"]);
        Assert.Equal("00:30:00", warning.Properties["Default"]);
    }

    [Fact]
    public void No_warning_is_logged_when_every_setting_can_be_read()
    {
        var logger = new CapturingLogger<ConfigurationExtensionsTests>();

        Shipped().WarnAboutInvalidSettings(logger);

        Assert.Empty(logger.Entries);
    }

    #endregion
}
