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

using Microsoft.AspNetCore.SignalR;
using Enigma5.App.Common.Extensions;
using Enigma5.App.Models;
using System.Net;

namespace Enigma5.App.Extensions;

public static class ConfigurationExtensions
{
    public static bool IsHttpRequestCallAuthorized(this IConfiguration configuration, HttpContext httpContext, ILogger? logger = null)
    {
        var blacklists = configuration.GetHttpBlacklists();
        if (blacklists.Count == 0)
        {
            return true;
        }

        var requestMethod = httpContext.Request.Method;

        if (string.IsNullOrWhiteSpace(requestMethod))
        {
            logger?.LogError($"HttpContext request method resolved to null.");
            return false;
        }

        var requestLocalIp = httpContext.Connection.LocalIpAddress;
        if (requestLocalIp == null)
        {
            logger?.LogError($"HttpContext connection IP resolved to null.");
            return false;
        }

        var matchingBlacklists = blacklists
            .Where(item => item.Endpoint.MatchUrl(requestLocalIp, httpContext.Connection.LocalPort))
            .ToList();

        if (matchingBlacklists.Count == 0)
        {
            return true;
        }

        // Every blacklist that matches the endpoint applies: their rules are combined.
        var requestPath = httpContext.Request.Path;
        return !matchingBlacklists.Any(blacklist => blacklist.Items?.Any(
            item => requestPath.StartsWithSegments(item.Path)
            && item.Methods.Any(method => string.Equals(method, requestMethod, StringComparison.OrdinalIgnoreCase))
        ) ?? false);
    }

    public static bool IsHubMethodCallAuthorized(this IConfiguration configuration, HubInvocationContext hubInvocationContext, ILogger? logger = null)
    {
        var blacklists = configuration.GetHubBlacklists();
        if (blacklists.Count == 0)
        {
            return true;
        }
        
        var httpContext = hubInvocationContext.Context.GetHttpContext();
        var requestLocalPort = (httpContext?.Connection.LocalPort ?? hubInvocationContext.Context.Items[Common.Constants.HubConnectionLocalPortKey]) as int?;

        if (!requestLocalPort.HasValue)
        {
            logger?.LogError($"HttpContext connection port resolved to null.");
            return false;
        }

        if ((httpContext?.Connection.LocalIpAddress ?? hubInvocationContext.Context.Items[Common.Constants.HubConnectionLocalIpKey]) is not IPAddress requestLocalIp)
        {
            logger?.LogError($"HttpContext connection IP resolved to null.");
            return false;
        }

        var matchingBlacklists = blacklists
            .Where(item => item.Endpoint.MatchUrl(requestLocalIp, requestLocalPort.Value))
            .ToList();

        if (matchingBlacklists.Count == 0)
        {
            return true;
        }

        // Every blacklist that matches the endpoint applies: their rules are combined.
        return !matchingBlacklists.Any(blacklist => blacklist.Items?.Any(
            item => item.Methods?.Any(method => string.Equals(method, hubInvocationContext.HubMethodName, StringComparison.OrdinalIgnoreCase)) ?? false
        ) ?? false);
    }

    // A blacklist only applies if its endpoint is an absolute URL with an IP address as host (see MatchUrl). It must
    // also cover the node's endpoint on its port: an endpoint the node listens on with more addresses than the
    // blacklist names is open on the others (Enigma5.Docs, Chapter 14).
    public static void WarnAboutBlacklistsThatNeverMatch(this IConfiguration configuration, ILogger logger)
    {
        var nodeEndpoints = configuration.GetSection("Kestrel:EndPoints").GetChildren()
            .Select(item => item["Url"])
            .OfType<string>()
            .Select(url => (Url: url, Binding: ParseNodeEndpoint(url)))
            .Where(item => item.Binding is not null)
            .Select(item => (item.Url, Binding: item.Binding!.Value))
            .ToList();

        WarnAboutBlacklists("HttpBlacklists", [.. configuration.GetHttpBlacklists().Select(item => item.Endpoint)], nodeEndpoints, logger);
        WarnAboutBlacklists("HubBlacklists", [.. configuration.GetHubBlacklists().Select(item => item.Endpoint)], nodeEndpoints, logger);
    }

    private static void WarnAboutBlacklists(string section, List<string?> blacklistEndpoints, List<(string Url, (IPAddress? Address, int Port) Binding)> nodeEndpoints, ILogger logger)
    {
        var valid = new List<(string Endpoint, IPAddress Address, int Port)>();
        foreach (var endpoint in blacklistEndpoints)
        {
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var parsedUrl) || !IPAddress.TryParse(parsedUrl.Host, out var address))
            {
                logger.LogWarning("The {Section} entry with endpoint {Endpoint} never applies: the endpoint must be an absolute URL with an IP address as host.", section, endpoint);
                continue;
            }
            valid.Add((endpoint!, address, parsedUrl.Port));
        }

        // Without endpoints in the configuration (for example in tests, or with --urls) there is nothing to compare.
        if (nodeEndpoints.Count == 0)
        {
            return;
        }

        foreach (var (endpoint, address, port) in valid)
        {
            var onPort = nodeEndpoints.Where(item => item.Binding.Port == port).ToList();
            if (onPort.Count == 0)
            {
                logger.LogWarning("The {Section} entry with endpoint {Endpoint} never applies: the node has no endpoint on port {Port}.", section, endpoint, port);
                continue;
            }
            foreach (var (url, binding) in onPort)
            {
                if (!valid.Any(other => other.Port == port && Covers(other.Address, binding.Address)))
                {
                    logger.LogWarning("The {Section} entry with endpoint {Endpoint} covers only part of the node's endpoint {NodeEndpoint}: connections to its other addresses are not checked against these rules. Use an endpoint of 0.0.0.0 or [::] with this port, or bind the node's endpoint to that address.", section, endpoint, url);
                }
            }
        }
    }

    // The address a node's endpoint listens on, or null for every address (0.0.0.0, [::], *, + or a host name,
    // as Kestrel binds those); localhost counts as more than one address. Null if the URL cannot be read.
    private static (IPAddress? Address, int Port)? ParseNodeEndpoint(string url)
    {
        try
        {
            var binding = BindingAddress.Parse(url);
            var host = binding.Host.Trim('[', ']');
            if (IPAddress.TryParse(host, out var address))
            {
                return (address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) ? null : address.Normalize(), binding.Port);
            }
            return (null, binding.Port);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    // Whether a blacklist on blacklistAddress sees every connection to a node's endpoint on nodeAddress (null: every
    // address).
    private static bool Covers(IPAddress blacklistAddress, IPAddress? nodeAddress)
    => blacklistAddress.Equals(IPAddress.Any)
    || blacklistAddress.Equals(IPAddress.IPv6Any)
    || (nodeAddress is not null && blacklistAddress.Normalize().Equals(nodeAddress));

    public static void WarnAboutInvalidSettings(this IConfiguration configuration, ILogger logger)
    {
        foreach (var setting in configuration.GetInvalidSettings())
        {
            logger.LogWarning("The setting {Setting} has the value {Value}, which cannot be read. The default {Default} is used instead.", setting.Key, setting.Value, setting.DefaultValue);
        }
    }

    public static List<HttpBlacklistDto> GetHttpBlacklists(this IConfiguration configuration)
    => configuration.GetSection("HttpBlacklists").Get<List<HttpBlacklistDto>>() ?? [];

    public static List<HubBlacklistDto> GetHubBlacklists(this IConfiguration configuration)
    => configuration.GetSection("HubBlacklists").Get<List<HubBlacklistDto>>() ?? [];
}
